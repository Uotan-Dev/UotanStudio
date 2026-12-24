using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.WindowsPhone;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Windows Phone read-only work orchestrated inside Comm: the host names the device and Comm borrows the settled
/// lease for one query, so no lease crosses the boundary.
/// <para>在 Comm 内部编排的 Windows Phone 只读工作：宿主指名设备，Comm 为一次查询借用已稳定租约，因此没有租约跨过边界。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Reads the Nokia Care Suite identity and configuration facts from a Lumia in normal mode through the
    /// NewCombi interface. The endpoint is borrowed or brought up from its stable key for the duration of the call
    /// and released afterwards; a method the device refuses leaves only its own fields empty.
    /// <para>经 NewCombi 接口从正常模式 Lumia 读取 Nokia Care Suite 身份与配置事实。调用期间按稳定键借用或拉起端点，
    /// 调用后归还；设备拒绝的方法只让其对应字段留空。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the Windows Phone normal-mode endpoint.
    /// <para>Windows Phone 正常模式端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the borrow and the exchanges.
    /// <para>取消借用与交互。</para></param>
    /// <returns>The facts collected over the read-only JSON-RPC methods.
    /// <para>经只读 JSON-RPC 方法收集到的事实。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="deviceKey"/> is blank. <para><paramref name="deviceKey"/> 为空白。</para></exception>
    /// <exception cref="IOException">The selected device does not carry a Windows Phone session, the endpoint no longer
    /// opens, or a USB transfer failed. <para>所选设备不携带 Windows Phone 会话、端点已无法打开，或 USB 传输失败。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed. <para>控制器已释放。</para></exception>
    public Task<WindowsPhoneDeviceInfo> QueryWindowsPhoneInfoAsync(string deviceKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        return Operations.RunAsync(new DeviceOperationRequest
        {
            DeviceKey = deviceKey,
            Kind = DeviceSessionKind.WindowsPhone,
        }, async (lease, token) =>
        {
            if (!lease.TryGetSession<WindowsPhoneDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose a Windows Phone session.");
            }

            return await session.ReadInfoAsync(token).ConfigureAwait(false);
        }, cancellationToken);
    }
}