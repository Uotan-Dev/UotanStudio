using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using UotanStudio.Comm.Transports.Usb.Backend.MacOS;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

internal static partial class MtkSerialPortFallback
{
    private const int MaxInstanceIdChars = 200;

    private static readonly Guid PortsClassGuid = new("4D36E978-E325-11CE-BFC1-08002BE10318");

    [GeneratedRegex(@"^COM[0-9]+\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ComPortNamePattern();

    /// <summary>
    /// Resolves the serial port name a MediaTek boot endpoint is bound to without opening it, so callers can key a
    /// parked connection by the exact port the endpoint owns. Every branch is fail-closed and resolves identity
    /// from the platform's own topology, requiring a unique candidate.
    /// <para>解析联发科启动端点绑定的串口名但不打开它，使调用方可以用端点实际拥有的端口作为暂存连接的键。
    /// 每个分支都要求平台拓扑只返回一个明确候选。</para>
    /// </summary>
    /// <param name="devicePath">The exact device-interface path of the endpoint.
    /// <para>端点的精确设备接口路径。</para></param>
    /// <returns>The resolved port name, or <see langword="null"/> when no port is bound or the platform is
    /// unsupported. <para>解析出的端口名；未绑定串口或平台不支持时为 <see langword="null"/>。</para></returns>
    internal static string? TryResolvePortName(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        if (OperatingSystem.IsLinux())
        {
            return LinuxDriverBindingProbe.Probe(devicePath).CandidatePorts is [var port] ? port : null;
        }

        return OperatingSystem.IsWindows()
            ? TryResolveWindowsPortName(devicePath)
            : OperatingSystem.IsOSPlatform("OSX")
                ? MacIoRegistryNative.TryFindSerialDeviceNode(devicePath)
                : null;
    }

    /// <summary>
    /// Normalizes a Windows device-interface path into a PnP device instance id. Endpoint keys carry the
    /// device-interface path (for example <c>\\?\usb#vid_0e8d&amp;pid_2000#10000030#{a5dcbf10-…}</c>) while
    /// <see cref="UsbPnpNative.TryLocateDevNode"/> needs the instance id (for example
    /// <c>USB\VID_0E8D&amp;PID_2000\10000030</c>). The conversion is pure string work and never touches system state.
    /// <para>把 Windows 设备接口路径归一化为 PnP 设备实例标识。端点键携带的是设备接口路径（例如
    /// <c>\\?\usb#vid_0e8d&amp;pid_2000#10000030#{a5dcbf10-…}</c>），而
    /// <see cref="UsbPnpNative.TryLocateDevNode"/> 需要实例标识（例如
    /// <c>USB\VID_0E8D&amp;PID_2000\10000030</c>）。转换是纯字符串操作，不触及系统状态。</para>
    /// </summary>
    /// <param name="devicePath">The device-interface path from a USB endpoint key.
    /// <para>USB 端点键中的设备接口路径。</para></param>
    /// <returns>The PnP instance id, or <see langword="null"/> when the path is not a USB device-interface path of
    /// plausible length. <para>PnP 实例标识；路径不是长度合理的 USB 设备接口路径时为 <see langword="null"/>。</para></returns>
    internal static string? TryDeriveInstanceId(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        var path = devicePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? devicePath[4..] : devicePath;
        var guidMarker = path.IndexOf("#{", StringComparison.Ordinal);
        if (guidMarker >= 0)
        {
            path = path[..guidMarker];
        }

        path = path.Replace('#', '\\');
        if (path.Length == 0 || path.Length > MaxInstanceIdChars ||
            !path.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return path;
    }

    /// <summary>
    /// Reports whether a devnode's current kernel binding is WinUSB, which leaves no serial port. The kernel service
    /// name is the authority: a WinUSB takeover installs WinUSB as the service, while every VCOM serial driver
    /// (<c>usbser</c>, <c>wdm_usb</c>) keeps the port. Registered interface GUIDs are deliberately not consulted,
    /// because a released takeover leaves its DeviceInterfaceGUIDs value behind.
    /// <para>判断设备节点当前的内核绑定是否为 WinUSB——是则没有串口。内核服务名是权威：WinUSB 接管会安装 WinUSB
    /// 为服务，而所有 VCOM 串口驱动（<c>usbser</c>、<c>wdm_usb</c>）都保留串口。注册的接口 GUID 一律不参与判定
    /// ——解除接管会残留 DeviceInterfaceGUIDs 值。</para>
    /// </summary>
    /// <param name="driverService">The devnode's kernel service name.<para>设备节点的内核服务名。</para></param>
    /// <returns><see langword="true"/> when a serial fallback must not be attempted.
    /// <para>不应尝试串口回退时为 <see langword="true"/>。</para></returns>
    internal static bool IsWinUsbBoundNode(string? driverService)
        => string.Equals(driverService, "WinUSB", StringComparison.OrdinalIgnoreCase);

    [SupportedOSPlatform("windows")]
    private static string? TryResolveWindowsPortName(string? devicePath)
    {
        var instanceId = TryDeriveInstanceId(devicePath);
        if (instanceId is null || !UsbPnpNative.TryLocateDevNode(instanceId, out var devInst))
        {
            UsbTrace.LogFormatted($"MTK serial fallback: device node '{devicePath}' cannot be located.");
            return null;
        }

        return WindowsDriverBindingProbe.ResolvePort(devInst);
    }

    /// <summary>Reads the COM port of one exact devnode, rejecting WinUSB-bound nodes and non-Ports classes.
    /// <para>读取一个精确设备节点的 COM 口，拒绝 WinUSB 绑定节点与非 Ports 类节点。</para></summary>
    [SupportedOSPlatform("windows")]
    internal static string? TryReadSerialPortName(uint devInst)
    {
        var instanceId = UsbPnpNative.GetDeviceId(devInst);
        if (string.IsNullOrEmpty(instanceId))
        {
            return null;
        }

        var properties = UsbPnpNative.ReadProperties(devInst, instanceId);
        if (IsWinUsbBoundNode(properties.DriverService))
        {
            UsbTrace.LogFormatted($"MTK serial fallback: device node '{instanceId}' is bound to WinUSB and exposes no serial port.");
            return null;
        }

        if (properties.ClassGuid is not { } classGuid || classGuid != PortsClassGuid)
        {
            return null;
        }

        return ReadPortName(properties, instanceId);
    }

    [SupportedOSPlatform("windows")]
    internal static string? ReadPortName(UsbDevNodeRawRecord properties, string instanceId)
    {
        var portName = ReadRegistryPortName(instanceId);
        if (portName is not null && !ComPortNamePattern().IsMatch(portName))
        {
            portName = null;
        }

        portName ??= ParsePortNameFromFriendlyName(properties.FriendlyName);
        return string.IsNullOrEmpty(portName) ? null : portName;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadRegistryPortName(string instanceId)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Enum\" + instanceId + @"\Device Parameters");
            return key?.GetValue("PortName") as string;
        }
        catch (Exception error)
        {
            UsbTrace.LogFormatted(
                $"MTK serial fallback: PortName registry read for '{instanceId}' failed: {error.GetType().Name}");
            return null;
        }
    }

    private static string? ParsePortNameFromFriendlyName(string? friendlyName)
    {
        if (string.IsNullOrEmpty(friendlyName))
        {
            return null;
        }

        var start = friendlyName.IndexOf("(COM", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return null;
        }

        var end = friendlyName.IndexOf(')', start + 4);
        if (end < 0)
        {
            return null;
        }

        var candidate = friendlyName[(start + 1)..end];
        return ComPortNamePattern().IsMatch(candidate) ? candidate : null;
    }
}