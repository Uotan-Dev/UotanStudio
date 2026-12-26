using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Nodes.EditorCommands;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    public Services.Ui.Workspace.IWorkflowDocuments? Documents { get; set; }
    private IReadOnlyList<NodeConnectorViewModel> _selectedParameterInputs = [];

    /// <summary>Relevant data and configuration inputs; flow belongs on the canvas.<para>相关的数据与配置输入；流端口仍归属画布。</para></summary>
    /// <value>The parameter inputs of the current selection.<para>当前选区的参数输入。</para></value>
    public IReadOnlyList<NodeConnectorViewModel> SelectedParameterInputs => _selectedParameterInputs;

    private sealed record SwitchState(object? Text, NodeConnectorViewModel[] Outputs);

    private IEditorCommand CreateInputEdit(NodeConnectorViewModel input, object? original, object? value)
    {
        if (original is not SwitchState before || input.OwnerNode is not SwitchNodeViewModel node)
        {
            return new PropertyChangeCommand($"Edit input {input.Title}", next => input.InitialValue = next, original, value);
        }

        return new SwitchEditCommand(this, node, input, before, value);
    }

    private sealed class SwitchEditCommand(NodeEditorViewModel editor, SwitchNodeViewModel node,
        NodeConnectorViewModel input, SwitchState before, object? value) : IEditorCommand
    {
        private readonly List<(int Index, NodeConnectionViewModel Edge)> _removed = [];
        private SwitchState? _after;

        public string DisplayName => "Edit switch cases";

        public void Execute()
        {
            if (_after is null)
            {
                input.InitialValue = value;
                _after = new SwitchState(input.InitialValue, [.. node.Output]);
                var missing = before.Outputs.Except(node.Output).ToHashSet();
                for (var i = 0; missing.Count > 0 && i < editor.Connections.Count; i++)
                {
                    var edge = editor.Connections[i];
                    if (edge.Source is { } source && missing.Contains(source))
                    {
                        _removed.Add((i, edge));
                    }
                }
            }
            else
            {
                Restore(_after);
            }
            foreach (var (_, edge) in _removed)
            {
                editor.Connections.Remove(edge);
            }
            UpdateTracking(before);
        }

        public void Undo()
        {
            Restore(before);
            UpdateTracking(_after!);
            foreach (var (index, edge) in _removed)
            {
                editor.Connections.Insert(Math.Min(index, editor.Connections.Count), edge);
            }
        }

        private void Restore(SwitchState state)
        {
            input.InitialValue = state.Text;
            node.RestoreBranches(state.Outputs);
            editor._trackedPropertyValues[(input, nameof(input.InitialValue))] = state;
        }

        private void UpdateTracking(SwitchState previous)
        {
            foreach (var port in previous.Outputs.Except(node.Output))
            {
                editor.DetachPropertyTracking(port);
                var pending = editor.PendingConnection;
                if (pending.Source == port || pending.PreviewTarget == port)
                {
                    pending.Source = null;
                    pending.PreviewTarget = null;
                    pending.PreviewText = null;
                }
            }
            foreach (var port in node.Output)
            {
                editor.AttachPropertyTracking(port);
            }
            editor.ClearNodeValidation(node);
        }
    }

    private void RefreshParameterPresentation()
    {
        OnPropertyChanged(nameof(SelectedSafety));
        var sources = Connections.Where(edge => edge.Target is not null)
            .GroupBy(edge => edge.Target!).ToDictionary(group => group.Key, group => group.First().Source);
        var owners = Nodes.SelectMany(node => node.Output.Select(port => (port, node)))
            .GroupBy(pair => pair.port).ToDictionary(group => group.Key, group => group.First().node);
        foreach (var node in Nodes)
        {
            foreach (var input in node.Input)
            {
                AttachPropertyTracking(input);
                var source = sources.GetValueOrDefault(input);
                var owner = source is null ? null : owners.GetValueOrDefault(source);
                input.SourceDescription = source is null ? string.Empty : (owner?.DisplayHeader ?? string.Empty) + " → " + source.LocalizedTitle;
            }
            node.RefreshCanvasInputs();
        }
        var visible = SelectedNode is not { } selected ? [] : selected.Input.Where(port =>
            port.PortType != NodePortType.Flow
            && (port.IsVisibleWhen?.Invoke(selected) != false || port.HasConnectedSource)).ToArray();
        if (!_selectedParameterInputs.SequenceEqual(visible))
        {
            _selectedParameterInputs = visible;
            OnPropertyChanged(nameof(SelectedParameterInputs));
        }
    }
}