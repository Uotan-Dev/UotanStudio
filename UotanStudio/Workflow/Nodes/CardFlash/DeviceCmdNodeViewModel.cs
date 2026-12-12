using System.Globalization;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Consolidated device command node. One type key covers the three command paths a workflow used to reach — the ADB/HDC
/// shell, the operation-discriminated command node and the MediaTek maintenance agent — and dispatches on the selected
/// operation, so each path keeps its own implementation, validation and failure reporting.
/// <para>收敛的设备命令节点。一个类型键覆盖工作流过去抵达的三条命令路径——ADB/HDC shell、带操作判别的命令节点与
/// 联发科维护代理——并按所选操作分派，因此每条路径保留自身实现、校验与失败报告。</para>
/// </summary>
/// <remarks>
/// The node frames no shell request, Fastboot query or MediaTek agent command itself: every arm delegates to the retired
/// node that owned the operation, so the confirmation gates of the destructive MediaTek operations stay as they were. A
/// session handle produced by the independent <c>Mtk.Session</c> node still feeds the <c>Session</c> port, which is why
/// that node keeps its own type key instead of being folded into this one.
/// <para>本节点自身不成帧 shell 请求、Fastboot 查询或联发科代理命令：每个分支都委托给原本拥有该操作的节点，
/// 因此破坏性联发科操作的确认门保持原样。独立的 <c>Mtk.Session</c> 节点产生的会话句柄仍可接入 <c>Session</c> 端口，
/// 这也是该节点保留自身类型键、不被并入本节点的原因。</para>
/// </remarks>
public sealed class DeviceCmdNodeViewModel : ConsolidatedDeviceNodeViewModel
{
    /// <summary>Stable type key of the consolidated device command node.
    /// <para>收敛设备命令节点的稳定类型键。</para></summary>
    public const string CmdTypeKey = "Device.Cmd";

    private DeviceCmdNodeViewModel() : base("Device Command", CmdTypeKey)
    {
    }

    /// <summary>Creates the consolidated device command node.<para>创建收敛的设备命令节点。</para></summary>
    /// <returns>The configured node.<para>配置完成的节点。</para></returns>
    public static DeviceCmdNodeViewModel CreateCmdNode() =>
        DeviceNodePorts.Build(DeviceNodePorts.Cmd(), static () => new DeviceCmdNodeViewModel());

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        ClearOutputs();
        var operation = Select(DeviceNodePorts.OperationTitle, DeviceNodePorts.CmdShell, DeviceNodePorts.CmdOperations);
        if (IsShellOperation(operation))
        {
            await RunDelegateAsync(context, DeviceShellNodeViewModel.CreateCommandNode()).ConfigureAwait(false);
            return;
        }

        await RunDelegateAsync(context, MtkDeviceOperationNodeViewModel.CreateOperationNode(), ApplyMtkProtocol)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Whether the operation is served by the shell and command delegate rather than the MediaTek agent.
    /// <para>该操作是由 shell 与命令被委托节点服务，还是由联发科代理服务。</para>
    /// </summary>
    /// <param name="operation">The canonical operation written by the selector.<para>选择器写出的规范化操作。</para></param>
    /// <returns><see langword="true"/> when the command delegate owns the operation.<para>由命令被委托节点拥有该操作时为 <see langword="true"/>。</para></returns>
    private static bool IsShellOperation(string operation)
    {
        foreach (var choice in DeviceNodePorts.CmdShellOperations)
        {
            if (string.Equals(choice, operation, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Restores the MediaTek default protocol when the shared <c>Protocol</c> port still carries the shell default.
    /// <para>当共享 <c>Protocol</c> 端口仍承载 shell 默认值时，恢复联发科默认协议。</para>
    /// </summary>
    /// <remarks>
    /// The two absorbed vocabularies share the port title, so one port has to carry both: an empty value or <c>any</c>
    /// addresses every transport on the shell path and is not a MediaTek protocol, so the MediaTek arm starts from the
    /// default the retired MediaTek node used instead of failing the run.
    /// <para>两套被吸收的取值词表共用该端口标题，因此一个端口必须同时承载两者：空值与 <c>any</c> 在 shell 路径上
    /// 表示任意传输，并不是联发科协议，因此联发科分支改用已停用联发科节点的默认值起步，而不是让运行失败。</para>
    /// </remarks>
    /// <param name="delegateNode">The MediaTek node that receives the protocol.<para>接收协议的联发科节点。</para></param>
    private void ApplyMtkProtocol(FlowNodeViewModel delegateNode)
    {
        var protocol = Convert.ToString(ReadInput(DeviceNodePorts.ProtocolTitle), CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(protocol)
            && !string.Equals(protocol.Trim(), DeviceNodePorts.AnyProtocol, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        AssignValue(delegateNode, DeviceNodePorts.ProtocolTitle, DeviceNodePorts.MtkXFlashProtocol);
    }
}