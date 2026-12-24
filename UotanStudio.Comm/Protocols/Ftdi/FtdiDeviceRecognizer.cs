namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Recognizes FTDI bridge chips from a USB vendor/product pair so the USB tree can keep them when the
/// "known protocol" filter is on. These chips carry no download protocol of their own, but they are the
/// bridges a serial console or a JTAG/debug path runs through and their configuration area is editable,
/// which is why they are treated as a first-class category here.
/// <para>依据 USB 厂商/产品 ID 识别 FTDI 桥接芯片，使「只看已知协议」过滤开启时 USB 树仍保留它们。这些芯片
/// 本身不承载下载协议，但串口控制台或 JTAG/调试通道正是经它们通行，且其配置区可编辑，因此在此被当作
/// 一个独立类别处理。</para>
/// </summary>
public static class FtdiDeviceRecognizer
{
    /// <summary>The protocol badge the USB tree shows for a recognized FTDI chip. <para>USB 树为已识别 FTDI 芯片显示的分类标记。</para></summary>
    public const string ProtocolBadge = "ftdi";

    /// <summary>
    /// Reports whether the pair belongs to an FTDI bridge whose configuration area follows the 93Cxx
    /// layout. The recognized set covers every USB Serial Converter product id claimed by the official FTDI
    /// CDM driver package plus the legacy ids this client already recognized; an FTDI pair that is not a USB
    /// serial converter (for example the FT4222 or programmer-board ids) or carries no product id is not claimed.
    /// <para>报告该组合是否属于配置区遵循 93Cxx 布局的 FTDI 桥接芯片。已识别集合覆盖官方 FTDI CDM 驱动包声明的
    /// 全部 USB Serial Converter 产品 ID，以及本客户端此前已识别的旧 ID；不属于 USB 串口转换器的 FTDI 组合
    /// （例如 FT4222 或编程板 ID）或缺少产品 ID 的组合不被认领。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id, or null when the node carries none. <para>USB 产品 ID；节点未携带时为 null。</para></param>
    /// <returns><see langword="true"/> when the pair names an EEPROM-backed FTDI bridge.
    /// <para>该组合指向 EEPROM 型 FTDI 桥接芯片时为 <see langword="true"/>。</para></returns>
    public static bool IsEepromBridge(ushort vendorId, ushort? productId)
    {
        if (vendorId != FtdiConstants.VendorId || productId is not ushort product)
        {
            return false;
        }

        return product switch
        {
            0x6001 or 0x6002 or 0x6003 or 0x6010 or 0x6011 or 0x6014 or 0x6015 => true,
            >= 0x6030 and <= 0x603A => true,
            >= 0x6040 and <= 0x6045 => true,
            >= 0x6047 and <= 0x604F => true,
            0x6050 => true,
            _ => false
        };
    }

    /// <summary>
    /// Resolves the chip family a pair names when the release number is unknown, which is what the USB
    /// tree can do before it has read the configuration area.
    /// <para>在版本号未知时解析该组合指向的芯片系列，这正是 USB 树在读取配置区之前能做的事。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id, or null when the node carries none. <para>USB 产品 ID；节点未携带时为 null。</para></param>
    /// <returns>The family, or the unknown family when the pair carries no known family mapping.
    /// <para>芯片系列；该组合没有已知系列映射时为未知系列。</para></returns>
    public static FtdiChipFamily ResolveFamily(ushort vendorId, ushort? productId)
        => productId is ushort product
            ? FtdiChipInfo.FamilyFromIds(vendorId, product, null)
            : FtdiChipFamily.Unknown;
}