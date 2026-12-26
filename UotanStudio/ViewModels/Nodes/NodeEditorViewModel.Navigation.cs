using System.Collections.Specialized;
using Avalonia;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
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
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasFailures));
            }
        }
    } = [];

    public bool HasFailures => FailedNodes.Count > 0;

    [RelayCommand]
    private void FitAll() => ViewportRequested?.Invoke(NodeViewportAction.FitAll);

    [RelayCommand]
    private void FocusSelection() => ViewportRequested?.Invoke(NodeViewportAction.FocusSelection);

    [RelayCommand]
    private void FocusFailure(FlowNodeViewModel? node)
    {
        node ??= FailedNodes.FirstOrDefault();
        if (node is not null && Nodes.Contains(node))
        {
            SetSelection([node]);
            FocusSelection();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void ValidateGraph()
    {
        var issues = WorkflowGraphValidation.Validate(Nodes, Connections, forExecution: true,
            deferConditionalRequirements: true, requireEntryExit: ResourcePackage is null).ToList();
        foreach (var node in Nodes)
        {
            var messages = issues.Where(issue => ReferenceEquals(issue.Node, node)).Select(issue => issue.Message);
            var message = string.Join(Environment.NewLine, messages);
            node.ExecutionError = message;
            node.ValidationMessage = message;
        }
        FailedNodes = [.. issues.Where(issue => issue.Node is not null).Select(issue => issue.Node!).Distinct()];
        var errors = issues.Select(issue => issue.DisplayText)
            .Distinct(StringComparer.Ordinal).ToList();
        if (errors.Count == 0)
        {
            ExecutionStatus = LanguageService.Instance.GetString("Node_Graph_Valid");
        }
        else
        {
            ExecutionStatus = string.Join(Environment.NewLine, errors);
            IsExecutionLogExpanded = true;
            AppendExecutionLog(ExecutionStatus);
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
        }
        else if (e.OldItems is not null)
        {
            foreach (FlowNodeViewModel node in e.OldItems)
            {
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
            if (e.Action != NotifyCollectionChangedAction.Reset)
            {
                ClearNodeValidation(node);
            }
            node.IsEditingLocked = IsExecuting;
            foreach (var port in node.Input.Concat(node.Output))
            {
                port.IsEditingLocked = IsExecuting;
            }
            AttachNodePropertyTracking(node);
        }
        if (e.Action == NotifyCollectionChangedAction.Remove)
        {
            foreach (var node in Nodes)
            {
                ClearNodeValidation(node);
            }
        }
        OnPropertyChanged(nameof(CanRun));
        RunCommand.NotifyCanExecuteChanged();
        PreviewCommand.NotifyCanExecuteChanged();
        ValidateGraphCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Clears stale validation and execution errors on a node after a graph edit.</summary>
    private void ClearNodeValidation(FlowNodeViewModel node)
    {
        if (!node.HasValidationError && node.ExecutionError.Length == 0)
        {
            return;
        }
        node.ValidationMessage = string.Empty;
        node.ExecutionError = string.Empty;
        if (FailedNodes.Contains(node))
        {
            FailedNodes = [.. FailedNodes.Where(failed => failed != node)];
        }
    }

    /// <summary>Clears stale validation on both endpoints of the added or removed connections.</summary>
    private void ClearConnectionValidation(NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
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