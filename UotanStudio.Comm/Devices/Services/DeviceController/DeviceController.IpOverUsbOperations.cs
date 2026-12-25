using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.WindowsPhone;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Windows Phone IpOverUsb read-only work orchestrated inside Comm: the host names the device and Comm borrows the
/// settled lease for one query, so no lease crosses the boundary.
/// <para>在 Comm 内部编排的 Windows Phone IpOverUsb 只读工作：宿主指名设备，Comm 为一次查询借用已稳定租约，因此没有
/// 租约跨过边界。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Reads the IpOverUsb tunnel facts from a Lumia in normal mode through its IpOverUsb function: the phone
    /// handshake partner GUID and negotiated buffer size, whether Sirep accepts an <c>Eci0</c> connect on port 29817,
    /// and the CoreCon system information when the ConMan client answers on port 6791. The endpoint is borrowed or
    /// brought up from its stable key for the duration of the call and released afterwards; a failed optional probe
    /// only leaves its own fields at their defaults and records an English diagnostic.
    /// <para>经正常模式 Lumia 的 IpOverUsb 功能读取 IpOverUsb 隧道事实：手机握手伙伴 GUID 与协商缓冲区大小、Sirep 是否在
    /// 29817 端口接受 <c>Eci0</c> 连接，以及 ConMan 客户端在 6791 端口应答时的 CoreCon 系统信息。调用期间按稳定键借用或
    /// 拉起端点，调用后归还；失败的可选探测只让其自身字段保持默认值并记录英文诊断。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the Windows Phone IpOverUsb endpoint.
    /// <para>Windows Phone IpOverUsb 端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the borrow and the probes.
    /// <para>取消借用与探测。</para></param>
    /// <returns>The tunnel identity, negotiation and probe results.
    /// <para>隧道身份、协商结果与探测结果。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="deviceKey"/> is blank. <para><paramref name="deviceKey"/> 为空白。</para></exception>
    /// <exception cref="IOException">The selected device does not carry an IpOverUsb session, the endpoint no longer
    /// opens, or the USB transfer failed. <para>所选设备不携带 IpOverUsb 会话、端点已无法打开，或 USB 传输失败。</para></exception>
    /// <exception cref="TimeoutException">The tunnel handshake did not complete within its wait windows.
    /// <para>隧道握手未在其等待窗口内完成。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed. <para>控制器已释放。</para></exception>
    public Task<IpOverUsbDeviceInfo> QueryIpOverUsbInfoAsync(string deviceKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        return Operations.RunAsync(new DeviceOperationRequest
        {
            DeviceKey = deviceKey,
            Kind = DeviceSessionKind.IpOverUsb,
        }, async (lease, token) =>
        {
            if (!lease.TryGetSession<IpOverUsbDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose an IpOverUsb session.");
            }

            return await session.ReadInfoAsync(token).ConfigureAwait(false);
        }, cancellationToken);
    }
}