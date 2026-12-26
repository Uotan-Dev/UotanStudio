using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodePackagePortTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_EncodedLiteral_OmitsOnlySensitiveSources(bool sensitive)
    {
        var encoder = DataNodeViewModel.CreateEncodeNode();
        var text = encoder.Input.Single(port => port.Title == "Text");
        text.InitialValue = "sample";
        var sink = sensitive
            ? VBMetaSignNodeViewModel.CreateSignNode().Input.Single(port => port.Title == "Private Key")
            : DataNodeViewModel.CreateChecksumNode().Input.Single(port => port.Title == "Data");
        var connection = new NodeConnectionViewModel(encoder.Output.Single(), sink);

        var package = VisualPluginPackageBuilder.Create("Encode", "test.encode", VisualPluginKind.CompositeNode,
            [encoder], [connection]);

        var snapshot = Assert.Single(package.Graph.Nodes);
        Assert.Equal(sensitive ? null : "sample", snapshot.InputInitialValues?.GetValueOrDefault("Text"));
        Assert.Equal(sensitive ? null : "sample", snapshot.InputInitialValuesByPortId?.GetValueOrDefault(text.StableId));
        Assert.Equal(sensitive, Assert.Single(package.Outputs).IsSensitive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Composite_ImagePathRoundTrip_PreservesContractAndRespectsPortability(bool portable)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var path = Path.Combine(directory.FullName, "ports.json");
            var image = Path.Combine(directory.FullName, "vbmeta.img");
            var node = VBMetaSignNodeViewModel.CreateSignNode();
            var input = node.Input.Single(port => port.Title == "VBMeta");
            input.InitialValue = image;
            input.ExposeOnComposite = true;
            var package = VisualPluginPackageBuilder.Create("Ports", "test.ports", VisualPluginKind.CompositeNode,
                [node], [], portable: portable);

            await VisualPluginFile.SaveAsync(path, package, token);
            var loaded = await VisualPluginFile.LoadAsync(path, token);
            var snapshot = Assert.Single(loaded.Graph.Nodes);
            var definition = Assert.Single(loaded.Inputs, port => port.PortId == input.StableId);
            Assert.Equal("ImagePath", definition.PortType);
            Assert.Equal("ImagePath", Assert.Single(snapshot.InputPorts, port => port.Id == input.StableId).PortType);
            Assert.Equal(portable ? null : image, definition.DefaultValue);
            Assert.Equal(portable ? null : image, snapshot.InputInitialValuesByPortId?.GetValueOrDefault(input.StableId));
            Assert.Equal(portable ? null : image, snapshot.InputInitialValues?.GetValueOrDefault(input.Title));
            var restored = new CompositeNodeViewModel(loaded);
            var port = Assert.Single(restored.Input, item => item.StableId == definition.Id);
            Assert.Equal(NodePortType.Path, port.PortType);
            Assert.Equal(NodePortType.ImagePath, port.SemanticType);
            Assert.False(NodeDataUtil.CanConnect(NodePortType.DirectoryPath, port.SemanticType));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}