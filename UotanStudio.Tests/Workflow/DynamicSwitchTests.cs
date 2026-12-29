using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Projects;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class DynamicSwitchTests : IDisposable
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
    public void Cases_ReorderAndRemove_RetainsMovedEdgesAndReplaysOriginalPorts()
    {
        var node = AddSwitch();
        var cases = Cases(node);
        var a = node.Output[0];
        var b = node.Output[1];
        var first = Connect(a);
        var second = Connect(b);
        var fallback = Connect(node.Output[^1]);

        cases.InitialValue = "B\nA\nC";
        Assert.Same(b, node.Output[0]);
        Assert.Same(a, node.Output[1]);
        Assert.Equal([first, second, fallback], _editor.Connections.ToArray());
        var c = node.Output[2];
        var third = Connect(c);
        _editor.SelectConnection(first);
        _editor.PendingConnection.Source = a;

        cases.InitialValue = "C\nB";
        Assert.Null(_editor.SelectedConnection);
        Assert.Null(_editor.PendingConnection.Source);
        Assert.False(first.Target!.HasConnectedSource);
        Assert.Equal([second, fallback, third], _editor.Connections.ToArray());
        Assert.Same(c, node.Output[0]);

        _editor.Undo();
        Assert.Same(a, node.Output[1]);
        Assert.True(first.Target!.HasConnectedSource);
        Assert.Equal([first, second, fallback, third], _editor.Connections.ToArray());
        _editor.Undo();
        Assert.DoesNotContain(third, _editor.Connections);
        _editor.Undo();
        _editor.Undo();
        Assert.DoesNotContain(c, node.Output);
        _editor.Redo();
        Assert.Same(c, node.Output[2]);
        _editor.Redo();
        _editor.Redo();
        _editor.Redo();
        Assert.Equal([second, fallback, third], _editor.Connections.ToArray());
        Assert.Same(third.Source, node.Output[0]);
        Assert.Empty(WorkflowGraphValidation.Validate(_editor.Nodes, _editor.Connections));
    }

    [Fact]
    public void Cases_BatchReplacement_UndoesBothDisconnectsTogether()
    {
        var left = AddSwitch();
        var right = AddSwitch();
        var first = Connect(left.Output[0]);
        var second = Connect(right.Output[1]);
        _editor.SetSelection([left, right]);

        _editor.BatchInputs.Single(input => input.Title == "Cases").TextValue = "New";
        Assert.Empty(_editor.Connections);
        _editor.Undo();
        Assert.Equal([first, second], _editor.Connections.ToArray());
        Assert.Same(first.Source, left.Output[0]);
        Assert.Same(second.Source, right.Output[1]);
        _editor.Redo();
        Assert.Empty(_editor.Connections);
        Assert.Equal("New", Cases(right).InitialValue);
    }

    [Theory]
    [InlineData("中文\nOther", false)]
    [InlineData("duplicate\nduplicate", true)]
    public async Task LoadFromAsync_SavedCases_RestoresLastValidWiringAndDraftValidation(string text, bool invalid)
    {
        var node = AddSwitch();
        Cases(node).InitialValue = "中文\nOther";
        var edge = Connect(node.Output[0]);
        Cases(node).InitialValue = text;
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var path = Path.Combine(directory.FullName, "switch.uotannode");
            Assert.True(await WorkflowPersistenceService.SaveAsync(path, _editor.Nodes, _editor.Connections, token));
            var snapshot = await WorkflowPersistenceService.LoadAsync(path, token);
            Assert.NotNull(snapshot);
            Assert.Equal(edge.Source!.StableId, Assert.Single(snapshot.Connections).SourcePortId);
            await _editor.LoadFromAsync(snapshot);
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        var restored = _editor.Nodes.Single(item => item.InstanceId == node.InstanceId);
        Assert.Equal(text, Cases(restored).InitialValue);
        Assert.Equal("Case: 中文", restored.Output[0].Title);
        Assert.Same(restored.Output[0], Assert.Single(_editor.Connections).Source);
        Assert.Equal(invalid, SwitchNodeViewModel.GetError(restored) is not null);
        Assert.False(_editor.IsDirty);
        if (invalid)
        {
            var issues = WorkflowGraphValidation.Validate(_editor.Nodes, _editor.Connections,
                forExecution: true, deferConditionalRequirements: true);
            Assert.Contains(issues, issue => ReferenceEquals(issue.Node, restored));
        }

        Cases(restored).InitialValue = "Other";
        Assert.Empty(_editor.Connections);
        Assert.DoesNotContain(restored, _editor.FailedNodes);
        Assert.False(restored.HasValidationError);
        _editor.Undo();
        Assert.Same(restored.Output[0], Assert.Single(_editor.Connections).Source);
        Assert.Equal(invalid, SwitchNodeViewModel.GetError(restored) is not null);
    }

    [Theory]
    [InlineData("Data.List.Map", "Operation")]
    [InlineData("Flow.Loop.While", "Condition")]
    [InlineData("Flow.Loop.DoWhile", "Condition")]
    public void Build_UninstalledComposite_PreservesExactSelectionWithoutSubstitution(string type, string title)
    {
        const string key = "visual.Uninstalled.MixedCase";
        var node = NodeTypeRegistry.Create(type)!;
        var selector = node.Input.Single(port => port.Title == title);
        selector.InitialValue = key;
        var snapshot = WorkflowPersistenceService.CloneForEditing(new WorkflowSnapshot
        {
            Nodes = WorkflowPersistenceService.BuildNodeDtos([node])
        });
        var dto = Assert.Single(snapshot.Nodes);
        Assert.Equal(key, dto.InputInitialValuesByPortId![selector.StableId]);
        dto.InputInitialValues = null;

        var runtime = WorkflowRuntimeBuilder.Build(snapshot);

        Assert.Empty(runtime.Errors);
        var restored = Assert.Single(runtime.Nodes);
        Assert.Equal(key, restored.Input.Single(port => port.Title == title).InitialValue);
        Assert.NotNull(CompositeOperation.GetError(restored, condition: title == "Condition"));
    }

    private SwitchNodeViewModel AddSwitch()
    {
        var node = SwitchNodeViewModel.CreateSwitchNode();
        _editor.AddNode(node);
        return node;
    }

    private NodeConnectionViewModel Connect(NodeConnectorViewModel source)
    {
        var target = AddSwitch().Input.Single(input => input.Title == "Flow");
        _editor.CreateConnection(source, target);
        return Assert.Single(_editor.Connections, edge => edge.Target == target);
    }

    private static NodeConnectorViewModel Cases(FlowNodeViewModel node)
        => node.Input.Single(input => input.Title == "Cases");
}