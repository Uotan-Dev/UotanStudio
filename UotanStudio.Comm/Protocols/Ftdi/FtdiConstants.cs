namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Wire-level constants shared by every FTDI access path: the vendor id every FTDI bridge answers to, the
/// vendor request codes the 93Cxx configuration area is read and written through, and the bounds that keep
/// a hostile or mislabeled device from making the reader run away.
/// <para>所有 FTDI 访问路径共用的线路级常量：每颗 FTDI 桥接芯片都会响应的厂商 ID、读写 93Cxx 配置区所用的
/// 厂商请求码，以及防止恶意或标识错误的设备让读取失控的边界。</para>
/// </summary>
public static class FtdiConstants
{
    /// <summary>FTDI's USB vendor id. <para>FTDI 的 USB 厂商 ID。</para></summary>
    public const ushort VendorId = 0x0403;

    /// <summary>The largest configuration area any FTDI bridge uses. <para>任意 FTDI 桥接芯片使用的最大配置区。</para></summary>
    public const int MaxEepromBytes = 0x200;

    /// <summary>
    /// The vendor request that reads one 16-bit word of the configuration area; the index field carries the
    /// word offset and the reply is the word itself.
    /// <para>读取配置区一个 16 位字的厂商请求；索引字段携带字偏移，应答即该字本身。</para>
    /// </summary>
    public const byte ReadEepromRequest = 0x90;

    /// <summary>
    /// The vendor request that writes one 16-bit word of the configuration area; the value field carries the
    /// word and the index field the word offset.
    /// <para>写入配置区一个 16 位字的厂商请求；值字段携带该字，索引字段为字偏移。</para>
    /// </summary>
    public const byte WriteEepromRequest = 0x91;

    /// <summary>
    /// The vendor request that marks the whole area erased before a rewrite, so no stale word survives.
    /// <para>在重写前把整个区域标记为已擦除的厂商请求，使没有旧字残留。</para>
    /// </summary>
    public const byte EraseEepromRequest = 0x92;

    /// <summary>The setup byte of a device-to-host vendor request. <para>设备到主机的厂商请求 setup 字节。</para></summary>
    public const byte VendorInRequestType = 0xC0;

    /// <summary>The setup byte of a host-to-device vendor request. <para>主机到设备的厂商请求 setup 字节。</para></summary>
    public const byte VendorOutRequestType = 0x40;

    /// <summary>
    /// The magic word written while probing the density of an attached EEPROM: it is read back at a
    /// different offset depending on how the address space wraps, which is what identifies 93C46, 93C56
    /// or 93C66.
    /// <para>探测外接 EEPROM 容量时写入的魔术字：地址空间回绕方式不同，回读到的偏移就不同，据此识别
    /// 93C46、93C56 或 93C66。</para>
    /// </summary>
    public const ushort DensityProbeWord = 0x55AA;

    /// <summary>The word offset the density probe is written at. <para>容量探测写入的字偏移。</para></summary>
    public const int DensityProbeWordOffset = 0xC0;

    /// <summary>Default timeout of one configuration-area transfer. <para>单次配置区传输的默认超时。</para></summary>
    public const int DefaultTransferTimeoutMs = 2000;

    /// <summary>Default timeout of the whole rewrite operation. <para>整次重写操作的默认超时。</para></summary>
    public const int DefaultProgramTimeoutMs = 15000;
}