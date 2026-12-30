using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

internal static class LoopNodes
{
    internal static readonly string[] ConditionOperators =
        ["Equal", "NotEqual", "Less", "LessOrEqual", "Greater", "GreaterOrEqual"];

    internal static FlowNodeViewModel CreateForEachNode()
    {
        var node = CreateLoop("For Each", "Flow.Collection.ForEach", NodeFlowKind.ForEach);
        node.Input.Add(new NodeConnectorViewModel { Title = "List", PortType = NodePortType.List, IsRequired = true });
        node.Output.Add(new NodeConnectorViewModel { Title = "Item", PortType = NodePortType.Any });
        return node;
    }

    internal static FlowNodeViewModel CreateWhileNode() =>
        CreateConditionalLoop("While", "Flow.Loop.While", NodeFlowKind.While);

    internal static FlowNodeViewModel CreateDoWhileNode() =>
        CreateConditionalLoop("Do While", "Flow.Loop.DoWhile", NodeFlowKind.DoWhile);

    internal static FlowNodeViewModel CreateBreakNode() =>
        new LoopNode("Break", "Flow.Loop.Break", NodeFlowKind.Break);

    internal static FlowNodeViewModel CreateContinueNode() =>
        new LoopNode("Continue", "Flow.Loop.Continue", NodeFlowKind.Continue);

    internal static string? GetError(FlowNodeViewModel node)
    {
        var condition = node.Input.FirstOrDefault(port => port.Title == "Condition");
        return condition is { InitialValue: string value } && ConditionOperators.Contains(value, StringComparer.Ordinal)
            ? null
            : LanguageService.Instance.GetString("Node_Error_ConditionOperator");
    }

    internal static bool Evaluate(FlowNodeViewModel node, int index)
    {
        var operation = node.ReadInput("Condition") as string;
        var value = NodeDataUtil.ToDouble(node.ReadInput("Value"), double.NaN);
        if (!double.IsFinite(value))
        {
            throw new InvalidDataException(LanguageService.Instance.GetString("Node_Error_LoopOperand"));
        }
        return operation switch
        {
            "Equal" => index == value,
            "NotEqual" => index != value,
            "Less" => index < value,
            "LessOrEqual" => index <= value,
            "Greater" => index > value,
            "GreaterOrEqual" => index >= value,
            _ => throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Error_ConditionOperator"))
        };
    }

    private static FlowNodeViewModel CreateConditionalLoop(string title, string typeKey, NodeFlowKind kind)
    {
        var node = CreateLoop(title, typeKey, kind);
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Condition",
            PortType = NodePortType.Text,
            InitialValue = "Less",
            Choices = [.. ConditionOperators.Select(value => new NodePortChoice(value))],
            IsConfiguration = true,
            DisplayResourceKey = "Node_Conn_Operator"
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Value",
            PortType = NodePortType.Number,
            InitialValue = 2d,
            DisplayResourceKey = "Node_Conn_Value"
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Limit",
            PortType = NodePortType.Number,
            InitialValue = (double)NodeExecutionEngine.MaxLoopIterations,
            DisplayResourceKey = "Node_Conn_Limit"
        });
        return node;
    }

    private static FlowNodeViewModel CreateLoop(string title, string typeKey, NodeFlowKind kind)
    {
        var node = new LoopNode(title, typeKey, kind);
        node.Output.Add(new NodeConnectorViewModel { Title = "Body", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Body });
        node.Output.Add(new NodeConnectorViewModel { Title = "Completed", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Completed });
        node.Output.Add(new NodeConnectorViewModel { Title = "Index", PortType = NodePortType.Number });
        return node;
    }

    private sealed class LoopNode : FlowNodeViewModel
    {
        internal LoopNode(string title, string typeKey, NodeFlowKind kind) : base(title, NodeCategory.Flow)
        {
            TypeKey = typeKey;
            FlowKind = kind;
            Location = new Point(100, 100);
            Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow, MaxConnections = 1 });
        }

        public override NodeFlowKind FlowKind { get; }

        public override Task ExecuteAsync(INodeExecutionContext context)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }
    }
}