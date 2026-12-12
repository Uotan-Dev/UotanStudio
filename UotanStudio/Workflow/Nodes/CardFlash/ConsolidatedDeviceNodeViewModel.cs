using System.Globalization;

using Avalonia;
using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Behaviour-preserving dispatch base for the consolidated device nodes. A merged node builds its ports from
/// <see cref="DeviceNodePorts"/> and, when executed, runs the original node that owned the selected target or operation:
/// the delegate reads the same input titles and writes the same output titles, so the merged node exposes historical
/// behaviour behind one type key instead of re-implementing it.
/// <para>收敛后设备节点的行为保持型分派基类。合并节点从 <see cref="DeviceNodePorts"/> 构建端口，执行时运行原本拥有所选目标或操作的节点：
/// 被委托节点读取同样的输入标题、写出同样的输出标题，因此合并节点在一个类型键之后保留既有行为，而不是重新实现它。</para>
/// </summary>
/// <remarks>
/// The delegate reads <see cref="NodeConnectorViewModel.Data"/> rather than the initial value, so the base copies the
/// value into the delegate port's <c>Data</c> before it runs and mirrors non-null outputs back afterwards; an unset input
/// stays unset so the delegate keeps its own default.
/// <para>被委托节点读取的是 <see cref="NodeConnectorViewModel.Data"/> 而非初始值，因此基类在运行前把取值写入被委托端口的 <c>Data</c>，
/// 运行后把非空输出镜像回本节点；未设置的输入保持未设置，使被委托节点沿用自身默认值。</para>
/// </remarks>
public abstract class ConsolidatedDeviceNodeViewModel : FlowNodeViewModel
{
    /// <summary>Creates a consolidated device node with the given title and type key.
    /// <para>创建具有给定标题与类型键的收敛设备节点。</para></summary>
    /// <param name="title">Fallback display title.<para>回退显示标题。</para></param>
    /// <param name="typeKey">Stable consolidated type key.<para>稳定的收敛类型键。</para></param>
    protected ConsolidatedDeviceNodeViewModel(string title, string typeKey) : base(title, NodeCategory.Flash)
    {
        TypeKey = typeKey;
        Location = new Point(100, 100);
    }

    /// <summary>
    /// Runs one original device node and republishes its non-null outputs on this node.
    /// <para>运行一个原始设备节点，并把它的非空输出重新发布到本节点。</para>
    /// </summary>
    /// <param name="context">The execution context handed to the delegate.<para>传递给被委托节点的执行上下文。</para></param>
    /// <param name="delegateNode">The original node owning the selected target or operation.<para>拥有所选目标或操作的原始节点。</para></param>
    /// <param name="configure">Optional callback applied after the input copy, for values the outer node does not expose.<para>可选回调，在输入复制之后应用，用于外层节点未暴露的取值。</para></param>
    /// <returns>A task representing the delegated execution.<para>表示委托执行的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="delegateNode"/> is <see langword="null"/>.<para><paramref name="delegateNode"/> 为 <see langword="null"/>。</para></exception>
    protected async Task RunDelegateAsync(INodeExecutionContext context, FlowNodeViewModel delegateNode,
        Action<FlowNodeViewModel>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(delegateNode);
        foreach (var target in delegateNode.Input)
        {
            if (Input.FirstOrDefault(port => string.Equals(port.Title, target.Title, StringComparison.Ordinal))
                is not { } source)
            {
                continue;
            }
            AssignValue(delegateNode, target.Title, source.Data ?? source.InitialValue);
        }

        configure?.Invoke(delegateNode);
        try
        {
            await delegateNode.ExecuteAsync(context).ConfigureAwait(false);
        }
        finally
        {
            CopyOutputs(delegateNode);
        }
    }

    private void CopyOutputs(FlowNodeViewModel delegateNode)
    {
        foreach (var produced in delegateNode.Output)
        {
            if (produced.Data is null
                || Output.FirstOrDefault(port => string.Equals(port.Title, produced.Title, StringComparison.Ordinal))
                    is not { } target)
            {
                continue;
            }
            target.Data = produced.Data;
        }
    }

    /// <summary>
    /// Writes one value on a delegate port, covering both the runtime value and the persisted initial value.
    /// <para>在委托端口上写入一个取值，同时覆盖运行期取值与持久化初始值。</para>
    /// </summary>
    /// <param name="node">The delegate node that receives the value.<para>接收取值的被委托节点。</para></param>
    /// <param name="title">The delegate port title; a missing port is ignored.<para>被委托端口标题；端口缺失时忽略。</para></param>
    /// <param name="value">The value to assign.<para>要写入的取值。</para></param>
    protected static void AssignValue(FlowNodeViewModel node, string title, object? value)
    {
        if (node.Input.FirstOrDefault(port => string.Equals(port.Title, title, StringComparison.Ordinal)) is not { } port)
        {
            return;
        }
        port.Data = value;
        port.InitialValue = value;
    }

    /// <summary>
    /// Reads a selector input and maps it onto the canonical choice spelling; an empty input yields the fallback while an
    /// unknown value fails before any device access.
    /// <para>读取选择器输入并映射为规范化选项拼写；输入为空时返回回退值，未知取值在任何设备访问之前失败。</para>
    /// </summary>
    /// <param name="title">The selector port title.<para>选择器端口标题。</para></param>
    /// <param name="fallback">The value used when the input is blank.<para>输入为空白时使用的取值。</para></param>
    /// <param name="choices">The accepted canonical values.<para>接受的规范化取值。</para></param>
    /// <returns>The canonical selector value.<para>规范化的选择器取值。</para></returns>
    /// <exception cref="InvalidOperationException">The value is not one of <paramref name="choices"/>.<para>取值不在 <paramref name="choices"/> 之中。</para></exception>
    protected string Select(string title, string fallback, IReadOnlyList<string> choices)
    {
        var text = Convert.ToString(ReadInput(title), CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        var trimmed = text.Trim();
        foreach (var choice in choices)
        {
            if (string.Equals(choice, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return choice;
            }
        }

        throw new InvalidOperationException(
            $"Unsupported {title} value '{text}'. Expected one of: {string.Join(", ", choices)}. " +
            $"不支持 {title} 取值 '{text}'。");
    }

    /// <summary>
    /// Reads the protocol of the device wired into the <c>Device</c> port; a missing device yields <see langword="null"/>.
    /// <para>读取接入 <c>Device</c> 端口设备的协议；设备缺失时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <returns>The connected protocol, or <see langword="null"/> when no device is wired.<para>已连接的协议；未接入设备时为 <see langword="null"/>。</para></returns>
    protected DeviceProtocolKind? ConnectedProtocol() => NodeDataUtil.ToDevice(ReadInput("Device"))?.Protocol;

    /// <summary>Clears every output so a run never reports a stale value from another target.
    /// <para>清空全部输出，使一次运行不会报告来自其他目标的陈旧取值。</para></summary>
    protected void ClearOutputs()
    {
        foreach (var port in Output)
        {
            port.Data = port.PortType == NodePortType.Flow ? false : null;
        }
    }
}