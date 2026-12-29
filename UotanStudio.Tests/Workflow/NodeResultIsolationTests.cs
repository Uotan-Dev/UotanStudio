using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodeResultIsolationTests : IDisposable
{
    private readonly HashSet<string> _previousKeys = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly NodeEditorViewModel _editor = new(showVisualPluginWorkspace: false);

    public void Dispose()
    {
        _editor.Dispose();
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_previousKeys.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    [Fact]
    public void CloseAllDocuments_ReturnToDraft_PreservesHistoryButNotResults()
    {
        Assert.True(_editor.DraftDocument.IsActive);
        var node = AddFailure();
        _editor.OpenDocument(new NodeProjectDocument("A"));
        Assert.False(_editor.DraftDocument.IsActive);
        AssertResultsCleared();
        AddFailure();

        _editor.CloseAllDocuments();

        Assert.True(_editor.DraftDocument.IsActive);
        Assert.Same(node, Assert.Single(_editor.Nodes));
        AssertResultsCleared();
        _editor.Undo();
        Assert.Empty(_editor.Nodes);
    }

    [Fact]
    public void ActivateDocument_AfterFailure_ResetsResultsWithoutChangingSavedGraph()
    {
        _editor.OpenDocument(new NodeProjectDocument("B"));
        _editor.OpenDocument(new NodeProjectDocument("A"));
        var node = AddFailure();
        _editor.MarkSaved();

        Assert.True(_editor.ActivateDocument("B"));

        AssertResultsCleared();
        Assert.False(_editor.HasUnsavedChanges);
        Assert.True(_editor.ActivateDocument("A"));
        Assert.Same(node, Assert.Single(_editor.Nodes));
        Assert.Equal(NodeExecutionStatus.Idle, node.ExecutionStatus);
        Assert.Empty(node.ExecutionError);
        Assert.Null(node.ValidationMessage);
        Assert.True(_editor.CanUndo);
        AssertResultsCleared();
    }

    [Fact]
    public void CloseDocument_InactiveThenActive_OnlyResetsActiveResults()
    {
        _editor.OpenDocument(new NodeProjectDocument("B"));
        _editor.OpenDocument(new NodeProjectDocument("A"));
        var node = AddFailure();

        Assert.True(_editor.CloseDocument("B"));
        Assert.Contains(node, _editor.FailedNodes);
        Assert.True(_editor.HasPatchReview);
        Assert.True(_editor.CloseDocument("A"));

        AssertResultsCleared();
        Assert.Empty(_editor.Nodes);
    }

    [Fact]
    public void Clear_AfterFailure_ClearsReviewOutcomeAndTruncation()
    {
        AddFailure();

        _editor.Clear();

        AssertResultsCleared();
    }

    [Fact]
    public void Undo_FailedNodeAddition_RemovesFailureAndRedoDoesNotRestoreIt()
    {
        var node = AddFailure();

        _editor.Undo();

        Assert.Empty(_editor.Nodes);
        Assert.Empty(_editor.FailedNodes);
        Assert.False(_editor.HasFailures);
        _editor.Redo();
        Assert.Same(node, Assert.Single(_editor.Nodes));
        Assert.Null(node.ValidationMessage);
        Assert.Equal(NodeExecutionStatus.Idle, node.ExecutionStatus);
        Assert.Empty(_editor.FailedNodes);
    }

    [Fact]
    public void Undo_PropertyEdit_ClearsFailureOnReplayedNode()
    {
        var node = AddFailure();
        node.CustomName = "Edited";
        Assert.DoesNotContain(node, _editor.FailedNodes);
        node.ValidationMessage = "invalid";
        node.ExecutionError = "invalid";
        _editor.FailedNodes = [node];
        Assert.Contains(node, _editor.FailedNodes);

        _editor.Undo();

        Assert.Same(node, Assert.Single(_editor.Nodes));
        Assert.Null(node.ValidationMessage);
        Assert.Empty(_editor.FailedNodes);
    }

    [Fact]
    public void Nodes_Reset_DropsDetachedFailureEntries()
    {
        AddFailure();

        _editor.Nodes.Clear();

        Assert.Empty(_editor.FailedNodes);
        Assert.False(_editor.HasFailures);
    }

    private FlowNodeViewModel AddFailure()
    {
        var node = SwitchNodeViewModel.CreateSwitchNode();
        node.Input.Single(port => port.Title == "Cases").InitialValue = "duplicate\nduplicate";
        _editor.AddNode(node);
        node.ValidationMessage = "Duplicate switch case.";
        node.ExecutionError = "Duplicate switch case.";
        _editor.FailedNodes = [node];
        _editor.ExecutionLog.Add(new LogEntry(
            DateTime.UnixEpoch, LogLevel.Warn, "NodeEditor", "Duplicate switch case."));
        _editor.IsExecutionLogExpanded = true;
        Assert.Contains(node, _editor.FailedNodes);
        Assert.True(node.HasValidationError);
        Assert.NotEmpty(_editor.ExecutionLog);
        Assert.True(_editor.IsExecutionLogExpanded);
        node.ExecutionStatus = NodeExecutionStatus.Failed;
        _editor.ExecutionProgress = 0.5;
        _editor.PatchReview.Publish(new ExecutionResult
        {
            PatchOutcome = PatchRunOutcome.Conflict,
            PatchChanges = [new PatchChange("data.txt", PatchChangeKind.Modified, 1, 2, null, null)],
            CompositeReportTruncated = true
        });
        Assert.True(_editor.HasPatchReview);
        return node;
    }

    private void AssertResultsCleared()
    {
        Assert.Empty(_editor.ExecutionLog);
        Assert.False(_editor.IsExecutionLogExpanded);
        Assert.Equal(0.0, _editor.ExecutionProgress);
        Assert.Equal(LanguageService.Instance.GetString("Node_StatusReady"), _editor.ExecutionStatus);
        Assert.Empty(_editor.FailedNodes);
        Assert.False(_editor.HasFailures);
        Assert.Empty(_editor.PatchChanges);
        Assert.False(_editor.HasPatchReview);
        Assert.False(_editor.CompositeReportTruncated);
    }
}