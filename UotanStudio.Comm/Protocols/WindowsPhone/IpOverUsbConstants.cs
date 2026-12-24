namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Wire constants of the Windows Phone IpOverUsb transport over USB: the 9-byte transfer and command
/// headers, the 512-byte zero-length-packet padding rule, the command numbers, the stream-id bit and the
/// handshake defaults.
/// <para>Windows Phone IpOverUsb USB 传输的线格式常量：9 字节传输头与命令头、512 字节零长度包填充规则、
/// 命令号、流 ID 位与握手默认值。</para>
/// </summary>
internal static class IpOverUsbConstants
{
    /// <summary>Size in bytes of the transfer header: length, CRC-32, sequence. <para>传输头字节数：长度、CRC-32、序号。</para></summary>
    public const int TransferHeaderSize = 9;

    /// <summary>Size in bytes of the command header: length, command number, tag. <para>命令头字节数：长度、命令号、标签。</para></summary>
    public const int CommandHeaderSize = 9;

    /// <summary>Alignment whose exact multiple makes the sender append one zero pad byte. <para>发送方恰好达到该对齐倍数时追加一个零填充字节。</para></summary>
    public const int PadAlignment = 512;

    /// <summary>The only pad byte the transport accepts after a transfer whose length is a multiple of 512. <para>传输长度是 512 的倍数时传输层唯一接受的填充字节。</para></summary>
    public const byte PadByte = 0;

    /// <summary>Largest transfer length the phone's partner buffer accepts; the reference uses 65535 bytes. <para>手机伙伴缓冲区接受的最大长度；参考实现为 65535 字节。</para></summary>
    public const int MaxTransferLength = 65535;

    /// <summary>Largest single command payload that fits into one transfer. <para>单条命令能装入一个传输的最大负载。</para></summary>
    public const int MaxCommandPayloadLength = MaxTransferLength - TransferHeaderSize - CommandHeaderSize;

    /// <summary>Bit 31 is set on host-opened stream ids in both directions; the phone clears it on replies. <para>主机打开的流 ID 在两个方向上均置位 bit 31；手机应答时清除该位。</para></summary>
    public const uint StreamIdFlipMask = 0x80000000;

    /// <summary>Number of commands whose order starts at 1. <para>命令号起始值。</para></summary>
    public const byte FirstCommandNumber = 1;

    /// <summary>Opens a stream. <para>打开流。</para></summary>
    public const byte CmdOpenStream = 1;

    /// <summary>Carries stream data. <para>承载流数据。</para></summary>
    public const byte CmdData = 2;

    /// <summary>Closes a stream. <para>关闭流。</para></summary>
    public const byte CmdCloseStream = 3;

    /// <summary>Marks the sender's writer side of a stream as shut down. <para>标记发送方已关闭该流的写端。</para></summary>
    public const byte CmdWriterShutdown = 4;

    /// <summary>Acknowledges delivered stream data for flow control. <para>确认流数据已交付，用于流控。</para></summary>
    public const byte CmdDataDelivered = 5;

    /// <summary>Acknowledges a reliable transfer; the tag carries the transfer sequence. <para>确认可靠传输；标签携带传输序号。</para></summary>
    public const byte CmdAck = 6;

    /// <summary>Carries the 36-byte partner handshake. <para>承载 36 字节伙伴握手。</para></summary>
    public const byte CmdHandshake = 7;

    /// <summary>Handshake tag of a request. <para>握手请求标签。</para></summary>
    public const uint HandshakeTagRequest = 0;

    /// <summary>Handshake tag of a reply. <para>握手应答标签。</para></summary>
    public const uint HandshakeTagReply = 1;

    /// <summary>Size in bytes of the handshake payload. <para>握手负载字节数。</para></summary>
    public const int HandshakePayloadSize = 36;

    /// <summary>Protocol version written into the handshake payload. <para>写入握手负载的协议版本。</para></summary>
    public const uint HandshakeVersion = 1;

    /// <summary>Partner transfer buffers advertised by the PC. <para>PC 宣告的伙伴传输缓冲区数量。</para></summary>
    public const uint PartnerTransferBuffers = 4;

    /// <summary>Partner transfer buffer size advertised by the PC. <para>PC 宣告的伙伴传输缓冲区大小。</para></summary>
    public const uint PartnerTransferBufferSize = 65535;

    /// <summary>Connection buffers advertised by the PC. <para>PC 宣告的连接缓冲区数量。</para></summary>
    public const uint ConnectionBuffers = 16;

    /// <summary>Connection buffer size advertised by the PC. <para>PC 宣告的连接缓冲区大小。</para></summary>
    public const uint ConnectionBufferSize = 16000;

    /// <summary>Bytes reserved by one transfer header plus one command header; subtracted from the partner buffer budget. <para>一个传输头加一个命令头预留的字节数；从伙伴缓冲区预算中扣除。</para></summary>
    public const int TransferCommandOverhead = TransferHeaderSize + CommandHeaderSize;

    /// <summary>Cap applied to the negotiated connection buffer size, matching the PC handshake value. <para>协商连接缓冲区大小的上限，与 PC 握手值一致。</para></summary>
    public const int MaxConnectionBufferSize = 16000;

    /// <summary>
    /// Flips bit 31 of a stream id. Host-to-phone commands carry the bit set and the phone answers with it cleared,
    /// so one xor maps a tag from either side to the other side's convention.
    /// <para>翻转流 ID 的 bit 31。主机发往手机的命令置位该位，手机应答时清除它，因此一次异或即可把任一方向的标签
    /// 映射到对端的约定。</para>
    /// </summary>
    /// <param name="tag">Stream id or tag received from the peer. <para>从对端收到的流 ID 或标签。</para></param>
    /// <returns>The stream id in the other side's convention. <para>对端约定下的流 ID。</para></returns>
    public static uint FlipStreamId(uint tag) => tag ^ StreamIdFlipMask;
}