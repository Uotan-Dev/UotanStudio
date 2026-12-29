using System.Collections.Specialized;
using Avalonia;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    internal event Action<NodeViewportAction>? ViewportRequested;
    internal Func<Point>? InsertionLocationProvider { get; set; }

    public bool IsExecutionLogExpanded
    {
        get;
        set => SetProperty(ref field, value);
    } = false;

    public IReadOnlyList<FlowNodeViewModel> FailedNodes
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasFailures));
            }
        }
    } = [];

    public bool HasFailures => FailedNodes.Count > 0;

    private void ResetDocumentResults()
    {
        _resultVersion++;
        FailedNodes = [];
        foreach (var node in Nodes)
        {
            node.ExecutionError = string.Empty;
            node.ValidationMessage = string.Empty;
            node.ExecutionStatus = NodeExecutionStatus.Idle;
        }
        ExecutionProgress = 0.0;
        ExecutionStatus = LanguageService.Instance.GetString("Node_StatusReady");
        PatchReview.Reset();
        IsExecutionLogExpanded = false;
        ExecutionLog.Clear();
    }

    [RelayCommand]
    private void FitAll() => ViewportRequested?.Invoke(NodeViewportAction.FitAll);

    [RelayCommand(CanExecute = nameof(HasSelectedNodes))]
    private void FocusSelection() => ViewportRequested?.Invoke(NodeViewportAction.FocusSelection);

    [RelayCommand]
    private void FocusFailure(FlowNodeViewModel? node)
    {
        node ??= FailedNodes.FirstOrDefault();
        if (node is not null && FailedNodes.Contains(node) && Nodes.Contains(node))
        {
            SetSelection([node]);
            FocusSelection();
        }
    }

    private void OnNodesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_suppressDirtyTracking)
        {
            MarkDirty();
        }
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            DetachAllPropertyTracking();
            FailedNodes = [];
        }
        else if (e.OldItems is not null)
        {
            foreach (FlowNodeViewModel node in e.OldItems)
            {
                ClearNodeValidation(node);
                DetachPropertyTracking(node);
                foreach (var port in node.Input.Concat(node.Output))
                {
                    DetachPropertyTracking(port);
                }
            }
        }
        var added = e.Action == NotifyCollectionChangedAction.Reset
            ? Nodes : e.NewItems?.Cast<FlowNodeViewModel>() ?? [];
        foreach (var node in added)
        {
            ClearNodeValidation(node);
            node.IsEditingLocked = IsExecuting;
            foreach (var port in node.Input.Concat(node.Output))
            {
                port.IsEditingLocked = IsExecuting;
            }
            AttachNodePropertyTracking(node);
        }
        if (e.Action is NotifyCollectionChangedAction.Remove or NotifyCollectionChangedAction.Replace)
        {
            foreach (var node in Nodes)
            {
                ClearNodeValidation(node);
            }
        }
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Clears stale validation and execution errors on a node after a graph edit. <para>编辑图后清除节点上失效的校验与执行错误。</para></summary>
    private void ClearNodeValidation(FlowNodeViewModel node)
    {
        if (node.ExecutionStatus == NodeExecutionStatus.Failed)
        {
            node.ExecutionStatus = NodeExecutionStatus.Idle;
        }
        node.ValidationMessage = string.Empty;
        node.ExecutionError = string.Empty;
        if (FailedNodes.Contains(node))
        {
            FailedNodes = [.. FailedNodes.Where(failed => failed != node)];
        }
    }

    /// <summary>Clears stale validation on both endpoints of the added or removed connections. <para>清除新增或移除连接两端的过期校验信息。</para></summary>
    private void ClearConnectionValidation(NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var node in Nodes)
            {
                ClearNodeValidation(node);
            }
            return;
        }
        if (e.OldItems is not null)
        {
            foreach (NodeConnectionViewModel connection in e.OldItems)
            {
                ClearConnectorValidation(connection.Source);
                ClearConnectorValidation(connection.Target);
            }
        }
        if (e.NewItems is not null)
        {
            foreach (NodeConnectionViewModel connection in e.NewItems)
            {
                ClearConnectorValidation(connection.Source);
                ClearConnectorValidation(connection.Target);
            }
        }
    }

    private void ClearConnectorValidation(NodeConnectorViewModel? connector)
    {
        if (connector is null)
        {
            return;
        }
        foreach (var node in Nodes)
        {
            if (node.Input.Contains(connector) || node.Output.Contains(connector))
            {
                ClearNodeValidation(node);
                return;
            }
        }
    }
}

internal enum NodeViewportAction
{
    FitAll,
    FocusSelection,
    Reset
}