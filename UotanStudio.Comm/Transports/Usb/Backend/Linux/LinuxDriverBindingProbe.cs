using UotanStudio.Comm.Knowledge.Drivers;



namespace UotanStudio.Comm.Transports.Usb.Backend.Linux;

internal static class LinuxDriverBindingProbe
{
    private const string TtyClassRoot = "/sys/class/tty";

    /// <summary>Probes one usbfs device path for an owning USB-serial driver and its exact tty node.
    /// <para>探测一个 usbfs 设备路径是否由 USB 转串口驱动占用及其精确 tty 节点。</para></summary>
    /// <param name="devicePath">The usbfs path, such as <c>/dev/bus/usb/005/010</c>.
    /// <para>usbfs 路径，例如 <c>/dev/bus/usb/005/010</c>。</para></param>
    /// <returns>The read-only observation. <para>只读观测结果。</para></returns>
    internal static DriverBindingObservation Probe(string? devicePath)
    {
        if (!TryParseUsbfs(devicePath, out var bus, out var address))
        {
            return DriverBindingObservation.Unavailable(
                $"The endpoint path '{devicePath}' is not a usbfs bus/device path.");
        }

        string[] deviceDirectories;
        try
        {
            deviceDirectories = [.. Directory.EnumerateDirectories(LinuxSysfsTopology.DefaultDevicesRoot)
                .Where(directory => LinuxSysfsTopology.ParseDecimalInt(LinuxSysfsTopology.ReadAttribute(directory, "busnum")) == bus
                    && LinuxSysfsTopology.ParseDecimalInt(LinuxSysfsTopology.ReadAttribute(directory, "devnum")) == address)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return DriverBindingObservation.Unavailable(
                $"Reading sysfs USB devices failed: {error.GetType().Name}: {error.Message}");
        }

        if (deviceDirectories.Length == 0)
        {
            return DriverBindingObservation.Unavailable(
                $"No sysfs USB device matches bus {bus} address {address}.");
        }

        if (deviceDirectories.Length > 1)
        {
            return DriverBindingObservation.Unavailable(
                $"Multiple sysfs USB devices match bus {bus} address {address}; refusing to guess the port.");
        }

        var deviceDirectory = Resolve(deviceDirectories[0]) ?? deviceDirectories[0];
        if (!TryListDirectories(deviceDirectory, out var interfaces) ||
            !TryListDirectories(TtyClassRoot, out var ttyClasses))
        {
            return DriverBindingObservation.Unavailable(
                $"The sysfs topology for '{deviceDirectory}' could not be enumerated.");
        }

        var tail = Path.GetFileName(deviceDirectory);
        var candidates = new List<PortCandidate>();
        string? nativeDriver = null;
        foreach (var interfaceDirectory in interfaces
                     .Where(LinuxSysfsTopology.IsInterfaceDirectoryName)
                     .OrderBy(path => path, StringComparer.Ordinal))
        {
            var driver = LinuxSysfsTopology.ReadDriverName(interfaceDirectory);
            if (driver is null)
            {
                continue;
            }

            nativeDriver ??= driver;
            var interfacePath = Resolve(interfaceDirectory) ?? interfaceDirectory;
            foreach (var ttyClass in ttyClasses.OrderBy(path => path, StringComparer.Ordinal))
            {
                var target = Resolve(Path.Combine(ttyClass, "device"));
                if (target is null || !IsUnder(target, interfacePath))
                {
                    continue;
                }

                var port = ReadDevName(ttyClass);
                if (port is null)
                {
                    return DriverBindingObservation.Serial(deviceDirectory, tail, driver, null, null, null, [],
                        "A matching tty exists but its device node is not ready.");
                }
                candidates.Add(new PortCandidate(Path.GetFileName(interfaceDirectory), driver, port));
            }
        }

        if (candidates.Count == 0)
        {
            return DriverBindingObservation.Native(deviceDirectory, tail, nativeDriver, null, null, null);
        }

        string[] ports = [.. candidates.Select(candidate => candidate.Port)
            .Distinct(StringComparer.Ordinal)];
        var chosen = candidates[0];
        return DriverBindingObservation.Serial(deviceDirectory, chosen.PhysicalPortChain, chosen.Driver, null,
            null, null, ports);
    }

    /// <summary>
    /// Reads the driver name bound to one interface of a usbfs device from sysfs. This is used before the
    /// legacy process-agnostic disconnect request so it never detaches a <c>usbfs</c> claim owned by another
    /// process. Returns <see langword="null"/> both when no driver is bound and when the mapping cannot be
    /// established, and callers must treat the unknown case as unsafe.
    /// <para>从 sysfs 读取 usbfs 设备某个接口绑定的驱动名。该读取用于旧式进程无关断开请求之前，使它绝不摘下其他进程
    /// 持有的 <c>usbfs</c> 申请。未绑定驱动或无法建立映射时都返回 <see langword="null"/>，调用方必须把未知情况视为不安全。</para>
    /// </summary>
    /// <param name="devicePath">The usbfs path, such as <c>/dev/bus/usb/005/010</c>.
    /// <para>usbfs 路径，例如 <c>/dev/bus/usb/005/010</c>。</para></param>
    /// <param name="interfaceId">The interface number whose driver binding is read.
    /// <para>要读取驱动绑定的接口号。</para></param>
    /// <param name="devicesRoot">The sysfs USB devices root; injectable for tests.
    /// <para>sysfs USB 设备根；可注入以便测试。</para></param>
    /// <returns>The bound driver name, or <see langword="null"/> when unbound or not provable.
    /// <para>已绑定驱动名；未绑定或无法证明时为 <see langword="null"/>。</para></returns>
    internal static string? ReadInterfaceDriverName(
        string? devicePath,
        byte interfaceId,
        string devicesRoot = LinuxSysfsTopology.DefaultDevicesRoot)
    {
        if (!TryParseUsbfs(devicePath, out var bus, out var address) ||
            !TryListDirectories(devicesRoot, out var deviceDirectories))
        {
            return null;
        }

        foreach (var deviceDirectory in deviceDirectories)
        {
            if (LinuxSysfsTopology.ParseDecimalInt(LinuxSysfsTopology.ReadAttribute(deviceDirectory, "busnum")) != bus ||
                LinuxSysfsTopology.ParseDecimalInt(LinuxSysfsTopology.ReadAttribute(deviceDirectory, "devnum")) != address)
            {
                continue;
            }

            if (!TryListDirectories(deviceDirectory, out var interfaceDirectories))
            {
                return null;
            }

            foreach (var interfaceDirectory in interfaceDirectories)
            {
                var name = Path.GetFileName(interfaceDirectory);
                if (!LinuxSysfsTopology.IsInterfaceDirectoryName(name) ||
                    LinuxSysfsTopology.ParseInterfaceNumber(name) != interfaceId)
                {
                    continue;
                }

                return LinuxSysfsTopology.ReadDriverName(interfaceDirectory);
            }

            return null;
        }

        return null;
    }

    private static bool TryParseUsbfs(string? path, out int bus, out int address)
    {
        bus = 0;
        address = 0;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && int.TryParse(parts[^2], out bus) && int.TryParse(parts[^1], out address) &&
            bus > 0 && address > 0;
    }

    private static bool TryListDirectories(string path, out string[] directories)
    {
        try
        {
            directories = [.. Directory.EnumerateDirectories(path)];
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            directories = [];
            return false;
        }
    }

    private static string? Resolve(string path)
    {
        try
        {
            var directory = new DirectoryInfo(path);
            var target = directory.ResolveLinkTarget(returnFinalTarget: true) ??
                File.ResolveLinkTarget(path, returnFinalTarget: true);
            return target?.FullName.TrimEnd(Path.DirectorySeparatorChar) ??
                directory.FullName.TrimEnd(Path.DirectorySeparatorChar);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsUnder(string path, string root)
        => string.Equals(path, root, StringComparison.Ordinal) ||
            path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static string? ReadDevName(string ttyClassDirectory)
    {
        var path = Path.Combine(ttyClassDirectory, "uevent");
        try
        {
            var lines = 0;
            foreach (var line in File.ReadLines(path))
            {
                if (++lines > 128)
                {
                    break;
                }

                if (!line.StartsWith("DEVNAME=", StringComparison.Ordinal))
                {
                    continue;
                }

                return ParseDeviceName(line["DEVNAME=".Length..], Path.GetFileName(ttyClassDirectory));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    internal static string? ParseDeviceName(string name, string tty)
    {
        var leaf = name.StartsWith("/dev/", StringComparison.Ordinal) ? name[5..] : name;
        return leaf == tty && leaf.Length > 3 && leaf.StartsWith("tty", StringComparison.Ordinal)
            && leaf.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? "/dev/" + leaf : null;
    }

    private sealed record PortCandidate(string PhysicalPortChain, string Driver, string Port);
}