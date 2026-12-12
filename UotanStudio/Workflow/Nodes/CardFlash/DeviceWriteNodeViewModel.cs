using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device write node. One type key covers partition flashing and ADB/HDC file push, and the execution path
/// delegates to the original node that owned the selected target.
/// <para>收敛的设备写入节点。一个类型键覆盖分区刷写与 ADB/HDC 文件推送，执行路径委托给原本拥有所选目标的节点。</para>
/// </summary>
/// <remarks>
/// The node declares <c>MutatesDevice</c>, so a run still requires explicit confirmation; the partition target dispatches
/// on the connected device protocol (EDL, Rockchip loader or Fastboot).
/// <para>节点声明 <c>MutatesDevice</c>，因此运行仍需明确确认；分区目标按已连接设备的协议（EDL、瑞芯微 loader 或 Fastboot）分派。</para>
/// </remarks>
public sealed class DeviceWriteNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device write node.<para>收敛设备写入节点的稳定类型键。</para></summary>
    public const string WriteTypeKey = "Device.Write";

    private DeviceWriteNodeViewModel() : base("Write to Device", WriteTypeKey)
    {
    }

    /// <summary>Creates the consolidated device write node.<para>创建收敛的设备写入节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceWriteNodeViewModel CreateWriteNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Write(), static () => new DeviceWriteNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var target = Select(DeviceNodePorts.TargetTitle, DeviceNodePorts.WriteTargetPartition, DeviceNodePorts.WriteTargets);
        FlowNodeViewModel delegateNode;
        switch (target)
        {
            case DeviceNodePorts.WriteTargetPartition:
                delegateNode = CreatePartitionWriter();
                break;
            case DeviceNodePorts.WriteTargetFile:
                delegateNode = DeviceFileTransferNodeViewModel.CreatePushNode();
                break;
            default:
                throw new InvalidOperationException("Unsupported device write target " + target + ".");
        }

        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }

    private FlowNodeViewModel CreatePartitionWriter() => ConnectedProtocol() switch
    {
        DeviceProtocolKind.Edl => DeviceEdlNodeViewModel.CreateFlashNode(),
        DeviceProtocolKind.Rkdl => DeviceRkdlNodeViewModel.CreateFlashNode(),
        _ => FlashNodeViewModel.CreateFlashNode()
    };
}