using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Comm.Protocols.Diag;

/// <summary>
/// Encodes and decodes the DIAG subsystem dispatch envelope wrapping every EFS2 operation.
/// <para>承载全部 EFS2 操作的 DIAG 子系统分发包络的编解码。</para>
/// </summary>
public static class DiagSubsysPacket
{
    internal static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>
    /// Encodes a subsystem dispatch request: command byte, subsystem id, subsystem command.
    /// <para>编码子系统分发请求：命令字节、子系统号、子系统命令。</para>
    /// </summary>
    /// <param name="subsystemId">The subsystem identifier. <para>子系统标识。</para></param>
    /// <param name="subsystemCommand">The subsystem command (EFS2 opcode).
    /// <para>子系统命令（EFS2 操作码）。</para></param>
    /// <param name="body">The operation body after the dispatch header.
    /// <para>分发头之后的操作体。</para></param>
    /// <returns>The full request payload starting with the 0x4B command byte.
    /// <para>以 0x4B 命令字节开头的完整请求负载。</para></returns>
    public static byte[] EncodeRequest(ushort subsystemId, ushort subsystemCommand, ReadOnlySpan<byte> body)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(subsystemId, (ushort)byte.MaxValue);
        var payload = new byte[checked(4 + body.Length)];
        payload[0] = DiagConstants.SubsysDispatchRequest;
        payload[1] = (byte)subsystemId;
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), subsystemCommand);
        body.CopyTo(payload.AsSpan(4));
        return payload;
    }

    /// <summary>
    /// Decodes a subsystem dispatch response: the payload starts at the 0x4B command byte.
    /// <para>解码子系统分发响应：负载从 0x4B 命令字节开始。</para>
    /// </summary>
    /// <param name="payload">The payload starting at the command byte.
    /// <para>从命令字节开始的负载。</para></param>
    /// <returns>The subsystem id, subsystem command and body.
    /// <para>子系统号、子系统命令与操作体。</para></returns>
    /// <exception cref="InvalidDataException">The payload is shorter than the dispatch header or
    /// carries a foreign command byte. <para>负载短于分发头或命令字节不符。</para></exception>
    public static (ushort SubsystemId, ushort SubsystemCommand, byte[] Body) DecodeResponse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 4 || payload[0] != DiagConstants.SubsysDispatchResponse)
        {
            throw new InvalidDataException("The response is not a subsystem dispatch reply.");
        }

        return (payload[1], BinaryPrimitives.ReadUInt16LittleEndian(payload[2..]), payload[4..].ToArray());
    }

    /// <summary>
    /// Encodes an EFS2 string argument: UTF-8 with a trailing NUL.
    /// <para>编码 EFS2 字符串参数：UTF-8 编码并以 NUL 结尾。</para>
    /// </summary>
    /// <param name="value">The path or name to encode. <para>待编码的路径或名称。</para></param>
    /// <returns>The encoded argument. <para>编码后的参数。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The encoded form exceeds the path limit.
    /// <para>编码结果超出路径上限。</para></exception>
    public static byte[] EncodeEfsString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0'))
        {
            throw new ArgumentException("An EFS string cannot contain NUL.", nameof(value));
        }

        var length = StrictUtf8.GetByteCount(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(length, DiagConstants.MaxEfsPathBytes, nameof(value));
        var bytes = new byte[length + 1];
        StrictUtf8.GetBytes(value, bytes);
        return bytes;
    }
}

/// <summary>
/// Represents the 32-bit errno at the command-specific offset in an EFS2 reply.
/// <para>表示 EFS2 应答中位于命令指定偏移的 32 位错误码。</para>
/// </summary>
public readonly record struct Efs2ResultHeader(uint Error)
{
    /// <summary>
    /// Decodes the 4-byte errno field.
    /// <para>解码 4 字节错误码字段。</para>
    /// </summary>
    /// <param name="body">The reply body. <para>应答体。</para></param>
    /// <returns>The decoded header. <para>解码后的头。</para></returns>
    /// <exception cref="InvalidDataException">The body is shorter than 4 bytes.
    /// <para>应答体短于 4 字节。</para></exception>
    public static Efs2ResultHeader Decode(ReadOnlySpan<byte> body)
    {
        if (body.Length < 4)
        {
            throw new InvalidDataException("The EFS2 reply is shorter than its result header.");
        }

        return new Efs2ResultHeader(BinaryPrimitives.ReadUInt32LittleEndian(body));
    }

    /// <summary>
    /// Whether the operation reported success.
    /// <para>操作是否报告成功。</para>
    /// </summary>
    public bool Succeeded => Error == 0;
}