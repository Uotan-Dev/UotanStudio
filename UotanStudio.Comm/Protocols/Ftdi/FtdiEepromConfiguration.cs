namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>The role one channel of a dual or quad FTDI bridge plays. <para>双通道或四通道 FTDI 桥接芯片某个通道的角色。</para></summary>
public enum FtdiChannelMode
{
    /// <summary>UART, the default serial mode. <para>UART，默认串口模式。</para></summary>
    Uart,

    /// <summary>245 FIFO. <para>245 FIFO 模式。</para></summary>
    Fifo,

    /// <summary>OPTO isolated mode. <para>OPTO 隔离模式。</para></summary>
    Opto,

    /// <summary>CPU FIFO. <para>CPU FIFO 模式。</para></summary>
    CpuFifo,

    /// <summary>FT1284, FT232H only. <para>FT1284，仅 FT232H。</para></summary>
    Ft1284
}

/// <summary>The driver bound to one channel. <para>某个通道绑定的驱动。</para></summary>
public enum FtdiChannelDriver
{
    /// <summary>D2XX vendor driver, the default when the EEPROM says nothing. <para>D2XX 厂商驱动；EEPROM 未声明时即此值。</para></summary>
    D2xx,

    /// <summary>Virtual COM port driver. <para>虚拟串口驱动。</para></summary>
    VirtualComPort
}

/// <summary>The drive strength of one IO pin group. <para>某一组 IO 引脚的驱动强度。</para></summary>
public enum FtdiPinDrive
{
    /// <summary>4 mA. <para>4 毫安。</para></summary>
    Ma4,

    /// <summary>8 mA. <para>8 毫安。</para></summary>
    Ma8,

    /// <summary>12 mA. <para>12 毫安。</para></summary>
    Ma12,

    /// <summary>16 mA. <para>16 毫安。</para></summary>
    Ma16
}

/// <summary>
/// The editable configuration of one channel: its mode, its driver and, on the quad family, whether
/// RS485 signalling is enabled.
/// <para>某个通道的可编辑配置：模式、驱动，以及四通道系列上是否启用 RS485 信令。</para>
/// </summary>
public sealed record FtdiChannelConfig
{
    /// <summary>The channel mode. <para>通道模式。</para></summary>
    public FtdiChannelMode Mode { get; init; }

    /// <summary>The driver bound to the channel. <para>该通道绑定的驱动。</para></summary>
    public FtdiChannelDriver Driver { get; init; }

    /// <summary>Whether RS485 signalling is enabled; FT4232H only. <para>是否启用 RS485 信令；仅 FT4232H。</para></summary>
    public bool Rs485Enabled { get; init; }
}

/// <summary>
/// The editable configuration of one IO pin group, as the hardware page of FTDI's own programmer exposes
/// it.
/// <para>某一组 IO 引脚的可编辑配置，与 FTDI 自家编程器的硬件页一致。</para>
/// </summary>
public sealed record FtdiPinGroupConfig
{
    /// <summary>The drive strength. <para>驱动强度。</para></summary>
    public FtdiPinDrive Drive { get; init; }

    /// <summary>Whether the Schmitt trigger input is enabled. <para>是否启用施密特触发输入。</para></summary>
    public bool SchmittTrigger { get; init; }

    /// <summary>Whether the slow slew rate is selected. <para>是否选用慢压摆率。</para></summary>
    public bool SlowSlew { get; init; }
}

/// <summary>
/// The editable field view of one FTDI configuration area. Every value maps onto a fixed byte or bit of
/// the 93Cxx layout; the raw bytes stay authoritative and a field edit rewrites only its own bits.
/// <para>一个 FTDI 配置区的可编辑字段视图。每个值映射到 93Cxx 布局中的固定字节或位；原始字节始终是权威，
/// 字段编辑只改自己那几位。</para>
/// </summary>
public sealed record FtdiEepromConfiguration
{
    /// <summary>The USB vendor id. <para>USB 厂商 ID。</para></summary>
    public ushort VendorId { get; init; } = FtdiConstants.VendorId;

    /// <summary>The USB product id. <para>USB 产品 ID。</para></summary>
    public ushort ProductId { get; init; }

    /// <summary>The device release number stored at <c>0x06</c>. <para>存储在 <c>0x06</c> 的设备版本号。</para></summary>
    public ushort BcdDevice { get; init; }

    /// <summary>The bcdUSB reported to the host. <para>上报给主机的 bcdUSB。</para></summary>
    public ushort BcdUsb { get; init; } = 0x0200;

    /// <summary>Whether the device reports itself as self powered. <para>设备是否声明为自供电。</para></summary>
    public bool SelfPowered { get; init; }

    /// <summary>Whether remote wakeup is enabled. <para>是否启用远程唤醒。</para></summary>
    public bool RemoteWakeup { get; init; }

    /// <summary>The maximum bus current in milliamperes, stored in half-milliampere units.
    /// <para>最大总线电流（毫安），以半毫安为单位存储。</para></summary>
    public int MaxPowerMilliamps { get; init; } = 100;

    /// <summary>The manufacturer string descriptor. <para>厂商字符串描述符。</para></summary>
    public string Manufacturer { get; init; } = string.Empty;

    /// <summary>The product string descriptor. <para>产品字符串描述符。</para></summary>
    public string Product { get; init; } = string.Empty;

    /// <summary>The serial number string descriptor. <para>序列号字符串描述符。</para></summary>
    public string SerialNumber { get; init; } = string.Empty;

    /// <summary>Whether the serial number string is presented to the host. <para>是否向主机提供序列号字符串。</para></summary>
    public bool UseSerialNumber { get; init; } = true;

    /// <summary>Whether the explicit USB version is programmed instead of the chip default.
    /// <para>是否写入显式 USB 版本而非芯片默认值。</para></summary>
    public bool UseExplicitUsbVersion { get; init; }

    /// <summary>Whether the IO pins are pulled low during suspend. <para>挂起期间是否把 IO 引脚拉低。</para></summary>
    public bool SuspendPullDowns { get; init; }

    /// <summary>Whether the device suspends on DBUS7 low; FT2232H only. <para>是否在 DBUS7 低电平时挂起；仅 FT2232H。</para></summary>
    public bool SuspendOnDbus7 { get; init; }

    /// <summary>Whether the transfer endpoints run isochronous. <para>传输端点是否使用等时模式。</para></summary>
    public bool IsochronousIn { get; init; }

    /// <summary>Whether the out endpoint runs isochronous. <para>输出端点是否使用等时模式。</para></summary>
    public bool IsochronousOut { get; init; }

    /// <summary>The per-channel configuration, in channel order. <para>按通道顺序排列的逐通道配置。</para></summary>
    public IReadOnlyList<FtdiChannelConfig> Channels { get; init; } = [];

    /// <summary>The per-group IO pin configuration, in group order. <para>按组顺序排列的逐组 IO 引脚配置。</para></summary>
    public IReadOnlyList<FtdiPinGroupConfig> PinGroups { get; init; } = [];
}