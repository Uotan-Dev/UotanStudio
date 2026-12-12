using System.Text;

namespace UotanStudio.Comm.Protocols.Ftdi;

/// <summary>
/// The user area of an FTDI configuration EEPROM: the bytes between the end of the string table and the
/// trailing checksum word. D2XX exposes it through <c>FT_EE_UASize</c>/<c>FT_EE_UARead</c>/
/// <c>FT_EE_UAWrite</c>; here the same bytes are carved out of the whole area already read over the managed
/// vendor, WinUSB or D2XX path, so no vendor library is needed. The checksum covers the user area, so a
/// write replaces the segment and reseals the whole area before handing it to the verified writer.
/// <para>FTDI 配置 EEPROM 的用户区：字符串表结束位置到尾部校验和字之间的字节。D2XX 通过
/// <c>FT_EE_UASize</c>/<c>FT_EE_UARead</c>/<c>FT_EE_UAWrite</c> 暴露它；这里则直接从已按托管厂商、
/// WinUSB 或 D2XX 路径读到的整块区域中切出同一段字节，因此无需厂商库。校验和覆盖用户区，故写入时先替换
/// 该段并重新封存整块区域，再交给带读回校验的写入器。</para>
/// </summary>
public static class FtdiUserArea
{
    /// <summary>The number of trailing bytes holding the configuration checksum. <para>尾部保存配置校验和的字节数。</para></summary>
    public const int ChecksumBytes = 2;

    /// <summary>
    /// Locates the user area inside one configuration image. The start is the first byte after the last
    /// string descriptor, floored at the chip's string-table base; the end is the checksum word. A chip
    /// whose layout leaves no gap reports a zero-length range instead of overlapping configuration bytes.
    /// <para>在一块配置镜像中定位用户区。起点为最后一个字符串描述符之后的第一个字节，并以芯片的字符串表
    /// 基址为下界；终点是校验和字。布局没有留出空隙的芯片报告零长度范围，而不会与配置字节重叠。</para>
    /// </summary>
    /// <param name="area">The whole area as read from the chip. <para>从芯片读到的整块区域。</para></param>
    /// <param name="info">The layout of the chip. <para>芯片布局。</para></param>
    /// <returns>The byte offset and length of the user area. <para>用户区的字节偏移与长度。</para></returns>
    public static (int Offset, int Length) GetRange(ReadOnlySpan<byte> area, FtdiChipInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        if (area.Length <= info.StringTableBase + ChecksumBytes)
        {
            return (0, 0);
        }

        var end = Math.Max(0, info.StringTableBase);
        foreach (var (offsetField, lengthField) in StringFields)
        {
            if (offsetField >= area.Length || lengthField >= area.Length)
            {
                continue;
            }

            var offset = area[offsetField];
            var stringLength = area[lengthField];
            if (stringLength < 4 || offset <= 0 || offset >= area.Length)
            {
                continue;
            }

            var stringEnd = offset + stringLength;
            if (stringEnd > end && stringEnd <= area.Length - ChecksumBytes)
            {
                end = stringEnd;
            }
        }

        var checksumOffset = area.Length - ChecksumBytes;
        var length = Math.Max(0, checksumOffset - end);
        return length > 0 ? (end, length) : (0, 0);
    }

    /// <summary>The offset and length fields of the three string descriptors, in table order.
    /// <para>三个字符串描述符的偏移与长度字段，按表内顺序排列。</para></summary>
    private static readonly (int OffsetField, int LengthField)[] StringFields =
    [
        (FtdiEepromCodec.ManufacturerOffsetField, FtdiEepromCodec.ManufacturerLengthField),
        (FtdiEepromCodec.ProductOffsetField, FtdiEepromCodec.ProductLengthField),
        (FtdiEepromCodec.SerialOffsetField, FtdiEepromCodec.SerialLengthField)
    ];

    /// <summary>
    /// Extracts the user area bytes from one configuration image. <para>从一块配置镜像中提取用户区字节。</para>
    /// </summary>
    /// <param name="area">The whole area. <para>整块区域。</para></param>
    /// <param name="info">The chip layout. <para>芯片布局。</para></param>
    /// <returns>The user area, empty when the chip has none. <para>用户区；芯片没有时为空。</para></returns>
    public static byte[] Read(ReadOnlySpan<byte> area, FtdiChipInfo info)
    {
        var (offset, length) = GetRange(area, info);
        return length <= 0 ? [] : area.Slice(offset, length).ToArray();
    }

    /// <summary>
    /// Produces a full configuration image with <paramref name="userArea"/> written into the user area and
    /// the checksum resealed. Bytes outside the user area are copied verbatim, so a user-area write cannot
    /// change the identity, power, channel or string fields.
    /// <para>生成一块完整配置镜像：把 <paramref name="userArea"/> 写入用户区并重新封存校验和。用户区之外的字节
    /// 原样复制，因此一次用户区写入不会改变身份、供电、通道或字符串字段。</para>
    /// </summary>
    /// <param name="area">The whole area read from the chip. <para>从芯片读到的整块区域。</para></param>
    /// <param name="userArea">The bytes to place in the user area. <para>要写入用户区的字节。</para></param>
    /// <param name="info">The chip layout. <para>芯片布局。</para></param>
    /// <returns>The sealed image to pass to the writer. <para>交给写入器的已封存镜像。</para></returns>
    /// <exception cref="FtdiException">The chip has no user area, or the buffer has the wrong size.
    /// <para>芯片没有用户区，或缓冲区大小不符。</para></exception>
    public static byte[] BuildImage(ReadOnlySpan<byte> area, ReadOnlySpan<byte> userArea, FtdiChipInfo info)
    {
        var (offset, length) = GetRange(area, info);
        if (length <= 0)
        {
            throw new FtdiException("Ftdi.UserArea.Unavailable",
                "This chip has no user area between its configuration and checksum.");
        }

        if (userArea.Length != length)
        {
            throw new FtdiException("Ftdi.UserArea.SizeMismatch",
                $"The user area is {length} bytes, but {userArea.Length} were supplied.");
        }

        var image = area.ToArray();
        userArea.CopyTo(image.AsSpan(offset, length));
        FtdiEepromCodec.ApplyChecksum(image);
        return image;
    }

    /// <summary>
    /// Parses editable hexadecimal text into user area bytes, tolerating whitespace and an optional
    /// <c>0x</c> prefix per byte. <para>把可编辑的十六进制文本解析为用户区字节，容忍空白及每字节可选的 <c>0x</c> 前缀。</para>
    /// </summary>
    /// <param name="text">The editable text. <para>可编辑文本。</para></param>
    /// <returns>The parsed bytes. <para>解析得到的字节。</para></returns>
    /// <exception cref="FtdiException">The text is not valid hexadecimal. <para>文本不是合法的十六进制。</para></exception>
    public static byte[] ParseHex(string? text)
    {
        List<byte> bytes = [];
        var lines = (text ?? string.Empty).Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            var tokens = line.Replace(",", " ", StringComparison.Ordinal)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            for (var index = 0; index < tokens.Length; index++)
            {
                var token = tokens[index];
                if (index == 0 && token.Length == 4 &&
                    ushort.TryParse(token, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out _))
                {
                    continue;
                }

                var value = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
                if (value.Length is < 1 or > 2 ||
                    !byte.TryParse(value, System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                {
                    throw new FtdiException("Ftdi.UserArea.InvalidHex",
                        $"'{token}' is not a hexadecimal byte.");
                }

                bytes.Add(parsed);
            }
        }

        return [.. bytes];
    }

    /// <summary>
    /// Formats user area bytes as a fixed-width hexadecimal dump suitable for an editable text box.
    /// <para>把用户区字节格式化为适合可编辑文本框的定宽十六进制转储。</para></summary>
    /// <param name="bytes">The user area bytes. <para>用户区字节。</para></param>
    /// <returns>The dump text. <para>转储文本。</para></returns>
    public static string FormatHex(ReadOnlySpan<byte> bytes)
    {
        var builder = new StringBuilder(bytes.Length * 3);
        for (var offset = 0; offset < bytes.Length; offset += 16)
        {
            builder.Append(offset.ToString("X4")).Append("  ");
            for (var column = 0; column < 16 && offset + column < bytes.Length; column++)
            {
                builder.Append(bytes[offset + column].ToString("X2")).Append(' ');
            }

            builder.AppendLine();
        }

        return builder.ToString();
    }
}