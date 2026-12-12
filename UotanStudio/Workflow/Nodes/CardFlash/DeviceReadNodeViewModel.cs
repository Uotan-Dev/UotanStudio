using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device read node. One type key covers the property, partition-table, partition-image and remote-file
/// reads that used to be separate nodes, and the execution path delegates to the original node that owned the selected
/// target so the behaviour, status codes and log lines stay unchanged.
/// <para>收敛的设备读取节点。一个类型键覆盖过去分开的属性、分区表、分区镜像与远端文件读取，执行路径委托给原本拥有所选目标的节点，
/// 因此行为、状态码与日志文本保持不变。</para>
/// </summary>
/// <remarks>
/// The partition target dispatches on the connected device protocol (EDL, Rockchip loader or Fastboot), which is how a
/// workflow reached the same operation before the merge.
/// <para>分区目标按已连接设备的协议（EDL、瑞芯微 loader 或 Fastboot）分派，与合并前工作流抵达同一操作的方式一致。</para>
/// </remarks>
public sealed class DeviceReadNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device read node.<para>收敛设备读取节点的稳定类型键。</para></summary>
    public const string ReadTypeKey = "Device.Read";

    private DeviceReadNodeViewModel() : base("Read from Device", ReadTypeKey)
    {
    }

    /// <summary>Creates the consolidated device read node.<para>创建收敛的设备读取节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceReadNodeViewModel CreateReadNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Read(), static () => new DeviceReadNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var target = Select(DeviceNodePorts.TargetTitle, DeviceNodePorts.ReadTargetProperty, DeviceNodePorts.ReadTargets);
        FlowNodeViewModel delegateNode;
        switch (target)
        {
            case DeviceNodePorts.ReadTargetProperty:
                delegateNode = ConnectedProtocol() == DeviceProtocolKind.Hdc
                    ? HdcPropertyNodeViewModel.CreatePropertyNode()
                    : DevicePropertyNodeViewModel.CreateDevicePropertyNode();
                break;
            case DeviceNodePorts.ReadTargetTable:
                delegateNode = DeviceServiceNodeViewModel.CreatePartitionTableReadNode();
                break;
            case DeviceNodePorts.ReadTargetPartition:
                delegateNode = CreatePartitionReader();
                break;
            case DeviceNodePorts.ReadTargetFile:
                delegateNode = DeviceFileTransferNodeViewModel.CreatePullNode();
                break;
            default:
                throw new InvalidOperationException("Unsupported device read target " + target + ".");
        }

        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }

    private FlowNodeViewModel CreatePartitionReader() => ConnectedProtocol() switch
    {
        DeviceProtocolKind.Edl => DeviceEdlNodeViewModel.CreateReadPartitionNode(),
        DeviceProtocolKind.Rkdl => DeviceRkdlNodeViewModel.CreateReadPartitionNode(),
        _ => DevicePartitionReadNodeViewModel.CreateReadNode()
    };
}