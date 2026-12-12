using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device maintenance node. One type key covers the four EDL maintenance paths a workflow used to reach —
/// partition backup, GPT repair, UFS provisioning and UFS reset — and dispatches on the selected operation, so each path
/// keeps the EDL service call, progress reporting and failure reporting it had before the merge.
/// <para>收敛的设备维护节点。一个类型键覆盖工作流过去抵达的四条 EDL 维护路径——分区备份、GPT 修复、UFS 配置与
/// UFS 复位——并按所选操作分派，因此每条路径保留合并前的 EDL 服务调用、进度报告与失败报告。</para>
/// </summary>
/// <remarks>
/// The node declares <c>MutatesDevice</c>, so a run needs explicit confirmation, and it never writes to the device
/// itself: every arm delegates to the original EDL node, so the GPT repair, provisioning and reset guards — including the
/// <c>Confirm</c> input the reset path reads before it discards the pending UFS configuration — stay as they were.
/// <para>本节点声明 <c>MutatesDevice</c>，因此运行需要明确确认，且自身从不写入设备：每个分支都委托给原始 EDL 节点，
/// 因此 GPT 修复、配置与复位防护——包含复位路径在丢弃待生效 UFS 配置之前读取的 <c>Confirm</c> 输入——保持原样。</para>
/// </remarks>
public sealed class DeviceExecNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device maintenance node.
    /// <para>收敛设备维护节点的稳定类型键。</para></summary>
    public const string ExecTypeKey = "Device.Exec";

    private DeviceExecNodeViewModel() : base("Device Execute", ExecTypeKey)
    {
    }

    /// <summary>Creates the consolidated device maintenance node.<para>创建收敛的设备维护节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceExecNodeViewModel CreateExecNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Exec(), static () => new DeviceExecNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var operation = Select(DeviceNodePorts.OperationTitle, DeviceNodePorts.ExecBackup,
            DeviceNodePorts.ExecOperations);
        FlowNodeViewModel delegateNode = operation switch
        {
            DeviceNodePorts.ExecBackup => DeviceEdlNodeViewModel.CreateBackupNode(),
            DeviceNodePorts.ExecRepairGpt => DeviceEdlNodeViewModel.CreateRepairGptNode(),
            DeviceNodePorts.ExecUfsProvision => DeviceEdlNodeViewModel.CreateUfsProvisionNode(),
            DeviceNodePorts.ExecUfsReset => DeviceEdlNodeViewModel.CreateUfsResetNode(),
            _ => throw new InvalidOperationException("Unsupported device maintenance operation " + operation + ".")
        };
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}