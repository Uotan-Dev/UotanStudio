using System.Collections.Frozen;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// The static description of one FTDI chip family: the byte layout its configuration area uses, how large
/// that area is, and whether the family carries the channel and IO-pin fields the hardware page exposes.
/// <para>一个 FTDI 芯片系列的静态描述：其配置区使用的字节布局、该区域的大小，以及该系列是否带有硬件页
/// 所暴露的通道与 IO 引脚字段。</para>
/// </summary>
/// <remarks>
/// Every offset here comes from the fixed 93Cxx configuration-area layout and is shared by the D2XX and
/// WinUSB access paths: the two differ only in how bytes reach the chip, never in what the bytes mean.
/// <para>此处每个偏移都来自固定的 93Cxx 配置区布局，并由 D2XX 与 WinUSB 两条访问路径共用：两者只在字节
/// 如何到达芯片上不同，绝不在字节含义上不同。</para>
/// </remarks>
public sealed record FtdiChipInfo
{
    /// <summary>The chip family. <para>芯片系列。</para></summary>
    public required FtdiChipFamily Family { get; init; }

    /// <summary>The model name shown to the user, e.g. FT2232H. <para>展示给用户的型号名，例如 FT2232H。</para></summary>
    public required string Name { get; init; }

    /// <summary>
    /// Offset of the first string descriptor, which is also where a chip carrying no string table starts
    /// its trailing configuration bytes.
    /// <para>首个字符串描述符的偏移，同时也是不含字符串表的芯片其尾部配置字节的起始偏移。</para>
    /// </summary>
    public required int StringTableBase { get; init; }

    /// <summary>
    /// The configuration-area size in bytes when no chip-type byte is stored, i.e. the largest area this
    /// family may use.
    /// <para>未存储芯片类型字节时的配置区字节数，即该系列可能使用的最大区域。</para>
    /// </summary>
    public required int DefaultEepromBytes { get; init; }

    /// <summary>
    /// Offset of the byte naming the attached EEPROM density, or <see langword="null"/> when this family
    /// does not store one.
    /// <para>记录外接 EEPROM 容量代码的字节偏移；该系列不存储时为 <see langword="null"/>。</para>
    /// </summary>
    public int? ChipTypeByteOffset { get; init; }

    /// <summary>The number of independent serial channels. <para>独立串行通道数。</para></summary>
    public required int ChannelCount { get; init; }

    /// <summary>
    /// The number of IO pin groups whose drive strength, Schmitt trigger and slew rate are configurable.
    /// <para>可配置驱动强度、施密特触发与压摆率的 IO 引脚组数。</para>
    /// </summary>
    public required int IoPinGroupCount { get; init; }

    /// <summary>
    /// Whether the configuration lives in a package-internal EEPROM that needs no chip-type byte.
    /// <para>配置是否位于封装内置、无需芯片类型字节的 EEPROM 中。</para>
    /// </summary>
    public bool HasInternalEeprom { get; init; }

    /// <summary>The bcdDevice value this family programs by default. <para>该系列默认写入的 bcdDevice 值。</para></summary>
    public required ushort DefaultBcdDevice { get; init; }

    /// <summary>
    /// Whether the byte layout is known well enough to edit fields; a family that is not is offered
    /// raw-byte editing only.
    /// <para>字节布局是否已知到可以按字段编辑；未知的系列只提供原始字节编辑。</para>
    /// </summary>
    public bool SupportsFieldEditing => Family is not FtdiChipFamily.Unknown and not FtdiChipFamily.Ft260;
    /// <summary>The description of a family keyed by its enum value. <para>按枚举值索引的系列描述表。</para></summary>
    private static readonly FrozenDictionary<FtdiChipFamily, FtdiChipInfo> _byFamily =
        new FtdiChipInfo[]
        {
            new()
            {
                Family = FtdiChipFamily.Ft232Am, Name = "FT232AM", StringTableBase = 0x94,
                DefaultEepromBytes = 0x80, ChannelCount = 1, IoPinGroupCount = 0, DefaultBcdDevice = 0x0200
            },
            new()
            {
                Family = FtdiChipFamily.Ft232Bm, Name = "FT232BM", StringTableBase = 0x94,
                DefaultEepromBytes = 0x80, ChannelCount = 1, IoPinGroupCount = 0, DefaultBcdDevice = 0x0400
            },
            new()
            {
                Family = FtdiChipFamily.Ft2232C, Name = "FT2232C", StringTableBase = 0x96,
                DefaultEepromBytes = 0x80, ChipTypeByteOffset = 0x14, ChannelCount = 2, IoPinGroupCount = 0,
                DefaultBcdDevice = 0x0500
            },
            new()
            {
                Family = FtdiChipFamily.Ft232R, Name = "FT232R", StringTableBase = 0x98,
                DefaultEepromBytes = 0x80, ChipTypeByteOffset = 0x16, ChannelCount = 1, IoPinGroupCount = 0,
                HasInternalEeprom = true, DefaultBcdDevice = 0x0600
            },
            new()
            {
                Family = FtdiChipFamily.Ft2232H, Name = "FT2232H", StringTableBase = 0x9A,
                DefaultEepromBytes = 0x100, ChipTypeByteOffset = 0x18, ChannelCount = 2, IoPinGroupCount = 4,
                DefaultBcdDevice = 0x0700
            },
            new()
            {
                Family = FtdiChipFamily.Ft4232H, Name = "FT4232H", StringTableBase = 0x9A,
                DefaultEepromBytes = 0x100, ChipTypeByteOffset = 0x18, ChannelCount = 4, IoPinGroupCount = 4,
                DefaultBcdDevice = 0x0800
            },
            new()
            {
                Family = FtdiChipFamily.Ft232H, Name = "FT232H", StringTableBase = 0x9C,
                DefaultEepromBytes = 0x100, ChipTypeByteOffset = 0x1E, ChannelCount = 1, IoPinGroupCount = 2,
                DefaultBcdDevice = 0x0900
            },
            new()
            {
                Family = FtdiChipFamily.Ft260, Name = "FT260", StringTableBase = 0x00,
                DefaultEepromBytes = 0x00, ChannelCount = 0, IoPinGroupCount = 0, DefaultBcdDevice = 0x0000
            },
            new()
            {
                Family = FtdiChipFamily.Unknown, Name = "FTDI", StringTableBase = 0x9A,
                DefaultEepromBytes = 0x100, ChannelCount = 0, IoPinGroupCount = 0, DefaultBcdDevice = 0x0000
            }
        }.ToFrozenDictionary(info => info.Family);

    /// <summary>Gets the static description of a family. <para>获取某系列的静态描述。</para></summary>
    /// <param name="family">The family to describe. <para>要描述的系列。</para></param>
    /// <returns>The description; an unknown family reports the raw-only fallback.
    /// <para>该描述；未知系列返回只支持原始字节的回退描述。</para></returns>
    public static FtdiChipInfo For(FtdiChipFamily family)
        => _byFamily.TryGetValue(family, out var info) ? info : _byFamily[FtdiChipFamily.Unknown];

    /// <summary>
    /// Resolves the family from the D2XX device type code reported for an attached chip.
    /// <para>依据设备上报的 D2XX 设备类型码解析芯片系列。</para>
    /// </summary>
    /// <param name="deviceType">The FT_DEVICE code. <para>FT_DEVICE 代码。</para></param>
    /// <returns>The family, or the unknown family for a code naming no EEPROM layout.
    /// <para>芯片系列；代码不对应任何 EEPROM 布局时为未知系列。</para></returns>
    public static FtdiChipFamily FamilyFromDeviceType(uint deviceType) => deviceType switch
    {
        0 => FtdiChipFamily.Ft232Bm,
        1 => FtdiChipFamily.Ft232Am,
        4 => FtdiChipFamily.Ft2232C,
        5 => FtdiChipFamily.Ft232R,
        6 => FtdiChipFamily.Ft2232H,
        7 => FtdiChipFamily.Ft4232H,
        8 => FtdiChipFamily.Ft232H,
        _ => FtdiChipFamily.Unknown
    };

    /// <summary>
    /// Resolves the family from a VID/PID pair and the bcdDevice stored in the configuration area. Several
    /// FTDI product ids cover two generations and the release number is what separates them, so a caller
    /// that already read the area must pass it.
    /// <para>依据 VID/PID 与配置区中的 bcdDevice 解析芯片系列。多个 FTDI 产品 ID 覆盖两代芯片，版本号正是
    /// 区分它们的值，因此已读取配置区的调用方必须传入该值。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id. <para>USB 产品 ID。</para></param>
    /// <param name="bcdDevice">The release number read from the area, or null when unread.
    /// <para>从配置区读到的版本号；未读取时为 null。</para></param>
    /// <returns>The family, or the unknown family when the pair carries no known family mapping.
    /// <para>芯片系列；该组合没有已知系列映射时为未知系列。</para></returns>
    public static FtdiChipFamily FamilyFromIds(ushort vendorId, ushort productId, ushort? bcdDevice)
    {
        if (vendorId != FtdiConstants.VendorId)
        {
            return FtdiChipFamily.Unknown;
        }

        return productId switch
        {
            0x6001 => bcdDevice >= 0x0600 ? FtdiChipFamily.Ft232R
                : bcdDevice >= 0x0400 ? FtdiChipFamily.Ft232Bm
                : FtdiChipFamily.Ft232Am,
            0x6002 => FtdiChipFamily.Ft232Am,
            0x6003 => FtdiChipFamily.Ft232Am,
            0x6010 => bcdDevice >= 0x0700 ? FtdiChipFamily.Ft2232H : FtdiChipFamily.Ft2232C,
            0x6011 => FtdiChipFamily.Ft4232H,
            0x6014 => FtdiChipFamily.Ft232H,
            0x6030 => FtdiChipFamily.Ft2232H,
            0x6040 => FtdiChipFamily.Ft2232H,
            0x6041 => FtdiChipFamily.Ft4232H,
            0x6044 => FtdiChipFamily.Ft232H,
            0x6045 => FtdiChipFamily.Ft232H,
            0x6050 => FtdiChipFamily.Ft4232H,
            _ => FtdiChipFamily.Unknown
        };
    }

    /// <summary>
    /// Converts the chip-density code stored in the area (0x46, 0x56 or 0x66) into a byte count, following
    /// the 93Cxx convention where the digits name the stored bits.
    /// <para>把区域中存储的芯片容量代码（0x46、0x56 或 0x66）换算成字节数，遵循数字表示存储位数的 93Cxx 约定。</para>
    /// </summary>
    /// <param name="chipCode">The stored code. <para>存储的代码。</para></param>
    /// <returns>The byte count, or null when the code names no known density.
    /// <para>字节数；代码不对应已知容量时为 null。</para></returns>
    public static int? EepromBytesFromChipCode(byte chipCode) => chipCode switch
    {
        0x46 => 0x80,
        0x56 => 0x100,
        0x66 => 0x200,
        _ => null
    };
}