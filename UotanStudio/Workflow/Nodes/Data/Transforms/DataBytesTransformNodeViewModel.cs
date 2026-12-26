using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated byte-transform node: concatenation, slicing and byte-order swapping share one type key and are
/// selected by the operation port; the ports belonging to another operation stay hidden by their visibility rules.
/// <para>收敛的字节变换节点：拼接、切片与字节序转换共用一个类型键并由操作端口选择；属于其他操作的端口由其可见性规则隐藏。</para>
/// </summary>
public sealed class DataBytesTransformNodeViewModel : ConsolidatedDataNodeViewModel
{
    /// <summary>Stable type key of the consolidated byte-transform node.<para>收敛字节变换节点的稳定类型键。</para></summary>
    public const string BytesTransformTypeKey = "Data.Bytes.Transform";

    private DataBytesTransformNodeViewModel() : base("Bytes", BytesTransformTypeKey)
    {
    }

    /// <summary>Creates the consolidated byte-transform node.<para>创建收敛的字节变换节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DataBytesTransformNodeViewModel CreateBytesTransformNode() =>
        DataNodePorts.Build(DataNodePorts.ByteTransform(), () => new DataBytesTransformNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var operation = Selector(DataNodePorts.OperationTitle, DataNodePorts.ConcatOperation);
        var delegateNode = operation switch
        {
            DataNodePorts.SliceOperation => ExtendedDataNodeViewModel.CreateSliceNode(),
            DataNodePorts.SwapOperation => ExtendedDataNodeViewModel.CreateByteSwapNode(),
            _ => ExtendedDataNodeViewModel.CreateConcatNode()
        };
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}