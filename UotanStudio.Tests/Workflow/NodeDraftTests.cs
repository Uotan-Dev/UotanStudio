using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodeDraftTests : IDisposable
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
    public async Task SaveDraftAsync_PublishesConnectedGraphAndKeepsLiveUndoHistory()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var solution = Path.Combine(directory.FullName, "Demo.uotan");
            var session = new ProjectSession();
            await session.CreateNewSolutionAsync(solution, token);
            using var editor = new NodeEditorViewModel(false);
            var workspace = new ProjectWorkspaceCoordinator { NodeEditor = editor };
            var start = new StartNodeViewModel();
            var end = new EndNodeViewModel();
            editor.AddNode(start);
            editor.AddNode(end);
            editor.CreateConnection(Assert.Single(start.Output), Assert.Single(end.Input));
            var original = editor.DraftDocument;

            Assert.True(await editor.SaveDraftAsync("Flow", async snapshot =>
            {
                if (!await session.CreateNodeProjectFromSnapshotAsync(snapshot, token))
                {
                    return false;
                }
                await workspace.RestoreWorkflowAsync(snapshot.ProjectName, snapshot);
                return true;
            }));

            Assert.Same(original, editor.ActiveDocument);
            Assert.True(original.IsActive);
            Assert.Equal("Flow", editor.ActiveDocumentTitle);
            Assert.False(editor.DraftDocument.IsDirty);
            Assert.False(editor.HasUnsavedChanges);
            Assert.Empty(editor.DraftDocument.Nodes);
            var data = new ProjectDataWorkspace();
            var reopened = new ProjectSession(data);
            Assert.True(await reopened.OpenProjectFromPathAsync(solution, token));
            var saved = data.Workflows["Flow"];
            Assert.Equal(2, saved.Nodes.Count);
            var edge = Assert.Single(saved.Connections);
            Assert.Equal(start.InstanceId, edge.SourceInstanceId);
            Assert.Equal(end.InstanceId, edge.TargetInstanceId);
            editor.Undo();
            Assert.Empty(editor.Connections);
            Assert.True(editor.IsDirty);
            editor.Redo();
            Assert.Single(editor.Connections);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SaveDraftAsync_CancelOrCollision_PreservesDraftAndExistingFile()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var session = new ProjectSession();
            await session.CreateNewSolutionAsync(Path.Combine(directory.FullName, "Demo.uotan"), token);
            using var editor = new NodeEditorViewModel(false);
            var start = new StartNodeViewModel();
            editor.AddNode(start);
            var draft = editor.ActiveDocument;
            session.BeforeProjectChangeAsync = () => Task.FromResult(false);
            Task<bool> Commit(NodeProjectSnapshot snapshot) => session.CreateNodeProjectFromSnapshotAsync(snapshot, token);
            Assert.False(await editor.SaveDraftAsync("Flow", Commit));
            Assert.Empty(session.Context.NodeProjects);
            session.BeforeProjectChangeAsync = null;
            var nodes = Directory.CreateDirectory(session.Context.NodeProjectsDirectory!);
            var file = Path.Combine(nodes.FullName, "Flow.uotannode");
            await File.WriteAllTextAsync(file, "existing", token);
            await Assert.ThrowsAsync<IOException>(() => editor.SaveDraftAsync("Flow", Commit));
            Assert.Equal("existing", await File.ReadAllTextAsync(file, token));
            Assert.Empty(session.Context.NodeProjects);
            Assert.Same(draft, editor.ActiveDocument);
            Assert.Same(start, Assert.Single(editor.Nodes));
            Assert.True(editor.IsDirty);
            Assert.True(editor.CanUndo);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SaveDraftAsync_EditDuringCommit_PreservesNewerChanges()
    {
        using var editor = new NodeEditorViewModel(false);
        editor.AddNode(new StartNodeViewModel());
        Assert.False(await editor.SaveDraftAsync("Flow", snapshot =>
        {
            editor.AddNode(new EndNodeViewModel());
            Assert.Single(snapshot.Nodes);
            return Task.FromResult(editor.TryPromoteDraft("Flow", snapshot));
        }));
        Assert.True(editor.IsDirty);
        Assert.Equal(2, editor.Nodes.Count);
        var revisions = editor.CaptureRevisions();
        editor.Undo();
        editor.MarkSaved(revisions);
        Assert.True(editor.IsDirty);
        editor.MarkSaved(editor.CaptureRevisions());
        Assert.False(editor.IsDirty);
    }

    [Fact]
    public void ActiveDocumentTitle_BlankName_UsesDraftLabel_ElseProjectName()
    {
        using var editor = new NodeEditorViewModel(false);
        Assert.Equal(LanguageService.Instance.GetString("Node_Draft"), editor.ActiveDocumentTitle);
        editor.OpenDocument(new NodeProjectDocument("Flow"));
        Assert.Equal("Flow", editor.ActiveDocumentTitle);
    }

    [Fact]
    public void ActivateDraft_SwitchAndCloseRegisteredDocuments_PreservesDraftAndMarksActiveTab()
    {
        using var editor = new NodeEditorViewModel(false);
        var start = new StartNodeViewModel();
        editor.AddNode(start);
        var project = new NodeProjectDocument("Other");
        editor.OpenDocument(project);
        Assert.True(editor.DraftDocument.IsDirty);
        Assert.True(project.IsActive);
        Assert.False(editor.DraftDocument.IsActive);
        editor.MarkAllSaved();
        Assert.True(editor.HasUnsavedChanges);
        editor.ActivateDraftCommand.Execute(null);
        Assert.True(editor.DraftDocument.IsActive);
        Assert.False(project.IsActive);
        Assert.Same(start, Assert.Single(editor.Nodes));
        Assert.True(editor.ActivateDocument("Other"));
        editor.CloseAllDocuments();
        Assert.Same(start, Assert.Single(editor.Nodes));
        editor.Undo();
        Assert.Empty(editor.Nodes);
    }

    [Fact]
    public async Task CloseNodeProjectAsync_UnreadableSolution_DoesNotDropDocument()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var data = new ProjectDataWorkspace();
            var session = new ProjectSession(data);
            var solution = Path.Combine(directory.FullName, "Demo.uotan");
            await session.CreateNewSolutionAsync(solution, token);
            Assert.True(await session.CreateNodeProjectAsync("Flow", token));
            var original = data.Workflows["Flow"];
            await File.WriteAllTextAsync(solution, "{", token);
            await Assert.ThrowsAsync<InvalidDataException>(() => session.CloseNodeProjectAsync("Flow", token));
            Assert.Same(original, data.Workflows["Flow"]);
            Assert.True(Assert.Single(session.Context.NodeProjects).IsOpen);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}