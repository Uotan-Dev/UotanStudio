using System.Buffers.Binary;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// One Amlogic WorldCup wire session: identify, raw memory load, jump, textual commands, the v2 media channel and
/// the AMLC boot-ROM handshake. Every request passes the stage guard first, reads are bounded, and every exchange
/// is cancellable.
/// <para>一个 Amlogic WorldCup 线路会话：身份识别、裸内存加载、跳转、文本命令、v2 媒体通道与 AMLC boot ROM 握手。
/// 每次请求先经阶段守卫，读取有上限，每次交互都可取消。</para>
/// </summary>
/// <remarks>
/// The device answers are untrusted input: lengths are checked against the buffers that were handed out, text
/// replies are NUL-trimmed before they are compared, and a reply the protocol cannot explain faults the session.
/// A call is never concurrent with another call on the same session; the controller serialises commands per device.
/// <para>设备应答按不可信输入处理：长度按已交出的缓冲区校验，文本应答在比较前按 NUL 截断，协议无法解释的应答会使会话失效。
/// 同一会话上的调用绝不并发；控制器按设备串行化命令。</para>
/// </remarks>
internal sealed class AmlogicSession
{
    /// <summary>Largest raw-memory read this client requests in one call, so a caller cannot ask for an unbounded block.
    /// <para>本客户端单次请求的最大裸内存读取量，使调用方无法请求无界数据块。</para></summary>
    private const int MaximumReadBytes = 4096;

    /// <summary>Largest FIP the AMLC handshake accepts; a typical FIP is below 1 MiB.
    /// <para>AMLC 握手接受的最大 FIP；典型 FIP 小于 1 MiB。</para></summary>
    private const long MaximumFipBytes = 16 * 1024 * 1024;

    /// <summary>Handshake commands one AMLC session may answer before it is reported as looping.
    /// <para>一次 AMLC 会话在上报为循环前允许应答的握手命令数。</para></summary>
    private const int MaximumHandshakeCommands = 64;

    private readonly IAmlogicTransport _transport;
    private AmlogicIdentify? _identify;

    /// <summary>Initializes the session over one transport. <para>在一条传输之上初始化会话。</para></summary>
    /// <param name="transport">Transport the session runs on. <para>会话所使用的传输。</para></param>
    public AmlogicSession(IAmlogicTransport transport) => _transport = transport;

    /// <summary>Gets the identify tuple the last identify exchange returned, or <see langword="null"/> before it ran.
    /// <para>获取最近一次身份交互返回的元组；尚未运行时为 <see langword="null"/>。</para></summary>
    public AmlogicIdentify? Identify => _identify;

    /// <summary>Gets the identified stage, or <see cref="AmlogicBootStage.Unknown"/> before an identify exchange ran.
    /// <para>获取已识别阶段；尚未执行身份交互时为 <see cref="AmlogicBootStage.Unknown"/>。</para></summary>
    public AmlogicBootStage Stage => _identify?.Stage ?? AmlogicBootStage.Unknown;

    /// <summary>
    /// Sends <c>IDENTIFY_HOST</c> and classifies the answer. Every later request depends on the stage this decides,
    /// and the device only answers textual commands after it in the same session.
    /// <para>发送 <c>IDENTIFY_HOST</c> 并分类应答。之后每次请求都依赖这里判定的阶段，且设备在同一会话中只在该交互之后应答文本命令。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The parsed tuple. <para>解析出的元组。</para></returns>
    /// <exception cref="AmlogicProtocolException">The answer is shorter than the four-byte tuple.
    /// <para>应答短于四字节元组。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled. <para>令牌被取消。</para></exception>
    public async Task<AmlogicIdentify> IdentifyAsync(CancellationToken cancellationToken)
    {
        var answer = new byte[8];
        var read = await _transport.ControlInAsync((byte)AmlogicRequest.IdentifyHost, 0, 0, answer,
            AmlogicConstants.IdentifyTimeoutMs, cancellationToken).ConfigureAwait(false);
        if (read < 4)
        {
            throw new AmlogicProtocolException(
                $"The identify exchange returned {read} bytes; the device is not answering the WorldCup protocol.");
        }

        _identify = AmlogicFrames.ParseIdentify(answer.AsSpan(0, read));
        return _identify;
    }

    /// <summary>Reopens the transport handle at the SPL so the next large-memory control gets a fresh handle.
    /// <para>在 SPL 上重新打开传输句柄，使下一次大内存控制使用新句柄。</para></summary>
    /// <param name="cancellationToken">Cancels the reopen. <para>取消重开。</para></param>
    /// <returns>A task that completes after the handle was reopened. <para>句柄重开后完成的任务。</para></returns>
    internal async Task RearmForSplAsync(CancellationToken cancellationToken)
    {
        if (Stage == AmlogicBootStage.Spl && _transport is IAmlogicTransportRearm rearmer)
        {
            await rearmer.RearmAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Streams a boot image into RAM with <c>WR_LARGE_MEM</c>. The payload is split into pieces of at most 64 KiB and
    /// each piece carries its own 16-bit one's-complement checksum; a whole-image checksum stalls the device after the
    /// first 512-byte packet.
    /// <para>用 <c>WR_LARGE_MEM</c> 把引导镜像流入 RAM。负载按不超过 64 KiB 的片段切分，每个片段带自己的 16 位一补数校验和；
    /// 整镜像校验和会让设备在首个 512 字节包之后停住。</para>
    /// </summary>
    /// <param name="address">Destination address in device memory. <para>设备内存中的目标地址。</para></param>
    /// <param name="source">Readable stream positioned at the first payload byte. <para>定位在负载首字节的可读流。</para></param>
    /// <param name="length">Payload byte count to transfer. <para>要传输的负载字节数。</para></param>
    /// <param name="progress">Optional cumulative byte progress. <para>可选的累计字节进度。</para></param>
    /// <param name="cancellationToken">Cancels between pieces and between bulk chunks. <para>在片段之间与批量分块之间取消。</para></param>
    /// <returns>A task that completes when every piece is on the wire. <para>每个片段都上线后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage does not answer the request, or the backend accepted fewer
    /// bytes than sent. <para>阶段不应答该请求，或后端接受的字节少于发送量。</para></exception>
    public async Task WriteLargeMemoryAsync(uint address, Stream source, long length,
        IProgress<long>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.WriteLargeMem);
        var buffer = new byte[AmlogicConstants.LargeMemoryPiece];
        var header = new byte[16];
        var completed = 0L;
        var sequence = 0u;
        var rearmer = Stage == AmlogicBootStage.Spl && _transport is IAmlogicTransportRearm splRearm
            ? splRearm
            : null;
        while (completed < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var piece = (int)Math.Min(AmlogicConstants.LargeMemoryPiece, length - completed);
            await ReadExactlyAsync(source, buffer.AsMemory(0, piece), cancellationToken).ConfigureAwait(false);
            var checksum = AmlogicChecksums.PieceSum(buffer.AsSpan(0, piece));
            AmlogicFrames.WriteLargeMemHeader(header, checked(address + (uint)completed), (uint)piece, checksum,
                sequence);
            var transferSize = Math.Min(AmlogicConstants.LargeMemoryBlock, piece);
            var blocks = (piece + transferSize - 1) / transferSize;
            await _transport.ControlOutAsync((byte)AmlogicRequest.WriteLargeMem,
                (ushort)transferSize, (ushort)blocks, header, AmlogicConstants.ControlTimeoutMs,
                cancellationToken).ConfigureAwait(false);
            for (var sent = 0; sent < piece;)
            {
                var chunk = Math.Min(transferSize, piece - sent);
                var written = await _transport.BulkWriteAsync(buffer.AsMemory(sent, chunk),
                    AmlogicConstants.BulkTimeoutMs, cancellationToken).ConfigureAwait(false);
                if (written != chunk)
                {
                    throw new AmlogicProtocolException(
                        $"The USB backend accepted {written} of {chunk} bytes of a WR_LARGE_MEM chunk.");
                }

                sent += chunk;
            }

            completed += piece;
            sequence++;
            progress?.Report(completed);
            if (rearmer is not null)
            {
                await rearmer.RearmAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Streams <paramref name="length"/> bytes of a media chunk from one stream into the current download target.
    /// Each chunk is acknowledged through the bulk IN status line, and a <c>Continue:32</c> keep-alive is polled a
    /// bounded number of times.
    /// <para>把一条流中的 <paramref name="length"/> 字节作为一个媒体分块流入当前下载目标。每块经批量 IN 状态行确认，
    /// 并对 <c>Continue:32</c> 保活做有界轮询。</para>
    /// </summary>
    /// <param name="source">Readable stream positioned at the first payload byte. <para>定位在负载首字节的可读流。</para></param>
    /// <param name="length">Payload byte count to transfer. <para>要传输的负载字节数。</para></param>
    /// <param name="progress">Optional cumulative byte progress. <para>可选的累计字节进度。</para></param>
    /// <param name="cancellationToken">Cancels between chunks and during busy polling. <para>在分块之间与忙轮询期间取消。</para></param>
    /// <returns>A task that completes when the device acknowledged the last chunk. <para>设备确认最后一块后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">A chunk was not acknowledged after the retry budget, or the stage
    /// does not carry a media channel. <para>分块在重试预算后仍未获确认，或该阶段不提供媒体通道。</para></exception>
    public async Task MediaWriteAsync(Stream source, long length, IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.Download);
        var buffer = new byte[AmlogicConstants.MediaChunk];
        var packet = new byte[AmlogicConstants.MediaPacket];
        var completed = 0L;
        var sequence = 0u;
        while (completed < length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var chunk = (int)Math.Min(AmlogicConstants.MediaChunk, length - completed);
            await ReadExactlyAsync(source, buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
            var checksum = AmlogicChecksums.MediaSum(buffer.AsSpan(0, chunk));
            await WriteMediaChunkAsync(packet, buffer.AsMemory(0, chunk), checksum, sequence, cancellationToken)
                .ConfigureAwait(false);
            completed += chunk;
            sequence = checked(sequence + AmlogicConstants.MediaSequenceStep);
            progress?.Report(completed);
        }
    }

    /// <summary>
    /// Runs the AMLC boot-ROM handshake: the device asks for one blob of the FIP through an 18-byte CBW, the client
    /// answers <c>OKAY</c> and streams 64 KiB chunks, and the handshake ends with the <c>AMLS</c> trailer carrying the
    /// sequence and the summed checksum.
    /// <para>运行 AMLC boot ROM 握手：设备经 18 字节 CBW 索取 FIP 的一段，客户端答复 <c>OKAY</c> 并流式发送 64 KiB 分块，
    /// 最后以携带序号与校验和之和的 <c>AMLS</c> 尾部结束。</para>
    /// </summary>
    /// <param name="fip">Seekable stream over the DDR and U-Boot FIP. <para>DDR 与 U-Boot FIP 的可寻址流。</para></param>
    /// <param name="cancellationToken">Cancels between chunks and between handshake commands. <para>在分块之间与握手命令之间取消。</para></param>
    /// <returns>A task that completes when the boot ROM reports BL2 END. <para>boot ROM 上报 BL2 结束时完成的任务。</para></returns>
    /// <exception cref="AmlogicStageTransitionException">The stage reported an error code or a short packet.
    /// <para>阶段上报错误码或短包。</para></exception>
    /// <exception cref="AmlogicProtocolException">The stage does not answer the AMLC requests. <para>阶段不应答 AMLC 请求。</para></exception>
    public async Task AmlcBootAsync(Stream fip, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fip);
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.AmlcStart);
        if (fip.CanSeek && fip.Length > MaximumFipBytes)
        {
            throw new AmlogicProtocolException(
                $"The boot FIP is {fip.Length} bytes, above the {MaximumFipBytes}-byte handshake limit.");
        }

        var buffer = new byte[AmlogicConstants.LargeMemoryPiece];
        var cbw = new byte[AmlogicConstants.CommandReplyBytes];
        var csw = new byte[AmlogicConstants.AmlcPacket];
        var okay = AmlogicFrames.BuildHandshakeOkay();
        for (var command = 0; command < MaximumHandshakeCommands; command++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _transport.ControlOutAsync((byte)AmlogicRequest.AmlcStart, 0x0200, 0, ReadOnlyMemory<byte>.Empty,
                AmlogicConstants.ControlTimeoutMs, cancellationToken).ConfigureAwait(false);
            var read = await _transport.BulkReadAsync(cbw, AmlogicConstants.BulkTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            if (read < 18)
            {
                throw new AmlogicStageTransitionException(
                    $"The AMLC handshake returned a {read}-byte CBW; the gadget stopped answering.", Stage);
            }

            var requestType = cbw[17];
            if (requestType == 1)
            {
                await WriteOkayAsync(okay, "the BL2 end reply", cancellationToken).ConfigureAwait(false);
                return;
            }

            if (requestType != 0)
            {
                throw new AmlogicStageTransitionException(
                    $"The AMLC handshake reported error code {requestType}.", Stage);
            }

            var sequence = BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(4));
            var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(8));
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(cbw.AsSpan(12));
            var checksumRequested = (cbw[16] & 1) == 0;
            if ((long)offset + dataSize > fip.Length)
            {
                throw new AmlogicStageTransitionException(
                    $"The AMLC handshake asked for {dataSize} bytes at offset {offset}, past the {fip.Length}-byte FIP.",
                    Stage);
            }

            await WriteOkayAsync(okay, "the data request", cancellationToken).ConfigureAwait(false);
            fip.Position = offset;
            var completed = 0u;
            var checksum = 0u;
            var lastChunk = 0;
            while (completed < dataSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var chunk = (int)Math.Min(AmlogicConstants.LargeMemoryPiece, dataSize - completed);
                lastChunk = chunk;
                await _transport.ControlOutAsync((byte)AmlogicRequest.AmlcCommand, (ushort)(completed >> 9),
                    (ushort)(chunk - 1), ReadOnlyMemory<byte>.Empty, AmlogicConstants.ControlTimeoutMs,
                    cancellationToken).ConfigureAwait(false);
                await ReadExactlyAsync(fip, buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
                var written = await _transport.BulkWriteAsync(buffer.AsMemory(0, chunk),
                    AmlogicConstants.BulkTimeoutMs, cancellationToken).ConfigureAwait(false);
                if (written != chunk)
                {
                    throw new AmlogicStageTransitionException(
                        $"The USB backend accepted {written} of {chunk} AMLC chunk bytes.", Stage);
                }

                var cswRead = await _transport.BulkReadAsync(csw, AmlogicConstants.BulkTimeoutMs, cancellationToken)
                    .ConfigureAwait(false);
                if (cswRead < 4 || !csw.AsSpan(0, 4).SequenceEqual("OKAY"u8))
                {
                    throw new AmlogicStageTransitionException(
                        $"The AMLC chunk at offset {offset + completed} was not acknowledged.", Stage);
                }

                if (checksumRequested)
                {
                    checksum = unchecked(checksum + AmlogicChecksums.MediaSum(buffer.AsSpan(0, chunk)));
                }

                completed = unchecked(completed + AmlogicConstants.LargeMemoryPiece);
            }

            await _transport.ControlOutAsync((byte)AmlogicRequest.AmlcCommand, (ushort)(offset >> 9), 0x01FF,
                ReadOnlyMemory<byte>.Empty, AmlogicConstants.ControlTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            var trailer = AmlogicFrames.BuildAmlcFinalPacket(sequence, checksum, buffer.AsSpan(0, lastChunk));
            var trailerWritten = await _transport.BulkWriteAsync(trailer, AmlogicConstants.BulkTimeoutMs,
                cancellationToken).ConfigureAwait(false);
            if (trailerWritten != trailer.Length)
            {
                throw new AmlogicStageTransitionException(
                    $"The USB backend accepted {trailerWritten} of {trailer.Length} AMLS trailer bytes.", Stage);
            }

            var finalRead = await _transport.BulkReadAsync(csw, AmlogicConstants.BulkTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            if (finalRead < 4 || !csw.AsSpan(0, 4).SequenceEqual("OKAY"u8))
            {
                throw new AmlogicStageTransitionException(
                    "The AMLC handshake did not acknowledge the AMLS trailer.", Stage);
            }
        }

        throw new AmlogicStageTransitionException(
            $"The AMLC handshake asked for more than {MaximumHandshakeCommands} commands; it is looping.", Stage);
    }

    /// <summary>
    /// Reads raw device memory with <c>READ_MEM</c>, in transfers of at most 64 bytes.
    /// <para>用 <c>READ_MEM</c> 读取裸设备内存，每次传输不超过 64 字节。</para>
    /// </summary>
    /// <param name="address">First source address. <para>首个源地址。</para></param>
    /// <param name="length">Byte count to read; must be positive and at most 4096. <para>要读取的字节数；必须为正且不超过 4096。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The bytes read. <para>读取到的字节。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The length is outside the accepted range.
    /// <para>长度超出接受范围。</para></exception>
    /// <exception cref="AmlogicProtocolException">The stage does not answer <c>READ_MEM</c>.
    /// <para>阶段不应答 <c>READ_MEM</c>。</para></exception>
    public async Task<byte[]> ReadMemoryAsync(uint address, int length, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, MaximumReadBytes);
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.ReadMem);
        var buffer = new byte[length];
        var completed = 0;
        while (completed < length)
        {
            var chunk = Math.Min(AmlogicConstants.SmallMemoryTransfer, length - completed);
            AmlogicFrames.SplitAddress(checked(address + (uint)completed), out var value, out var index);
            var read = await _transport.ControlInAsync((byte)AmlogicRequest.ReadMem, value, index,
                buffer.AsMemory(completed, chunk), AmlogicConstants.ControlTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            if (read <= 0)
            {
                throw new AmlogicProtocolException(
                    $"READ_MEM at 0x{address + (uint)completed:X8} returned {read} bytes.");
            }

            completed += Math.Min(read, chunk);
        }

        return buffer;
    }

    /// <summary>
    /// Jumps to an address with <c>RUN_IN_ADDR</c>, setting the keep-power-on flag the device needs after the jump.
    /// <para>用 <c>RUN_IN_ADDR</c> 跳转到某个地址，并置上设备在跳转后所需的保持供电标志。</para>
    /// </summary>
    /// <param name="address">Entry address. <para>入口地址。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消本次命令。</para></param>
    /// <returns>A task that completes when the device acknowledged the jump. <para>设备确认跳转后完成的任务。</para></returns>
    public async Task RunAsync(uint address, CancellationToken cancellationToken)
    {
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.RunInAddr);
        AmlogicFrames.SplitAddress(address, out var value, out var index);
        await _transport.ControlOutAsync((byte)AmlogicRequest.RunInAddr, value, index,
            AmlogicFrames.BuildRunInAddress(address), AmlogicConstants.ControlTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Sends one textual device command through <c>TPL_CMD</c>.
    /// <para>经 <c>TPL_CMD</c> 发送一条文本设备命令。</para>
    /// </summary>
    /// <param name="text">Command text; the device receives at most 64 bytes. <para>命令文本；设备最多接收 64 字节。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消本次命令。</para></param>
    /// <returns>A task that completes when the device accepted the command. <para>设备接受命令后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage does not answer <c>TPL_CMD</c>. <para>阶段不应答 <c>TPL_CMD</c>。</para></exception>
    public async Task SendCommandAsync(string text, CancellationToken cancellationToken)
    {
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.TplCommand);
        var buffer = AmlogicFrames.BuildCommandBuffer(text, 0, 1);
        await _transport.ControlOutAsync((byte)AmlogicRequest.TplCommand, 0, 1,
            buffer.AsMemory(0, AmlogicConstants.CommandPayload), AmlogicConstants.ControlTimeoutMs,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the reply of the last textual command through <c>TPL_STAT</c>.
    /// <para>经 <c>TPL_STAT</c> 读取上一条文本命令的应答。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The trimmed reply text. <para>去填充后的应答文本。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage does not answer <c>TPL_STAT</c>. <para>阶段不应答 <c>TPL_STAT</c>。</para></exception>
    public async Task<string> ReadCommandStatusAsync(CancellationToken cancellationToken)
    {
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.TplStatus);
        var buffer = new byte[AmlogicConstants.CommandPayload];
        var read = await _transport.ControlInAsync((byte)AmlogicRequest.TplStatus, 0, 0, buffer,
            AmlogicConstants.StatusTimeoutMs, cancellationToken).ConfigureAwait(false);
        return AmlogicFrames.DecodeText(buffer.AsSpan(0, Math.Clamp(read, 0, buffer.Length)));
    }

    /// <summary>
    /// Sends a textual command through <c>BULK_CMD</c> and reads its reply from the bulk IN endpoint, polling a
    /// bounded number of times while the device answers <c>Continue:34</c>.
    /// <para>经 <c>BULK_CMD</c> 发送文本命令并从批量 IN 端点读取应答，在设备答复 <c>Continue:34</c> 时做有界轮询。</para>
    /// </summary>
    /// <param name="text">Command text; the device receives at most 64 bytes. <para>命令文本；设备最多接收 64 字节。</para></param>
    /// <param name="cancellationToken">Cancels the command and its polling. <para>取消命令及其轮询。</para></param>
    /// <returns>The trimmed reply text. <para>去填充后的应答文本。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage does not answer <c>BULK_CMD</c>. <para>阶段不应答 <c>BULK_CMD</c>。</para></exception>
    public async Task<string> BulkCommandAsync(string text, CancellationToken cancellationToken)
    {
        AmlogicStagePolicy.Require(Stage, AmlogicRequest.BulkCommand);
        var command = AmlogicFrames.BuildCommandBuffer(text, 0, 2);
        await _transport.ControlOutAsync((byte)AmlogicRequest.BulkCommand, 0, 2,
            command.AsMemory(0, AmlogicConstants.CommandPayload), AmlogicConstants.ControlTimeoutMs,
            cancellationToken).ConfigureAwait(false);
        var buffer = new byte[AmlogicConstants.CommandReplyBytes];
        for (var attempt = 0; attempt <= AmlogicConstants.BulkBusyRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await _transport.BulkReadAsync(buffer, AmlogicConstants.StatusTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            var reply = AmlogicFrames.DecodeText(buffer.AsSpan(0, Math.Clamp(read, 0, buffer.Length)));
            if (!AmlogicFrames.IsBulkBusy(reply))
            {
                return reply;
            }

            await Task.Delay(AmlogicConstants.BulkBusyDelayMs, cancellationToken).ConfigureAwait(false);
        }

        throw new AmlogicProtocolException(
            $"The bulk command '{text}' stayed busy for {AmlogicConstants.BulkBusyRetries} polls.");
    }

    /// <summary>
    /// Leaves the burning stage with a textual <c>reset</c> or <c>poweroff</c> command. The device may drop the pipe
    /// before it answers, which is the expected outcome and therefore not an error.
    /// <para>用文本 <c>reset</c> 或 <c>poweroff</c> 命令离开烧录阶段。设备可能在应答前就断开管道，这是预期结果，因此不算错误。</para>
    /// </summary>
    /// <param name="mode">How the device leaves the stage. <para>设备离开阶段的方式。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消本次命令。</para></param>
    /// <returns>A task that completes once the command was sent. <para>命令发出后完成的任务。</para></returns>
    public async Task LeaveStageAsync(AmlogicRebootMode mode, CancellationToken cancellationToken)
    {
        var text = mode == AmlogicRebootMode.PowerOff ? "poweroff" : "reset";
        await SendCommandAsync(text, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteMediaChunkAsync(byte[] packet, ReadOnlyMemory<byte> chunk, uint checksum,
        uint sequence, CancellationToken cancellationToken)
    {
        var status = new byte[AmlogicConstants.CommandReplyBytes];
        for (var attempt = 0; attempt < AmlogicConstants.MediaAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AmlogicFrames.WriteMediaPacket(packet, (uint)attempt, (uint)chunk.Length, sequence, checksum);
            await _transport.ControlOutAsync((byte)AmlogicRequest.Download, 1, 0xFFFF, packet,
                AmlogicConstants.ControlTimeoutMs, cancellationToken).ConfigureAwait(false);
            var written = await _transport.BulkWriteAsync(chunk, AmlogicConstants.MediaTimeoutMs, cancellationToken)
                .ConfigureAwait(false);
            if (written != chunk.Length)
            {
                throw new AmlogicProtocolException(
                    $"The USB backend accepted {written} of {chunk.Length} media chunk bytes.");
            }

            for (var poll = 0; poll <= AmlogicConstants.MediaBusyRetries; poll++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await _transport.BulkReadAsync(status, AmlogicConstants.MediaTimeoutMs, cancellationToken)
                    .ConfigureAwait(false);
                var reply = AmlogicFrames.DecodeText(status.AsSpan(0, Math.Clamp(read, 0, status.Length)));
                if (AmlogicFrames.IsMediaComplete(reply))
                {
                    return;
                }

                if (!AmlogicFrames.IsMediaBusy(reply))
                {
                    break;
                }

                await Task.Delay(AmlogicConstants.MediaBusyDelayMs, cancellationToken).ConfigureAwait(false);
            }
        }

        throw new AmlogicProtocolException(
            $"The media chunk at sequence {sequence} was not acknowledged after {AmlogicConstants.MediaAttempts} attempts.");
    }

    private async Task WriteOkayAsync(ReadOnlyMemory<byte> okay, string context, CancellationToken cancellationToken)
    {
        var written = await _transport.BulkWriteAsync(okay, AmlogicConstants.BulkTimeoutMs, cancellationToken)
            .ConfigureAwait(false);
        if (written != okay.Length)
        {
            throw new AmlogicStageTransitionException(
                $"The USB backend accepted {written} of {okay.Length} AMLC acknowledgement bytes for {context}.", Stage);
        }
    }

    private static async Task ReadExactlyAsync(Stream source, Memory<byte> destination,
        CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < destination.Length)
        {
            var read = await source.ReadAsync(destination[filled..], cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                throw new EndOfStreamException(
                    $"The payload ended after {filled} of {destination.Length} bytes.");
            }

            filled += read;
        }
    }
}
