using UotanStudio.Comm.Diagnostics;

namespace UotanStudio.Comm.Transports.Usb.Backend.MacOS;

internal static partial class MacIoRegistryNative
{
    private const string SerialClass = "IOSerialBSDClient";
    private const string DialinKey = "IODialinDevice";
    private const string CalloutKey = "IOCalloutDevice";
    private const string RegistryEntryIdProperty = "IORegistryEntryID";

    private static readonly string[] SerialDeviceClassNames = ["IOUSBHostDevice", "IOUSBDevice"];

    /// <summary>
    /// Parses the registry entry id out of the <c>IOKit:&lt;id&gt;</c> device path macOS reports for an endpoint,
    /// accepting only the exact documented prefix and a fully numeric tail.
    /// <para>从 macOS 为端点上报的 <c>IOKit:&lt;id&gt;</c> 设备路径中解析注册表条目 ID，只接受文档记载的确切前缀
    /// 与纯数字尾部。</para>
    /// </summary>
    /// <param name="devicePath">The enumerated device path.<para>已枚举的设备路径。</para></param>
    /// <returns>The numeric entry id, or <see langword="null"/> when the path is not that shape.
    /// <para>数字条目 ID；路径不是该形态时为 <see langword="null"/>。</para></returns>
    internal static ulong? TryParseRegistryEntryId(string? devicePath)
    {
        const string prefix = "IOKit:";
        if (string.IsNullOrWhiteSpace(devicePath) ||
            !devicePath.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var tail = devicePath[prefix.Length..];
        return tail.Length > 0 && ulong.TryParse(tail, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    /// <summary>
    /// Resolves every distinct BSD character device published by an <c>IOSerialBSDClient</c> descendant of the
    /// exact USB registry service. More than one result means the port cannot be chosen without guessing.
    /// <para>解析精确 USB 注册表服务的 <c>IOSerialBSDClient</c> 后代发布的全部去重 BSD 字符设备。结果多于一个时
    /// 说明无法在不猜测的情况下选定端口。</para>
    /// </summary>
    /// <param name="devicePath">The enumerated device path carrying the registry entry id.
    /// <para>携带注册表条目 ID 的已枚举设备路径。</para></param>
    /// <returns>The distinct device nodes, or an empty list.
    /// <para>去重后的设备节点；不存在时为空列表。</para></returns>
    internal static IReadOnlyList<string> TryFindSerialDeviceNodes(string? devicePath)
    {
        if (!IsAvailable || TryParseRegistryEntryId(devicePath) is not { } entryId)
        {
            return [];
        }

        try
        {
            return FindSerialDevices(entryId);
        }
        catch (Exception error) when (IsIgnorableInteropFailure(error))
        {
            UsbTrace.LogFormatted($"macOS serial probe: IOKit read failed: {error.GetType().Name}: {error.Message}");
            return [];
        }
    }

    /// <summary>Resolves a single unambiguous BSD character device.
    /// <para>仅在唯一匹配时返回 BSD 字符设备。</para></summary>
    /// <param name="devicePath">The enumerated device path. <para>已枚举的设备路径。</para></param>
    /// <returns>The device node, or <see langword="null"/>. <para>设备节点；没有时为 <see langword="null"/>。</para></returns>
    internal static string? TryFindSerialDeviceNode(string? devicePath)
        => TryFindSerialDeviceNodes(devicePath) is [var port] ? port : null;

    private static IReadOnlyList<string> FindSerialDevices(ulong entryId)
    {
        var devices = new List<string>();
        foreach (var className in SerialDeviceClassNames)
        {
            var matching = IOServiceMatching(className);
            if (matching == IntPtr.Zero)
            {
                continue;
            }

            var iterator = IntPtr.Zero;
            try
            {
                if (IOServiceGetMatchingServices(IntPtr.Zero, matching, out var acquired) != Success ||
                    acquired == IntPtr.Zero)
                {
                    continue;
                }

                matching = IntPtr.Zero;
                iterator = acquired;

                for (var next = IOIteratorNext(iterator); next != 0; next = IOIteratorNext(iterator))
                {
                    var service = new IntPtr(next);
                    try
                    {
                        if (ReadNumber(service, RegistryEntryIdProperty) is not { } raw ||
                            unchecked((ulong)raw) != entryId)
                        {
                            continue;
                        }

                        FindSerialDescendants(service, depth: 0, devices);
                    }
                    finally
                    {
                        IOObjectRelease(service);
                    }
                }
            }
            finally
            {
                if (matching != IntPtr.Zero)
                {
                    CFRelease(matching);
                }

                if (iterator != IntPtr.Zero)
                {
                    IOObjectRelease(iterator);
                }
            }
        }

        return [.. devices.Distinct(StringComparer.Ordinal)];
    }

    private static void FindSerialDescendants(IntPtr service, int depth, List<string> devices)
    {
        if (depth > MaxClimbDepth ||
            IORegistryEntryCreateIterator(service, ServicePlane, 0, out var iterator) != Success ||
            iterator == IntPtr.Zero)
        {
            return;
        }

        try
        {
            for (var next = IOIteratorNext(iterator); next != 0; next = IOIteratorNext(iterator))
            {
                var child = new IntPtr(next);
                try
                {
                    if (string.Equals(ReadString(child, "IOClass"), SerialClass, StringComparison.Ordinal))
                    {
                        if (ReadString(child, DialinKey) is { Length: > 0 } dialin)
                        {
                            devices.Add(dialin);
                        }
                        else if (ReadString(child, CalloutKey) is { Length: > 0 } callout)
                        {
                            devices.Add(callout);
                        }
                    }

                    FindSerialDescendants(child, depth + 1, devices);
                }
                finally
                {
                    IOObjectRelease(child);
                }
            }
        }
        finally
        {
            IOObjectRelease(iterator);
        }
    }
}