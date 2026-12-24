using System.Buffers.Binary;
using System.Text;
using UotanStudio.Hash.Sums;

namespace UotanStudio.Comm.Protocols.Hdc;

/// <summary>Device-side framing and SerialStruct protobuf encoding, distinct from host channels.</summary>
internal static class HdcDaemonCodec
{
    /// <summary>Maximum accepted serialized metadata length. <para>接受的最大序列化元数据长度。</para></summary>
    public const int MaximumMetadataSize = 1024;

    /// <summary>Encodes the PayloadHead and PayloadProtect structures of the HDC daemon wire format. <para>编码 HDC 守护进程线上格式的 PayloadHead 与 PayloadProtect 结构。</para></summary>
    public static byte[] Encode(HdcMessage message)
    {
        var payload = message.Payload ?? [];
        if (payload.Length > HdcConstants.MaxPayloadSize) throw new InvalidDataException("HDC payload exceeds limit.");
        Span<byte> metadata = stackalloc byte[32];
        var metadataLength = WriteMetadata(metadata, message.ChannelId, (uint)message.Command);
        var packet = new byte[checked(11 + metadataLength + payload.Length)];
        packet[0] = (byte)'H'; packet[1] = (byte)'W'; packet[4] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(5), (ushort)metadataLength);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(7), (uint)payload.Length);
        metadata[..metadataLength].CopyTo(packet.AsSpan(11));
        payload.CopyTo(packet, 11 + metadataLength);
        return packet;
    }

    private static int WriteMetadata(Span<byte> destination, uint channelId, uint command)
    {
        var offset = WriteNumber(destination, 0, 1, channelId);
        offset = WriteNumber(destination, offset, 2, command);
        offset = WriteNumber(destination, offset, 3, 0);
        return WriteNumber(destination, offset, 4, 9);
    }

    internal static int WriteNumber(Span<byte> destination, int offset, uint field, ulong value)
    {
        offset = WriteVarint(destination, offset, (ulong)field << 3);
        return WriteVarint(destination, offset, value);
    }

    private static int WriteVarint(Span<byte> destination, int offset, ulong value)
    {
        while (value >= 128)
        {
            destination[offset++] = (byte)(value | 128);
            value >>= 7;
        }

        destination[offset++] = (byte)value;
        return offset;
    }

    /// <summary>Validates a fixed daemon header before allocating its body. <para>在分配报文体之前校验定长的守护进程头部。</para></summary>
    public static (int Metadata, int Payload) ReadHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length != 11 || header[0] != 'H' || header[1] != 'W' || header[2] != 0 || header[3] != 0 || header[4] != 1)
            throw new InvalidDataException("Invalid or unsupported HDC daemon header.");
        var metadata = BinaryPrimitives.ReadUInt16BigEndian(header[5..]);
        var payload = BinaryPrimitives.ReadUInt32BigEndian(header[7..]);
        if (metadata is 0 or > MaximumMetadataSize || payload > HdcConstants.MaxPayloadSize)
            throw new InvalidDataException("HDC daemon frame exceeds limits.");
        return (metadata, (int)payload);
    }

    /// <summary>Decodes a complete device packet and checks its verification code and optional checksum. <para>解码完整的设备数据包，并校验其校验码与可选校验和。</para></summary>
    public static HdcMessage Decode(ReadOnlySpan<byte> packet) => packet.Length < 11
        ? throw new InvalidDataException("Truncated HDC packet.")
        : Decode(packet[..11], packet[11..]);

    /// <summary>
    /// Decodes a device packet supplied as its 11-byte header and body segments, so callers reading the
    /// two segments separately never need to concatenate them.
    /// <para>按 11 字节头部与主体两段解码设备包，分段读取的调用方因此无需拼接。</para>
    /// </summary>
    public static HdcMessage Decode(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        if (header.Length != 11) throw new InvalidDataException("Truncated HDC packet.");
        var (metadata, payloadSize) = ReadHeader(header);
        if (body.Length != metadata + payloadSize) throw new InvalidDataException("HDC packet length mismatch.");
        var fields = ReadFields(body[..metadata]);
        var channel = GetNumber(fields, 1); var command = GetNumber(fields, 2);
        var checksum = GetNumber(fields, 3);
        if (GetNumber(fields, 4) != 9 || channel > uint.MaxValue || command > ushort.MaxValue || checksum > 255)
            throw new InvalidDataException("Invalid HDC protection metadata.");
        var payload = body[metadata..];
        if (checksum != 0 && checksum != (uint)Checksum8(payload))
            throw new InvalidDataException("HDC payload checksum mismatch.");
        return new((HdcCommand)command, (uint)channel, 0, payload.ToArray());
    }

    private static int Checksum8(ReadOnlySpan<byte> data) => ByteSum8.Compute(data);

    /// <summary>Serializes a daemon authentication handshake. The auth state is not a signing algorithm. <para>序列化守护进程认证握手。认证状态不是签名算法。</para></summary>
    public static byte[] Handshake(byte authState, uint sessionId, string connectKey, ReadOnlySpan<byte> buffer, string version)
    {
        using var output = new MemoryStream();
        Bytes(output, 1, Encoding.UTF8.GetBytes(HdcConstants.HandshakeMessage));
        Number(output, 2, authState); Number(output, 3, sessionId);
        Bytes(output, 4, Encoding.UTF8.GetBytes(connectKey)); Bytes(output, 5, buffer);
        Bytes(output, 6, Encoding.UTF8.GetBytes(version));
        return output.ToArray();
    }

    /// <summary>
    /// Serializes the <c>HeartbeatMsg</c> payload: the varint counter and the empty reserved string field
    /// that the vendor serializer always emits.
    /// <para>序列化 <c>HeartbeatMsg</c> 负载：varint 计数与 vendor 序列化器始终输出的空保留字符串字段。</para>
    /// </summary>
    /// <param name="count">Heartbeat counter sent to the peer. <para>发送给对端的心跳计数。</para></param>
    /// <returns>The encoded heartbeat payload. <para>编码后的心跳负载。</para></returns>
    public static byte[] Heartbeat(ulong count)
    {
        Span<byte> buffer = stackalloc byte[16];
        var length = WriteNumber(buffer, 0, 1, count);
        buffer[length++] = 0x12;
        buffer[length++] = 0;
        return buffer[..length].ToArray();
    }

    /// <summary>Parses bounded protobuf handshake fields. <para>解析有界的 protobuf 握手字段。</para></summary>
    public static (byte State, uint SessionId, byte[] Buffer, string Version) ReadHandshake(ReadOnlySpan<byte> payload)
    {
        var fields = ReadFields(payload);
        if (Encoding.UTF8.GetString(GetBytes(fields, 1)) != HdcConstants.HandshakeMessage)
            throw new InvalidDataException("Invalid HDC handshake banner.");
        var state = GetNumber(fields, 2); var session = GetNumber(fields, 3);
        if (state > 255 || session > uint.MaxValue) throw new InvalidDataException("Invalid HDC handshake identity.");
        return ((byte)state, (uint)session, GetBytes(fields, 5), Encoding.UTF8.GetString(GetBytes(fields, 6)));
    }

    private static void Varint(Stream output, ulong value)
    {
        while (value >= 128) { output.WriteByte((byte)(value | 128)); value >>= 7; }
        output.WriteByte((byte)value);
    }
    internal static void Number(Stream output, uint field, ulong value) { Varint(output, field << 3); Varint(output, value); }
    internal static void Bytes(Stream output, uint field, ReadOnlySpan<byte> value)
    {
        Varint(output, (field << 3) | 2); Varint(output, (uint)value.Length); output.Write(value);
    }
    private static ulong Varint(ReadOnlySpan<byte> input, ref int offset)
    {
        ulong value = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            if (offset >= input.Length) throw new InvalidDataException("Truncated HDC varint.");
            var next = input[offset++];
            if (shift == 63 && next > 1) throw new InvalidDataException("Overflowing HDC varint.");
            value |= (ulong)(next & 127) << shift;
            if (next < 128) return value;
        }
        throw new InvalidDataException("Overflowing HDC varint.");
    }
    internal static Dictionary<uint, (ulong Number, byte[]? Bytes)> ReadFields(ReadOnlySpan<byte> input, bool allowPadding = false)
    {
        if (input.Length > HdcConstants.MaxPayloadSize) throw new InvalidDataException("HDC structure exceeds limit.");
        Dictionary<uint, (ulong Number, byte[]? Bytes)> fields = new(8);
        var offset = 0;
        while (offset < input.Length)
        {
            var key = Varint(input, ref offset);
            if (allowPadding && key == 0) break;
            if (key >> 3 is 0 or > 536870911 || fields.Count >= 64) throw new InvalidDataException("Invalid HDC field tag.");
            var tag = (uint)(key >> 3);
            switch (key & 7)
            {
                case 0: fields[tag] = (Varint(input, ref offset), null); break;
                case 2:
                    var length = Varint(input, ref offset);
                    if (length > (ulong)(input.Length - offset)) throw new InvalidDataException("Truncated HDC field.");
                    fields[tag] = (0, input.Slice(offset, (int)length).ToArray()); offset += (int)length; break;
                case 1:
                case 5:
                    var skip = (key & 7) == 1 ? 8 : 4;
                    if (input.Length - offset < skip) throw new InvalidDataException("Truncated HDC fixed field.");
                    offset += skip; break;
                default: throw new InvalidDataException("Unsupported HDC field wire type.");
            }
        }
        return fields;
    }
    internal static ulong GetNumber(Dictionary<uint, (ulong Number, byte[]? Bytes)> fields, uint tag)
        => fields.TryGetValue(tag, out var field) && field.Bytes is null ? field.Number : throw new InvalidDataException("Missing HDC integer field.");
    internal static byte[] GetBytes(Dictionary<uint, (ulong Number, byte[]? Bytes)> fields, uint tag)
        => fields.TryGetValue(tag, out var field) && field.Bytes is { } bytes ? bytes : [];
}