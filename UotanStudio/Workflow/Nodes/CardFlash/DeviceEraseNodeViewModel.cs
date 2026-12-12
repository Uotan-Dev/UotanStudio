using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device erase node. One type key covers the two partition-erase paths a workflow used to reach — the
/// transport-independent erase and the EDL erase — and dispatches on the protocol of the device wired into the
/// <c>Device</c> port, so each path keeps its own implementation, progress reporting and failure reporting.
/// <para>收敛的设备擦除节点。一个类型键覆盖工作流过去抵达的两条分区擦除路径——与传输无关的擦除与 EDL 擦除——并按接入
/// <c>Device</c> 端口设备的协议分派，因此每条路径保留自身实现、进度报告与失败报告。</para>
/// </summary>
/// <remarks>
/// The node declares <c>MutatesDevice</c>, so a run needs explicit confirmation, and it never reaches the storage
/// itself: both arms delegate to the original node, which keeps the existing destructive-operation confirmation chain
/// and the EDL whole-storage wipe guards exactly as they were.
/// <para>本节点声明 <c>MutatesDevice</c>，因此运行需要明确确认，且自身从不直接触达存储：两个分支都委托给原始节点，
/// 从而完整保留既有的危险操作确认链与 EDL 整盘擦写防护。</para>
/// </remarks>
public sealed class DeviceEraseNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device erase node.<para>收敛设备擦除节点的稳定类型键。</para></summary>
    public const string EraseTypeKey = "Device.Erase";

    private DeviceEraseNodeViewModel() : base("Device Erase", EraseTypeKey)
    {
    }

    /// <summary>Creates the consolidated device erase node.<para>创建收敛的设备擦除节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceEraseNodeViewModel CreateEraseNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Erase(), static () => new DeviceEraseNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var target = Select(DeviceNodePorts.TargetTitle, DeviceNodePorts.EraseTargetPartition,
            DeviceNodePorts.EraseTargets);
        FlowNodeViewModel delegateNode = target switch
        {
            DeviceNodePorts.EraseTargetPartition => CreatePartitionEraser(),
            _ => throw new InvalidOperationException("Unsupported device erase target " + target + ".")
        };
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }

    private FlowNodeViewModel CreatePartitionEraser() => ConnectedProtocol() == DeviceProtocolKind.Edl
        ? DeviceEdlNodeViewModel.CreateEraseNode()
        : DevicePartitionEraseNodeViewModel.CreateEraseNode();
}