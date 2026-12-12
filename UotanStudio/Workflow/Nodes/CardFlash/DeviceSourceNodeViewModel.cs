using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device source node. One type key covers the two ways a workflow used to obtain a device target —
/// resolving the first scanned device or a serial, and matching a serial together with a protocol — and the execution
/// path delegates to the original node so status codes and log lines stay unchanged.
/// <para>收敛的设备来源节点。一个类型键覆盖工作流过去获取设备目标的两种方式——解析首台扫描设备或按序列号解析，
/// 以及按序列号与协议匹配——执行路径委托给原始节点，因此状态码与日志文本保持不变。</para>
/// </summary>
/// <remarks>
/// The node resolves its device through the shared device monitor and never opens a USB or socket session itself. The
/// <c>Matched</c> output is published by the match mode only, and an unset or <c>any</c> <c>Protocol</c> accepts every
/// transport.
/// <para>本节点经共享设备监视器解析设备，自身不打开 USB 或套接字会话。<c>Matched</c> 输出仅由匹配模式发布，
/// 未填写或为 <c>any</c> 的 <c>Protocol</c> 接受任意传输。</para>
/// </remarks>
public sealed class DeviceSourceNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device source node.<para>收敛设备来源节点的稳定类型键。</para></summary>
    public const string SourceTypeKey = "Device.Source";

    private DeviceSourceNodeViewModel() : base("Device Source", SourceTypeKey)
    {
    }

    /// <summary>Creates the consolidated device source node.<para>创建收敛的设备来源节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceSourceNodeViewModel CreateSourceNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Source(), static () => new DeviceSourceNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var mode = Select(DeviceNodePorts.SourceModeTitle, DeviceNodePorts.SourceModeSelect,
            DeviceNodePorts.SourceModes);
        FlowNodeViewModel delegateNode = mode switch
        {
            DeviceNodePorts.SourceModeSelect => SelectDeviceNodeViewModel.CreateSelectDeviceNode(),
            DeviceNodePorts.SourceModeMatch => DeviceMatchNodeViewModel.CreateMatchNode(),
            _ => throw new InvalidOperationException("Unsupported device source mode " + mode + ".")
        };
        await RunDelegateAsync(context, delegateNode).ConfigureAwait(false);
    }
}