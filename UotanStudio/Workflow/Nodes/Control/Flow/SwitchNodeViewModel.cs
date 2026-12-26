using System.Buffers;
using System.Globalization;
using System.Text;
using Avalonia;
using UotanStudio.Hash.Digests;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

internal sealed class SwitchNodeViewModel : FlowNodeViewModel
{
    private const int MaxCases = 64;
    private const int MaxCaseLength = 256;
    private const string CasePrefix = "Case: ";
    private readonly NodeConnectorViewModel _cases = new()
    {
        Title = "Cases",
        PortType = NodePortType.Text,
        IsConfiguration = true,
        IsMultiline = true,
        HintResourceKey = "Node_Hint_SwitchCases",
        InitialValue = "A\nB"
    };

    private bool _invalidCases;

    private SwitchNodeViewModel() : base("Switch", NodeCategory.Flow)
    {
        TypeKey = "Flow.Condition.Switch";
        Location = new Point(100, 100);
        Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow, MaxConnections = 1 });
        Input.Add(new NodeConnectorViewModel { Title = "Value", PortType = NodePortType.Text, InitialValue = string.Empty });
        Input.Add(_cases);
        Output.Add(new NodeConnectorViewModel
        {
            Title = "Default",
            DisplayResourceKey = "Node_Conn_DefaultBranch",
            PortType = NodePortType.Flow,
            FlowRole = NodeFlowRole.Default
        });
        _cases.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(NodeConnectorViewModel.InitialValue))
            {
                RefreshCases();
            }
        };
        RefreshCases();
    }

    /// <inheritdoc />
    public override NodeFlowKind FlowKind => NodeFlowKind.Switch;

    internal static SwitchNodeViewModel CreateSwitchNode() => new();

    internal static string? GetError(FlowNodeViewModel node)
        => node is SwitchNodeViewModel { _invalidCases: true }
            ? LanguageService.Instance.GetString("Node_Error_SwitchCases") : null;

    internal static void RestoreOutputs(FlowNodeViewModel node, IEnumerable<string> outputTitles)
    {
        if (node is not SwitchNodeViewModel { _invalidCases: true } draft)
        {
            return;
        }
        var labels = new List<string>();
        var hasDefault = false;
        foreach (var title in outputTitles)
        {
            if (!hasDefault && title == "Default")
            {
                hasDefault = true;
                continue;
            }
            if (title is null || title.Length > CasePrefix.Length + MaxCaseLength
                || !title.StartsWith(CasePrefix, StringComparison.Ordinal)
                || !TryAddLabel(labels, title.AsSpan(CasePrefix.Length)))
            {
                return;
            }
        }
        if (hasDefault && labels.Count > 0)
        {
            draft.ApplyCases(labels);
        }
    }

    private void RefreshCases()
    {
        var text = (_cases.InitialValue as string).AsSpan();
        var labels = new List<string>();
        while (!text.IsEmpty)
        {
            var end = text.IndexOfAny('\r', '\n');
            var line = end < 0 ? text : text[..end];
            if (!TryAddLabel(labels, line.Trim()))
            {
                _invalidCases = true;
                return;
            }
            if (end < 0)
            {
                break;
            }
            text = text[end..].StartsWith("\r\n", StringComparison.Ordinal) ? text[(end + 2)..] : text[(end + 1)..];
        }
        _invalidCases = labels.Count == 0;
        if (!_invalidCases)
        {
            ApplyCases(labels);
        }
    }

    private static bool TryAddLabel(List<string> labels, ReadOnlySpan<char> value)
    {
        if (labels.Count == MaxCases || value.Length is 0 or > MaxCaseLength || value.Trim().Length != value.Length)
        {
            return false;
        }
        var remaining = value;
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var consumed) != OperationStatus.Done
                || rune.Value is 0x0A or 0x0B or 0x0C or 0x0D or 0x85 or 0x2028 or 0x2029)
            {
                return false;
            }
            remaining = remaining[consumed..];
        }
        var label = value.ToString();
        if (labels.Contains(label))
        {
            return false;
        }
        labels.Add(label);
        return true;
    }

    private void ApplyCases(List<string> labels)
    {
        var existing = Output.ToDictionary(port => port.Title, StringComparer.Ordinal);
        var branches = new List<NodeConnectorViewModel>(labels.Count + 1);
        foreach (var label in labels)
        {
            var title = CasePrefix + label;
            if (!existing.TryGetValue(title, out var branch))
            {
                branch = new NodeConnectorViewModel
                {
                    Title = title,
                    DisplayName = label,
                    PortId = "case-" + Sha256.ComputeHexLower(Encoding.UTF8.GetBytes(label)),
                    PortType = NodePortType.Flow,
                    FlowRole = NodeFlowRole.Case
                };
            }
            branches.Add(branch);
        }
        branches.Add(existing["Default"]);
        RestoreBranches(branches);
    }

    internal void RestoreBranches(IReadOnlyList<NodeConnectorViewModel> outputs)
    {
        for (var i = Output.Count - 1; i >= 0; i--)
        {
            if (!outputs.Contains(Output[i]))
            {
                Output.RemoveAt(i);
            }
        }
        for (var i = 0; i < outputs.Count; i++)
        {
            var index = Output.IndexOf(outputs[i]);
            if (index < 0)
            {
                Output.Insert(i, outputs[i]);
            }
            else if (index != i)
            {
                Output.Move(index, i);
            }
        }
    }

    /// <inheritdoc />
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (_invalidCases || _cases.HasRuntimeSource)
        {
            throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Error_SwitchCases"));
        }
        var value = Convert.ToString(ReadInput("Value"), CultureInfo.InvariantCulture);
        var selected = Output.FirstOrDefault(port => port.FlowRole == NodeFlowRole.Case
            && port.Title.AsSpan(CasePrefix.Length).SequenceEqual(value))
            ?? Output.Single(port => port.FlowRole == NodeFlowRole.Default);
        foreach (var port in Output)
        {
            port.Data = port == selected;
        }
        return Task.CompletedTask;
    }
}