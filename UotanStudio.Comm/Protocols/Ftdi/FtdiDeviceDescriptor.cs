namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Which access path talks to the chip. The paths differ only in how the configuration words reach the
/// device, so a caller picks one and the layout logic above stays identical.
/// <para>与芯片通信的访问路径。各条路径只在配置字如何到达设备上不同，因此调用方选定一条后，上层的布局逻辑
/// 完全一致。</para>
/// </summary>
public enum FtdiAccessPath
{
    /// <summary>No path can reach the chip. <para>没有路径可以到达该芯片。</para></summary>
    None,

    /// <summary>The managed vendor I/O-control protocol, which works in place while the chip is bound to
    /// FTDI's VCP driver and loads no vendor library.
    /// <para>托管的厂商 I/O 控制协议，在芯片绑定 FTDI VCP 驱动时就地工作，且不装载任何厂商库。</para></summary>
    VendorIoctl,

    /// <summary>The vendor D2XX library, which works while the chip is bound to FTDI's own driver.
    /// <para>厂商 D2XX 库，在芯片绑定 FTDI 自家驱动时可用。</para></summary>
    D2xx,

    /// <summary>Vendor control requests over a WinUSB-bound device, which needs the takeover driver.
    /// <para>经 WinUSB 绑定设备发送的厂商控制请求，需要接管驱动。</para></summary>
    WinUsb
}

/// <summary>
/// One FTDI chip found on the system, together with the path that can reach its configuration area. The
/// description is what the USB tree and the configuration window key on, so it carries the driver-assigned
/// identity rather than a host-specific instance id.
/// <para>系统上找到的一颗 FTDI 芯片，以及可到达其配置区的路径。描述正是 USB 树与配置窗口的键，因此它携带
/// 驱动分配的标识而不是宿主特有的实例 ID。</para>
/// </summary>
public sealed record FtdiDeviceDescriptor
{
    /// <summary>The chip family. <para>芯片系列。</para></summary>
    public required FtdiChipFamily Family { get; init; }

    /// <summary>The USB vendor id. <para>USB 厂商 ID。</para></summary>
    public required ushort VendorId { get; init; }

    /// <summary>The USB product id. <para>USB 产品 ID。</para></summary>
    public required ushort ProductId { get; init; }

    /// <summary>The serial number string, empty when the chip reports none. <para>序列号字符串；芯片未上报时为空。</para></summary>
    public required string SerialNumber { get; init; }

    /// <summary>The product description string, empty when the chip reports none. <para>产品描述字符串；芯片未上报时为空。</para></summary>
    public required string Description { get; init; }

    /// <summary>The access path that reaches this chip. <para>可到达该芯片的访问路径。</para></summary>
    public required FtdiAccessPath AccessPath { get; init; }

    /// <summary>The D2XX enumeration index, or <see langword="null"/> on every other path.
    /// <para>D2XX 枚举索引；其它路径上为 <see langword="null"/>。</para></summary>
    public int? D2xxIndex { get; init; }

    /// <summary>The host device instance id for the WinUSB path, or <see langword="null"/> elsewhere.
    /// <para>WinUSB 路径的宿主设备实例 ID；其它路径上为 <see langword="null"/>。</para></summary>
    public string? DeviceInstanceId { get; init; }

    /// <summary>The OS device path used to open the chip: a WinUSB interface path, or a vendor-driver
    /// interface path when <see cref="AccessPath"/> is <see cref="FtdiAccessPath.VendorIoctl"/>.
    /// <para>打开芯片所用的操作系统设备路径：WinUSB 接口路径，或在 <see cref="AccessPath"/> 为
    /// <see cref="FtdiAccessPath.VendorIoctl"/> 时的厂商驱动接口路径。</para></summary>
    public string? DevicePath { get; init; }

    /// <summary>A stable key identifying the chip across replugs. <para>跨重新插拔识别该芯片的稳定键。</para></summary>
    public string StableKey => string.IsNullOrEmpty(SerialNumber)
        ? $"{VendorId:X4}:{ProductId:X4}"
        : $"{VendorId:X4}:{ProductId:X4}:{SerialNumber.ToUpperInvariant()}";
}