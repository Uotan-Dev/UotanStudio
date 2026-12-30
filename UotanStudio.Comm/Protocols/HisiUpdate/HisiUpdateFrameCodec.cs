using System.Buffers.Binary;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc16X25;

namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Encodes and decodes HiSilicon USB Update frames: payload, little-endian CRC-16/X-25, then byte escaping
/// (<c>0x7E</c> as <c>0x7D 0x5E</c> and <c>0x7D</c> as <c>0x7D 0x5D</c>) between <c>0x7E</c> delimiters.
/// <para>编解码麒麟 USB Update 帧：载荷、小端 CRC-16/X-25，随后在 <c>0x7E</c> 定界符之间做字节转义
/// （<c>0x7E</c> 写作 <c>0x7D 0x5E</c>，<c>0x7D</c> 写作 <c>0x7D 0x5D</c>）。</para>
/// </summary>
public static class HisiUpdateFrameCodec
{
    /// <summary>
    /// Escapes <paramref name="data"/> so no payload byte equals the frame delimiter.
    /// <para>转义 <paramref name="data"/>，使载荷字节不再等于帧定界符。</para>
    /// </summary>
    /// <param name="data">Raw payload or payload-with-checksum bytes. <para>原始载荷或带校验和的载荷字节。</para></param>
    /// <returns>The escaped bytes, at most twice the input length. <para>转义后的字节，最多为输入长度的两倍。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The escaped length would exceed the maximum array length.
    /// <para>转义后的长度会超过最大数组长度。</para></exception>
    public static byte[] Escape(ReadOnlySpan<byte> data)
    {
        if (data.Length > int.MaxValue / 2)
        {
            throw new ArgumentOutOfRangeException(nameof(data), "The payload is too large to escape.");
        }

        var length = 0;
        foreach (var value in data)
        {
            length += value is HisiUpdateConstants.FrameDelimiter or HisiUpdateConstants.EscapeByte ? 2 : 1;
        }

        var escaped = new byte[length];
        var offset = 0;
        foreach (var value in data)
        {
            if (value == HisiUpdateConstants.FrameDelimiter)
            {
                escaped[offset++] = HisiUpdateConstants.EscapeByte;
                escaped[offset++] = HisiUpdateConstants.EscapedFrameDelimiter;
            }
            else if (value == HisiUpdateConstants.EscapeByte)
            {
                escaped[offset++] = HisiUpdateConstants.EscapeByte;
                escaped[offset++] = HisiUpdateConstants.EscapedEscapeByte;
            }
            else
            {
                escaped[offset++] = value;
            }
        }

        return escaped;
    }

    /// <summary>
    /// Reverses <see cref="Escape"/> and rejects a dangling escape prefix, an unknown escape sequence or an
    /// unescaped delimiter.
    /// <para>逆转 <see cref="Escape"/>，并拒绝悬空转义前缀、未知转义序列或未转义定界符。</para>
    /// </summary>
    /// <param name="data">Escaped bytes without the surrounding delimiters. <para>不含首尾定界符的转义字节。</para></param>
    /// <returns>The decoded raw bytes. <para>解码后的原始字节。</para></returns>
    /// <exception cref="InvalidDataException">The escape sequence is incomplete, unknown or contains a raw delimiter; the error code is <c>comm.hisiupdate.escape_invalid</c>.
    /// <para>转义序列不完整、未知或包含原始定界符；错误码为 <c>comm.hisiupdate.escape_invalid</c>。</para></exception>
    public static byte[] Unescape(ReadOnlySpan<byte> data)
    {
        var decoded = new byte[data.Length];
        var count = 0;
        for (var index = 0; index < data.Length; index++)
        {
            var value = data[index];
            if (value == HisiUpdateConstants.EscapeByte)
            {
                if (index + 1 >= data.Length)
                {
                    throw InvalidEscape("The escape prefix is not followed by a mapped byte.");
                }

                var mapped = data[++index];
                decoded[count++] = mapped switch
                {
                    HisiUpdateConstants.EscapedFrameDelimiter => HisiUpdateConstants.FrameDelimiter,
                    HisiUpdateConstants.EscapedEscapeByte => HisiUpdateConstants.EscapeByte,
                    _ => throw InvalidEscape($"The escape sequence 0x7D 0x{mapped:X2} is not defined.")
                };
            }
            else if (value == HisiUpdateConstants.FrameDelimiter)
            {
                throw InvalidEscape("The escaped payload contains an unescaped frame delimiter.");
            }
            else
            {
                decoded[count++] = value;
            }
        }

        return decoded[..count];
    }

    /// <summary>
    /// Builds a complete command frame: leading <c>0x7E</c>, escaped payload followed by its little-endian
    /// CRC-16/X-25, and trailing <c>0x7E</c>.
    /// <para>构建完整命令帧：前导 <c>0x7E</c>、载荷及其小端 CRC-16/X-25、转义后的内容和尾部 <c>0x7E</c>。</para>
    /// </summary>
    /// <param name="payload">Command payload without the checksum. <para>不含校验和的命令载荷。</para></param>
    /// <returns>The complete escaped frame. <para>完整的转义帧。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The payload length cannot hold the checksum. <para>载荷长度无法容纳校验和。</para></exception>
    public static byte[] EncodeFrame(ReadOnlySpan<byte> payload) => EncodeCore(payload, leadingDelimiter: true);

    /// <summary>
    /// Validates and decodes one complete frame produced by <see cref="EncodeFrame"/>.
    /// <para>校验并解码由 <see cref="EncodeFrame"/> 生成的完整帧。</para>
    /// </summary>
    /// <param name="frame">Complete frame including both delimiters. <para>包含首尾定界符的完整帧。</para></param>
    /// <returns>The payload bytes without the checksum. <para>不含校验和的载荷字节。</para></returns>
    /// <exception cref="InvalidDataException">The delimiters are absent, the body is not valid escaped data, the checksum is missing or the checksum does not match; the error code is <c>comm.hisiupdate.frame_invalid</c>.
    /// <para>定界符缺失、帧体不是合法转义数据、校验和缺失或不匹配；错误码为 <c>comm.hisiupdate.frame_invalid</c>。</para></exception>
    public static byte[] DecodeFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[0] != HisiUpdateConstants.FrameDelimiter || frame[^1] != HisiUpdateConstants.FrameDelimiter)
        {
            throw InvalidFrame("The frame must start and end with the 0x7E delimiter.");
        }

        byte[] decoded;
        try
        {
            decoded = Unescape(frame[1..^1]);
        }
        catch (InvalidDataException error)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The frame body is not valid escaped data.", error),
                new ErrorCode(HisiUpdateErrorCodes.FrameInvalid));
        }

        if (decoded.Length < HisiUpdateConstants.ChecksumLength)
        {
            throw InvalidFrame("The frame body is shorter than the checksum.");
        }

        var payloadLength = decoded.Length - HisiUpdateConstants.ChecksumLength;
        var expected = BinaryPrimitives.ReadUInt16LittleEndian(decoded.AsSpan(payloadLength));
        var actual = Crc16X25.Compute(decoded.AsSpan(0, payloadLength));
        if (expected != actual)
        {
            throw InvalidFrame($"The frame checksum 0x{expected:X4} does not match the computed 0x{actual:X4}.");
        }

        return decoded[..payloadLength];
    }

    internal static byte[] EncodeFrameWithoutLeadingDelimiter(ReadOnlySpan<byte> payload) => EncodeCore(payload, leadingDelimiter: false);

    private static byte[] EncodeCore(ReadOnlySpan<byte> payload, bool leadingDelimiter)
    {
        if (payload.Length > int.MaxValue - HisiUpdateConstants.ChecksumLength)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "The payload is too large to carry a checksum.");
        }

        var raw = new byte[payload.Length + HisiUpdateConstants.ChecksumLength];
        payload.CopyTo(raw);
        var checksum = Crc16X25.Compute(payload);
        raw[^2] = (byte)checksum;
        raw[^1] = (byte)(checksum >> 8);
        var escaped = Escape(raw);
        var frame = new byte[escaped.Length + (leadingDelimiter ? 2 : 1)];
        var offset = 0;
        if (leadingDelimiter)
        {
            frame[offset++] = HisiUpdateConstants.FrameDelimiter;
        }

        escaped.CopyTo(frame.AsSpan(offset));
        frame[offset + escaped.Length] = HisiUpdateConstants.FrameDelimiter;
        return frame;
    }

    private static InvalidDataException InvalidEscape(string message) =>
        ErrorCodeTag.Tag(new InvalidDataException(message), new ErrorCode(HisiUpdateErrorCodes.EscapeInvalid));

    private static InvalidDataException InvalidFrame(string message) =>
        ErrorCodeTag.Tag(new InvalidDataException(message), new ErrorCode(HisiUpdateErrorCodes.FrameInvalid));
}