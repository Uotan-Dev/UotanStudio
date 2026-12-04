using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.SpacemiT;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Runs a SpacemiT flash package against the device while Comm holds one fastboot lease across the whole run:
    /// the re-enumeration the vendor script triggers after <c>continue</c> or an accepted super-speed switch is
    /// waited for and reopened inside Comm, so no lease or session crosses the host boundary.
    /// <para>在跨越整个运行的 Comm fastboot 租约上执行进迭时空烧录包：厂商脚本在 <c>continue</c> 之后或被接受的
    /// super speed 切换之后触发的重新枚举由 Comm 内部等待并重开，因此没有租约或会话跨过宿主边界。</para>
    /// </summary>
    /// <remarks>
    /// The reconnection wait verifies the replacement endpoint's identity and never falls back to VID/PID or
    /// serial matching; a container-policy timeout retries once under the physical-port policy before the run is
    /// failed with the flasher's own re-enumeration error.
    /// <para>重连等待会校验替代端点的身份，绝不回退到 VID/PID 或序列号匹配；容器策略超时后按物理端口策略再试
    /// 一次，然后才让运行以烧录器自身的重枚举错误失败。</para>
    /// </remarks>
    /// <param name="device">The selected SpacemiT fastboot device row. <para>所选进迭时空 fastboot 设备行。</para></param>
    /// <param name="package">The loaded flash package whose script drives the run.
    /// <para>已加载、其脚本驱动本次运行的烧录包。</para></param>
    /// <param name="options">Flash options; the confirmation phrase must already be set by the caller.
    /// <para>烧录选项；确认短语必须已由调用方设置。</para></param>
    /// <param name="progress">Optional progress sink receiving the flasher's phase and byte reports.
    /// <para>接收烧录器阶段与字节报告的可选进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels between actions, between transfer chunks and during the
    /// reconnection waits. <para>在动作之间、传输分块之间与重连等待期间取消。</para></param>
    /// <exception cref="IOException">The device does not expose a fastboot session, or a reopened endpoint
    /// reported a different session kind. <para>设备不提供 fastboot 会话，或重开的端点报告了别的会话类型。</para></exception>
    /// <exception cref="FastbootException">The package script failed after all retries.
    /// <para>包脚本在重试耗尽后失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    internal async Task RunSpacemiTFlashAsync(DetectedDevice device, SpacemiTFlashPackage package,
        SpacemiTFlashOptions options, IProgress<SpacemiTFlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(options);
        CancelBackgroundEndpointWork(device);
        await _controller.FlashSpacemiTAsync(device.Key, package, options, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one partition read-back against the SpacemiT U-Boot fastboot gadget while holding a single fastboot lease
    /// for the whole run: the session is opened through the controller (never a host-owned USB or socket handle), the
    /// caller's operation receives it, and the lease is released afterwards even when the operation fails or is cancelled.
    /// <para>在跨越整个运行的一条 fastboot 租约上对进迭时空 U-Boot fastboot gadget 执行一次分区回读：会话经控制器打开
    /// （绝不由宿主自己持有 USB 或套接字句柄），交给调用方的操作使用，并在操作失败或被取消时同样释放租约。</para>
    /// </summary>
    /// <param name="device">The selected SpacemiT fastboot device row. <para>所选进迭时空 fastboot 设备行。</para></param>
    /// <param name="operation">Read-back work run against the connected fastboot session.
    /// <para>在已连接 fastboot 会话上执行的回读工作。</para></param>
    /// <param name="cancellationToken">Cancels the lease and the operation. <para>取消租约与操作。</para></param>
    /// <exception cref="IOException">The device does not expose a fastboot session.
    /// <para>设备不提供 fastboot 会话。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.
    /// <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    internal async Task RunSpacemiTReadbackAsync(DetectedDevice device,
        Func<FastbootSession, CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(operation);
        CancelBackgroundEndpointWork(device);
        var lease = LeaseEndpoint(device, sessionKind: DeviceSessionKind.Fastboot,
            cancellationToken: cancellationToken);
        try
        {
            if (!lease.TryGetSession<FastbootSession>(out var session))
            {
                throw new IOException("The selected device does not expose Fastboot.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await operation(session, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CloseLease(lease);
        }
    }
}