using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated cipher node: one type key covers encrypting and decrypting, selected by the direction port.
/// <para>收敛的加密节点：一个类型键同时覆盖加密与解密，由方向端口选择。</para>
/// </summary>
public sealed class DataCipherNodeViewModel : ConsolidatedDataNodeViewModel
{
    /// <summary>Stable type key of the consolidated cipher node.<para>收敛加密节点的稳定类型键。</para></summary>
    public const string CipherTypeKey = "Data.Cipher";

    private DataCipherNodeViewModel() : base("Cipher", CipherTypeKey)
    {
    }

    /// <summary>Creates the consolidated cipher node.<para>创建收敛的加密节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DataCipherNodeViewModel CreateCipherNode()
    {
        var node = DataNodePorts.Build(DataNodePorts.Cipher(), () => new DataCipherNodeViewModel());
        node.Input.First(port => port.Title == "Key").IsSensitive = true;
        return node;
    }

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        ClearOutputs();
        var direction = Selector(DataNodePorts.DirectionTitle, DataNodePorts.EncryptDirection);
        FlowNodeViewModel delegateNode = direction == DataNodePorts.DecryptDirection
            ? DecryptNodeViewModel.CreateDecryptNode()
            : ExtendedDataNodeViewModel.CreateEncryptNode();
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}