using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Amlogic;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Runs one operation on a leased Amlogic USB Burning endpoint. The lease resolves the burning stage through the
    /// identify exchange, so an operation the current stage cannot carry out fails inside Comm before any device write.
    /// <para>在已租用的 Amlogic USB 烧录端点上执行一次操作。租约经身份交互确定烧录阶段，因此当前阶段无法执行的操作会在任何
    /// 设备写入之前由 Comm 内部拒绝。</para>
    /// </summary>
    /// <typeparam name="TResult">Result of the operation. <para>操作的结果。</para></typeparam>
    /// <param name="device">The selected Amlogic endpoint. <para>所选 Amlogic 端点。</para></param>
    /// <param name="operation">Work to run over the session and its lease. <para>经会话及其租约执行的工作。</para></param>
    /// <param name="cancellationToken">Cancels discovery, opening and the operation. <para>取消发现、打开与操作。</para></param>
    /// <returns>The value produced by <paramref name="operation"/>. <para><paramref name="operation"/> 产生的值。</para></returns>
    /// <exception cref="ArgumentException">The device is not an Amlogic endpoint. <para>设备不是 Amlogic 端点。</para></exception>
    /// <exception cref="IOException">The endpoint does not expose an Amlogic session. <para>端点未提供 Amlogic 会话。</para></exception>
    internal async Task<TResult> RunAmlogicAsync<TResult>(DetectedDevice device,
        Func<AmlogicDeviceSession, DeviceLease, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();
        if (device.Protocol != DeviceProtocolKind.Amlogic)
        {
            throw new ArgumentException("An Amlogic target is required.", nameof(device));
        }

        var lease = LeaseEndpoint(device, sessionKind: DeviceSessionKind.Amlogic,
            cancellationToken: cancellationToken);
        try
        {
            if (!lease.TryGetSession<AmlogicDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose an Amlogic session.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return await operation(session, lease, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CloseLease(lease);
        }
    }

    /// <summary>
    /// Reads the burning status the Amlogic status rows show: the identified stage, the version tuple, the USB
    /// identity shape and, at the boot-ROM stage, the chip id. The query opens and releases the endpoint inside Comm,
    /// so the caller never holds the exclusive burning pipe.
    /// <para>读取 Amlogic 状态行显示的烧录状态：已识别阶段、版本元组、USB 身份形态，以及 boot ROM 阶段的芯片 ID。
    /// 查询在 Comm 内部打开并释放端点，调用方因此绝不持有独占烧录管道。</para>
    /// </summary>
    /// <param name="device">The selected Amlogic endpoint. <para>所选 Amlogic 端点。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The reported status. <para>上报的状态。</para></returns>
    /// <exception cref="ArgumentException">The device is not an Amlogic endpoint. <para>设备不是 Amlogic 端点。</para></exception>
    internal Task<AmlogicDeviceStatus> QueryAmlogicStatusAsync(DetectedDevice device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.Amlogic)
        {
            throw new ArgumentException("An Amlogic target is required.", nameof(device));
        }

        return _controller.QueryAmlogicStatusAsync(device.Key, cancellationToken);
    }

    /// <summary>
    /// Leaves the burning stage by rebooting the device into the installed system, which is how an Amlogic endpoint
    /// gets its final <c>burn_complete</c> answer. The endpoint re-enumerates afterwards, so the cached USB inventory
    /// is dropped and the next scan reports the new shape.
    /// <para>通过把设备重启到已安装系统来离开烧录阶段，这是 Amlogic 端点得到最终 <c>burn_complete</c> 应答的方式。
    /// 端点随后重新枚举，因此缓存的 USB 清单被丢弃，下一轮扫描报告新的形态。</para>
    /// </summary>
    /// <param name="device">The selected Amlogic endpoint. <para>所选 Amlogic 端点。</para></param>
    /// <param name="cancellationToken">Cancels the request. <para>取消本次请求。</para></param>
    /// <returns>A task completing once the commands were sent. <para>命令发出后完成的任务。</para></returns>
    /// <exception cref="ArgumentException">The device is not an Amlogic endpoint. <para>设备不是 Amlogic 端点。</para></exception>
    internal async Task RebootAmlogicAsync(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.Amlogic)
        {
            throw new ArgumentException("An Amlogic target is required.", nameof(device));
        }

        await _controller.RebootAmlogicAsync(device.Key, AmlogicRebootMode.Reboot, cancellationToken)
            .ConfigureAwait(false);
        RefreshAfterModeSwitch();
    }
}