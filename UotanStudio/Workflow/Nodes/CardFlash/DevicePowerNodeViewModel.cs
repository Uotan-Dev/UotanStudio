using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device power and transport node. One type key covers reboot, A/B slot query and switch, endpoint
/// waiting for every transport, and the HDC disconnect, remount and forward management operations.
/// <para>收敛的设备电源与传输节点。一个类型键覆盖重启、A/B 槽位查询与切换、各传输的端点等待，以及 HDC 断开、重新挂载与转发管理操作。</para>
/// </summary>
/// <remarks>
/// Reboot, slot switch, disconnect and remount declare <c>MutatesDevice</c>, so a run still requires explicit confirmation.
/// The MediaTek wait delegate receives a fixed <c>Mtk</c> protocol because the merged node does not expose that transport
/// filter, and an unset <c>Timeout</c> stays unset so each wait keeps its own historical default.
/// <para>重启、槽位切换、断开与重新挂载声明 <c>MutatesDevice</c>，因此运行仍需明确确认。联发科等待的被委托节点收到固定的
/// <c>Mtk</c> 协议，因为合并节点不暴露该传输过滤项；未填写的 <c>Timeout</c> 保持未设置，使每种等待沿用各自的历史默认值。</para>
/// </remarks>
public sealed class DevicePowerNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device power node.<para>收敛设备电源节点的稳定类型键。</para></summary>
    public const string PowerTypeKey = "Device.Power";

    private DevicePowerNodeViewModel() : base("Device Power", PowerTypeKey)
    {
    }

    /// <summary>Creates the consolidated device power node.<para>创建收敛的设备电源节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DevicePowerNodeViewModel CreatePowerNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Power(), static () => new DevicePowerNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var operation = Select(DeviceNodePorts.OperationTitle, DeviceNodePorts.PowerReboot,
            DeviceNodePorts.PowerOperations);
        switch (operation)
        {
            case DeviceNodePorts.PowerReboot:
                await RunDelegateAsync(context, FlashNodeViewModel.CreateRebootNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerSlotQuery:
                await RunDelegateAsync(context, DeviceSlotNodeViewModel.CreateQueryNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerSlotSwitch:
                await RunDelegateAsync(context, DeviceSlotNodeViewModel.CreateSwitchNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerWait:
                await RunDelegateAsync(context, DeviceWaitNodeViewModel.CreateWaitForDeviceNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerHdcDisconnect:
                await RunDelegateAsync(context, HdcDisconnectNodeViewModel.CreateDisconnectNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerHdcRemount:
                await RunDelegateAsync(context, HdcRemountNodeViewModel.CreateRemountNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerHdcForward:
                await RunDelegateAsync(context, HdcForwardNodeViewModel.CreateForwardNode()).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerMtkWait:
                await RunDelegateAsync(context, MtkWaitNodeViewModel.CreateWaitNode(),
                    static node => AssignValue(node, "Protocol", "Mtk")).ConfigureAwait(false);
                break;
            case DeviceNodePorts.PowerRkdlWait:
                await RunDelegateAsync(context, DeviceRkdlNodeViewModel.CreateWaitNode()).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException("Unsupported device power operation " + operation + ".");
        }
    }
}