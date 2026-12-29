using System.Globalization;
using System.Text;
using UotanStudio.Hash.Crc16Xmodem;

namespace UotanStudio.Comm.Protocols.HisiSeboot;

/// <summary>
/// Ymodem control bytes and packet start bytes used by the SEBOOT transfer.
/// <para>SEBOOT 传输使用的 Ymodem 控制字节与包起始字节。</para>
/// </summary>
public enum HisiSebootYmodemControl : byte
{
    /// <summary>128-byte packet start. <para>128 字节包起始。</para></summary>
    Soh = 0x01,
    /// <summary>1024-byte packet start. <para>1024 字节包起始。</para></summary>
    Stx = 0x02,
    /// <summary>End of transmission. <para>传输结束。</para></summary>
    Eot = 0x04,
    /// <summary>Positive acknowledgement. <para>肯定确认。</para></summary>
    Ack = 0x06,
    /// <summary>Negative acknowledgement. <para>否定确认。</para></summary>
    Nak = 0x15,
    /// <summary>Transfer cancel. <para>取消传输。</para></summary>
    Can = 0x18,
    /// <summary>Receiver requests CRC mode with the letter C. <para>接收方以字母 C 请求 CRC 模式。</para></summary>
    CrcRequest = 0x43,
    /// <summary>2048-byte packet start. <para>2048 字节包起始。</para></summary>
    Stx2048 = 0x0A,
    /// <summary>4096-byte packet start. <para>4096 字节包起始。</para></summary>
    Stx4096 = 0x0B,
    /// <summary>8192-byte packet start. <para>8192 字节包起始。</para></summary>
    Stx8192 = 0x0C,
}

/// <summary>
/// A decoded Ymodem control byte or data packet with validated sequence complement and CRC.
/// <para>已解码的 Ymodem 控制字节或数据包，已校验包号反码与 CRC。</para>
/// </summary>
public sealed class HisiSebootYmodemPacket
{
    internal HisiSebootYmodemPacket(HisiSebootYmodemControl control, byte number, byte[] data)
    {
        Control = control;
        Number = number;
        Data = data;
    }

    /// <summary>Gets the control byte or packet start byte. <para>获取控制字节或包起始字节。</para></summary>
    public HisiSebootYmodemControl Control { get; }

    /// <summary>Gets a value indicating whether this reply is a single control byte.
    /// <para>获取该回复是否为单个控制字节。</para></summary>
    public bool IsControl => Data.Length == 0;

    /// <summary>Gets the packet sequence number; zero for control replies.
    /// <para>获取包序号；控制回复为零。</para></summary>
    public byte Number { get; }

    /// <summary>Gets the data bytes of the packet, zero-padded to the packet size.
    /// <para>获取包的数据字节，已补零到包大小。</para></summary>
    public ReadOnlyMemory<byte> Data { get; }

    /// <summary>Gets the number of data bytes carried by a data packet; zero for control replies.
    /// <para>获取数据包携带的数据字节数；控制回复为零。</para></summary>
    public int PacketSize => Data.Length;
}

/// <summary>
/// Encodes and decodes Ymodem header, data and control packets for SEBOOT transfers.
/// <para>为 SEBOOT 传输编解码 Ymodem 文件头、数据包与控制字节。</para>
/// </summary>
public static class HisiSebootYmodem
{
    /// <summary>Length of the 133-byte header and end-of-transfer packet. <para>133 字节文件头与传输结束包长度。</para></summary>
    public const int HeaderLength = 133;

    /// <summary>Largest data packet payload size. <para>最大数据包负载长度。</para></summary>
    public const int MaxDataLength = 8192;

    /// <summary>Largest complete data packet length including start, number, complement and CRC.
    /// <para>包含起始、包号、反码与 CRC 的最大完整数据包长度。</para></summary>
    public const int MaxPacketLength = MaxDataLength + 5;

    /// <summary>The data payload size carried by a start byte, or zero when the byte is not a packet start.
    /// <para>起始字节携带的数据负载长度；不是包起始字节时为零。</para></summary>
    /// <param name="startByte">A candidate packet start byte. <para>候选包起始字节。</para></param>
    /// <returns>128, 1024, 2048, 4096 or 8192, or zero for a non-start byte.
    /// <para>128、1024、2048、4096 或 8192；非起始字节时为零。</para></returns>
    public static int GetDataLength(byte startByte) => startByte switch
    {
        (byte)HisiSebootYmodemControl.Soh => 128,
        (byte)HisiSebootYmodemControl.Stx => 1024,
        (byte)HisiSebootYmodemControl.Stx2048 => 2048,
        (byte)HisiSebootYmodemControl.Stx4096 => 4096,
        (byte)HisiSebootYmodemControl.Stx8192 => 8192,
        _ => 0,
    };

    /// <summary>Returns the packet start byte that carries a given payload size.
    /// <para>返回携带给定负载长度的包起始字节。</para>
    /// </summary>
    /// <param name="packetSize">One of 128, 1024, 2048, 4096 or 8192. <para>128、1024、2048、4096 或 8192 之一。</para></param>
    /// <returns>The packet start byte. <para>包起始字节。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="packetSize"/> is not a supported size.
    /// <para><paramref name="packetSize"/> 不是受支持的大小。</para></exception>
    public static HisiSebootYmodemControl GetStartByte(int packetSize) => packetSize switch
    {
        128 => HisiSebootYmodemControl.Soh,
        1024 => HisiSebootYmodemControl.Stx,
        2048 => HisiSebootYmodemControl.Stx2048,
        4096 => HisiSebootYmodemControl.Stx4096,
        8192 => HisiSebootYmodemControl.Stx8192,
        _ => throw new ArgumentOutOfRangeException(nameof(packetSize), packetSize,
            "A Ymodem data packet must be 128, 1024, 2048, 4096 or 8192 bytes."),
    };

    /// <summary>
    /// Encodes a 133-byte Ymodem header carrying the file name and decimal byte count.
    /// <para>编码携带文件名与十进制字节数的 133 字节 Ymodem 文件头。</para>
    /// </summary>
    /// <param name="number">The packet sequence number. <para>包序号。</para></param>
    /// <param name="fileName">A printable ASCII file name without NUL. <para>不含 NUL 的可打印 ASCII 文件名。</para></param>
    /// <param name="fileSize">The file length written as a decimal string. <para>写为十进制字符串的文件长度。</para></param>
    /// <returns>The 133-byte header packet. <para>133 字节文件头包。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty, not printable ASCII or does not fit
    /// in the 128-byte header block with its size text.
    /// <para><paramref name="fileName"/> 为空、非可打印 ASCII，或连同长度文本无法放入 128 字节头块。</para></exception>
    public static byte[] EncodeHeader(byte number, string fileName, uint fileSize)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        foreach (var character in fileName)
        {
            if (character is < ' ' or > '~')
            {
                throw new ArgumentException("A Ymodem header file name must be printable ASCII.", nameof(fileName));
            }
        }

        var nameBytes = Encoding.ASCII.GetBytes(fileName);
        var sizeBytes = Encoding.ASCII.GetBytes(fileSize.ToString(CultureInfo.InvariantCulture));
        if (nameBytes.Length + 1 + sizeBytes.Length > 128)
        {
            throw new ArgumentException("The Ymodem header file name and size do not fit in 128 bytes.", nameof(fileName));
        }

        var data = new byte[128];
        nameBytes.CopyTo(data, 0);
        sizeBytes.CopyTo(data, nameBytes.Length + 1);
        var packet = new byte[HeaderLength];
        packet[0] = (byte)HisiSebootYmodemControl.Soh;
        packet[1] = number;
        packet[2] = unchecked((byte)~number);
        data.CopyTo(packet, 3);
        WriteCrc(packet, data);
        return packet;
    }

    /// <summary>
    /// Encodes a zero-filled 133-byte end-of-transfer header.
    /// <para>编码全零填充的 133 字节传输结束头。</para>
    /// </summary>
    /// <param name="number">The packet sequence number, zero by convention. <para>包序号，约定为零。</para></param>
    /// <returns>The 133-byte zero header packet. <para>133 字节零文件头包。</para></returns>
    public static byte[] EncodeZeroHeader(byte number = 0)
    {
        var packet = new byte[HeaderLength];
        packet[0] = (byte)HisiSebootYmodemControl.Soh;
        packet[1] = number;
        packet[2] = unchecked((byte)~number);
        var data = new byte[128];
        WriteCrc(packet, data);
        return packet;
    }

    /// <summary>
    /// Encodes one Ymodem data packet, zero-padding the data to the packet size.
    /// <para>编码一个 Ymodem 数据包，将数据补零到包大小。</para>
    /// </summary>
    /// <param name="number">The packet sequence number. <para>包序号。</para></param>
    /// <param name="data">The bytes to send; at most <paramref name="packetSize"/> bytes.
    /// <para>待发送字节；最多 <paramref name="packetSize"/> 字节。</para></param>
    /// <param name="packetSize">The payload size: 128, 1024, 2048, 4096 or 8192.
    /// <para>负载大小：128、1024、2048、4096 或 8192。</para></param>
    /// <returns>The complete data packet. <para>完整数据包。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="packetSize"/> is unsupported or
    /// <paramref name="data"/> is longer than it. <para><paramref name="packetSize"/> 不受支持，或
    /// <paramref name="data"/> 长于该大小。</para></exception>
    public static byte[] EncodeData(byte number, ReadOnlySpan<byte> data, int packetSize)
    {
        var start = GetStartByte(packetSize);
        if (data.Length > packetSize)
        {
            throw new ArgumentOutOfRangeException(nameof(data), data.Length,
                "Ymodem data cannot be longer than the packet size.");
        }

        var packet = new byte[packetSize + 5];
        packet[0] = (byte)start;
        packet[1] = number;
        packet[2] = unchecked((byte)~number);
        var payload = packet.AsSpan(3, packetSize);
        data.CopyTo(payload);
        var crc = Crc16Xmodem.Compute(payload);
        packet[packetSize + 3] = (byte)(crc >> 8);
        packet[packetSize + 4] = (byte)crc;
        return packet;
    }

    /// <summary>
    /// Returns the single end-of-transmission byte.
    /// <para>返回单个传输结束字节。</para>
    /// </summary>
    /// <returns>A one-byte array holding <see cref="HisiSebootYmodemControl.Eot"/>.
    /// <para>仅含 <see cref="HisiSebootYmodemControl.Eot"/> 的一字节数组。</para></returns>
    public static byte[] EncodeEot() => [(byte)HisiSebootYmodemControl.Eot];

    /// <summary>Returns whether a byte is one of the Ymodem control replies.
    /// <para>判断字节是否为 Ymodem 控制回复之一。</para></summary>
    /// <param name="value">The candidate byte. <para>候选字节。</para></param>
    /// <returns><see langword="true"/> for EOT, ACK, NAK, CAN or C. <para>为 EOT、ACK、NAK、CAN 或 C 时为 <see langword="true"/>。</para></returns>
    public static bool IsControlByte(byte value) => value is
        (byte)HisiSebootYmodemControl.Eot or (byte)HisiSebootYmodemControl.Ack or
        (byte)HisiSebootYmodemControl.Nak or (byte)HisiSebootYmodemControl.Can or
        (byte)HisiSebootYmodemControl.CrcRequest;

    /// <summary>
    /// Decodes the first control byte or data packet at the start of a buffer.
    /// <para>解码缓冲区开头的第一个控制字节或数据包。</para>
    /// </summary>
    /// <param name="data">Buffered bytes received from the transport. <para>从传输收到的缓冲字节。</para></param>
    /// <param name="packet">The decoded packet when the call succeeds.
    /// <para>调用成功时解码出的包。</para></param>
    /// <param name="consumed">Bytes consumed from <paramref name="data"/>.
    /// <para>从 <paramref name="data"/> 消耗的字节数。</para></param>
    /// <returns><see langword="true"/> when a complete valid control byte or packet was decoded.
    /// <para>解码出完整有效的控制字节或包时为 <see langword="true"/>。</para></returns>
    public static bool TryDecode(ReadOnlySpan<byte> data, out HisiSebootYmodemPacket? packet, out int consumed)
        => Parse(data, out packet, out consumed) == HisiSebootYmodemParseStatus.Success;

    /// <summary>
    /// Parses a 133-byte header into its ASCII file name and decimal or <c>0x</c> hex byte count.
    /// <para>将 133 字节文件头解析为 ASCII 文件名与十进制或 <c>0x</c> 十六进制字节数。</para>
    /// </summary>
    /// <param name="data">At least 133 bytes whose first packet is the header.
    /// <para>至少 133 字节，其第一个包为文件头。</para></param>
    /// <param name="fileName">The parsed file name. <para>解析出的文件名。</para></param>
    /// <param name="fileSize">The parsed file size. <para>解析出的文件大小。</para></param>
    /// <returns><see langword="true"/> when the packet number complement, CRC, name and size are valid.
    /// <para>包号反码、CRC、文件名与大小均有效时为 <see langword="true"/>。</para></returns>
    public static bool TryParseHeader(ReadOnlySpan<byte> data, out string? fileName, out uint fileSize)
    {
        fileName = null;
        fileSize = 0;
        if (data.Length < HeaderLength || data[0] != (byte)HisiSebootYmodemControl.Soh ||
            (byte)(data[1] + data[2]) != 0xFF)
        {
            return false;
        }

        var block = data.Slice(3, 128);
        var crc = (ushort)((data[131] << 8) | data[132]);
        if (Crc16Xmodem.Compute(block) != crc)
        {
            return false;
        }

        return TryParseHeaderBlock(block, out fileName, out fileSize);
    }

    internal static bool TryParseHeaderBlock(ReadOnlySpan<byte> block, out string? fileName, out uint fileSize)
    {
        fileName = null;
        fileSize = 0;
        if (block.Length != 128)
        {
            return false;
        }

        var nameEnd = block.IndexOf((byte)0);
        if (nameEnd <= 0)
        {
            return false;
        }

        var nameBytes = block[..nameEnd];
        foreach (var value in nameBytes)
        {
            if (value is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        var remainder = block[(nameEnd + 1)..];
        var sizeEnd = remainder.IndexOf((byte)0);
        var sizeBytes = sizeEnd < 0 ? remainder : remainder[..sizeEnd];
        if (sizeBytes.IsEmpty)
        {
            return false;
        }

        foreach (var value in sizeBytes)
        {
            if (value is < 0x20 or > 0x7E)
            {
                return false;
            }
        }

        var sizeText = Encoding.ASCII.GetString(sizeBytes);
        var parsed = sizeText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.TryParse(sizeText.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out fileSize)
            : uint.TryParse(sizeText, NumberStyles.None, CultureInfo.InvariantCulture, out fileSize);
        if (!parsed)
        {
            return false;
        }

        fileName = Encoding.ASCII.GetString(nameBytes);
        return true;
    }

    internal enum HisiSebootYmodemParseStatus
    {
        Incomplete,
        Invalid,
        Success,
    }

    internal static HisiSebootYmodemParseStatus Parse(ReadOnlySpan<byte> data, out HisiSebootYmodemPacket? packet,
        out int consumed)
    {
        packet = null;
        consumed = 0;
        if (data.IsEmpty)
        {
            return HisiSebootYmodemParseStatus.Incomplete;
        }

        var first = data[0];
        if (IsControlByte(first))
        {
            packet = new HisiSebootYmodemPacket((HisiSebootYmodemControl)first, 0, []);
            consumed = 1;
            return HisiSebootYmodemParseStatus.Success;
        }

        var dataLength = GetDataLength(first);
        if (dataLength == 0)
        {
            consumed = 1;
            return HisiSebootYmodemParseStatus.Invalid;
        }

        var total = dataLength + 5;
        if (data.Length < total)
        {
            return HisiSebootYmodemParseStatus.Incomplete;
        }

        consumed = total;
        if ((byte)(data[1] + data[2]) != 0xFF)
        {
            return HisiSebootYmodemParseStatus.Invalid;
        }

        var payload = data.Slice(3, dataLength);
        var crc = (ushort)((data[3 + dataLength] << 8) | data[4 + dataLength]);
        if (Crc16Xmodem.Compute(payload) != crc)
        {
            return HisiSebootYmodemParseStatus.Invalid;
        }

        packet = new HisiSebootYmodemPacket((HisiSebootYmodemControl)first, data[1], payload.ToArray());
        return HisiSebootYmodemParseStatus.Success;
    }

    private static void WriteCrc(byte[] packet, ReadOnlySpan<byte> data)
    {
        var crc = Crc16Xmodem.Compute(data);
        packet[HeaderLength - 2] = (byte)(crc >> 8);
        packet[HeaderLength - 1] = (byte)crc;
    }
}