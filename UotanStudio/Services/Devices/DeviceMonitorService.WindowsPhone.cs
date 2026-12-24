using UotanStudio.Comm.Protocols.WindowsPhone;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Reads the identity, firmware versions, security state, SIM lock and network addresses of a Windows Phone
    /// (Nokia Lumia) endpoint in normal mode through the Nokia Care Suite information interface. The query is
    /// read-only and opens and releases its session inside Comm, so the caller holds no endpoint lease afterwards.
    /// <para>经 Nokia Care Suite 信息接口读取正常模式下 Windows Phone（诺基亚 Lumia）端点的身份、固件版本、安全状态、
    /// SIM 锁与网络地址。查询只读，会话在 Comm 内部打开并释放，因此调用方事后不持有端点租约。</para>
    /// </summary>
    /// <param name="device">The selected Windows Phone endpoint. <para>所选 Windows Phone 端点。</para></param>
    /// <param name="cancellationToken">Cancels discovery, opening and the query. <para>取消发现、打开与查询。</para></param>
    /// <returns>The reported device information. <para>上报的设备信息。</para></returns>
    /// <exception cref="ArgumentException">The device is not a Windows Phone endpoint. <para>设备不是 Windows Phone 端点。</para></exception>
    internal Task<WindowsPhoneDeviceInfo> QueryWindowsPhoneInfoAsync(DetectedDevice device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.WindowsPhone)
        {
            throw new ArgumentException("A Windows Phone target is required.", nameof(device));
        }

        return _controller.QueryWindowsPhoneInfoAsync(device.Key, cancellationToken);
    }
}