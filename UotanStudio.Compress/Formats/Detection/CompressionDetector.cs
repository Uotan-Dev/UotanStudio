using System.Buffers.Binary;
using UotanStudio.Compress.Models.Definitions;

namespace UotanStudio.Compress.Formats.Detection;

/// <summary>Detects compression framing from bytes or a stream header without selecting a codec by extension.
/// <para>从字节或流头部检测压缩封装，不按扩展名选择编解码器。</para></summary>
public static class CompressionDetector
{
    private static readonly byte[] MagicGzip = [0x1F, 0x8B];
    private static readonly byte[] MagicZstd = [0x28, 0xB5, 0x2F, 0xFD];
    private static readonly byte[] MagicBzip2 = [0x42, 0x5A, 0x68];
    private static readonly byte[] MagicXz = [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00];
    private static readonly byte[] MagicLzop = [0x89, 0x4C, 0x5A, 0x4F, 0x00, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Detects the compression format from the leading bytes of a buffer.
    /// <para>根据缓冲区的前导字节检测压缩格式。</para></summary>
    /// <param name="data">Buffer to inspect. <para>要检查的缓冲区。</para></param>
    /// <returns>The matching format, or <see cref="CompressionFormat.None"/> when no magic applies.
    /// <para>匹配到的格式；无适用魔数时返回 <see cref="CompressionFormat.None"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null. <para><paramref name="data"/> 为 null。</para></exception>
    public static CompressionFormat Detect(byte[] data) => data == null ? throw new ArgumentNullException(nameof(data)) : Detect(data.AsSpan());

    /// <summary>
    /// Detects the compression format from a byte span by magic and structural heuristics.
    /// <para>通过魔数与结构启发式，从字节跨度检测压缩格式。</para>
    /// </summary>
    /// <param name="data">Leading bytes of the payload; spans shorter than two bytes are never a known format.
    /// <para>数据的起始字节；短于两字节的跨度不视为已知格式。</para></param>
    /// <returns>Gzip, zstd, bzip2, xz, lzop, LZ4, LZ4 legacy, LZMA or zlib framing; LZMA and zlib rely on
    /// heuristics, and <see cref="CompressionFormat.None"/> means no match.
    /// <para>可返回 Gzip、zstd、bzip2、xz、lzop、LZ4、LZ4 legacy、LZMA 或 zlib 封装；LZMA 与 zlib 依赖启发式，
    /// <see cref="CompressionFormat.None"/> 表示无匹配。</para></returns>
    public static CompressionFormat Detect(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return CompressionFormat.None;
        }


        if (StartsWith(data, MagicGzip))
        {
            return CompressionFormat.Gzip;
        }

        if (StartsWith(data, MagicZstd))
        {
            return CompressionFormat.Zstd;
        }

        if (StartsWith(data, MagicBzip2))
        {
            return CompressionFormat.Bzip2;
        }

        if (StartsWith(data, MagicXz))
        {
            return CompressionFormat.Xz;
        }

        if (StartsWith(data, MagicLzop))
        {
            return CompressionFormat.Lzop;
        }


        if (data.Length >= 4)
        {
            if (data[0] == 0x04 && data[1] == 0x22 && data[2] == 0x4D && data[3] == 0x18)
            {
                return CompressionFormat.Lz4;
            }

            if (data[0] == 0x02 && data[1] == 0x21 && data[2] == 0x4C && data[3] == 0x18)
            {
                return CompressionFormat.Lz4Legacy;
            }
        }


        return IsLzmaFormat(data) ? CompressionFormat.Lzma : IsZlibFormat(data) ? CompressionFormat.Zlib : CompressionFormat.None;
    }

    /// <summary>
    /// Detects a container from short signatures used when a format scans candidate buffers for compression
    /// headers. Unlike <see cref="Detect(ReadOnlySpan{byte})"/>, it requires four bytes, accepts the bare
    /// <c>5D 00 00</c> LZMA prefix and the four-byte LZOP signature without validating the full header, and never
    /// guesses zlib.
    /// <para>按格式扫描候选缓冲区压缩头时使用的短签名检测。与 <see cref="Detect(ReadOnlySpan{byte})"/> 不同，
    /// 它要求至少四个字节，接受裸 <c>5D 00 00</c> LZMA 前缀与四字节 LZOP 签名而不校验完整头，并且不猜测 zlib。</para>
    /// </summary>
    /// <param name="data">Leading bytes of the candidate buffer; fewer than four bytes yield
    /// <see cref="CompressionFormat.None"/>. <para>候选缓冲区的前导字节；不足四字节返回 <see cref="CompressionFormat.None"/>。</para></param>
    /// <returns>The matching container format, or <see cref="CompressionFormat.None"/> when no signature applies.
    /// <para>匹配到的容器格式；无签名匹配时为 <see cref="CompressionFormat.None"/>。</para></returns>
    public static CompressionFormat DetectShortMagic(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            return CompressionFormat.None;
        }

        if (data[0] == 0x1F && data[1] == 0x8B)
        {
            return CompressionFormat.Gzip;
        }

        if (data[0] == 0x02 && data[1] == 0x21 && data[2] == 0x4C && data[3] == 0x18)
        {
            return CompressionFormat.Lz4Legacy;
        }

        if (data[0] == 0x04 && data[1] == 0x22 && data[2] == 0x4D && data[3] == 0x18)
        {
            return CompressionFormat.Lz4;
        }

        if (data.Length >= 6 && data[0] == 0xFD && data[1] == 0x37 && data[2] == 0x7A
            && data[3] == 0x58 && data[4] == 0x5A && data[5] == 0x00)
        {
            return CompressionFormat.Xz;
        }

        if (data[0] == (byte)'B' && data[1] == (byte)'Z' && data[2] == (byte)'h')
        {
            return CompressionFormat.Bzip2;
        }

        if (data[0] == 0x28 && data[1] == 0xB5 && data[2] == 0x2F && data[3] == 0xFD)
        {
            return CompressionFormat.Zstd;
        }

        if (data[0] == 0x89 && data[1] == 0x4C && data[2] == 0x5A && data[3] == 0x4F)
        {
            return CompressionFormat.Lzop;
        }

        if (data[0] == 0x0B && data[1] == 0x0A)
        {
            return CompressionFormat.Brotli;
        }

        return data[0] == 0x5D && data[1] == 0x00 && data[2] == 0x00 ? CompressionFormat.Lzma : CompressionFormat.None;
    }

    /// <summary>
    /// Reads the stream head to detect the compression format; restores the position when the stream is seekable.
    /// <para>读取流头部检测压缩格式；若流可定位则恢复原位置。</para>
    /// </summary>
    /// <param name="input">Stream to peek at up to 16 bytes; for non-seekable streams the consumed head bytes
    /// are not restored. <para>最多窥探 16 字节的流；对不可定位的流，已消费的头部字节不会恢复。</para></param>
    /// <returns>The detected format, or <see cref="CompressionFormat.None"/> for a short or unknown head.
    /// <para>检测到的格式；头部过短或未知时返回 <see cref="CompressionFormat.None"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> is null. <para><paramref name="input"/> 为 null。</para></exception>
    public static CompressionFormat Detect(Stream input)
    {
        if (input == null)
        {
            throw new ArgumentNullException(nameof(input));
        }

        var buffer = new byte[16];
        var read = 0;
        long? position = input.CanSeek ? input.Position : null;

        while (read < buffer.Length)
        {
            var n = input.Read(buffer, read, buffer.Length - read);
            if (n <= 0)
            {
                break;
            }

            read += n;
        }

        if (position.HasValue)
        {
            input.Position = position.Value;
        }

        return Detect(buffer.AsSpan(0, read));
    }

    private static bool StartsWith(ReadOnlySpan<byte> data, byte[] magic)
    {
        if (data.Length < magic.Length)
        {
            return false;
        }

        for (var i = 0; i < magic.Length; i++)
        {
            if (data[i] != magic[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Detects whether the data conforms to the LZMA format (heuristic).
    /// <para>检测数据是否符合 LZMA 格式（启发式）。</para>
    /// </summary>
    private static bool IsLzmaFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length < 13)
        {
            return false;
        }

        if (!IsValidLzmaPropertyByte(data[0]))
        {
            return false;
        }

        var dictSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(1, 4));
        return dictSize != 0 && (dictSize & (dictSize - 1)) == 0 && dictSize is >= 4096 and <= 0x8000000;
    }

    /// <summary>
    /// Validates the LZMA property byte (lc + 9 * (lp + 5 * pb), lc≤8, lp≤4, pb≤4).
    /// <para>验证 LZMA 属性字节是否有效（lc + 9 * (lp + 5 * pb)，lc≤8，lp≤4，pb≤4）。</para>
    /// </summary>
    private static bool IsValidLzmaPropertyByte(byte propertyByte)
    {
        if (propertyByte > 0xE0)
        {
            return false;
        }

        var pb = propertyByte / (9 * 5);
        var rem = propertyByte % (9 * 5);
        var lp = rem / 9;
        var lc = rem % 9;

        return pb <= 4 && lp <= 4 && lc <= 8;
    }

    /// <summary>
    /// Detects whether the data conforms to the ZLIB format (heuristic: CM=8 and (CMF*256+FLG) % 31 == 0).
    /// <para>检测数据是否符合 ZLIB 格式（启发式：CM=8 且 CMF/FLG 可被 31 整除）。</para>
    /// </summary>
    private static bool IsZlibFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length < 2)
        {
            return false;
        }

        var cmf = data[0];
        var flg = data[1];

        return (cmf & 0x0F) == 8 && (cmf >> 4) <= 7 && ((cmf << 8) | flg) % 31 == 0;
    }

}