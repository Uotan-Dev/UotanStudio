using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated codec node: one type key covers both compressing and decompressing, and the algorithm selector is
/// generated from <see cref="UotanStudio.Compress.Models.Definitions.CompressionFormats"/> so a newly registered
/// format never goes missing from the choices.
/// <para>收敛的编解码节点：一个类型键同时覆盖压缩与解压，算法选择器由
/// <see cref="UotanStudio.Compress.Models.Definitions.CompressionFormats"/> 生成，因此新注册的格式不会从候选项中缺失。</para>
/// </summary>
public sealed class DataCodecNodeViewModel : ConsolidatedDataNodeViewModel
{
    /// <summary>Stable type key of the consolidated codec node.<para>收敛编解码节点的稳定类型键。</para></summary>
    public const string CodecTypeKey = "Data.Codec";

    private DataCodecNodeViewModel() : base("Codec", CodecTypeKey)
    {
    }

    /// <summary>Creates the consolidated codec node.<para>创建收敛的编解码节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DataCodecNodeViewModel CreateCodecNode() =>
        DataNodePorts.Build(DataNodePorts.Codec(), () => new DataCodecNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var direction = Selector(DataNodePorts.DirectionTitle, DataNodePorts.CompressDirection);
        FlowNodeViewModel delegateNode = direction == DataNodePorts.DecompressDirection
            ? DecompressNodeViewModel.CreateDecompressNode()
            : ExtendedDataNodeViewModel.CreateCompressNode();
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}