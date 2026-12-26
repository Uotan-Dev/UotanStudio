using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Retry node view model that repeats a body flow for a configured number of attempts.
/// <para>重试节点视图模型，按配置的尝试次数重复执行体流程。</para>
/// </summary>
public class RetryNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a retry node with the specified display title.
    /// <para>创建具有指定显示标题的重试节点。</para>
    /// </summary>
    /// <param name="title">The display title of the node. <para>节点的显示标题。</para></param>
    public RetryNodeViewModel(string title) : base(title, NodeCategory.Flow)
    {
    }

    /// <inheritdoc />
    public override NodeFlowKind FlowKind => NodeFlowKind.Loop;

    /// <summary>
    /// Creates the default retry node with count and delay inputs and body/completed flow outputs.
    /// <para>创建默认重试节点，包含次数与延迟输入以及循环体/完成流输出。</para>
    /// </summary>
    /// <returns>The configured node instance. <para>配置完成的节点实例。</para></returns>
    public static FlowNodeViewModel CreateRetryNode()
    {
        var node = new RetryNodeViewModel("Retry")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Execution.Retry"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        node.Input.Add(new NodeConnectorViewModel { Title = "Count", PortType = NodePortType.Number, InitialValue = 3d });
        node.Input.Add(new NodeConnectorViewModel { Title = "DelayMs", PortType = NodePortType.Number, InitialValue = 0d });
        node.Output.Add(new NodeConnectorViewModel { Title = "Body", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Body });
        node.Output.Add(new NodeConnectorViewModel { Title = "Completed", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Completed });
        return node;
    }

    /// <summary>
    /// Executes the retry node by recording its configured attempt count and delay; the engine performs the iterations.
    /// <para>执行重试节点，仅记录配置的尝试次数与延迟；迭代由执行引擎完成。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution. <para>表示异步执行的任务。</para></returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        var count = NodeDataUtil.ToInt(ReadInput("Count"), 3);
        var delay = NodeDataUtil.ToInt(ReadInput("DelayMs"), 0);
        context.Log.Write(LogLevel.Info, Title,
            $"Retry configured for {count} attempt(s) with {Math.Max(0, delay)} ms delay.  已配置重试。");
        context.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }
}