using System.Buffers.Binary;

namespace UotanStudio.Compress.Processor.Zstd;

internal static class ZstdFrameHeader
{
    internal const int MaximumHeaderLength = 22;

    internal enum ParseResult
    {
        /// <summary>The header is complete and the window was read. <para>帧头完整且已读出窗口。</para></summary>
        Parsed,
        /// <summary>More bytes are needed before the window can be read. <para>字节不足，尚不能读出窗口。</para></summary>
        NeedsMoreData,
        /// <summary>The bytes do not carry a parseable zstd frame header. <para>这些字节不含可解析的 zstd 帧头。</para></summary>
        Invalid,
    }

    /// <summary>
    /// Reads the window the frame declares out of the leading header bytes.
    /// <para>从帧的前导头字节中读出该帧声明的窗口。</para>
    /// </summary>
    /// <param name="source">Frame bytes starting at the magic; leading bytes may be fewer than the full header, in
    /// which case the parse reports that more data is needed rather than a parse failure.
    /// <para>从魔数开始的帧字节；前导字节可以少于完整帧头，此时解析报告需要更多数据而不是解析失败。</para></param>
    /// <param name="windowSize">Receives the declared window in bytes once the result is
    /// <see cref="ParseResult.Parsed"/>. <para>结果为 <see cref="ParseResult.Parsed"/> 时接收以字节计的声明窗口。</para></param>
    /// <returns>The parse outcome. <para>解析结果。</para></returns>
    internal static ParseResult TryReadWindow(ReadOnlySpan<byte> source, out long windowSize)
    {
        windowSize = 0;
        if (source.Length < 5)
        {
            return ParseResult.NeedsMoreData;
        }

        if (source[0] != 0x28 || source[1] != 0xB5 || source[2] != 0x2F || source[3] != 0xFD)
        {
            return ParseResult.Invalid;
        }

        var descriptor = source[4];
        if ((descriptor & 0x08) != 0)
        {
            return ParseResult.Invalid;
        }

        var offset = 5;
        if ((descriptor & 0x20) == 0)
        {
            if (source.Length < offset + 1)
            {
                return ParseResult.NeedsMoreData;
            }

            var windowDescriptor = source[offset];
            var exponent = windowDescriptor >> 3;
            var mantissa = windowDescriptor & 0x07;
            var windowLog = 10 + exponent;
            windowSize = (1L << windowLog) + ((long)mantissa << (windowLog - 3));
            return ParseResult.Parsed;
        }

        var dictionaryIdSize = (descriptor & 0x03) switch { 0 => 0, 1 => 1, 2 => 4, _ => 8 };
        var contentSizeField = (descriptor >> 6) switch { 0 => 1, 1 => 4, 2 => 8, _ => 2 };
        if (source.Length < offset + dictionaryIdSize + contentSizeField)
        {
            return ParseResult.NeedsMoreData;
        }

        var field = source[(offset + dictionaryIdSize)..];
        windowSize = contentSizeField switch
        {
            1 => field[0],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(field) + 256,
            4 => BinaryPrimitives.ReadUInt32LittleEndian(field),
            _ => unchecked((long)BinaryPrimitives.ReadUInt64LittleEndian(field)),
        };
        return ParseResult.Parsed;
    }
}