using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal sealed class ConditionNodes : FlowNodeViewModel
{
    private static readonly NodeInputDeclaration BooleanOperator = new("Operator", NodePortType.Text, "And")
    {
        Choices = ["And", "Or", "Xor", "Not"]
    };

    private static readonly NodeInputDeclaration CompareOperator = new("Operator", NodePortType.Text, "Less")
    {
        Choices = ["Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual"]
    };

    private readonly NodeConnectorViewModel _operator;

    private ConditionNodes(string title, string typeKey, NodePortType type, object initialValue, NodeInputDeclaration operation)
        : base(title, NodeCategory.Flow)
    {
        TypeKey = typeKey;
        Location = new Point(100, 100);
        Input.Add(new NodeConnectorViewModel { Title = "Left", PortType = type, InitialValue = initialValue });
        Input.Add(new NodeConnectorViewModel
        {
            Title = "Right",
            PortType = type,
            InitialValue = type == NodePortType.Number ? 2d : initialValue,
            IsVisibleWhen = type == NodePortType.Boolean ? NodePortVisibility.NotEquals(operation, "Not") : null
        });
        _operator = new NodeConnectorViewModel
        {
            Title = operation.Title,
            PortType = operation.PortType,
            InitialValue = operation.InitialValue,
            Choices = operation.Choices!.Select(value => new NodePortChoice(value)).ToArray(),
            IsConfiguration = true
        };
        Input.Add(_operator);
        Output.Add(new NodeConnectorViewModel { Title = "Result", PortType = NodePortType.Boolean });
    }

    internal static ConditionNodes CreateCompareNode()
        => new("Compare", "Flow.Condition.Compare", NodePortType.Number, 0d, CompareOperator);

    internal static ConditionNodes CreateBooleanNode()
        => new("Boolean", "Flow.Condition.Boolean", NodePortType.Boolean, false, BooleanOperator);

    internal static string? GetError(FlowNodeViewModel node)
        => node is ConditionNodes condition && condition._operator.SelectedChoice is null
            ? LanguageService.Instance.GetString("Node_Error_ConditionOperator") : null;

    /// <inheritdoc />
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var operation = (_operator.Data ?? _operator.InitialValue) as string;
        var result = TypeKey == "Flow.Condition.Compare"
            ? Compare(operation, NodeDataUtil.ToDouble(ReadInput("Left")), NodeDataUtil.ToDouble(ReadInput("Right")))
            : EvaluateBoolean(operation, NodeDataUtil.ToBool(ReadInput("Left")));
        WriteOutput("Result", result);
        return Task.CompletedTask;
    }

    private static bool Compare(string? operation, double left, double right) => operation switch
    {
        "Equal" => left == right,
        "NotEqual" => left != right,
        "Less" => left < right,
        "LessOrEqual" => left <= right,
        "Greater" => left > right,
        "GreaterOrEqual" => left >= right,
        _ => throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Error_ConditionOperator"))
    };

    private bool EvaluateBoolean(string? operation, bool left) => operation switch
    {
        "And" => left && NodeDataUtil.ToBool(ReadInput("Right")),
        "Or" => left || NodeDataUtil.ToBool(ReadInput("Right")),
        "Xor" => left ^ NodeDataUtil.ToBool(ReadInput("Right")),
        "Not" => !left,
        _ => throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Error_ConditionOperator"))
    };
}