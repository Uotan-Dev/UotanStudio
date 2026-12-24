using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// Byte-exact builders and parsers of the Amlogic WorldCup control payloads: the identify answer, the
/// <c>WR_LARGE_MEM</c> header, the jump command, the textual command buffer, the media control packet and the
/// AMLC handshake packets.
/// <para>Amlogic WorldCup 控制负载的逐字节构造与解析：身份应答、<c>WR_LARGE_MEM</c> 头、跳转命令、文本命令缓冲区、
/// 媒体控制包与 AMLC 握手包。</para>
/// </summary>
internal static class AmlogicFrames
{
    /// <summary>
    /// Parses the <c>IDENTIFY_HOST</c> answer. The first four bytes are the firmware and stage tuple; byte 4 marks a
    /// password-protected chip and byte 5 reports whether the password check passed; bytes 6 and 7 carry page-map
    /// support.
    /// <para>解析 <c>IDENTIFY_HOST</c> 应答。前四字节是固件与阶段元组；第 4 字节标记受密码保护的芯片，第 5 字节报告口令
    /// 校验是否通过；第 6、7 字节携带页表支持信息。</para>
    /// </summary>
    /// <param name="source">Answer bytes, at least four. <para>应答字节，至少四个。</para></param>
    /// <returns>The parsed tuple. <para>解析出的元组。</para></returns>
    /// <exception cref="AmlogicProtocolException">The answer is shorter than the four-byte tuple.
    /// <para>应答短于四字节元组。</para></exception>
    public static AmlogicIdentify ParseIdentify(ReadOnlySpan<byte> source)
    {
        if (source.Length < 4)
        {
            throw new AmlogicProtocolException(
                $"The identify answer carries {source.Length} bytes; at least 4 are required.");
        }

        return new AmlogicIdentify(source[0], source[1], source[2], source[3],
            source.Length > 4 && source[4] == 1);
    }

    /// <summary>
    /// Splits a raw address into the <c>wValue</c>/<c>wIndex</c> halves the vendor requests address memory with.
    /// <para>把裸地址拆成厂商请求寻址内存所用的 <c>wValue</c>/<c>wIndex</c> 两半。</para>
    /// </summary>
    /// <param name="address">The raw address. <para>裸地址。</para></param>
    /// <param name="value">Receives the high 16 bits. <para>接收高 16 位。</para></param>
    /// <param name="index">Receives the low 16 bits. <para>接收低 16 位。</para></param>
    public static void SplitAddress(uint address, out ushort value, out ushort index)
    {
        value = (ushort)(address >> 16);
        index = (ushort)(address & 0xFFFF);
    }

    /// <summary>
    /// Writes the 16-byte <c>WR_LARGE_MEM</c> header: destination address, piece size, piece checksum and sequence.
    /// <para>写入 16 字节 <c>WR_LARGE_MEM</c> 头：目标地址、片段大小、片段校验和与序号。</para>
    /// </summary>
    /// <param name="destination">Destination span of at least 16 bytes. <para>至少 16 字节的目标跨度。</para></param>
    /// <param name="address">Destination address of the piece. <para>片段的目标地址。</para></param>
    /// <param name="size">Piece size in bytes. <para>片段字节数。</para></param>
    /// <param name="checksum">16-bit one's-complement checksum of the piece. <para>片段的 16 位一补数校验和。</para></param>
    /// <param name="sequence">Sequence number of the control transfer. <para>控制传输的序号。</para></param>
    public static void WriteLargeMemHeader(Span<byte> destination, uint address, uint size, ushort checksum,
        uint sequence)
    {
        var header = destination[..16];
        BinaryPrimitives.WriteUInt32LittleEndian(header, address);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], size);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], checksum);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], sequence);
    }

    /// <summary>
    /// Builds the four-byte payload of a <c>RUN_IN_ADDR</c> transfer: the little-endian address with
    /// <see cref="AmlogicConstants.KeepPowerOnFlag"/> ORed in, without which the device powers its PHY down after
    /// the jump and disappears from the bus.
    /// <para>构造 <c>RUN_IN_ADDR</c> 传输的四字节负载：小端地址按位或上 <see cref="AmlogicConstants.KeepPowerOnFlag"/>；
    /// 缺少该标志时设备会在跳转后关闭 PHY 并从总线消失。</para>
    /// </summary>
    /// <param name="address">Entry address. <para>入口地址。</para></param>
    /// <returns>The four-byte payload. <para>四字节负载。</para></returns>
    public static byte[] BuildRunInAddress(uint address)
    {
        var payload = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(payload, address | AmlogicConstants.KeepPowerOnFlag);
        return payload;
    }

    /// <summary>
    /// Builds the 68-byte command buffer of a textual command: 64 payload bytes, then the <c>wValue</c> and
    /// <c>wIndex</c> the request carries in its tail.
    /// <para>构造文本命令的 68 字节缓冲区：64 字节负载，随后是请求尾部携带的 <c>wValue</c> 与 <c>wIndex</c>。</para>
    /// </summary>
    /// <param name="text">Command text, truncated to the 64-byte payload window.
    /// <para>命令文本，超出 64 字节负载窗口时截断。</para></param>
    /// <param name="value">Value field placed at offset 64. <para>置于偏移 64 的 value 字段。</para></param>
    /// <param name="index">Index field placed at offset 66. <para>置于偏移 66 的 index 字段。</para></param>
    /// <returns>The command buffer. <para>命令缓冲区。</para></returns>
    public static byte[] BuildCommandBuffer(string text, ushort value, ushort index)
    {
        ArgumentNullException.ThrowIfNull(text);
        var buffer = new byte[AmlogicConstants.CommandBuffer];
        var payload = Encoding.ASCII.GetBytes(text);
        var length = Math.Min(payload.Length, AmlogicConstants.CommandPayload);
        payload.AsSpan(0, length).CopyTo(buffer);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(64), value);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(66), index);
        return buffer;
    }

    /// <summary>
    /// Writes the 32-byte <c>CmdData_WriteMedia</c> control packet of the media channel: retry counter, chunk
    /// length, media sequence, 32-bit media checksum, algorithm selector and bulk acknowledgement length.
    /// <para>写入媒体通道的 32 字节 <c>CmdData_WriteMedia</c> 控制包：重试计数、分块长度、媒体序号、32 位媒体校验和、
    /// 算法选择值与批量应答应长度。</para>
    /// </summary>
    /// <param name="destination">Destination span of at least 32 bytes. <para>至少 32 字节的目标跨度。</para></param>
    /// <param name="retry">Retry attempt the packet belongs to. <para>该包所属的重试次数。</para></param>
    /// <param name="length">Chunk length in bytes. <para>分块字节数。</para></param>
    /// <param name="sequence">Media sequence of the chunk, which advances by 16 per chunk.
    /// <para>分块的媒体序号，每块递增 16。</para></param>
    /// <param name="checksum">32-bit media checksum of the chunk. <para>分块的 32 位媒体校验和。</para></param>
    public static void WriteMediaPacket(Span<byte> destination, uint retry, uint length, uint sequence,
        uint checksum)
    {
        var packet = destination[..AmlogicConstants.MediaPacket];
        packet.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(packet, retry);
        BinaryPrimitives.WriteUInt32LittleEndian(packet[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet[8..], sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(packet[12..], checksum);
        BinaryPrimitives.WriteUInt16LittleEndian(packet[16..], AmlogicConstants.MediaChecksumAddSum);
        BinaryPrimitives.WriteUInt16LittleEndian(packet[18..], AmlogicConstants.MediaBulkAckLength);
    }

    /// <summary>
    /// Builds the 16-byte zero-padded <c>OKAY</c> reply of the AMLC handshake.
    /// <para>构造 AMLC 握手所用的 16 字节零填充 <c>OKAY</c> 应答。</para>
    /// </summary>
    /// <returns>The reply bytes. <para>应答字节。</para></returns>
    public static byte[] BuildHandshakeOkay()
    {
        var reply = new byte[AmlcPacketSize];
        "OKAY"u8.CopyTo(reply);
        return reply;
    }

    /// <summary>
    /// Builds the 512-byte AMLC trailer that closes one handshake command: <c>AMLS</c>, the sequence, the summed
    /// 32-bit media checksum of every chunk, a zero word and a copy of bytes 16 through 512 of the last transferred
    /// chunk, zero-filled when that chunk is shorter.
    /// <para>构造结束一条 AMLC 握手命令的 512 字节尾部：<c>AMLS</c>、序号、各分块 32 位媒体校验和之和、一个零字，
    /// 以及最后传输分块第 16 至 512 字节的拷贝；该分块较短时其余字节补零。</para>
    /// </summary>
    /// <param name="sequence">Sequence the command carried. <para>该命令携带的序号。</para></param>
    /// <param name="checksum">Summed checksum of the transferred chunks. <para>已传输分块的校验和之和。</para></param>
    /// <param name="lastChunk">Bytes of the last chunk the command transferred, which seed the trailer tail.
    /// <para>该命令最后传输的分块字节，用于填充尾部。</para></param>
    /// <returns>The trailer packet. <para>尾部数据包。</para></returns>
    public static byte[] BuildAmlcFinalPacket(uint sequence, uint checksum, ReadOnlySpan<byte> lastChunk)
    {
        var packet = new byte[AmlogicConstants.AmlcFinalPacket];
        "AMLS"u8.CopyTo(packet);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(4), sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(8), checksum);
        var length = Math.Min(lastChunk.Length, AmlogicConstants.AmlcFinalPacket);
        if (length > AmlcPacketSize)
        {
            lastChunk[16..length].CopyTo(packet.AsSpan(16));
        }

        return packet;
    }

    /// <summary>
    /// Decodes a NUL-terminated ASCII reply and trims the padding.
    /// <para>解码以 NUL 结尾的 ASCII 应答并去掉填充。</para>
    /// </summary>
    /// <param name="source">Reply bytes. <para>应答字节。</para></param>
    /// <returns>The trimmed text. <para>去填充后的文本。</para></returns>
    public static string DecodeText(ReadOnlySpan<byte> source)
    {
        var terminator = source.IndexOf((byte)0);
        var text = terminator >= 0 ? source[..terminator] : source;
        return Encoding.ASCII.GetString(text).Trim();
    }

    /// <summary>Reports whether a decoded reply is the success marker. <para>报告解码后的应答是否为成功标记。</para></summary>
    /// <param name="reply">Decoded reply. <para>解码后的应答。</para></param>
    /// <returns><see langword="true"/> for a reply starting with <c>success</c>. <para>应答以 <c>success</c> 开头时为 <see langword="true"/>。</para></returns>
    public static bool IsSuccess(string reply)
        => reply.StartsWith("success", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reports whether a decoded reply is the media channel's completion marker. <para>报告解码后的应答是否为媒体通道的完成标记。</para></summary>
    /// <param name="reply">Decoded reply. <para>解码后的应答。</para></param>
    /// <returns><see langword="true"/> for a reply starting with <c>OK!!</c>. <para>应答以 <c>OK!!</c> 开头时为 <see langword="true"/>。</para></returns>
    public static bool IsMediaComplete(string reply) => reply.StartsWith("OK!!", StringComparison.Ordinal);

    /// <summary>Reports whether a decoded reply is the media channel's busy keep-alive. <para>报告解码后的应答是否为媒体通道的忙保活。</para></summary>
    /// <param name="reply">Decoded reply. <para>解码后的应答。</para></param>
    /// <returns><see langword="true"/> for <c>Continue:32</c>. <para>为 <c>Continue:32</c> 时返回 <see langword="true"/>。</para></returns>
    public static bool IsMediaBusy(string reply) => reply.StartsWith("Continue:32", StringComparison.Ordinal);

    /// <summary>Reports whether a decoded reply is the bulk command channel's busy keep-alive. <para>报告解码后的应答是否为批量命令通道的忙保活。</para></summary>
    /// <param name="reply">Decoded reply. <para>解码后的应答。</para></param>
    /// <returns><see langword="true"/> for <c>Continue:34</c>. <para>为 <c>Continue:34</c> 时返回 <see langword="true"/>。</para></returns>
    public static bool IsBulkBusy(string reply) => reply.StartsWith("Continue:34", StringComparison.Ordinal);

    /// <summary>Reports whether a decoded reply is one of the two busy keep-alives. <para>报告解码后的应答是否为两种忙保活之一。</para></summary>
    /// <param name="reply">Decoded reply. <para>解码后的应答。</para></param>
    /// <returns><see langword="true"/> for <c>Continue:32</c> or <c>Continue:34</c>. <para>为 <c>Continue:32</c> 或 <c>Continue:34</c> 时返回 <see langword="true"/>。</para></returns>
    public static bool IsContinue(string reply) => IsMediaBusy(reply) || IsBulkBusy(reply);

    private const int AmlcPacketSize = 16;
}

/// <summary>
/// Minimal vendor-request surface the Amlogic session needs, so the protocol is testable without a device.
/// <para>Amlogic 会话所需的最小厂商请求面，使协议无需设备即可测试。</para>
/// </summary>
internal interface IAmlogicTransport
{
    /// <summary>Gets the product id the endpoint enumerated with. <para>获取端点枚举时的产品 ID。</para></summary>
    ushort ProductId { get; }

    /// <summary>Sends one vendor OUT control transfer. <para>发送一次厂商 OUT 控制传输。</para></summary>
    /// <param name="request">The <c>bRequest</c> byte. <para><c>bRequest</c> 字节。</para></param>
    /// <param name="value">The <c>wValue</c> field. <para><c>wValue</c> 字段。</para></param>
    /// <param name="index">The <c>wIndex</c> field. <para><c>wIndex</c> 字段。</para></param>
    /// <param name="data">Payload bytes. <para>负载字节。</para></param>
    /// <param name="timeoutMs">Transfer timeout. <para>传输超时。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消本次传输。</para></param>
    /// <returns>Bytes the backend accepted. <para>后端接受的字节数。</para></returns>
    Task<int> ControlOutAsync(byte request, ushort value, ushort index, ReadOnlyMemory<byte> data, int timeoutMs,
        CancellationToken cancellationToken);

    /// <summary>Sends one vendor IN control transfer. <para>发送一次厂商 IN 控制传输。</para></summary>
    /// <param name="request">The <c>bRequest</c> byte. <para><c>bRequest</c> 字节。</para></param>
    /// <param name="value">The <c>wValue</c> field. <para><c>wValue</c> 字段。</para></param>
    /// <param name="index">The <c>wIndex</c> field. <para><c>wIndex</c> 字段。</para></param>
    /// <param name="buffer">Destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="timeoutMs">Transfer timeout. <para>传输超时。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消本次传输。</para></param>
    /// <returns>Bytes the device returned. <para>设备返回的字节数。</para></returns>
    Task<int> ControlInAsync(byte request, ushort value, ushort index, Memory<byte> buffer, int timeoutMs,
        CancellationToken cancellationToken);

    /// <summary>Writes bytes to the bulk OUT endpoint. <para>向批量 OUT 端点写入字节。</para></summary>
    /// <param name="data">Bytes to write. <para>待写入字节。</para></param>
    /// <param name="timeoutMs">Transfer timeout. <para>传输超时。</para></param>
    /// <param name="cancellationToken">Cancels the write. <para>取消本次写入。</para></param>
    /// <returns>Bytes the backend accepted. <para>后端接受的字节数。</para></returns>
    Task<int> BulkWriteAsync(ReadOnlyMemory<byte> data, int timeoutMs, CancellationToken cancellationToken);

    /// <summary>Reads up to one buffer from the bulk IN endpoint. <para>从批量 IN 端点最多读取一个缓冲区。</para></summary>
    /// <param name="buffer">Destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="timeoutMs">Transfer timeout. <para>传输超时。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>Bytes actually received, which may be fewer than requested. <para>实际收到的字节数，可能少于请求量。</para></returns>
    Task<int> BulkReadAsync(Memory<byte> buffer, int timeoutMs, CancellationToken cancellationToken);
}

/// <summary>
/// Transport that can reopen its interface handle between <c>WR_LARGE_MEM</c> controls. The SPL accepts one
/// large-memory control per opened handle, so each 64 KiB piece runs on a fresh handle.
/// <para>能在 <c>WR_LARGE_MEM</c> 控制之间重新打开接口句柄的传输。SPL 每个已打开句柄只接受一次大内存控制，
/// 因此每个 64 KiB 片段都在新句柄上运行。</para>
/// </summary>
internal interface IAmlogicTransportRearm
{
    /// <summary>Reopens the interface handle before the next control can use it.
    /// <para>在下一个控制使用接口句柄前重新打开它。</para></summary>
    /// <param name="cancellationToken">Cancels the reopen. <para>取消重开。</para></param>
    /// <returns>A task that completes after the interface is reopened. <para>接口重新打开后完成的任务。</para></returns>
    Task RearmAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Adapter that runs the Amlogic session over an opened USB device session.
/// <para>把 Amlogic 会话跑在已打开的 USB 设备会话之上的适配器。</para>
/// </summary>
internal sealed class AmlogicUsbTransport(IUsbDeviceSession session) : IAmlogicTransport, IAmlogicTransportRearm
{
    /// <inheritdoc/>
    public ushort ProductId => session.DeviceInfo.ProductId;

    /// <inheritdoc/>
    public async Task<int> ControlOutAsync(byte request, ushort value, ushort index, ReadOnlyMemory<byte> data,
        int timeoutMs, CancellationToken cancellationToken)
    {
        var packet = new UsbSetupPacket
        {
            RequestType = AmlogicConstants.RequestOut,
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)data.Length
        };
        var buffer = data.ToArray();
        return await session.ControlTransferAsync(packet, buffer.Length == 0 ? null : buffer, 0, buffer.Length,
            timeoutMs, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<int> ControlInAsync(byte request, ushort value, ushort index, Memory<byte> buffer,
        int timeoutMs, CancellationToken cancellationToken)
    {
        var packet = new UsbSetupPacket
        {
            RequestType = AmlogicConstants.RequestIn,
            Request = request,
            Value = value,
            Index = index,
            Length = (ushort)buffer.Length
        };
        var destination = new byte[buffer.Length];
        var read = await session.ControlTransferAsync(packet, destination, 0, destination.Length, timeoutMs,
            cancellationToken).ConfigureAwait(false);
        destination.AsSpan(0, Math.Min(read, destination.Length)).CopyTo(buffer.Span);
        return read;
    }

    /// <inheritdoc/>
    public async Task<int> BulkWriteAsync(ReadOnlyMemory<byte> data, int timeoutMs,
        CancellationToken cancellationToken)
    {
        var buffer = data.ToArray();
        var written = await session.WriteAsync(buffer, 0, buffer.Length, timeoutMs, cancellationToken)
            .ConfigureAwait(false);
        return (int)written;
    }

    /// <inheritdoc/>
    public async Task<int> BulkReadAsync(Memory<byte> buffer, int timeoutMs, CancellationToken cancellationToken)
    {
        var destination = new byte[buffer.Length];
        var read = await session.ReadIntoAsync(destination, 0, destination.Length, timeoutMs, cancellationToken)
            .ConfigureAwait(false);
        destination.AsSpan(0, Math.Min(read, destination.Length)).CopyTo(buffer.Span);
        return read;
    }

    /// <inheritdoc/>
    public Task RearmAsync(CancellationToken cancellationToken)
        => session is IUsbDeviceSessionReopenable reopenable
            ? reopenable.ReopenAsync(cancellationToken)
            : Task.CompletedTask;
}
