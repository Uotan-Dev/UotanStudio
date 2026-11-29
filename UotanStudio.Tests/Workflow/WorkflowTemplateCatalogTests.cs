using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Templates;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public class WorkflowTemplateCatalogTests
{
    [Theory]
    [InlineData("image-repack")]
    [InlineData("boot-cmdline")]
    [InlineData("config-edit")]
    [InlineData("partition-backup")]
    [InlineData("safe-flash")]
    [InlineData("ota-extract")]
    [InlineData("wizard-boot-patch")]
    public void CreatePackage_BuiltInTemplate_ReturnsWorkflowTemplateWithoutCompositePorts(string templateKey)
    {
        var package = WorkflowTemplateCatalog.CreatePackage(templateKey);

        Assert.NotNull(package);
        Assert.Equal(VisualPluginKind.WorkflowTemplate, package.Kind);
        Assert.NotEmpty(package.Graph.Nodes);
        Assert.NotEmpty(package.Manifest.RequiredNodeTypes);
        var requiredNodeTypes = package.Manifest.RequiredNodeTypes;
        Assert.All(package.Graph.Nodes,
            node => Assert.Contains(node.TypeKey, requiredNodeTypes, StringComparer.OrdinalIgnoreCase));
        Assert.Empty(package.Inputs);
        Assert.Empty(package.Outputs);
    }

    [Fact]
    public void TryCreatePackage_MissingTemplate_ReturnsFalseWithError()
    {
        var created = WorkflowTemplateCatalog.TryCreatePackage("missing-template", out _, out var error);

        Assert.False(created);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}