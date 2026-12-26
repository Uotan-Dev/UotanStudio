using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Loop and jump declarations; the execution engine owns iteration and dispatch.
/// <para>循环与跳转节点声明；迭代与分派由执行引擎负责。</para></summary>
internal static class LoopNodes
{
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

    internal static async Task<bool> EvaluateAsync(FlowNodeViewModel node, int index, INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var result = await CompositeOperation.InvokeAsync(node, true, (double)index, context).ConfigureAwait(false);
        context.CancellationToken.ThrowIfCancellationRequested();
        return result is bool condition
            ? condition
            : throw new InvalidDataException(LanguageService.Instance.GetString("Node_Graph_InvalidConditionResult"));
    }

    private static FlowNodeViewModel CreateConditionalLoop(string title, string typeKey, NodeFlowKind kind)
    {
        var node = CreateLoop(title, typeKey, kind);
        node.Input.Add(CompositeOperation.CreateSelector("Condition", condition: true));
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Limit",
            PortType = NodePortType.Number,
            InitialValue = (double)NodeExecutionEngine.MaxLoopIterations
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
            if (FlowKind is NodeFlowKind.While or NodeFlowKind.DoWhile
                && CompositeOperation.GetError(this, condition: true, validateExecution: FlowKind == NodeFlowKind.DoWhile) is { } error)
            {
                throw new InvalidOperationException(error);
            }

            return Task.CompletedTask;
        }
    }
}