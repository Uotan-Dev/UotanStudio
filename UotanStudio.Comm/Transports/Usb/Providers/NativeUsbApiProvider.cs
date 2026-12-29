using System.Runtime.InteropServices;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend;
using UotanStudio.Comm.Transports.Usb.Backend.Android;
using UotanStudio.Comm.Transports.Usb.Backend.Harmony;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;



namespace UotanStudio.Comm.Transports.Usb.Providers;

internal sealed class NativeUsbApiProvider : UsbApiProviderBase
{
    public const string ApiNameConst = "native";

    public override string ApiName => ApiNameConst;

    public override UsbApiKind ApiKind => UsbApiKind.Native;

    /// <summary>
    /// Gets whether this provider can serve the current platform: Windows, Linux or macOS natively, or Android
    /// when the host published its context and the process runs on a Java VM.
    /// <para>获取本提供器能否服务当前平台：Windows、Linux 或 macOS 走原生路径；Android 在宿主已公布上下文且进程运行于
    /// Java VM 时可用。</para>
    /// </summary>
    public override bool IsSupportedOnCurrentPlatform =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
        RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ||
        AndroidUsbHost.IsAvailable ||
        HarmonyUsbSurfaceRegistry.IsAvailable;

    public override UsbApiCapabilities GetCapabilities()
    {
        var isWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        var isLinux = RuntimeInformation.IsOSPlatform(OSPlatform.Linux);
        var isAndroid = AndroidUsbHost.IsAvailable;
        var isHarmony = HarmonyUsbSurfaceRegistry.IsAvailable;
        var notes = "WinUSB overlapped I/O (Windows) and USBDEVFS URBs (Linux) implement bulk and interrupt async I/O natively; macOS IOUSBHost/IOKit calls are synchronous. Hot-plug monitoring is event-driven on Windows (WM_DEVICECHANGE), Linux (uevent netlink) and macOS (IOKit service notifications).";

        return new UsbApiCapabilities
        {
            ApiName = ApiName,
            ApiKind = ApiKind,
            IsSupportedOnCurrentPlatform = IsSupportedOnCurrentPlatform,
            SupportsNativeDiscovery = true,
            SupportsDeviceSessions = true,
            SupportsControlTransfers = true,
            SupportsInterfaceConfigSwitching = !isAndroid && !isHarmony,
            SupportsNativeAsyncIo = isWindows || isLinux,
            SupportsNativeHotPlugMonitoring = isWindows || isLinux || RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || isAndroid || isHarmony,
            RequiresExternalRuntime = false,
            ResetReenumeratesDevice = true,
            Notes = notes,
            HostForm = ResolveHostForm(),
            Backends =
            [
                new UsbBackendCapability { BackendName = "winusb", SupportsNativeAsyncIo = true, ResetReenumeratesDevice = false, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "rockusb", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = false, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "winusb-legacy", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = false, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "libusb0", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = false, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "linux-usbfs", SupportsNativeAsyncIo = true, ResetReenumeratesDevice = false, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "macos-usbhost", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = true, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "macos-iokit", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = true, HostForm = UsbHostForm.Desktop },
                new UsbBackendCapability { BackendName = "android-usbhost", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = true, HostForm = UsbHostForm.Mobile },
                new UsbBackendCapability { BackendName = "ohusb", SupportsNativeAsyncIo = false, ResetReenumeratesDevice = true, HostForm = UsbHostForm.Mobile }
            ],
        };
    }

    /// <summary>
    /// Resolves the interface form this process presents, from the backend that actually serves it.
    /// <para>从实际服务本进程的后端解析其所呈现的接口形态。</para>
    /// </summary>
    /// <returns>The form in force. <para>当前生效的形态。</para></returns>
    private static UsbHostForm ResolveHostForm()
    {
        if (AndroidUsbHost.IsAvailable)
        {
            return UsbHostForm.Mobile;
        }

        if (HarmonyUsbSurfaceRegistry.IsAvailable)
        {
            return UsbHostForm.Mobile;
        }

        return UsbHostForm.Desktop;
    }

    /// <inheritdoc/>
    protected override UsbDeviceProbeResult ProbeDeviceInfoCore(UsbDeviceProbeHint hint, UsbDeviceFilter? filter)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            if (string.IsNullOrWhiteSpace(hint.DevicePath))
            {
                return UsbDeviceProbeResult.Unhandled;
            }

            return FromProbe(WinUSBFinder.ProbeSingleDevice(hint.DevicePath!), filter);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            var probed = LinuxUsbFinder.ProbeDevice(hint.DevicePath, filter, out var handled);
            return handled ? FromProbe(probed, filter) : UsbDeviceProbeResult.Unhandled;
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            if (!hint.IsSpecific)
            {
                return UsbDeviceProbeResult.Unhandled;
            }

            var match = EnumerateDeviceInfos(filter).FirstOrDefault(hint.Matches);
            return match is null ? UsbDeviceProbeResult.Absent : UsbDeviceProbeResult.Found(match);
        }

        if (AndroidUsbHost.IsAvailable)
        {
            var probed = AndroidUsbFinder.ProbeDevice(hint.DevicePath, filter, out var handled);
            return handled ? FromProbe(probed, filter) : UsbDeviceProbeResult.Unhandled;
        }

        if (HarmonyUsbSurfaceRegistry.IsAvailable)
        {
            var probed = HarmonyUsbFinder.ProbeDevice(hint.DevicePath, filter, out var handled);
            return handled ? FromProbe(probed, filter) : UsbDeviceProbeResult.Unhandled;
        }

        return UsbDeviceProbeResult.Unhandled;
    }

    /// <summary>
    /// Opens one exact interface path on Windows through the recorded backend, so a reopen-by-key of a device
    /// the inventory already classified skips the whole device-tree walk. Other platforms have no single-path
    /// open and fall through to enumeration.
    /// <para>在 Windows 上按已记录的后端打开单条精确接口路径，使重开一个清单已分类的设备跳过整棵设备树遍历。
    /// 其他平台没有单路径打开能力，回退到枚举。</para>
    /// </summary>
    /// <param name="devicePath">The exact interface path. <para>精确接口路径。</para></param>
    /// <returns>The opened backend device, or <see langword="null"/>.
    /// <para>已打开的后端设备，或 <see langword="null"/>。</para></returns>
    protected override UsbDevice? TryOpenExactBackendDevice(string devicePath)
        => RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? WinUSBFinder.TryOpenSingleDevice(devicePath)
            : null;

    /// <summary>Enumerates devices through the active native USB backend. <para>通过当前原生 USB 后端枚举设备。</para></summary>
    /// <remarks>
    /// IOUSBHost loaded but described nothing. The classic IOKit path may still enumerate the device,
    /// so try it instead of reporting an empty macOS inventory; if both are empty the result is empty.
    /// <para>IOUSBHost 已加载但没有描述任何设备。经典 IOKit 路径仍可能枚举到设备，因此改用它而不是
    /// 直接上报空的 macOS 清单；两者都为空时结果才为空。</para>
    /// </remarks>
    protected override List<UsbDevice> EnumerateBackendDevices(UsbDeviceFilter? filter)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return WinUSBFinder.FindDevice(filter, new UsbSessionOptions { MetadataOnly = true });
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            return LinuxUsbFinder.FindDevice(filter);
        }

        if (AndroidUsbHost.IsAvailable)
        {
            return AndroidUsbFinder.FindDevice(filter);
        }

        if (HarmonyUsbSurfaceRegistry.IsAvailable)
        {
            return HarmonyUsbFinder.FindDevice(filter);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            var usbHostDevices = UsbHostFinder.FindDevice(filter);
            if (!UsbHostFinder.LastUsbHostAvailable)
            {
                return IOKitUsbFinder.FindDevice(filter);
            }

            if (usbHostDevices.Count == 0)
            {
                var iokitDevices = IOKitUsbFinder.FindDevice(filter);
                return iokitDevices.Count > 0 ? iokitDevices : usbHostDevices;
            }

            return SplitByOpenability(usbHostDevices, filter);
        }

        return [];
    }

    /// <summary>
    /// Replaces IOUSBHost entries that expose no interface with the classic IOKit objects that can
    /// select a configuration.
    /// <para>把不暴露任何接口的 IOUSBHost 条目替换为能够选择配置的经典 IOKit 对象。</para>
    /// </summary>
    /// <remarks>
    /// A bootrom in EDL state (<c>bDeviceClass=0</c>, one configuration, none selected) enumerates and
    /// exposes readable properties but publishes no interface children, and <c>IOUSBHostDevice</c>
    /// cannot select a configuration while its own device client holds the device: the request is
    /// refused with no transfer. Replacing those entries with <see cref="IOKitUsbDevice"/> is what lets
    /// the same native provider session reach them — that backend selects configuration 1 through
    /// <c>IOUSBDeviceInterface</c> and then performs bulk I/O. Devices that expose interface metadata
    /// keep the IOUSBHost path unchanged, including every adb and fastboot target.
    /// <para>EDL 状态的 bootrom（<c>bDeviceClass=0</c>、单一配置且未选择）能枚举并暴露可读属性，但不发布
    /// 任何接口子项；而 <c>IOUSBHostDevice</c> 在自己的设备客户端持有设备时无法选择配置——该请求会被拒绝且
    /// 没有传输。把这些条目替换为 <see cref="IOKitUsbDevice"/>，同一 native 提供器的会话才能到达它们：
    /// 该后端经 <c>IOUSBDeviceInterface</c> 选择配置 1 后再做批量 I/O。暴露接口元数据的设备（包括所有
    /// adb 与 fastboot 目标）继续走原 IOUSBHost 路径。</para>
    /// </remarks>
    /// <param name="usbHostDevices">Devices the IOUSBHost finder reported. <para>IOUSBHost 查找器报告的设备。</para></param>
    /// <param name="filter">The active discovery filter. <para>当前发现过滤器。</para></param>
    /// <returns>The device list whose every entry this provider can open.
    /// <para>每一项都能被本提供器打开的设备清单。</para></returns>
    private static List<UsbDevice> SplitByOpenability(List<UsbDevice> usbHostDevices, UsbDeviceFilter? filter)
    {
        if (!usbHostDevices.Any(device => device.Interfaces.Count == 0 && device.InterfaceClass is null))
        {
            return usbHostDevices;
        }

        var usable = new List<UsbDevice>(usbHostDevices.Count);
        List<UsbDevice>? classic = null;
        foreach (var device in usbHostDevices)
        {
            if (device.Interfaces.Count == 0 && device.InterfaceClass is null)
            {
                classic ??= IOKitUsbFinder.FindDevice(filter);
                var replacement = classic.FirstOrDefault(candidate =>
                    candidate.VendorId == device.VendorId && candidate.ProductId == device.ProductId);
                if (replacement is not null)
                {
                    UsbTrace.Log($"NativeUsbApiProvider: routing {device.VendorId:X4}:{device.ProductId:X4} to the classic IOKit backend (no interface, no selected configuration)");
                    usable.Add(replacement);
                    continue;
                }
            }

            usable.Add(device);
        }

        return usable;
    }

    /// <summary>
    /// Options-aware backend enumeration: forwards <see cref="UsbSessionOptions"/> into the
    /// WinUSB finder on Windows so timeouts/RAW_IO take effect before a session handle is
    /// created; other platforms ignore the options (Linux usbfs / macOS IOKit do not expose
    /// pipe-level policies).
    /// <para>options 感知的后端枚举：在 Windows 上将 <see cref="UsbSessionOptions"/> 透传给
    /// WinUSB finder，使超时/RAW_IO 在会话句柄创建前生效；其他平台忽略选项
    /// （Linux usbfs / macOS IOKit 不暴露管道级策略）。</para>
    /// </summary>
    /// <param name="filter">Optional device filter. <para>可选设备过滤器。</para></param>
    /// <param name="options">Optional session tuning options. <para>可选的会话调优选项。</para></param>
    /// <returns>The discovered backend devices. <para>发现的后端设备。</para></returns>
    protected override List<UsbDevice> EnumerateBackendDevices(UsbDeviceFilter? filter, UsbSessionOptions? options)
    {
        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? WinUSBFinder.FindDevice(filter, options)
            : base.EnumerateBackendDevices(filter, options);
    }
}