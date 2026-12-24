using System.Buffers;
using System.Globalization;
using System.Text;

namespace UotanStudio.Comm.Protocols.Fastboot;

/// <summary>
/// Classifies the four-byte status prefix of a fastboot command-response frame.
/// <para>对 fastboot 命令应答帧的四字节状态前缀进行分类。</para>
/// </summary>
public enum FastbootFrameKind
{
    /// <summary>The frame is not a recognized status prefix.
    /// <para>该帧不是可识别的状态前缀。</para></summary>
    Unknown,

    /// <summary>A terminal OKAY frame.
    /// <para>终止的 OKAY 帧。</para></summary>
    Okay,

    /// <summary>A terminal FAIL frame.
    /// <para>终止的 FAIL 帧。</para></summary>
    Fail,

    /// <summary>A non-terminal INFO frame.
    /// <para>非终止的 INFO 帧。</para></summary>
    Info,

    /// <summary>A non-terminal TEXT frame.
    /// <para>非终止的 TEXT 帧。</para></summary>
    Text,

    /// <summary>A terminal DATA frame carrying a hexadecimal size field.
    /// <para>携带十六进制尺寸字段的终止 DATA 帧。</para></summary>
    Data
}

/// <summary>
/// Result of decoding one fastboot command-response frame from wire bytes.
/// <para>从线上字节解码一帧 fastboot 命令应答的结果。</para>
/// </summary>
/// <param name="Kind">The classified frame kind. <para>分类出的帧类型。</para></param>
/// <param name="Content">The decoded frame payload: terminal OKAY/FAIL text, INFO/TEXT content, or the
/// text following an unrecognized status prefix.
/// <para>解码出的帧负载：终止 OKAY/FAIL 文本、INFO/TEXT 内容，或无法识别状态前缀之后的文本。</para></param>
/// <param name="DataSize">The DATA size field in bytes; <see langword="null"/> for every other frame.
/// <para>DATA 尺寸字段（字节）；其它帧为 <see langword="null"/>。</para></param>
/// <param name="DataSizeStatus">Whether the DATA size field was valid, malformed, or out of range.
/// <para>DATA 尺寸字段是有效、格式错误还是越界。</para></param>
public readonly record struct FastbootFrame(
    FastbootFrameKind Kind,
    string Content,
    long? DataSize,
    FastbootFrame.DataSizeParseStatus DataSizeStatus)
{
    /// <summary>Describes the outcome of parsing a DATA frame's hexadecimal size field.
    /// <para>描述解析 DATA 帧十六进制尺寸字段的结果。</para></summary>
    public enum DataSizeParseStatus
    {
        /// <summary>The frame is not a DATA frame. <para>该帧不是 DATA 帧。</para></summary>
        NotApplicable,

        /// <summary>The size field is valid. <para>尺寸字段有效。</para></summary>
        Valid,

        /// <summary>The size field is malformed. <para>尺寸字段格式错误。</para></summary>
        Malformed,

        /// <summary>The size field exceeds the protocol ceiling. <para>尺寸字段超过协议上限。</para></summary>
        TooLarge
    }

    /// <summary>Gets whether this frame terminates a command response.
    /// <para>获取该帧是否终止一条命令应答。</para></summary>
    public bool IsTerminal => Kind is FastbootFrameKind.Okay or FastbootFrameKind.Fail
        or FastbootFrameKind.Data or FastbootFrameKind.Unknown;
}

/// <summary>
/// Pure frame-level helpers for fastboot command responses. This codec models the frame shape only;
/// it does not perform transport I/O or drive the session state machine.
/// <para>fastboot 命令应答的纯帧级帮助方法。本编解码器只建模帧形态，不执行传输 I/O，也不驱动会话状态机。</para>
/// </summary>
/// <remarks>
/// A fastboot response is a sequence of ASCII status prefixes (OKAY, FAIL, INFO, TEXT, DATA). Terminal
/// frames carry optional text; INFO/TEXT frames carry a payload ending at the first NUL/CR/LF or where
/// the next status prefix starts; DATA carries an eight-digit hexadecimal size. Decoding is deliberately
/// bounded: a size field longer than eight digits or above the protocol ceiling is rejected instead of
/// wrapping an integer, so a hostile device cannot announce a negative transfer length.
/// <para>fastboot 应答是一串 ASCII 状态前缀（OKAY、FAIL、INFO、TEXT、DATA）。终止帧可携带文本；
/// INFO/TEXT 帧的负载结束于首个 NUL/CR/LF 或下一个状态前缀起点；DATA 携带八位十六进制尺寸。解码刻意
/// 有界：超过八位或高于协议上限的尺寸字段会被拒绝，而不是让整数回绕，从而阻止恶意设备声明负长度。</para>
/// </remarks>
public static class FastbootFrameCodec
{
    private static readonly SearchValues<byte> Delimiters = SearchValues.Create([(byte)0, (byte)'\r', (byte)'\n']);

    /// <summary>
    /// Classifies the status prefix at <paramref name="offset"/>.
    /// <para>对 <paramref name="offset"/> 处的状态前缀进行分类。</para>
    /// </summary>
    /// <param name="frame">The buffered response bytes. <para>已缓冲的应答字节。</para></param>
    /// <param name="offset">The position of the frame prefix. <para>帧前缀的位置。</para></param>
    /// <returns>The classified kind, or <see cref="FastbootFrameKind.Unknown"/> when fewer than four bytes remain.
    /// <para>分类出的类型；剩余不足四字节时为 <see cref="FastbootFrameKind.Unknown"/>。</para></returns>
    public static FastbootFrameKind Classify(ReadOnlySpan<byte> frame, int offset)
    {
        if ((uint)offset > (uint)frame.Length || frame.Length - offset < 4)
        {
            return FastbootFrameKind.Unknown;
        }

        var prefix = frame.Slice(offset, 4);
        if (prefix.SequenceEqual("OKAY"u8))
        {
            return FastbootFrameKind.Okay;
        }

        if (prefix.SequenceEqual("FAIL"u8))
        {
            return FastbootFrameKind.Fail;
        }

        if (prefix.SequenceEqual("INFO"u8))
        {
            return FastbootFrameKind.Info;
        }

        if (prefix.SequenceEqual("TEXT"u8))
        {
            return FastbootFrameKind.Text;
        }

        return prefix.SequenceEqual("DATA"u8) ? FastbootFrameKind.Data : FastbootFrameKind.Unknown;
    }

    /// <summary>
    /// Tries to decode one frame. INFO/TEXT frames need their terminating delimiter or the next status
    /// prefix before their payload can be decoded; DATA frames need a complete eight-digit field or a
    /// delimiter. Terminal OKAY/FAIL frames use all remaining bytes as text up to the first NUL. An
    /// unrecognized four-byte prefix decodes as a terminal Unknown frame carrying the remaining text.
    /// <para>尝试解码一帧。INFO/TEXT 帧需要结束分隔符或下一个状态前缀才能解码负载；DATA 帧需要完整的
    /// 八位字段或分隔符。终止 OKAY/FAIL 帧使用从首个 NUL 起的全部剩余字节作为文本。无法识别的四字节前缀
    /// 解码为终止的 Unknown 帧，携带其余文本。</para>
    /// </summary>
    /// <param name="frame">The buffered response bytes. <para>已缓冲的应答字节。</para></param>
    /// <param name="offset">The position of the frame prefix. <para>帧前缀的位置。</para></param>
    /// <param name="result">The decoded frame. <para>解码出的帧。</para></param>
    /// <returns><see langword="true"/> when a complete frame was decoded; <see langword="false"/> when more
    /// bytes are required. <para>解码出完整帧时为 <see langword="true"/>；需要更多字节时为
    /// <see langword="false"/>。</para></returns>
    public static bool TryDecode(ReadOnlySpan<byte> frame, int offset, out FastbootFrame result)
    {
        result = default;
        if ((uint)offset > (uint)frame.Length || frame.Length - offset < 4)
        {
            return false;
        }

        var kind = Classify(frame, offset);
        if (kind is FastbootFrameKind.Unknown)
        {
            result = new FastbootFrame(kind, DecodeUtf8(frame[(offset + 4)..]), null,
                FastbootFrame.DataSizeParseStatus.NotApplicable);
            return true;
        }

        var contentStart = offset + 4;
        if (kind is FastbootFrameKind.Okay or FastbootFrameKind.Fail)
        {
            result = new FastbootFrame(kind, ExtractTerminalText(frame, contentStart), null,
                FastbootFrame.DataSizeParseStatus.NotApplicable);
            return true;
        }

        if (kind is FastbootFrameKind.Info or FastbootFrameKind.Text)
        {
            var end = FindPayloadEnd(frame, contentStart);
            if (end < 0)
            {
                return false;
            }

            result = new FastbootFrame(kind, DecodeUtf8(frame[contentStart..end]), null,
                FastbootFrame.DataSizeParseStatus.NotApplicable);
            return true;
        }

        var dataEnd = FindDataEnd(frame, contentStart);
        if (dataEnd < 0)
        {
            return false;
        }

        var field = DecodeUtf8(frame[contentStart..dataEnd]).Trim();
        var (size, status) = ParseDataSize(field);
        result = new FastbootFrame(kind, field, size, status);
        return true;
    }

    /// <summary>
    /// Parses a DATA frame's hexadecimal size field without integer overflow or sign wraparound.
    /// <para>解析 DATA 帧的十六进制尺寸字段，不发生整数溢出或符号回绕。</para>
    /// </summary>
    /// <param name="field">The trimmed hexadecimal text. <para>去空白后的十六进制文本。</para></param>
    /// <returns>The size and the parse status. The size is <see langword="null"/> on malformed input
    /// and for an out-of-range value. <para>尺寸与解析状态；格式错误或越界时尺寸为
    /// <see langword="null"/>。</para></returns>
    public static (long? Size, FastbootFrame.DataSizeParseStatus Status) ParseDataSize(string field)
    {
        if (field.Length is 0 or > 8)
        {
            return (null, FastbootFrame.DataSizeParseStatus.Malformed);
        }

        foreach (var digit in field)
        {
            if (!Uri.IsHexDigit(digit))
            {
                return (null, FastbootFrame.DataSizeParseStatus.Malformed);
            }
        }

        if (!uint.TryParse(field, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size))
        {
            return (null, FastbootFrame.DataSizeParseStatus.Malformed);
        }

        return size > FastbootConstants.SparseMaxDownloadSize
            ? (null, FastbootFrame.DataSizeParseStatus.TooLarge)
            : (size, FastbootFrame.DataSizeParseStatus.Valid);
    }

    /// <summary>
    /// Advances past the NUL/CR/LF padding that ends an INFO/TEXT frame, stopping at the first byte
    /// that is not padding and still starts a known status prefix. This keeps unpadded frames from
    /// being swallowed when a TCP carrier sends consecutive frames back to back.
    /// <para>越过结束 INFO/TEXT 帧的 NUL/CR/LF 填充，停在第一个非填充且仍是已知状态前缀的字节上。
    /// TCP carrier 连续发送无填充帧时，这可避免吞掉下一帧。</para>
    /// </summary>
    /// <param name="frame">The buffered response bytes. <para>已缓冲的应答字节。</para></param>
    /// <param name="position">The first byte after the frame payload. <para>帧负载后的第一个字节。</para></param>
    /// <returns>The first position at or after <paramref name="position"/> that begins a new frame.
    /// <para>从 <paramref name="position"/> 起、作为新帧起点的最小位置。</para></returns>
    public static int SkipPadding(ReadOnlySpan<byte> frame, int position)
    {
        var start = position;
        while (position < frame.Length && Delimiters.Contains(frame[position]))
        {
            position++;
        }

        return position < frame.Length && Classify(frame, position) is FastbootFrameKind.Unknown
            ? start
            : position;
    }

    private static string ExtractTerminalText(ReadOnlySpan<byte> frame, int start)
    {
        if (start >= frame.Length)
        {
            return string.Empty;
        }

        var nul = frame[start..].IndexOf((byte)0);
        return nul < 0 ? DecodeUtf8(frame[start..]) : DecodeUtf8(frame.Slice(start, nul));
    }

    private static int FindPayloadEnd(ReadOnlySpan<byte> frame, int start)
    {
        var delimiter = frame[start..].IndexOfAny(Delimiters);
        if (delimiter >= 0)
        {
            return start + delimiter;
        }

        for (var i = start; i <= frame.Length - 4; i++)
        {
            if (Classify(frame, i) is not FastbootFrameKind.Unknown)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindDataEnd(ReadOnlySpan<byte> frame, int start)
    {
        var limit = Math.Min(frame.Length, start + 8);
        var delimiter = frame[start..limit].IndexOfAny(Delimiters);
        if (delimiter >= 0)
        {
            return start + delimiter;
        }

        if (frame.Length < start + 8)
        {
            return -1;
        }

        if (frame.Length > start + 8 && !Delimiters.Contains(frame[start + 8]))
        {
            var extra = start + 9;
            while (extra < frame.Length && Delimiters.Contains(frame[extra]))
            {
                extra++;
            }

            return extra;
        }

        return start + 8;
    }

    private static string DecodeUtf8(ReadOnlySpan<byte> bytes)
        => bytes.IsEmpty ? string.Empty : Encoding.UTF8.GetString(bytes);
}