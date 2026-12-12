using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Flow control node view model, providing conditional branch, loop, delay, parallel, and termination capabilities.
/// <para>流程控制节点视图模型，提供条件分支、循环、延迟、并行和终止功能。</para>
/// </summary>
public class FlowControlNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a flow control node with the specified title.
    /// <para>创建具有指定标题的流程控制节点。</para>
    /// </summary>
    /// <param name="title">
    /// The display title of the node.
    /// <para>节点的显示标题。</para>
    /// </param>
    public FlowControlNodeViewModel(string title) : base(title, NodeCategory.Flow)
    {
    }

    /// <summary>Operation selector of the consolidated execution node.<para>收敛执行节点的操作选择器。</para></summary>
    private static readonly NodeInputDeclaration ExecutionOperation = new("Operation", NodePortType.Text, "Delay")
    {
        Choices = ["Delay", "Terminate"],
        IsConfiguration = true
    };

    /// <summary>Delay duration, relevant only while the operation pauses the flow.
    /// <para>延迟时长，仅在操作暂停流程时相关。</para></summary>
    private static readonly NodeInputDeclaration ExecutionMilliseconds = new("Milliseconds", NodePortType.Number, 0d)
    {
        VisibleWhen = NodePortVisibility.MayEqualAny(ExecutionOperation, "Delay")
    };

    /// <summary>Termination reason, relevant only while the operation terminates the run.
    /// <para>终止原因，仅在操作终止整次运行时相关。</para></summary>
    private static readonly NodeInputDeclaration ExecutionReason = new("Reason", NodePortType.Text, string.Empty)
    {
        VisibleWhen = NodePortVisibility.MayEqualAny(ExecutionOperation, "Terminate")
    };

    /// <inheritdoc />
    public override NodeFlowKind FlowKind => TypeKey switch
    {
        "Flow.Condition.Branch" or "Flow.Applicability.Gate" => NodeFlowKind.Branch,
        "Flow.Collection.Loop" => NodeFlowKind.Loop,
        "Flow.Execution.Parallel" => NodeFlowKind.Parallel,
        _ => NodeFlowKind.None
    };

    /// <summary>
    /// Creates a default branch node that selects execution paths based on a boolean input.
    /// <para>创建默认的条件分支节点，根据布尔输入选择执行路径。</para>
    /// </summary>
    public static FlowControlNodeViewModel CreateBranchNode()
    {
        var node = new FlowControlNodeViewModel("Branch")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Condition.Branch"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Condition", PortType = NodePortType.Boolean });
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow, MaxConnections = 1 });
        node.Output.Add(new NodeConnectorViewModel { Title = "True", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.True });
        node.Output.Add(new NodeConnectorViewModel { Title = "False", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.False });
        return node;
    }

    /// <summary>
    /// Creates a default loop node that repeats a sub-flow a specified number of times.
    /// <para>创建默认的循环节点，按指定次数重复执行子流程。</para>
    /// </summary>
    public static FlowControlNodeViewModel CreateLoopNode()
    {
        var node = new FlowControlNodeViewModel("Loop")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Collection.Loop"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Count", PortType = NodePortType.Number });
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        node.Output.Add(new NodeConnectorViewModel { Title = "Body", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Body });
        node.Output.Add(new NodeConnectorViewModel { Title = "Completed", PortType = NodePortType.Flow, FlowRole = NodeFlowRole.Completed });
        node.Output.Add(new NodeConnectorViewModel { Title = "Index", PortType = NodePortType.Number });
        return node;
    }

    /// <summary>
    /// Creates a default delay node that pauses the flow for a specified number of milliseconds.
    /// <para>创建默认的延迟节点，在流程中暂停指定毫秒数。</para>
    /// </summary>
    public static FlowControlNodeViewModel CreateDelayNode()
    {
        var node = new FlowControlNodeViewModel("Delay")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Execution.Delay"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Milliseconds", PortType = NodePortType.Number });
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        node.Output.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        return node;
    }

    /// <summary>
    /// Creates a default parallel node that runs multiple sub-flows concurrently.
    /// <para>创建默认的并行执行节点，同时运行多个子流程。</para>
    /// </summary>
    public static FlowControlNodeViewModel CreateParallelNode()
    {
        var node = new FlowControlNodeViewModel("Parallel")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Execution.Parallel"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        node.Output.Add(new NodeConnectorViewModel { Title = "Branch A", PortType = NodePortType.Flow });
        node.Output.Add(new NodeConnectorViewModel { Title = "Branch B", PortType = NodePortType.Flow });
        return node;
    }

    /// <summary>
    /// Creates a default terminate node that immediately aborts the entire workflow execution.
    /// <para>创建默认的终止节点，立即中止整个工作流执行。</para>
    /// </summary>
    public static FlowControlNodeViewModel CreateTerminateNode()
    {
        var node = new FlowControlNodeViewModel("Terminate")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Execution.Terminate"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        node.Input.Add(new NodeConnectorViewModel { Title = "Reason", PortType = NodePortType.Text });
        return node;
    }


    /// <summary>
    /// Creates the consolidated execution node that pauses the flow or terminates the whole run, selected by the
    /// operation port; the delay duration and the termination reason stay hidden unless their operation applies.
    /// <para>创建收敛的执行节点：按操作端口暂停流程或终止整次运行；延迟时长与终止原因只在所属操作生效时可见。</para>
    /// </summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static FlowControlNodeViewModel CreateExecutionNode()
    {
        var node = new FlowControlNodeViewModel("Execution")
        {
            Location = new Point(100, 100),
            TypeKey = "Flow.Execution"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        foreach (var declaration in new[] { ExecutionOperation, ExecutionMilliseconds, ExecutionReason })
        {
            node.Input.Add(new NodeConnectorViewModel
            {
                Title = declaration.Title,
                PortType = declaration.PortType,
                InitialValue = declaration.InitialValue,
                Choices = declaration.Choices?.Select(value => new NodePortChoice(value)).ToArray() ?? [],
                IsConfiguration = declaration.IsConfiguration,
                IsVisibleWhen = declaration.VisibleWhen
            });
        }
        node.Output.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow });
        return node;
    }

    /// <summary>
    /// Executes the flow-control node according to its type key.
    /// <para>按节点类型键执行对应的流程控制节点。</para>
    /// </summary>
    /// <param name="context">
    /// The execution context.
    /// <para>执行上下文。</para>
    /// </param>
    /// <returns>
    /// A task representing the asynchronous execution.
    /// <para>表示异步执行的任务。</para>
    /// </returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        switch (TypeKey)
        {
            case "Flow.Condition.Branch":
                ExecuteBranch(context);
                break;
            case "Flow.Collection.Loop":
                ExecuteLoop(context);
                break;
            case "Flow.Execution.Delay":
                return ExecuteDelayAsync(context);
            case "Flow.Execution":
                return ExecuteExecutionAsync(context);
            case "Flow.Execution.Parallel":
                context.Log.Write(LogLevel.Info, Title, "Parallel branches dispatched.  分支并行分派。");
                break;
            case "Flow.Execution.Terminate":
                {
                    var declared = Convert.ToString(ReadInput("Reason"), System.Globalization.CultureInfo.InvariantCulture);
                    context.Log.Write(LogLevel.Warn, Title, "Terminate requested.  请求终止工作流。");
                    throw new WorkflowTerminatedException(declared);
                }
            default:
                return base.ExecuteAsync(context);
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private void ExecuteBranch(INodeExecutionContext context)
    {
        var condition = NodeDataUtil.ToBool(ReadInput("Condition"), false);
        WriteOutput("True", condition);
        WriteOutput("False", !condition);
        context.Log.Write(LogLevel.Info, Title, $"Branch condition = {condition}.  分支条件评估。");
    }

    private void ExecuteLoop(INodeExecutionContext context)
    {
        var count = NodeDataUtil.ToInt(ReadInput("Count"), 0);
        context.Log.Write(LogLevel.Info, Title, $"Loop iterations planned: {count}.  计划循环 {count} 次。");
    }

    private Task ExecuteExecutionAsync(INodeExecutionContext context)
    {
        var operation = Convert.ToString(ReadInput("Operation"), System.Globalization.CultureInfo.InvariantCulture)?.Trim();
        if (string.Equals(operation, "Terminate", StringComparison.OrdinalIgnoreCase))
        {
            var declared = Convert.ToString(ReadInput("Reason"), System.Globalization.CultureInfo.InvariantCulture);
            context.Log.Write(LogLevel.Warn, Title, "Terminate requested.  请求终止工作流。");
            throw new WorkflowTerminatedException(declared);
        }
        return ExecuteDelayAsync(context);
    }

    private async Task ExecuteDelayAsync(INodeExecutionContext context)
    {
        var milliseconds = NodeDataUtil.ToInt(ReadInput("Milliseconds"), 0);
        await Task.Delay(Math.Max(0, milliseconds), context.CancellationToken).ConfigureAwait(false);
        context.Log.Write(LogLevel.Info, Title, $"Paused for {Math.Max(0, milliseconds)} ms.  已延迟。");
    }
}