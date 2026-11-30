using UotanStudio.Comm.Devices.Services.DriverArbitration;

namespace UotanStudio.Comm.Transports.Usb.Backend.Linux;

/// <summary>
/// Read-only Linux driver-occupancy probe. It maps the usbfs path of an endpoint to its sysfs device, reads
/// the interface <c>driver</c> links and resolves <c>/sys/class/tty/&lt;port&gt;/device</c> links with the
/// kernel's own target paths, so the exact port is proven by topology instead of a name guess.
/// <para>Linux 只读驱动占用探针。它把端点的 usbfs 路径映射到 sysfs 设备，读取接口的 <c>driver</c> 链接，并用
/// 内核自身的目标路径解析 <c>/sys/class/tty/&lt;port&gt;/device</c> 链接，因此精确端口由拓扑证明而非名称猜测。</para>
/// </summary>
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
                if (port is not null)
                {
                    candidates.Add(new PortCandidate(Path.GetFileName(interfaceDirectory), driver, port));
                }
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

                var name = line["DEVNAME=".Length..].Trim();
                return name.StartsWith("/dev/", StringComparison.Ordinal) ? name : null;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    private sealed record PortCandidate(string PhysicalPortChain, string Driver, string Port);
}