using UotanStudio.Comm.Devices.Services.DriverArbitration;

namespace UotanStudio.Comm.Transports.Usb.Backend.MacOS;

/// <summary>
/// Read-only macOS driver-occupancy probe. The USB device service is matched by its exact
/// <c>IORegistryEntryID</c>; a serial driver is proved only by an <c>IOSerialBSDClient</c> descendant that
/// publishes a BSD character device. No device is opened or claimed.
/// <para>macOS 只读驱动占用探针。USB 设备服务按精确的 <c>IORegistryEntryID</c> 匹配；只有发布 BSD 字符设备的
/// <c>IOSerialBSDClient</c> 后代才能证明串口驱动占用。不会打开或申请任何设备。</para>
/// </summary>
internal static class MacDriverBindingProbe
{
    /// <summary>Probes one IOKit device path for a serial binding and its exact BSD nodes.
    /// <para>探测一个 IOKit 设备路径是否存在串口绑定及其精确 BSD 节点。</para></summary>
    /// <param name="devicePath">The enumerated <c>IOKit:&lt;entry id&gt;</c> path.
    /// <para>已枚举的 <c>IOKit:&lt;entry id&gt;</c> 路径。</para></param>
    /// <returns>The read-only observation. <para>只读观测结果。</para></returns>
    internal static DriverBindingObservation Probe(string? devicePath)
    {
        var entryId = MacIoRegistryNative.TryParseRegistryEntryId(devicePath);
        if (entryId is null)
        {
            return DriverBindingObservation.Unavailable(
                $"The endpoint path '{devicePath}' carries no IORegistryEntryID.");
        }

        if (!MacIoRegistryNative.IsAvailable)
        {
            return DriverBindingObservation.Unavailable("The I/O Registry is not reachable from this process.");
        }

        var identity = devicePath!;
        var tail = entryId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var ports = MacIoRegistryNative.TryFindSerialDeviceNodes(devicePath);
        if (ports.Count == 0)
        {
            return DriverBindingObservation.Native(identity, tail, null, null, null, null);
        }

        return DriverBindingObservation.Serial(identity, tail, "IOSerialBSDClient", null, null,
            "IOSerialBSDClient", ports);
    }
}