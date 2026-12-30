using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class WorkflowTemplateLibraryTests
{
    [Fact]
    public async Task ExportThenImport_AddsListEntryWithoutChangingCanvasAndEntryInsertsIntoAnotherCanvas()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            NodeFactoryRegistrar.RegisterAll();
            var pluginDirectory = Path.Combine(directory.FullName, "plugins");
            var trustPath = Path.Combine(directory.FullName, "trust.json");
            var manager = new VisualPluginManager(pluginDirectory, new PublisherTrustStore(trustPath));
            using var source = new NodeEditorViewModel(manager);
            var start = StartNodeViewModel.CreateStartNode();
            var end = EndNodeViewModel.CreateEndNode();
            source.AddNode(start);
            source.AddNode(end);
            source.CreateConnection(
                start.Output.Single(port => port.Title == "Completed"),
                end.Input.Single(port => port.Title == "Flow"));
            var package = source.CreateVisualPluginPackage("Roundtrip Template", "test.roundtrip", VisualPluginKind.WorkflowTemplate,
                description: "Template description", version: "2.3.4");
            Assert.Equal("2.3.4", package.Manifest.Version);
            Assert.Equal("Template description", package.Manifest.Description);
            var path = Path.Combine(directory.FullName, "roundtrip.uotanplugin.json");
            await VisualPluginFile.SaveAsync(path, package, TestContext.Current.CancellationToken);

            Assert.Empty(source.WorkflowTemplates);
            var nodeCount = source.Nodes.Count;
            var registration = await source.ImportTemplateToLibraryAsync(path, TestContext.Current.CancellationToken);

            Assert.True(registration.IsTemplate);
            Assert.True(registration.IsAvailable);
            Assert.Equal(nodeCount, source.Nodes.Count);
            Assert.Single(source.WorkflowTemplates);
            var imported = Assert.Single(source.WorkflowTemplates, item => item.Name == "Roundtrip Template");
            Assert.Equal("Template description", imported.Summary);
            Assert.Equal("2.3.4", imported.Version);
            Assert.True(source.AreWorkflowTemplatesExpanded);

            var reopenedManager = new VisualPluginManager(pluginDirectory, new PublisherTrustStore(trustPath));
            using var target = new NodeEditorViewModel(reopenedManager);
            var persisted = Assert.Single(target.WorkflowTemplates, item => item.Name == "Roundtrip Template");
            Assert.Equal("Template description", persisted.Summary);
            Assert.Equal("2.3.4", persisted.Version);
            persisted.CreateCommand.Execute(null);
            Assert.Equal(package.Graph.Nodes.Count, target.Nodes.Count);
            Assert.Contains(target.Nodes, node => node.TypeKey == StartNodeViewModel.StartTypeKey);
            Assert.Equal(imported.Name, persisted.Name);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}