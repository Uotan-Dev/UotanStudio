using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Dfu;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Runs one operation on a leased USB DFU endpoint and returns the session to Comm afterwards.
    /// <para>在已租用的 USB DFU 端点上执行一次操作，随后把会话归还 Comm。</para>
    /// </summary>
    /// <typeparam name="TResult">Result of the operation. <para>操作的结果。</para></typeparam>
    /// <param name="device">The selected DFU endpoint. <para>所选 DFU 端点。</para></param>
    /// <param name="operation">Work to run over the DFU session and its lease. <para>经 DFU 会话及其租约执行的工作。</para></param>
    /// <param name="cancellationToken">Cancels discovery, opening and the operation. <para>取消发现、打开与操作。</para></param>
    /// <returns>The value produced by <paramref name="operation"/>. <para><paramref name="operation"/> 产生的值。</para></returns>
    /// <exception cref="ArgumentException">The device is not a DFU endpoint. <para>设备不是 DFU 端点。</para></exception>
    /// <exception cref="IOException">The endpoint does not expose a DFU session. <para>端点未提供 DFU 会话。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal async Task<TResult> RunDfuAsync<TResult>(DetectedDevice device,
        Func<DfuDeviceSession, DeviceLease, CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(operation);
        if (device.Protocol != DeviceProtocolKind.Dfu)
        {
            throw new ArgumentException("A DFU target is required.", nameof(device));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var lease = LeaseEndpoint(device, sessionKind: DeviceSessionKind.Dfu,
            cancellationToken: cancellationToken);
        try
        {
            if (!lease.TryGetSession<DfuDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose a DFU session.");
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
    /// Reads the DFU status and returns the lease to Comm before returning the snapshot.
    /// <para>读取 DFU 状态并在返回快照前把租约归还 Comm。</para>
    /// </summary>
    /// <param name="device">The selected DFU endpoint. <para>所选 DFU 端点。</para></param>
    /// <param name="cancellationToken">Cancels opening and the status request. <para>取消打开与状态请求。</para></param>
    /// <returns>The DFU status response. <para>DFU 状态应答。</para></returns>
    internal Task<DfuStatusResponse> QueryDfuStatusAsync(DetectedDevice device,
        CancellationToken cancellationToken = default)
        => RunDfuAsync(device, static (session, _, token) => session.GetStatusAsync(token), cancellationToken);
}