using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// A scoped loan of a Comm-owned device. Disposing it returns the device to Comm and never tears the device down;
/// Comm decides the device's lifetime, the caller only decides when its own work is done.
/// <para>Comm 持有设备的作用域借用。释放它只把设备归还 Comm，绝不拆除设备；设备生命周期由 Comm 决定，调用方只决定
/// 自己何时用完。</para>
/// </summary>
public interface IDeviceLoan : IDisposable
{
    /// <summary>
    /// The borrowed lease for the lifetime of this loan; it stays valid while the loan is alive.
    /// <para>本借用存续期间借得的租约；借用存续期间保持有效。</para>
    /// </summary>
    /// <value>
    /// The live lease held for this loan; it stays valid while the loan is alive.
    /// <para>本借用持有的在线租约；借用存续期间保持有效。</para>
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