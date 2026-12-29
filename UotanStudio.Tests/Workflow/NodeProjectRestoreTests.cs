using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodeProjectRestoreTests : IDisposable
{
    private readonly HashSet<string> _previousKeys = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_previousKeys.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    [Fact]
    public async Task OpenNodeProjectAsync_AlreadyOpenWithUnreadableFile_ActivatesUnsavedDocumentWithoutReloading()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var workspace = new ProjectDataWorkspace();
            var session = new ProjectSession(workspace);
            var solutionPath = Path.Combine(directory.FullName, "sample.uotan");
            await session.CreateNewSolutionAsync(solutionPath, token);
            Assert.True(await session.CreateNodeProjectAsync("First", token));
            Assert.True(await session.CreateNodeProjectAsync("Second", token));
            var original = workspace.Workflows["First"];
            original.Nodes.Add(new NodeDto { TypeKey = StartNodeViewModel.StartTypeKey, InstanceId = "unsaved" });
            var first = session.Context.NodeProjects.Single(project => project.Name == "First");
            var path = session.Context.ResolveNodeProjectPath(first);
            Assert.NotNull(path);
            await File.WriteAllTextAsync(path, "{", token);

            Assert.True(await session.OpenNodeProjectAsync("first", token));

            Assert.Same(original, workspace.Workflows["First"]);
            Assert.Equal("unsaved", Assert.Single(original.Nodes).InstanceId);
            Assert.Equal("First", workspace.ActiveWorkflowName);
            Assert.Equal("First", session.Context.ActiveNodeProject?.Name);
            var persisted = await SolutionPersistenceService.LoadSolutionAsync(solutionPath, token);
            Assert.NotNull(persisted?.NodeProjects);
            Assert.Equal("First", Assert.Single(persisted.NodeProjects, project => project.IsActive).Name);
            Assert.Equal("{", await File.ReadAllTextAsync(path, token));

            Assert.True(await session.CloseNodeProjectAsync("First", token));
            await Assert.ThrowsAsync<InvalidDataException>(() => session.OpenNodeProjectAsync("First", token));
            Assert.Equal("Second", workspace.ActiveWorkflowName);
            Assert.DoesNotContain("First", workspace.OpenWorkflowNames);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Current")]
    [InlineData("Other")]
    public async Task RestoreWorkflowAsync_MissingEndpoint_PreservesCurrentDocumentAndHistory(string name)
    {
        using var editor = new NodeEditorViewModel(showVisualPluginWorkspace: false);
        var workspace = new ProjectWorkspaceCoordinator { NodeEditor = editor };
        var original = new NodeProjectDocument("Current");
        editor.OpenDocument(original);
        var node = new StartNodeViewModel();
        editor.AddNode(node);
        var snapshot = ConnectedGraph();
        snapshot.Connections[0].TargetInstanceId = "missing";

        await Assert.ThrowsAsync<InvalidDataException>(() => workspace.RestoreWorkflowAsync(name, snapshot));

        Assert.Same(original, Assert.Single(editor.OpenDocuments));
        Assert.Same(original, editor.ActiveDocument);
        Assert.Same(node, Assert.Single(editor.Nodes));
        Assert.True(editor.IsDirty);
        Assert.True(editor.CanUndo);
        editor.Undo();
        Assert.Empty(editor.Nodes);
    }

    [Fact]
    public async Task RestoreWorkflowAsync_ValidGraph_PresentsConnectedCleanDocumentWithFreshHistory()
    {
        using var editor = new NodeEditorViewModel(showVisualPluginWorkspace: false);
        var workspace = new ProjectWorkspaceCoordinator { NodeEditor = editor };

        await workspace.RestoreWorkflowAsync("Flow", ConnectedGraph());

        Assert.Equal("Flow", editor.ActiveDocumentName);
        Assert.Same(editor.ActiveDocument, Assert.Single(editor.OpenDocuments));
        var edge = Assert.Single(editor.Connections);
        var start = editor.Nodes.Single(node => node.InstanceId == "start");
        var end = editor.Nodes.Single(node => node.InstanceId == "end");
        Assert.Same(Assert.Single(start.Output), edge.Source);
        var input = Assert.Single(end.Input);
        Assert.Same(input, edge.Target);
        Assert.True(input.HasConnectedSource);
        Assert.False(editor.IsDirty);
        Assert.False(editor.CanUndo);
        Assert.False(editor.CanRedo);
    }

    [Fact]
    public async Task OpenSolution_InvalidSecondGraph_LeavesCurrentEditorAndContextIntact()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var solution = Path.Combine(directory.FullName, "Incoming.uotan");
            var writer = new ProjectSession();
            await writer.CreateNewSolutionAsync(solution, token);
            Assert.True(await writer.CreateNodeProjectAsync("First", token));
            var broken = ConnectedGraph();
            broken.ProjectName = "Second";
            broken.Connections[0].TargetInstanceId = "missing";
            Assert.True(await writer.CreateNodeProjectFromSnapshotAsync(broken, token));
            using var editor = new NodeEditorViewModel(false);
            var original = new NodeProjectDocument("Original");
            editor.OpenDocument(original);
            editor.AddNode(new StartNodeViewModel());
            var session = new ProjectSession(new ProjectWorkspaceCoordinator { NodeEditor = editor });

            Assert.False(await session.OpenProjectFromPathAsync(solution, token));

            Assert.Null(session.CurrentProjectPath);
            Assert.Equal(ProjectOpenFailure.InvalidNodeProject, session.OpenFailure);
            Assert.EndsWith("Second.uotannode", session.OpenFailurePath, StringComparison.Ordinal);
            Assert.Same(original, Assert.Single(editor.OpenDocuments));
            Assert.Same(original, editor.ActiveDocument);
            Assert.True(editor.IsDirty);
            Assert.True(editor.CanUndo);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static NodeProjectSnapshot ConnectedGraph() => new()
    {
        Nodes =
        [
            new NodeDto { TypeKey = StartNodeViewModel.StartTypeKey, InstanceId = "start" },
            new NodeDto { TypeKey = EndNodeViewModel.EndTypeKey, InstanceId = "end" }
        ],
        Connections =
        [
            new ConnectionDto
            {
                SourceInstanceId = "start",
                SourcePortId = "completed",
                TargetInstanceId = "end",
                TargetPortId = "flow"
            }
        ]
    };
}