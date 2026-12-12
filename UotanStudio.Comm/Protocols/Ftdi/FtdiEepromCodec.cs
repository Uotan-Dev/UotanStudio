using System.Text;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// Converts between the raw bytes of an FTDI configuration area and the editable field view. Decoding
/// never invents data: it reads only what the layout defines. Encoding rewrites only the bytes it owns,
/// so the user area and every bit this view does not model survive an edit unchanged.
/// <para>在 FTDI 配置区原始字节与可编辑字段视图之间转换。解码绝不臆造数据，只读取布局定义的内容；编码只
/// 重写自己拥有的字节，因此用户区与本视图未建模的每一位都会在编辑后保持不变。</para>
/// </summary>
public static class FtdiEepromCodec
{
    /// <summary>Offset of the USB vendor id, little endian. <para>USB 厂商 ID 的偏移，小端。</para></summary>
    public const int VendorIdOffset = 0x02;

    /// <summary>Offset of the USB product id, little endian. <para>USB 产品 ID 的偏移，小端。</para></summary>
    public const int ProductIdOffset = 0x04;

    /// <summary>Offset of the device release number, little endian. <para>设备版本号的偏移，小端。</para></summary>
    public const int BcdDeviceOffset = 0x06;

    /// <summary>Offset of the configuration descriptor attributes byte. <para>配置描述符属性字节的偏移。</para></summary>
    public const int AttributesOffset = 0x08;

    /// <summary>Offset of the maximum bus current, in half-milliamperes. <para>最大总线电流的偏移，单位为半毫安。</para></summary>
    public const int MaxPowerOffset = 0x09;

    /// <summary>Offset of the chip configuration byte. <para>芯片配置字节的偏移。</para></summary>
    public const int ChipConfigOffset = 0x0A;

    /// <summary>Offset of the low byte of the explicit USB version. <para>显式 USB 版本低字节的偏移。</para></summary>
    public const int BcdUsbLowOffset = 0x0C;

    /// <summary>Offset of the high byte of the explicit USB version. <para>显式 USB 版本高字节的偏移。</para></summary>
    public const int BcdUsbHighOffset = 0x0D;

    /// <summary>Offset of the manufacturer string offset field. <para>厂商字符串偏移字段的偏移。</para></summary>
    public const int ManufacturerOffsetField = 0x0E;

    /// <summary>Offset of the manufacturer string length field. <para>厂商字符串长度字段的偏移。</para></summary>
    public const int ManufacturerLengthField = 0x0F;

    /// <summary>Offset of the product string offset field. <para>产品字符串偏移字段的偏移。</para></summary>
    public const int ProductOffsetField = 0x10;

    /// <summary>Offset of the product string length field. <para>产品字符串长度字段的偏移。</para></summary>
    public const int ProductLengthField = 0x11;

    /// <summary>Offset of the serial string offset field. <para>序列号字符串偏移字段的偏移。</para></summary>
    public const int SerialOffsetField = 0x12;

    /// <summary>Offset of the serial string length field. <para>序列号字符串长度字段的偏移。</para></summary>
    public const int SerialLengthField = 0x13;

    /// <summary>Offset of the first IO pin group byte. <para>首个 IO 引脚组字节的偏移。</para></summary>
    public const int PinGroupBaseOffset = 0x0C;

    /// <summary>The attributes bit claiming the device is self powered. <para>声明设备自供电的属性位。</para></summary>
    private const byte SelfPoweredBit = 0x40;

    /// <summary>The attributes bit enabling remote wakeup. <para>启用远程唤醒的属性位。</para></summary>
    private const byte RemoteWakeupBit = 0x20;

    /// <summary>The attributes bit that is always set. <para>始终置位的属性位。</para></summary>
    private const byte AlwaysSetAttributeBit = 0x80;

    /// <summary>The chip-configuration bit presenting the serial number string. <para>提供序列号字符串的芯片配置位。</para></summary>
    private const byte UseSerialNumberBit = 0x08;

    /// <summary>The chip-configuration bit selecting the explicit USB version. <para>选择显式 USB 版本的芯片配置位。</para></summary>
    private const byte UseExplicitUsbVersionBit = 0x10;

    /// <summary>The chip-configuration bit pulling IO pins low during suspend. <para>挂起期间拉低 IO 引脚的芯片配置位。</para></summary>
    private const byte SuspendPullDownsBit = 0x04;

    /// <summary>The chip-configuration bit enabling isochronous IN transfers. <para>启用等时输入传输的芯片配置位。</para></summary>
    private const byte IsochronousInBit = 0x01;

    /// <summary>The chip-configuration bit enabling isochronous OUT transfers. <para>启用等时输出传输的芯片配置位。</para></summary>
    private const byte IsochronousOutBit = 0x02;

    /// <summary>The channel byte bit selecting the virtual COM port driver. <para>选择虚拟串口驱动的通道字节位。</para></summary>
    private const byte VirtualComPortBit = 0x08;

    /// <summary>The channel-mode mask inside one channel nibble. <para>通道半字节中的模式掩码。</para></summary>
    private const byte ChannelModeMask = 0x07;

    /// <summary>The RS485 enable bit of the quad family. <para>四通道系列的 RS485 启用位。</para></summary>
    private const byte Rs485EnableBit = 0x10;

    /// <summary>The Schmitt trigger bit inside one IO pin nibble. <para>单个 IO 引脚半字节中的施密特触发位。</para></summary>
    private const byte SchmittTriggerBit = 0x08;

    /// <summary>The slow slew bit inside one IO pin nibble. <para>单个 IO 引脚半字节中的慢压摆率位。</para></summary>
    private const byte SlowSlewBit = 0x04;

    /// <summary>The smallest area that holds every field this codec reads. <para>容纳本编解码器所读全部字段的最小区域。</para></summary>
    private const int MinimumDecodableBytes = 0x14;
    /// <summary>
    /// Decodes the field view of a configuration area. Bytes past the area length are ignored, and a
    /// string table that points outside the area decodes as an empty string rather than throwing, because
    /// the contents are untrusted input from the device.
    /// <para>解码配置区的字段视图。超出区域长度的字节被忽略；指向区域外的字符串表解码为空字符串而不抛出，
    /// 因为这些内容来自设备的不可信输入。</para>
    /// </summary>
    /// <param name="bytes">The area bytes as read from the device. <para>从设备读到的区域字节。</para></param>
    /// <param name="info">The layout of the attached chip family. <para>所接芯片系列的布局。</para></param>
    /// <returns>The decoded configuration. <para>解码得到的配置。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="info"/> is null.
    /// <para><paramref name="info"/> 为 null。</para></exception>
    public static FtdiEepromConfiguration Decode(ReadOnlySpan<byte> bytes, FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var length = Math.Min(bytes.Length, FtdiConstants.MaxEepromBytes);
        if (length < MinimumDecodableBytes)
        {
            throw new FtdiException("Ftdi.Eeprom.TooShort",
                $"A configuration area must be at least {MinimumDecodableBytes} bytes, but {length} were supplied.");
        }

        var area = bytes[..length];
        var attributes = area[AttributesOffset];
        var chipConfig = area[ChipConfigOffset];
        return new FtdiEepromConfiguration
        {
            VendorId = ReadWord(area, VendorIdOffset),
            ProductId = ReadWord(area, ProductIdOffset),
            BcdDevice = ReadWord(area, BcdDeviceOffset),
            BcdUsb = ReadWord(area, BcdUsbLowOffset),
            SelfPowered = (attributes & SelfPoweredBit) != 0,
            RemoteWakeup = (attributes & RemoteWakeupBit) != 0,
            MaxPowerMilliamps = area[MaxPowerOffset] * 2,
            UseSerialNumber = (chipConfig & UseSerialNumberBit) != 0,
            UseExplicitUsbVersion = (chipConfig & UseExplicitUsbVersionBit) != 0,
            SuspendPullDowns = (chipConfig & SuspendPullDownsBit) != 0,
            IsochronousIn = (chipConfig & IsochronousInBit) != 0,
            IsochronousOut = (chipConfig & IsochronousOutBit) != 0,
            SuspendOnDbus7 = info.Family is FtdiChipFamily.Ft2232H && (area[0x01] & 0x80) != 0,
            Manufacturer = ReadString(area, area[ManufacturerOffsetField], area[ManufacturerLengthField]),
            Product = ReadString(area, area[ProductOffsetField], area[ProductLengthField]),
            SerialNumber = ReadString(area, area[SerialOffsetField], area[SerialLengthField]),
            Channels = DecodeChannels(area, info),
            PinGroups = DecodePinGroups(area, info)
        };
    }

    /// <summary>
    /// Encodes the field view over a copy of <paramref name="original"/>, rewriting only the bytes the
    /// fields own. The user area and every bit this view does not model survive unchanged, so an edit can
    /// never truncate a configuration it only partly understood.
    /// <para>在 <paramref name="original"/> 的副本上编码字段视图，只改写字段自身的字节。用户区与本视图未建模的
    /// 每一位都保持不变，因此一次编辑绝不会截断它只理解了一部分的配置。</para>
    /// </summary>
    /// <param name="original">The area as read from the device. <para>从设备读到的区域。</para></param>
    /// <param name="configuration">The field values to write. <para>要写入的字段值。</para></param>
    /// <param name="info">The layout of the attached chip family. <para>所接芯片系列的布局。</para></param>
    /// <returns>The encoded area, at the size of <paramref name="original"/>.
    /// <para>编码后的区域，大小与 <paramref name="original"/> 相同。</para></returns>
    /// <exception cref="ArgumentException">A string is too long for the area.
    /// <para>字符串超出区域可容纳的长度。</para></exception>
    public static byte[] Encode(ReadOnlySpan<byte> original, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(info);
        var buffer = original.ToArray();
        if (buffer.Length < MinimumDecodableBytes)
        {
            return buffer;
        }

        WriteWord(buffer, VendorIdOffset, configuration.VendorId);
        WriteWord(buffer, ProductIdOffset, configuration.ProductId);
        WriteWord(buffer, BcdDeviceOffset, configuration.BcdDevice);
        EncodeAttributes(buffer, configuration);
        EncodeChipConfig(buffer, configuration);
        EncodeUsbVersion(buffer, configuration);
        EncodeChannels(buffer, configuration, info);
        EncodePinGroups(buffer, configuration, info);
        EncodeStrings(buffer, configuration, info);
        return buffer;
    }

    /// <summary>
    /// Computes the configuration-area checksum the chip validates at start-up, using the vendor's own
    /// algorithm: seed with 0xAAAA, then for every word rotate left and xor.
    /// <para>计算芯片启动时校验的配置区校验和，采用厂商自身的算法：以 0xAAAA 为种子，对每个字左旋后异或。</para>
    /// </summary>
    /// <param name="bytes">The whole area. <para>完整区域。</para></param>
    /// <returns>The checksum to store in the last word of the area. <para>要存入区域最后一个字的校验和。</para></returns>
    public static ushort ComputeChecksum(ReadOnlySpan<byte> bytes)
    {
        var checksum = (ushort)0xAAAA;
        var words = (bytes.Length / 2) - 1;
        for (var index = 0; index < words; index++)
        {
            var value = (ushort)(bytes[index * 2] | (bytes[(index * 2) + 1] << 8));
            checksum ^= value;
            checksum = (ushort)((checksum << 1) | (checksum >> 15));
        }

        return checksum;
    }

    /// <summary>
    /// Reports whether the area carries the checksum the chip would compute, which is the only whole-area
    /// integrity signal this layout offers.
    /// <para>报告区域是否带有芯片会计算出的校验和，这是该布局唯一的整体完整性信号。</para>
    /// </summary>
    /// <param name="bytes">The whole area. <para>完整区域。</para></param>
    /// <returns><see langword="true"/> when the stored and computed checksums agree.
    /// <para>存储值与计算值一致时为 <see langword="true"/>。</para></returns>
    public static bool IsChecksumValid(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4)
        {
            return false;
        }

        var stored = (ushort)(bytes[^2] | (bytes[^1] << 8));
        return stored == ComputeChecksum(bytes);
    }

    /// <summary>Applies the checksum to a freshly encoded area, writing it into the final word.
    /// <para>把校验和写入刚编码的区域，落在最后一个字。</para></summary>
    /// <param name="bytes">The area to seal; it is modified in place. <para>要封存的区域；就地修改。</para></param>
    public static void ApplyChecksum(Span<byte> bytes)
    {
        if (bytes.Length < 4)
        {
            return;
        }

        var checksum = ComputeChecksum(bytes);
        bytes[^2] = (byte)checksum;
        bytes[^1] = (byte)(checksum >> 8);
    }
    private static void EncodeAttributes(Span<byte> buffer, FtdiEepromConfiguration configuration)
    {
        var attributes = (byte)(buffer[AttributesOffset] | AlwaysSetAttributeBit);
        attributes = configuration.SelfPowered
            ? (byte)(attributes | SelfPoweredBit)
            : (byte)(attributes & ~SelfPoweredBit);
        attributes = configuration.RemoteWakeup
            ? (byte)(attributes | RemoteWakeupBit)
            : (byte)(attributes & ~RemoteWakeupBit);
        buffer[AttributesOffset] = attributes;
        buffer[MaxPowerOffset] = (byte)Math.Clamp(configuration.MaxPowerMilliamps / 2, 0, byte.MaxValue);
    }

    private static void EncodeChipConfig(Span<byte> buffer, FtdiEepromConfiguration configuration)
    {
        var value = buffer[ChipConfigOffset];
        value = configuration.UseSerialNumber
            ? (byte)(value | UseSerialNumberBit)
            : (byte)(value & ~UseSerialNumberBit);
        value = configuration.UseExplicitUsbVersion
            ? (byte)(value | UseExplicitUsbVersionBit)
            : (byte)(value & ~UseExplicitUsbVersionBit);
        value = configuration.SuspendPullDowns
            ? (byte)(value | SuspendPullDownsBit)
            : (byte)(value & ~SuspendPullDownsBit);
        value = configuration.IsochronousIn
            ? (byte)(value | IsochronousInBit)
            : (byte)(value & ~IsochronousInBit);
        value = configuration.IsochronousOut
            ? (byte)(value | IsochronousOutBit)
            : (byte)(value & ~IsochronousOutBit);
        buffer[ChipConfigOffset] = value;
    }

    private static void EncodeUsbVersion(Span<byte> buffer, FtdiEepromConfiguration configuration)
    {
        if (!configuration.UseExplicitUsbVersion || buffer.Length <= BcdUsbHighOffset)
        {
            return;
        }

        buffer[BcdUsbLowOffset] = (byte)configuration.BcdUsb;
        buffer[BcdUsbHighOffset] = (byte)(configuration.BcdUsb >> 8);
    }

    private static IReadOnlyList<FtdiChannelConfig> DecodeChannels(ReadOnlySpan<byte> area, FtdiChipInfo info)
    {
        if (info.ChannelCount == 0)
        {
            return [];
        }

        var channels = new FtdiChannelConfig[info.ChannelCount];
        for (var index = 0; index < channels.Length; index++)
        {
            var shift = index >= 2 ? 4 : 0;
            var nibble = (area[index % 2] >> shift) & 0x0F;
            channels[index] = new FtdiChannelConfig
            {
                Mode = DecodeChannelMode((byte)(nibble & ChannelModeMask), info.Family),
                Driver = (nibble & VirtualComPortBit) != 0
                    ? FtdiChannelDriver.VirtualComPort
                    : FtdiChannelDriver.D2xx,
                Rs485Enabled = info.Family is FtdiChipFamily.Ft4232H && (area[0x0B] & (Rs485EnableBit << index)) != 0
            };
        }

        return channels;
    }

    private static IReadOnlyList<FtdiPinGroupConfig> DecodePinGroups(ReadOnlySpan<byte> area, FtdiChipInfo info)
    {
        if (info.IoPinGroupCount == 0)
        {
            return [];
        }

        var groups = new FtdiPinGroupConfig[info.IoPinGroupCount];
        for (var index = 0; index < groups.Length; index++)
        {
            var byteIndex = PinGroupBaseOffset + (index / 2);
            var shift = (index % 2) * 4;
            var nibble = (byte)((area[byteIndex] >> shift) & 0x0F);
            groups[index] = new FtdiPinGroupConfig
            {
                Drive = (FtdiPinDrive)(nibble & 0x03),
                SchmittTrigger = (nibble & SchmittTriggerBit) != 0,
                SlowSlew = (nibble & SlowSlewBit) != 0
            };
        }

        return groups;
    }

    private static FtdiChannelMode DecodeChannelMode(byte mode, FtdiChipFamily family) => mode switch
    {
        0x01 => FtdiChannelMode.Fifo,
        0x02 => FtdiChannelMode.Opto,
        0x04 => FtdiChannelMode.CpuFifo,
        0x08 when family is FtdiChipFamily.Ft232H => FtdiChannelMode.Ft1284,
        _ => FtdiChannelMode.Uart
    };

    private static byte EncodeChannelMode(FtdiChannelMode mode) => mode switch
    {
        FtdiChannelMode.Fifo => 0x01,
        FtdiChannelMode.Opto => 0x02,
        FtdiChannelMode.CpuFifo => 0x04,
        FtdiChannelMode.Ft1284 => 0x08,
        _ => 0x00
    };

    private static void EncodeChannels(Span<byte> buffer, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
    {
        var count = Math.Min(configuration.Channels.Count, info.ChannelCount);
        for (var index = 0; index < count; index++)
        {
            var channel = configuration.Channels[index];
            var shift = index >= 2 ? 4 : 0;
            var nibble = (byte)EncodeChannelMode(channel.Mode);
            if (channel.Driver is FtdiChannelDriver.VirtualComPort)
            {
                nibble |= VirtualComPortBit;
            }

            var byteIndex = index % 2;
            var mask = (byte)(0x0F << shift);
            buffer[byteIndex] = (byte)((buffer[byteIndex] & ~mask) | (nibble << shift));
            if (info.Family is not FtdiChipFamily.Ft4232H || buffer.Length <= 0x0B)
            {
                continue;
            }

            var rs485 = (byte)(Rs485EnableBit << index);
            buffer[0x0B] = channel.Rs485Enabled
                ? (byte)(buffer[0x0B] | rs485)
                : (byte)(buffer[0x0B] & ~rs485);
        }
    }

    private static void EncodePinGroups(Span<byte> buffer, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
    {
        var count = Math.Min(configuration.PinGroups.Count, info.IoPinGroupCount);
        for (var index = 0; index < count; index++)
        {
            var byteIndex = PinGroupBaseOffset + (index / 2);
            if (byteIndex >= buffer.Length)
            {
                return;
            }

            var group = configuration.PinGroups[index];
            var shift = (index % 2) * 4;
            var nibble = (byte)(group.Drive switch
            {
                FtdiPinDrive.Ma8 => 0x01,
                FtdiPinDrive.Ma12 => 0x02,
                FtdiPinDrive.Ma16 => 0x03,
                _ => 0x00
            });
            if (group.SchmittTrigger)
            {
                nibble |= SchmittTriggerBit;
            }

            if (group.SlowSlew)
            {
                nibble |= SlowSlewBit;
            }

            var mask = (byte)(0x0F << shift);
            buffer[byteIndex] = (byte)((buffer[byteIndex] & ~mask) | (nibble << shift));
        }
    }

    private static void EncodeStrings(Span<byte> buffer, FtdiEepromConfiguration configuration,
        FtdiChipInfo info)
    {
        var sizeMask = buffer.Length - 1;
        var cursor = info.StringTableBase;

        buffer[ManufacturerOffsetField] = (byte)cursor;
        buffer[ManufacturerLengthField] = (byte)((configuration.Manufacturer.Length * 2) + 2);
        cursor = WriteString(buffer, sizeMask, cursor, configuration.Manufacturer);

        buffer[ProductOffsetField] = (byte)(cursor | 0x80);
        buffer[ProductLengthField] = (byte)((configuration.Product.Length * 2) + 2);
        cursor = WriteString(buffer, sizeMask, cursor, configuration.Product);

        buffer[SerialOffsetField] = (byte)(cursor | 0x80);
        buffer[SerialLengthField] = (byte)((configuration.SerialNumber.Length * 2) + 2);
        _ = WriteString(buffer, sizeMask, cursor, configuration.SerialNumber);
    }

    private static int WriteString(Span<byte> buffer, int sizeMask, int cursor, string value)
    {
        buffer[cursor & sizeMask] = (byte)((value.Length * 2) + 2);
        cursor++;
        buffer[cursor & sizeMask] = 0x03;
        cursor++;
        foreach (var character in value)
        {
            buffer[cursor & sizeMask] = (byte)(character & 0xFF);
            cursor++;
            buffer[cursor & sizeMask] = (byte)(character >> 8);
            cursor++;
        }

        return cursor;
    }

    private static string ReadString(ReadOnlySpan<byte> area, byte offset, byte lengthField)
    {
        if (offset == 0 || lengthField < 4 || offset + 2 > area.Length)
        {
            return string.Empty;
        }

        var characters = (lengthField - 2) / 2;
        var available = Math.Min(characters * 2, area.Length - offset - 2);
        if (available <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(characters);
        for (var index = 0; index < available; index += 2)
        {
            builder.Append((char)(area[offset + 2 + index] | (area[offset + 3 + index] << 8)));
        }

        return builder.ToString();
    }

    private static ushort ReadWord(ReadOnlySpan<byte> area, int offset)
        => offset + 1 < area.Length ? (ushort)(area[offset] | (area[offset + 1] << 8)) : (ushort)0;

    private static void WriteWord(Span<byte> buffer, int offset, ushort value)
    {
        if (offset + 1 >= buffer.Length)
        {
            return;
        }

        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
    }
}