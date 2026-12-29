using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal readonly record struct IpOverUsbHandshake(
    Guid PartnerGuid,
    uint Version,
    uint PartnerTransferBuffers,
    uint PartnerTransferBufferSize,
    uint ConnectionBuffers,
    uint ConnectionBufferSize)
{
    /// <summary>Size in bytes of the encoded handshake payload. <para>编码后的握手负载字节数。</para></summary>
    public const int PayloadSize = IpOverUsbConstants.HandshakePayloadSize;

    /// <summary>
    /// Creates the PC-side handshake: version 1, 4 partner transfer buffers of
    /// 65535 bytes, 16 connection buffers of 16000 bytes.
    /// <para>创建PC 侧握手：版本 1、4 个 65535 字节的伙伴传输缓冲区、16 个 16000 字节的连接缓冲区。</para>
    /// </summary>
    /// <param name="partnerGuid">The partner GUID to advertise. <para>要宣告的伙伴 GUID。</para></param>
    /// <returns>The PC-side handshake. <para>PC 侧握手。</para></returns>
    public static IpOverUsbHandshake CreateDefault(Guid partnerGuid) => new(
        partnerGuid,
        IpOverUsbConstants.HandshakeVersion,
        IpOverUsbConstants.PartnerTransferBuffers,
        IpOverUsbConstants.PartnerTransferBufferSize,
        IpOverUsbConstants.ConnectionBuffers,
        IpOverUsbConstants.ConnectionBufferSize);

    /// <summary>
    /// Encodes the handshake into its 36-byte payload.
    /// <para>把握手编码为 36 字节负载。</para>
    /// </summary>
    /// <returns>The 36-byte payload. <para>36 字节负载。</para></returns>
    public byte[] ToPayload()
    {
        var payload = new byte[PayloadSize];
        PartnerGuid.ToByteArray().CopyTo(payload, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16), Version);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20), PartnerTransferBuffers);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(24), PartnerTransferBufferSize);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28), ConnectionBuffers);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32), ConnectionBufferSize);
        return payload;
    }

    /// <summary>
    /// Decodes a 36-byte handshake payload. The version is preserved rather than rejected so a caller can decide
    /// which versions it supports.
    /// <para>解码 36 字节握手负载。版本被保留而不直接拒绝，由调用方决定支持的版本。</para>
    /// </summary>
    /// <param name="payload">Exactly 36 payload bytes. <para>恰好 36 字节的负载。</para></param>
    /// <returns>The decoded handshake. <para>解码后的握手。</para></returns>
    /// <exception cref="InvalidDataException">The payload is not exactly 36 bytes. <para>负载不是恰好 36 字节。</para></exception>
    public static IpOverUsbHandshake Parse(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != PayloadSize)
        {
            throw new InvalidDataException(
                $"An IpOverUsb handshake payload is exactly {PayloadSize} bytes; {payload.Length} were supplied.");
        }

        return new IpOverUsbHandshake(
            new Guid(payload[..16]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[16..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[20..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[24..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[28..]),
            BinaryPrimitives.ReadUInt32LittleEndian(payload[32..]));
    }

    /// <summary>
    /// Computes the connection buffer size the PC must use after this handshake:
    /// <c>min(ConnectionBufferSize, 16000, min(PartnerTransferBufferSize, 65535) - 18)</c>. The 18 bytes are one
    /// 9-byte transfer header plus one 9-byte command header.
    /// <para>按此握手计算 PC 必须使用的连接缓冲区大小：<c>min(ConnectionBufferSize, 16000, min(PartnerTransferBufferSize, 65535) - 18)</c>。
    /// 其中 18 字节为一个 9 字节传输头加一个 9 字节命令头。</para>
    /// </summary>
    /// <returns>The negotiated connection buffer size in bytes. <para>协商得到的连接缓冲区字节数。</para></returns>
    /// <exception cref="InvalidDataException">The advertised values leave no room for stream data in one transfer. <para>宣告值使单个传输没有空间承载流数据。</para></exception>
    public int ComputeConnectionBufferSize()
    {
        long partnerBuffer = Math.Min((long)PartnerTransferBufferSize, IpOverUsbConstants.PartnerTransferBufferSize);
        long size = Math.Min((long)ConnectionBufferSize, IpOverUsbConstants.MaxConnectionBufferSize);
        size = Math.Min(size, partnerBuffer - IpOverUsbConstants.TransferCommandOverhead);
        if (size <= 0)
        {
            throw new InvalidDataException(
                $"The partner handshake yields a non-positive connection buffer size ({size} bytes; connection buffer size {ConnectionBufferSize}, partner transfer buffer size {PartnerTransferBufferSize}).");
        }

        return (int)size;
    }
}