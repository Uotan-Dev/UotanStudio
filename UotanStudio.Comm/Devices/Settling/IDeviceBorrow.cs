using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// One scoped claim on a settled device. The device stays owned by Comm; the borrower only reaches the lease while
/// the claim is alive, and disposing the claim returns it.
/// <para>对已稳定设备的一次作用域内认领。设备仍由 Comm 持有；借用方仅在认领存活期间触及租约，释放认领即归还。</para>
/// </summary>
public interface IDeviceBorrow : IDisposable
{
    /// <summary>
    /// The leased device while the claim is alive, never <see langword="null"/> for a valid claim.
    /// <para>认领存活期间的已租用设备；有效认领下绝不为 <see langword="null"/>。</para>
    /// </summary>
    /// <value>
    /// The live lease; never <see langword="null"/> for a valid claim.
    /// <para>在线租约；有效认领下绝不为 <see langword="null"/>。</para>
    /// </value>
    /// <remarks>
    /// <c>DeviceLease.TryGetSession&lt;T&gt;</c> on this lease reaches the protocol session directly and bypasses
    /// the FIFO, strictly serial command path of <c>IDeviceCommandPort</c>. Two such calls on one settled device run
    /// concurrently instead of being submitted in order; consumers issuing commands must use
    /// <c>DeviceController.Commands</c> (single commands), <c>DeviceController.Operations</c> (scoped multi-step work)
    /// or <c>DeviceController.Streams</c> (streaming), which serialize and arbitrate access. Direct session access
    /// is reserved for callers that establish their own exclusive, short-lived endpoint transaction.
    /// <para>在此租约上调用 <c>DeviceLease.TryGetSession&lt;T&gt;</c> 会直达协议会话，绕过
    /// <c>IDeviceCommandPort</c> 的 FIFO、严格串行命令路径。对同一已稳定设备的两次此类调用会并发执行，而非按提交顺序
    /// 逐条执行；下发命令的消费者应使用 <c>DeviceController.Commands</c>（单条命令）、
    /// <c>DeviceController.Operations</c>（多步作用域工作）或 <c>DeviceController.Streams</c>（流式），它们会串行化并仲裁
    /// 访问。直接访问会话仅适用于自行建立独占、短生命周期端点事务的调用方。</para>
    /// </remarks>
    DeviceLease Lease { get; }
}