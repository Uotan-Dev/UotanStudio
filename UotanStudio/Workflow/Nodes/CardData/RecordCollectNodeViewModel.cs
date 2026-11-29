using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Record collection node view model that gathers non-empty inputs into one named record.
/// <para>记录收集节点视图模型，把非空输入汇集为一个命名记录。</para>
/// </summary>
public class RecordCollectNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a record collection node with the specified display title.
    /// <para>创建具有指定显示标题的记录收集节点。</para>
    /// </summary>
    /// <param name="title">The display title of the node. <para>节点的显示标题。</para></param>
    public RecordCollectNodeViewModel(string title) : base(title, NodeCategory.Data)
    {
    }

    /// <summary>
    /// Creates the default record collection node with three inputs and record/count outputs.
    /// <para>创建默认记录收集节点，包含三个输入以及记录/计数输出。</para>
    /// </summary>
    /// <returns>The configured node instance. <para>配置完成的节点实例。</para></returns>
    public static FlowNodeViewModel CreateCollectNode()
    {
        var node = new RecordCollectNodeViewModel("Collect Record")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Record.Collect"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "First", PortType = NodePortType.Any });
        node.Input.Add(new NodeConnectorViewModel { Title = "Second", PortType = NodePortType.Any });
        node.Input.Add(new NodeConnectorViewModel { Title = "Third", PortType = NodePortType.Any, IsAdvanced = true });
        node.Output.Add(new NodeConnectorViewModel { Title = "Record", PortType = NodePortType.Record });
        node.Output.Add(new NodeConnectorViewModel { Title = "Count", PortType = NodePortType.Number });
        return node;
    }

    /// <summary>
    /// Collects non-empty input values into a record keyed by port title and reports the collected field count.
    /// <para>把非空输入值按端口标题收集为记录，并输出已收集字段数量。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution. <para>表示异步执行的任务。</para></returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        var record = new Dictionary<string, object?>(StringComparer.Ordinal);
        Collect(record, "First", ReadInput("First"));
        Collect(record, "Second", ReadInput("Second"));
        Collect(record, "Third", ReadInput("Third"));

        WriteOutput("Record", record);
        WriteOutput("Count", (double)record.Count);
        context.Log.Write(LogLevel.Info, Title, $"Collected {record.Count} field(s) into a record.  已收集记录字段。");
        context.CancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    private static void Collect(Dictionary<string, object?> record, string title, object? value)
    {
        if (value is null)
        {
            return;
        }
        if (value is string text && string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        if (value is System.Collections.ICollection collection && collection.Count == 0)
        {
            return;
        }
        record[title] = value;
    }
}