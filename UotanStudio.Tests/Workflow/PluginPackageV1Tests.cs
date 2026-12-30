using System.Text;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class PluginPackageV1Tests
{
    [Fact]
    public void PackageFormat_UsesOnlyVersionOne()
    {
        Assert.Equal(1, VisualPluginPackage.CurrentFormatVersion);
        Assert.Equal(1, VisualPluginPackage.MinimumReadableFormatVersion);
        var package = CreatePackage("test.v1.format", VisualPluginKind.WorkflowTemplate);

        Assert.Empty(VisualPluginValidation.Validate(package));
        package.FormatVersion = 2;
        Assert.Contains(VisualPluginValidation.Validate(package), error => error.Contains("format version", StringComparison.OrdinalIgnoreCase));
        package.FormatVersion = 4;
        Assert.Contains(VisualPluginValidation.Validate(package), error => error.Contains("format version", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Bundle_WorkflowTemplateWithScriptAsset_RoundTripsAtVersionOne()
    {
        var root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var projectRoot = Path.Combine(root, "project");
            Directory.CreateDirectory(projectRoot);
            var sourcePath = Path.Combine(root, "main.js");
            const string script = "function main(input) { return { value: input.value + 1 }; }";
            await File.WriteAllTextAsync(sourcePath, script, new UTF8Encoding(false), TestContext.Current.CancellationToken);
            var asset = await VisualPluginAssetStore.CopyIntoProjectAsync("script.main", sourcePath, projectRoot,
                "test.v1.asset", TestContext.Current.CancellationToken);
            var package = CreatePackage("test.v1.asset", VisualPluginKind.WorkflowTemplate);
            package.Assets.Add(asset);
            var bundlePath = Path.Combine(root, "script-plugin.uotanplugin");

            await VisualPluginBundle.SaveAsync(bundlePath, package, projectRoot, TestContext.Current.CancellationToken);
            var loaded = VisualPluginBundle.Load(bundlePath);

            Assert.Equal(1, loaded.FormatVersion);
            Assert.Equal(VisualPluginKind.WorkflowTemplate, loaded.Kind);
            var loadedAsset = Assert.Single(loaded.Assets);
            Assert.Equal("script.main", loadedAsset.Id);
            using var stream = new MemoryStream();
            await VisualPluginBundle.CopyAssetAsync(loaded, loadedAsset.Id, stream, TestContext.Current.CancellationToken);
            Assert.Equal(script, Encoding.UTF8.GetString(stream.ToArray()));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void LegacyDependencyKindRestriction_IsRemovedForVersionOne()
    {
        var package = CreatePackage("test.v1.dependencies", VisualPluginKind.WorkflowTemplate);
        package.Manifest.Dependencies.Add(new VisualPluginDependency { Id = "test.other" });
        package.Manifest.Conflicts.Add("test.conflict");

        Assert.Empty(VisualPluginValidation.Validate(package));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PackageBuilder_SensitiveLiteral_OmitsValueFromSnapshot(bool sensitive)
    {
        var encoder = DataNodeViewModel.CreateEncodeNode();
        var text = encoder.Input.Single(port => port.Title == "Text");
        text.InitialValue = "sample";
        var sink = sensitive
            ? VBMetaSignNodeViewModel.CreateSignNode().Input.Single(port => port.Title == "Private Key")
            : DataNodeViewModel.CreateChecksumNode().Input.Single(port => port.Title == "Data");
        var connection = new NodeConnectionViewModel(encoder.Output.Single(), sink);

        var package = VisualPluginPackageBuilder.Create("Encode", "test.encode", VisualPluginKind.WorkflowTemplate,
            [encoder], [connection]);

        var snapshot = Assert.Single(package.Graph.Nodes);
        Assert.Equal(sensitive ? null : "sample", snapshot.InputInitialValues?.GetValueOrDefault("Text"));
        Assert.Equal(sensitive ? null : "sample", snapshot.InputInitialValuesByPortId?.GetValueOrDefault(text.StableId));
    }

    private static VisualPluginPackage CreatePackage(string id, VisualPluginKind kind)
    {
        var node = new JavaScriptNodeViewModel();
        return VisualPluginPackageBuilder.Create("V1 package", id, kind, [node], []);
    }
}