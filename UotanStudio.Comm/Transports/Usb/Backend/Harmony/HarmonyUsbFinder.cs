using UotanStudio.Comm.Contracts;using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Knowledge.Ports;





namespace UotanStudio.Comm.Transports.Usb.Backend.Harmony;

/// <summary>
/// Enumerates the devices the active HarmonyOS surface reports and projects them into backend devices.
/// <para>枚举当前鸿蒙接口层报告的设备，并投影为后端设备。</para>
/// </summary>
/// <remarks>
/// Discovery never opens a device or claims an interface: it reads published descriptor data, so a pass cannot
/// disturb a session another component holds. The device name is the platform's own <c>bus-devAddress</c>
/// identity, which is what the C surface hands to the permission calls.
/// <para>发现过程从不打开设备、也从不申请接口：它只读取已公布的描述符数据，因此一轮枚举不会干扰其它组件持有的会话。设备名
/// 是平台自有的 <c>总线号-设备地址</c> 标识，也正是 C 接口层交给权限调用的名称。</para>
/// </remarks>
internal static class HarmonyUsbFinder
{
    /// <summary>
    /// Enumerates every attached device matching the optional filter.
    /// <para>枚举全部匹配可选过滤器的接入设备。</para>
    /// </summary>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <returns>The discovered devices; empty when no surface can serve the process.
    /// <para>发现的设备；无接口层可服务本进程时为空。</para></returns>
    public static List<UsbDevice> FindDevice(UsbDeviceFilter? filter = null)
    {
        var surface = HarmonyUsbSurfaceRegistry.Current;
        if (surface is null || !surface.IsAvailable)
        {
            return [];
        }

        List<UsbDevice> devices = [];
        foreach (var record in surface.Enumerate())
        {
            var device = Project(record, surface, filter);
            if (device is not null)
            {
                devices.Add(device);
            }
        }

        UsbTrace.Log($"HarmonyUsbFinder: enumerated {devices.Count} device(s) through the {surface.Form} surface.");
        return devices;
    }

    /// <summary>
    /// Re-probes one device named by a hotplug event instead of walking the whole bus.
    /// <para>只重新探测热插拔事件点名的一台设备，而不是遍历整条总线。</para>
    /// </summary>
    /// <param name="devicePath">The platform device name. <para>平台设备名。</para></param>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <param name="handled">Whether this backend could answer incrementally.
    /// <para>后端能否增量作答。</para></param>
    /// <returns>The probed device, or <see langword="null"/> when it is absent.
    /// <para>探测到的设备；不在位时为 <see langword="null"/>。</para></returns>
    internal static UsbDevice? ProbeDevice(string? devicePath, UsbDeviceFilter? filter, out bool handled)
    {
        handled = false;
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        var surface = HarmonyUsbSurfaceRegistry.Current;
        if (surface is null || !surface.IsAvailable)
        {
            return null;
        }

        handled = true;
        foreach (var record in surface.Enumerate())
        {
            if (string.Equals(record.Name, devicePath, StringComparison.Ordinal))
            {
                return Project(record, surface, filter);
            }
        }

        return null;
    }

    private static UsbDevice? Project(HarmonyUsbDeviceRecord record, IHarmonyUsbSurface surface, UsbDeviceFilter? filter)
    {
        var primary = record.PrimaryInterface;
        if (primary is null)
        {
            return null;
        }

        var source = primary.Value;
        var interfaces = new List<UsbInterfaceInfo>(record.Interfaces.Count);
        foreach (var item in record.Interfaces)
        {
            var endpoints = new List<UsbEndpointInfo>(item.Endpoints.Count);
            foreach (var endpoint in item.Endpoints)
            {
                endpoints.Add(new UsbEndpointInfo
                {
                    EndpointAddress = endpoint.Address,
                    MaxPacketSize = endpoint.MaxPacketSize,
                    Attributes = endpoint.Attributes,
                    Interval = endpoint.Interval
                });
            }

            interfaces.Add(new UsbInterfaceInfo
            {
                InterfaceNumber = item.Id,
                Class = item.Class,
                SubClass = item.SubClass,
                Protocol = item.Protocol,
                Endpoints = endpoints
            });
        }

        var readEndpoint = default(HarmonyUsbEndpointRecord);
        var writeEndpoint = default(HarmonyUsbEndpointRecord);
        var foundRead = false;
        var foundWrite = false;
        foreach (var endpoint in source.Endpoints)
        {
            if (endpoint.IsIn && !foundRead)
            {
                readEndpoint = endpoint;
                foundRead = true;
            }
            else if (!endpoint.IsIn && !foundWrite)
            {
                writeEndpoint = endpoint;
                foundWrite = true;
            }
        }

        var protocol = UsbProtocolClassifier.Classify(
            record.VendorId,
            record.ProductId,
            source.Class,
            source.SubClass,
            source.Protocol);

        var device = new HarmonyUsbDevice
        {
            DevicePath = record.Name,
            VendorId = record.VendorId,
            ProductId = record.ProductId,
            BcdUsb = null,
            InterfaceClass = source.Class,
            InterfaceSubClass = source.SubClass,
            InterfaceProtocol = source.Protocol,
            InterfaceMetadataObserved = true,
            Speed = UsbDeviceSpeed.Unknown,
            Interfaces = interfaces,
            EnumeratedInterfaces = interfaces,
            ProtocolName = protocol,
            UsbDeviceType = UsbDeviceType.Harmony,
            Record = record,
            InterfaceId = source.Id,
            ReadEndpoint = readEndpoint,
            WriteEndpoint = writeEndpoint
        };

        var info = new UsbDeviceInfo
        {
            ApiName = "ohusb",
            SourceApiKind = UsbApiKind.Native,
            DevicePath = device.DevicePath,
            VendorId = device.VendorId,
            ProductId = device.ProductId,
            InterfaceClass = device.InterfaceClass,
            InterfaceSubClass = device.InterfaceSubClass,
            InterfaceProtocol = device.InterfaceProtocol,
            InterfaceMetadataObserved = true,
            Interfaces = device.Interfaces,
            EnumeratedInterfaces = device.EnumeratedInterfaces,
            Speed = UsbDeviceSpeed.Unknown
        };

        return filter is not null && !filter.MatchesBeforeOpen(info) ? null : device;
    }
}