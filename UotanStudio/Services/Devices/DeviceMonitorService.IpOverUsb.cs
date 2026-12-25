using UotanStudio.Comm.Protocols.WindowsPhone;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Reads the partner GUID, connection buffer, Sirep/CoreCon status and OS version of a Windows Phone
    /// (Nokia Lumia) endpoint in normal mode through the MI_01 IpOverUsb interface. The query is read-only and
    /// crosses the bounded Sirep/CoreCon probe inside Comm, so the caller holds no endpoint lease afterwards.
    /// <para>经 MI_01 IpOverUsb 接口读取正常模式下 Windows Phone（诺基亚 Lumia）端点的伙伴 GUID、连接缓冲区、
    /// Sirep/CoreCon 状态与系统版本。查询只读，受限的 Sirep/CoreCon 探测在 Comm 内部完成，因此调用方事后不持有端点租约。</para>
    /// </summary>
    /// <param name="device">The selected IpOverUsb endpoint. <para>所选 IpOverUsb 端点。</para></param>
    /// <param name="cancellationToken">Cancels opening, the probe and the query. <para>取消打开、探测与查询。</para></param>
    /// <returns>The reported interface information. <para>上报的接口信息。</para></returns>
    /// <exception cref="ArgumentException">The device is not an IpOverUsb endpoint. <para>设备不是 IpOverUsb 端点。</para></exception>
    internal Task<IpOverUsbDeviceInfo> QueryIpOverUsbInfoAsync(DetectedDevice device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (device.Protocol != DeviceProtocolKind.IpOverUsb)
        {
            throw new ArgumentException("An IpOverUsb target is required.", nameof(device));
        }

        return _controller.QueryIpOverUsbInfoAsync(device.Key, cancellationToken);
    }
}