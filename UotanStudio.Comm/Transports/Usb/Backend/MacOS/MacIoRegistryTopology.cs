using System.Globalization;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Transports.Usb.Abstractions;



namespace UotanStudio.Comm.Transports.Usb.Backend.MacOS;

internal sealed record MacIoRegistryEntry
{
    internal required string InstanceId { get; init; }

    internal string? ParentInstanceId { get; init; }

    internal string? IOClass { get; init; }

    internal ushort? VendorId { get; init; }

    internal ushort? ProductId { get; init; }

    internal ushort? BcdDevice { get; init; }

    internal byte? DeviceClass { get; init; }

    internal string? SerialNumber { get; init; }

    internal string? VendorName { get; init; }

    internal string? ProductName { get; init; }

    internal byte? InterfaceClass { get; init; }

    internal byte? InterfaceSubClass { get; init; }

    internal byte? InterfaceProtocol { get; init; }

    internal byte? InterfaceNumber { get; init; }

    internal string? InterfaceName { get; init; }

    internal string? Speed { get; init; }
}

internal static class MacIoRegistryTopology
{
    /// <summary>
    /// Shapes one registry property bag into the flat contract node, inheriting from
    /// <paramref name="parent"/> only the identity an interface entry cannot expose itself (vendor, product,
    /// release, serial, vendor name and the negotiated speed). macOS publishes no Windows-style hardware ids,
    /// so <c>HardwareIds</c> carries a synthetic <c>usb:vVVVVpPPPP</c> identifier when the vendor is known.
    /// <para>把单个注册表属性袋塑形为扁平契约节点，仅从 <paramref name="parent"/> 继承接口条目自身无法给出的
    /// 标识（厂商/产品/版本/序列号/厂商名，以及协商速率）。macOS 不发布 Windows 风格的硬件 ID，因此在厂商
    /// 已知时 <c>HardwareIds</c> 使用合成的 <c>usb:vVVVVpPPPP</c> 标识。</para>
    /// </summary>
    /// <param name="entry">
    /// The property bag as read. <para>按原样读到的属性袋。</para>
    /// </param>
    /// <param name="parent">
    /// The parent property bag when known, otherwise <see langword="null"/>. <para>已知时的父属性袋，否则为 <see langword="null"/>。</para>
    /// </param>
    /// <returns>
    /// The flat node with the role stated explicitly and unreadable attributes left <see langword="null"/>. The
    /// <c>IOClass</c> backs both <c>ClassName</c> and <c>DriverService</c>, and the registry service path is
    /// reported as an <c>ioreg:</c> location.
    /// <para>显式标注角色、不可读属性保持 <see langword="null"/> 的扁平节点。<c>IOClass</c> 同时作为
    /// <c>ClassName</c> 与 <c>DriverService</c>，注册表服务路径以 <c>ioreg:</c> 位置上报。</para>
    /// </returns>
    internal static UsbTopologyNode Shape(MacIoRegistryEntry entry, MacIoRegistryEntry? parent)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var kind = ResolveKind(entry.IOClass, entry.DeviceClass);
        var function = kind == UsbTopologyNodeKind.Function;
        var source = function ? parent : null;
        var vendorId = entry.VendorId ?? source?.VendorId;
        var productId = entry.ProductId ?? source?.ProductId;
        var bcdDevice = entry.BcdDevice ?? source?.BcdDevice;
        var serialNumber = entry.SerialNumber ?? source?.SerialNumber;
        var vendorName = entry.VendorName ?? source?.VendorName;
        var speed = MapSpeed(entry.Speed);
        if (speed == UsbDeviceSpeed.Unknown && source is not null)
        {
            speed = MapSpeed(source.Speed);
        }

        return new UsbTopologyNode
        {
            InstanceId = entry.InstanceId,
            ParentInstanceId = entry.ParentInstanceId,
            Kind = kind,
            Description = function ? entry.InterfaceName ?? entry.ProductName : entry.ProductName,
            ManufacturerName = vendorName,
            ClassName = entry.IOClass,
            DriverService = entry.IOClass,
            VendorId = vendorId,
            ProductId = productId,
            Revision = bcdDevice is { } release
                ? release.ToString("X4", CultureInfo.InvariantCulture)
                : null,
            SerialNumber = serialNumber,
            InterfaceNumber = function ? entry.InterfaceNumber : null,
            InterfaceClass = function ? entry.InterfaceClass : null,
            InterfaceSubClass = function ? entry.InterfaceSubClass : null,
            InterfaceProtocol = function ? entry.InterfaceProtocol : null,
            Speed = speed,
            HardwareIds = BuildHardwareIds(function, vendorId, productId, entry),
            LocationPaths = [$"ioreg:{entry.InstanceId}"]
        };
    }

    /// <summary>
    /// States the topology role from the entry's own <c>IOClass</c> and the device class: a class carrying
    /// <c>Interface</c> is a function, <c>RootHub</c> is a root hub, a controller or <c>PCI</c> class is a
    /// host controller, a device class of <c>0x09</c> is a hub, and anything else is a device.
    /// <para>从条目自身的 <c>IOClass</c> 与设备类直接确定角色：含 <c>Interface</c> 的类为功能节点，
    /// <c>RootHub</c> 为根集线器，控制器或 <c>PCI</c> 类为主机控制器，设备类为 <c>0x09</c> 时为集线器，
    /// 其余为设备。</para>
    /// </summary>
    /// <param name="ioClass">
    /// The entry's <c>IOClass</c> text, or <see langword="null"/>. <para>条目的 <c>IOClass</c> 文本，或 <see langword="null"/>。</para>
    /// </param>
    /// <param name="deviceClass">
    /// The <c>bDeviceClass</c> number, or <see langword="null"/>. <para><c>bDeviceClass</c> 数值，或 <see langword="null"/>。</para>
    /// </param>
    /// <returns>
    /// The role stated by the registry. <para>注册表已明确给出的角色。</para>
    /// </returns>
    internal static UsbTopologyNodeKind ResolveKind(string? ioClass, byte? deviceClass)
    {
        var value = ioClass ?? string.Empty;
        if (value.Contains("Interface", StringComparison.OrdinalIgnoreCase))
        {
            return UsbTopologyNodeKind.Function;
        }

        if (value.Contains("RootHub", StringComparison.OrdinalIgnoreCase))
        {
            return UsbTopologyNodeKind.RootHub;
        }

        if (IsControllerClass(value))
        {
            return UsbTopologyNodeKind.HostController;
        }

        return deviceClass == 0x09 ? UsbTopologyNodeKind.Hub : UsbTopologyNodeKind.Device;
    }

    /// <summary>
    /// Maps the <c>kUSBDeviceSpeed</c> text onto <see cref="UsbDeviceSpeed"/>: an absent or unparsable value
    /// and the explicit <c>Unknown</c> token are <see cref="UsbDeviceSpeed.Unknown"/>; otherwise a speed word
    /// (<c>Low</c>, <c>Full</c>, <c>High</c>, <c>Super</c>/<c>SuperPlus</c>) selects the bucket, and a numeric
    /// rate falls back to the shared Mbps thresholds.
    /// <para>把 <c>kUSBDeviceSpeed</c> 文本映射到 <see cref="UsbDeviceSpeed"/>：缺失、不可解析或显式的
    /// <c>Unknown</c> 词均为 <see cref="UsbDeviceSpeed.Unknown"/>；否则由速度词（<c>Low</c>、<c>Full</c>、
    /// <c>High</c>、<c>Super</c>/<c>SuperPlus</c>）决定档位，数值速率回退到共享的 Mbps 阈值。</para>
    /// </summary>
    /// <param name="text">
    /// The raw speed text. <para>原始速度文本。</para>
    /// </param>
    /// <returns>
    /// The mapped speed. <para>映射后的速度。</para>
    /// </returns>
    internal static UsbDeviceSpeed MapSpeed(string? text)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return UsbDeviceSpeed.Unknown;
        }

        if (value.Contains("super", StringComparison.OrdinalIgnoreCase))
        {
            return value.Contains("plus", StringComparison.OrdinalIgnoreCase) ||
                value.Contains("10", StringComparison.Ordinal)
                ? UsbDeviceSpeed.SuperPlus
                : UsbDeviceSpeed.Super;
        }

        if (value.Contains("high", StringComparison.OrdinalIgnoreCase))
        {
            return UsbDeviceSpeed.High;
        }

        if (value.Contains("full", StringComparison.OrdinalIgnoreCase))
        {
            return UsbDeviceSpeed.Full;
        }

        if (value.Contains("low", StringComparison.OrdinalIgnoreCase))
        {
            return UsbDeviceSpeed.Low;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var mbps) && mbps > 0
            ? UsbSpeedInference.FromMbps(mbps)
            : UsbDeviceSpeed.Unknown;
    }

    private static bool IsControllerClass(string ioClass)
        => ioClass.Contains("XHCI", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("EHCI", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("UHCI", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("OHCI", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("HostController", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("USBController", StringComparison.OrdinalIgnoreCase) ||
            ioClass.Contains("PCI", StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string> BuildHardwareIds(bool function, ushort? vendorId, ushort? productId,
        MacIoRegistryEntry entry)
    {
        if (vendorId is not { } vendor)
        {
            return [];
        }

        var identity = productId is { } product
            ? $"usb:v{vendor:X4}p{product:X4}"
            : $"usb:v{vendor:X4}";
        if (function && entry.InterfaceClass is { } ifaceClass)
        {
            identity += $"ic{ifaceClass:X2}isc{entry.InterfaceSubClass ?? 0:X2}ip{entry.InterfaceProtocol ?? 0:X2}";
        }

        return [identity];
    }
}