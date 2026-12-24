using UotanStudio.Comm.Contracts;using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Knowledge.Ports;





namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// Enumerates the devices the platform's USB Host API reports and projects them into backend devices.
/// <para>枚举平台 USB Host API 报告的设备，并投影为后端设备。</para>
/// </summary>
/// <remarks>
/// Discovery never opens a device and never claims an interface: it reads the descriptor data the platform
/// already published, so an enumeration pass cannot disturb a session another component holds. The device
/// name is the platform's own identity for an attached device and is therefore the backend's device path.
/// <para>发现过程从不打开设备、也从不申请接口：它只读取平台已公布的描述符数据，因此一轮枚举不会干扰其它组件持有的
/// 会话。设备名是平台对某台接入设备的自有标识，因此也就是本后端的设备路径。</para>
/// </remarks>
internal static class AndroidUsbFinder
{
    /// <summary>
    /// Gets the number of devices skipped during the last enumeration because the process held no permission.
    /// <para>获取上次枚举中因进程不持有权限而跳过的设备数。</para>
    /// </summary>
    /// <remarks>
    /// Lets upper layers distinguish "no device attached" from "device attached but not authorized", which on
    /// Android is the difference between an empty bus and a pending user prompt.
    /// <para>让上层区分"没有设备接入"与"已接入但未授权"，在 Android 上这是空总线与待处理用户提示的区别。</para>
    /// </remarks>
    public static int UnauthorizedCount => Volatile.Read(ref _unauthorizedCount);

    private static int _unauthorizedCount;

    /// <summary>
    /// Enumerates every attached device matching the optional filter.
    /// <para>枚举全部匹配可选过滤器的接入设备。</para>
    /// </summary>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <returns>The discovered devices; empty when the backend is unavailable.
    /// <para>发现的设备；后端不可用时为空。</para></returns>
    public static List<UsbDevice> FindDevice(UsbDeviceFilter? filter = null)
    {
        Volatile.Write(ref _unauthorizedCount, 0);
        if (!AndroidUsbHost.IsAvailable)
        {
            return [];
        }

        if (!AndroidJni.TryGetEnvironment(out var env))
        {
            UsbTrace.Log("AndroidUsbFinder: the process exposed no JNI environment; reporting no devices.");
            return [];
        }

        var manager = AndroidUsbBridge.AcquireManager(env, AndroidUsbHost.ContextHandle);
        if (manager == IntPtr.Zero)
        {
            UsbTrace.Log("AndroidUsbFinder: UsbManager is unavailable from the published context.");
            return [];
        }

        var devices = new List<UsbDevice>();
        try
        {
            foreach (var record in AndroidUsbBridge.Enumerate(env, manager))
            {
                var device = Project(env, record, filter, out var keep);
                if (!keep)
                {
                    AndroidUsbBridge.ReleaseDevice(env, record);
                    continue;
                }

                devices.Add(device!);
            }
        }
        finally
        {
            AndroidJniEnv.DeleteGlobalRef(env, manager);
        }

        return devices;
    }

    /// <summary>
    /// Projects one platform record into a backend device, deciding whether it survives the filter.
    /// <para>把一条平台记录投影为后端设备，并判定它是否通过过滤器。</para>
    /// </summary>
    /// <param name="env">The JNI environment. <para>JNI 环境。</para></param>
    /// <param name="record">The platform record. <para>平台记录。</para></param>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <param name="keep">Whether the caller must hand the record to the device.
    /// <para>调用方是否必须把该记录交给设备对象。</para></param>
    /// <returns>The backend device, or <see langword="null"/> when the record was rejected.
    /// <para>后端设备；记录被拒绝时为 <see langword="null"/>。</para></returns>
    private static UsbDevice? Project(IntPtr env, AndroidUsbDeviceRecord record, UsbDeviceFilter? filter, out bool keep)
    {
        keep = false;
        var interfaces = new List<UsbInterfaceInfo>(record.Interfaces.Count);
        var enumerated = new List<UsbInterfaceInfo>(record.Interfaces.Count);
        byte bulkIn = 0;
        byte bulkOut = 0;
        foreach (var source in record.Interfaces)
        {
            var endpoints = BuildEndpointInfos(source);
            foreach (var endpoint in endpoints)
            {
                var address = endpoint.EndpointAddress;
                if (bulkIn == 0 && (address & 0x80) != 0)
                {
                    bulkIn = address;
                }
                else if (bulkOut == 0 && (address & 0x80) == 0)
                {
                    bulkOut = address;
                }
            }

            var info = new UsbInterfaceInfo
            {
                InterfaceNumber = source.InterfaceNumber,
                Class = source.Class,
                SubClass = source.SubClass,
                Protocol = source.Protocol,
                Endpoints = endpoints
            };
            interfaces.Add(info);
            enumerated.Add(info);
        }

        if (interfaces.Count == 0)
        {
            return null;
        }

        var protocol = UsbProtocolClassifier.Classify(
            record.VendorId,
            record.ProductId,
            interfaces[0].Class,
            interfaces[0].SubClass,
            interfaces[0].Protocol);

        var device = new AndroidUsbDevice
        {
            DevicePath = record.DeviceName,
            VendorId = record.VendorId,
            ProductId = record.ProductId,
            BcdUsb = null,
            InterfaceClass = interfaces[0].Class,
            InterfaceSubClass = interfaces[0].SubClass,
            InterfaceProtocol = interfaces[0].Protocol,
            InterfaceMetadataObserved = true,
            Speed = UsbDeviceSpeed.Unknown,
            Interfaces = interfaces,
            EnumeratedInterfaces = enumerated,
            Ep_in = bulkIn,
            Ep_out = bulkOut,
            ProtocolName = protocol,
            UsbDeviceType = UsbDeviceType.Android
        };

        var info2 = new UsbDeviceInfo
        {
            ApiName = "android",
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

        if (filter is not null && !filter.MatchesBeforeOpen(info2))
        {
            return null;
        }

        keep = true;
        device.PlatformRecord = record;
        return device;
    }

    /// <summary>
    /// Projects one platform interface's endpoints, preserving the real maximum packet size the platform reports
    /// so explicit zero-length-packet decisions see the endpoint's packet boundary.
    /// <para>投影一个平台接口的端点，保留平台报告的真实最大包长，使显式零长度包判定能看到端点的包边界。</para>
    /// </summary>
    /// <param name="source">The platform interface record. <para>平台接口记录。</para></param>
    /// <returns>The backend endpoint metadata. <para>后端端点元数据。</para></returns>
    internal static List<UsbEndpointInfo> BuildEndpointInfos(AndroidUsbInterfaceRecord source)
    {
        var endpoints = new List<UsbEndpointInfo>(source.Endpoints.Count);
        foreach (var endpoint in source.Endpoints)
        {
            endpoints.Add(new UsbEndpointInfo
            {
                EndpointAddress = endpoint.Address,
                MaxPacketSize = endpoint.MaxPacketSize,
                Attributes = 0,
                Interval = 0
            });
        }

        return endpoints;
    }

    /// <summary>
    /// Re-probes one device named by a hotplug event instead of walking the whole bus.
    /// <para>只重新探测热插拔事件点名的一台设备，而不是遍历整条总线。</para>
    /// </summary>
    /// <param name="devicePath">The platform device name. <para>平台设备名。</para></param>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <param name="handled">Whether this backend could answer incrementally. <para>后端能否增量作答。</para></param>
    /// <returns>The probed device, or <see langword="null"/> when it is absent.
    /// <para>探测到的设备；不在位时为 <see langword="null"/>。</para></returns>
    internal static UsbDevice? ProbeDevice(string? devicePath, UsbDeviceFilter? filter, out bool handled)
    {
        handled = false;
        if (string.IsNullOrWhiteSpace(devicePath) || !AndroidUsbHost.IsAvailable)
        {
            return null;
        }

        if (!AndroidJni.TryGetEnvironment(out var env))
        {
            return null;
        }

        var manager = AndroidUsbBridge.AcquireManager(env, AndroidUsbHost.ContextHandle);
        if (manager == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            foreach (var record in AndroidUsbBridge.Enumerate(env, manager))
            {
                if (!string.Equals(record.DeviceName, devicePath, StringComparison.Ordinal))
                {
                    AndroidUsbBridge.ReleaseDevice(env, record);
                    continue;
                }

                handled = true;
                var device = Project(env, record, filter, out var keep);
                if (!keep)
                {
                    AndroidUsbBridge.ReleaseDevice(env, record);
                    return null;
                }

                return device;
            }

            handled = true;
            return null;
        }
        finally
        {
            AndroidJniEnv.DeleteGlobalRef(env, manager);
        }
    }

    /// <summary>Records that an attached device was skipped because the process holds no permission.
    /// <para>记录某台已接入设备因进程不持有权限而被跳过。</para>
    /// </summary>
    internal static void ReportUnauthorized(string devicePath)
    {
        Interlocked.Increment(ref _unauthorizedCount);
        UsbTrace.Log($"AndroidUsbFinder: no USB permission for '{devicePath}'; the device stays enumerated but unopened.");
    }
}