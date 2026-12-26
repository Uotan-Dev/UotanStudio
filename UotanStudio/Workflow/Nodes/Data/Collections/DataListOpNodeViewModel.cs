using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated list node: splitting text, indexing, counting, mapping a sub-graph and listing a directory share one
/// type key and are selected by the operation port; only the fields of the selected operation stay visible.
/// <para>收敛的列表节点：文本切分、取元素、计数、映射子图与列目录共用一个类型键并由操作端口选择；只有所选操作的字段保持可见。</para>
/// </summary>
public sealed class DataListOpNodeViewModel : ConsolidatedDataNodeViewModel
{
    /// <summary>Stable type key of the consolidated list node.<para>收敛列表节点的稳定类型键。</para></summary>
    public const string ListOpTypeKey = "Data.List.Op";

    private DataListOpNodeViewModel() : base("List", ListOpTypeKey)
    {
    }

    /// <summary>Creates the consolidated list node.<para>创建收敛的列表节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DataListOpNodeViewModel CreateListOpNode() =>
        DataNodePorts.Build(DataNodePorts.ListOp(), () => new DataListOpNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var operation = Selector(DataNodePorts.OperationTitle, DataNodePorts.FromTextOperation);
        var delegateNode = operation switch
        {
            DataNodePorts.ElementAtOperation => DataListNodeViewModel.CreateElementAtNode(),
            DataNodePorts.CountOperation => DataListNodeViewModel.CreateCountNode(),
            DataNodePorts.MapOperation => ListMapNodeViewModel.CreateMapNode(),
            DataNodePorts.FromDirectoryOperation => DirectoryListNodeViewModel.CreateDirectoryListNode(),
            _ => DataListNodeViewModel.CreateFromTextNode()
        };
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}