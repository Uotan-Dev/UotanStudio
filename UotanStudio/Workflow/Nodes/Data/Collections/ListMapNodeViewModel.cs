using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Applies one installed composite to each element in order, stopping on the first failure.
/// <para>按顺序对每个元素调用同一已安装复合节点，首次失败即停止。</para></summary>
public sealed class ListMapNodeViewModel : FlowNodeViewModel
{
    /// <summary>Upper bound on mapped elements, matching the loop guard so a malformed list cannot run unbounded.<para>映射元素数量上限，与循环守卫一致，避免异常列表无界执行。</para></summary>
    public const int MaxElements = NodeExecutionEngine.MaxLoopIterations;

    /// <summary>
    /// Creates a map node with the specified display title.
    /// <para>创建具有指定显示标题的映射节点。</para>
    /// </summary>
    /// <param name="title">The display title of the node. <para>节点的显示标题。</para></param>
    public ListMapNodeViewModel(string title) : base(title, NodeCategory.Flow)
    {
    }

    /// <summary>Creates a list mapper with an installed operation selector.<para>创建带已安装操作选择器的列表映射节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static ListMapNodeViewModel CreateMapNode()
    {
        var node = new ListMapNodeViewModel("Map List")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.List.Map"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "List", PortType = NodePortType.List, IsRequired = true });
        node.Input.Add(CompositeOperation.CreateSelector("Operation", condition: false));
        node.Output.Add(new NodeConnectorViewModel { Title = "Results", PortType = NodePortType.List });
        node.Output.Add(new NodeConnectorViewModel { Title = "Count", PortType = NodePortType.Number });
        return node;
    }

    /// <inheritdoc/>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        WriteOutput("Results", null);
        WriteOutput("Count", null);
        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();
        var items = NodeDataUtil.ToBoundedList(ReadInput("List"), MaxElements, token);
        var operation = CompositeOperation.Resolve(this, condition: false);
        if (items.Count == 0 && operation.GetExecutionError() is { } error)
        {
            throw new InvalidOperationException(error);
        }
        var results = new List<object?>(items.Count);
        foreach (var item in items)
        {
            results.Add(await operation.InvokeAsync(this, item, context).ConfigureAwait(false));
            context.ReportProgress(results.Count / (double)items.Count);
        }

        token.ThrowIfCancellationRequested();
        WriteOutput("Results", results);
        WriteOutput("Count", (double)results.Count);
        context.Log.Write(LogLevel.Info, Title, $"Mapped {results.Count} element(s).");
    }
}