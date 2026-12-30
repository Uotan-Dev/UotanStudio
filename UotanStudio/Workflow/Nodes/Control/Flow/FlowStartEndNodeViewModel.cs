using Avalonia;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Entry node of a workflow graph. It has no inputs and exposes one flow output.
/// <para>工作流图的入口节点。没有输入，提供一个流程输出。</para></summary>
public sealed class StartNodeViewModel : FlowNodeViewModel
{
    /// <summary>Stable type key of the start node. <para>开始节点的稳定类型键。</para></summary>
    public const string StartTypeKey = "Flow.Start";

    /// <summary>Creates a start node with its single flow output. <para>创建带单个流程输出的开始节点。</para></summary>
    public StartNodeViewModel() : base("Start", NodeCategory.Flow)
    {
        TypeKey = StartTypeKey;
        Location = new Point(100, 100);
        Output.Add(new NodeConnectorViewModel
        {
            Title = "Completed",
            PortType = NodePortType.Flow,
            PortId = "completed",
            DisplayResourceKey = "Node_Conn_Flow"
        });
    }

    /// <summary>Creates a start node for the node catalog. <para>为节点目录创建开始节点。</para></summary>
    /// <returns>The start node. <para>开始节点。</para></returns>
    public static StartNodeViewModel CreateStartNode() => new();

    /// <inheritdoc />
    public override Task ExecuteAsync(INodeExecutionContext context) => Task.CompletedTask;
}

/// <summary>Terminal node of a workflow graph. Reaching it ends the whole run normally.
/// <para>工作流图的结束节点。到达后整次运行正常结束。</para></summary>
public sealed class EndNodeViewModel : FlowNodeViewModel
{
    /// <summary>Stable type key of the end node. <para>结束节点的稳定类型键。</para></summary>
    public const string EndTypeKey = "Flow.End";

    /// <summary>Creates an end node with its single flow input. <para>创建带单个流程输入的结束节点。</para></summary>
    public EndNodeViewModel() : base("End", NodeCategory.Flow)
    {
        TypeKey = EndTypeKey;
        Location = new Point(100, 100);
        Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow, PortId = "flow", MaxConnections = 1 });
    }

    /// <summary>Creates an end node for the node catalog. <para>为节点目录创建结束节点。</para></summary>
    /// <returns>The end node. <para>结束节点。</para></returns>
    public static EndNodeViewModel CreateEndNode() => new();

    /// <inheritdoc />
    public override Task ExecuteAsync(INodeExecutionContext context) => Task.CompletedTask;
}