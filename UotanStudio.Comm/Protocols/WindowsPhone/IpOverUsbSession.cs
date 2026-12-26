using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Thrown when the phone rejects an IpOverUsb operation, such as a SOCKS4 CONNECT refusal.
/// <para>当手机拒绝某项 IpOverUsb 操作（例如 SOCKS4 CONNECT 被拒）时抛出。</para>
/// </summary>
internal sealed class IpOverUsbException : IOException
{
    /// <summary>
    /// Initializes the exception with a diagnostic message.
    /// <para>使用诊断消息初始化异常。</para>
    /// </summary>
    /// <param name="message">English diagnostic text. <para>英文诊断文本。</para></param>
    public IpOverUsbException(string message) : base(message)
    {
    }
}

/// <summary>
/// Windows Phone IpOverUsb tunnel over one opened USB device session. It owns the reliable sequence numbers,
/// the pending-ACK slot, the opened-stream table and the background bulk-IN reader; the caller keeps ownership of
/// the USB session and this session never disposes it.
/// <para>运行在一个已打开 USB 设备会话之上的 Windows Phone IpOverUsb 隧道。它持有可靠序号、待确认 ACK 槽、
/// 已打开流表与后台批量 IN 读取循环；调用方保留 USB 会话的所有权，本会话绝不释放它。</para>
/// </summary>
/// <remarks>
/// <para>Reliable transfers are serialized one at a time: a sequence from 1 to 255 (wrapping through 255) is
/// assigned, the transfer is written and the session waits for a <c>CMD_ACK</c> whose low tag byte matches; a
/// timeout retransmits the same sequence up to five attempts. The reader acknowledges every reliable transfer it
/// receives, answers the first phone handshake with its own, feeds stream data to the matching stream and sends
/// <c>CMD_DATA_DELIVERED</c> for each data command through the same reliable path. Streams buffer inbound bytes
/// until the consumer reads them; a faulted reader fails pending handshakes, ACK waits and stream reads.</para>
/// <para>可靠传输逐条串行：分配 1 到 255（以 255 回绕）的序号，写出传输并等待低字节匹配的 <c>CMD_ACK</c>；
/// 超时后以同一序号重传，最多五次。读取循环确认它收到的每条可靠传输，用自身握手应答首次手机握手，把流数据
/// 送入对应流，并通过同一可靠路径为每条数据命令发送 <c>CMD_DATA_DELIVERED</c>。流在消费者读取前缓存入站字节；
/// 读取循环故障会使挂起的握手、ACK 等待与流读取失败。</para>
/// </remarks>
internal sealed class IpOverUsbSession : IAsyncDisposable
{
    /// <summary>Default timeout for a handshake wait window, one reliable send and one SOCKS4 reply. <para>握手等待窗口、一次可靠发送与一次 SOCKS4 应答的默认超时。</para></summary>
    public const int DefaultCommandTimeoutMs = 10000;

    /// <summary>Maximum attempts for one reliable transfer before it fails. <para>一条可靠传输失败前的最多尝试次数。</para></summary>
    public const int ReliableAttempts = 5;

    /// <summary>Gap between repeats of the handshake request while the phone handshake is still pending, at most a quarter of the wait window. <para>手机握手仍未到达时重复握手请求的间隔，至多为等待窗口的四分之一。</para></summary>
    public const int HandshakeRequestIntervalMs = 1000;

    /// <summary>Longest the reader waits for one bulk-IN transfer before looping. <para>读取循环每次批量 IN 传输的最长等待。</para></summary>
    public const int MaximumReadPollMs = 1000;

    /// <summary>Time budget for sending the close commands of all streams during disposal. <para>释放期间发送所有流关闭命令的时间预算。</para></summary>
    public const int CloseTimeoutMs = 3000;

    private const byte Socks4Version = 4;
    private const byte Socks4ConnectCommand = 1;
    private const byte Socks4ConnectAccepted = 0x5A;

    private readonly IUsbDeviceSession _usb;
    private readonly int _commandTimeoutMs;
    private readonly int _readPollTimeoutMs;
    private readonly IpOverUsbHandshake _handshake;
    private readonly Lock _stateGate = new();
    private readonly Dictionary<uint, IpOverUsbStream> _streams = [];
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly SemaphoreSlim _reliableGate = new(1, 1);
    private readonly TaskCompletionSource _handshakeCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _readerCts;
    private Task? _readerTask;
    private int _connectionBufferSize = (int)IpOverUsbConstants.ConnectionBufferSize;
    private uint _nextStreamId;
    private int _nextSequence;
    private int _pendingAckSequence;
    private TaskCompletionSource? _pendingAck;
    private Exception? _fault;
    private Guid? _partnerGuid;
    private bool _handshakeReplied;
    private int _started;
    private int _disposed;

    /// <summary>
    /// Initializes a session over an opened USB device session.
    /// <para>在一个已打开的 USB 设备会话上初始化会话。</para>
    /// </summary>
    /// <param name="usb">The opened USB session; this session never disposes it. <para>已打开的 USB 会话；本会话绝不释放它。</para></param>
    /// <param name="commandTimeoutMs">Timeout for one handshake wait window, one reliable send and one SOCKS4 reply. <para>一个握手等待窗口、一次可靠发送与一次 SOCKS4 应答的超时。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="usb"/> is <see langword="null"/>. <para><paramref name="usb"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="commandTimeoutMs"/> is not positive. <para><paramref name="commandTimeoutMs"/> 不是正数。</para></exception>
    public IpOverUsbSession(IUsbDeviceSession usb, int commandTimeoutMs = DefaultCommandTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(usb);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(commandTimeoutMs);
        _usb = usb;
        _commandTimeoutMs = commandTimeoutMs;
        _readPollTimeoutMs = Math.Min(MaximumReadPollMs, commandTimeoutMs);
        _handshake = IpOverUsbHandshake.CreateDefault(Guid.NewGuid());
    }

    /// <summary>Gets the connection buffer size negotiated by the phone handshake; 16000 before negotiation. <para>获取手机握手协商出的连接缓冲区大小；协商前为 16000。</para></summary>
    public int ConnectionBufferSize
    {
        get
        {
            lock (_stateGate)
            {
                return _connectionBufferSize;
            }
        }
    }

    /// <summary>
    /// Gets the partner GUID advertised by the phone's latest handshake payload, or <see langword="null"/> before a
    /// phone handshake arrived. This is the phone's own GUID, not the GUID this session advertises in its reply.
    /// <para>获取手机最新握手负载宣告的伙伴 GUID；手机握手到达前为 <see langword="null"/>。这是手机自身的 GUID，
    /// 不是本会话在应答中宣告的 GUID。</para>
    /// </summary>
    public Guid? PartnerGuid
    {
        get
        {
            lock (_stateGate)
            {
                return _partnerGuid;
            }
        }
    }

    /// <summary>
    /// Starts the bulk-IN reader and sends the handshake request at once, repeating it every
    /// <see cref="HandshakeRequestIntervalMs"/> while the phone handshake is pending, because the phone answers a
    /// request within milliseconds but never sends its handshake unprompted. When the phone handshake arrives the
    /// session replies with its own handshake, stores the negotiated connection buffer size and completes.
    /// <para>启动批量 IN 读取循环并立即发送握手请求；手机握手待定期间每隔 <see cref="HandshakeRequestIntervalMs"/>
    /// 重发一次，因为手机会在数毫秒内应答请求却从不主动发送握手。收到手机握手后，会话以自身握手应答、保存协商出的
    /// 连接缓冲区大小并完成。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait; the reader is stopped when the session fails to start. <para>取消等待；启动失败时会停止读取循环。</para></param>
    /// <returns>A task that completes when the handshake is complete. <para>握手完成时完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The session was already started. <para>会话已启动。</para></exception>
    /// <exception cref="TimeoutException">No phone handshake arrived within one wait window. <para>一个等待窗口内未收到手机握手。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    /// <exception cref="IOException">The USB transport failed before the handshake completed. <para>握手完成前 USB 传输失败。</para></exception>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The IpOverUsb session has already been started.");
        }

        var readerCts = new CancellationTokenSource();
        _readerCts = readerCts;
        _readerTask = Task.Run(() => ReadLoopAsync(readerCts.Token), CancellationToken.None);
        try
        {
            var requestIntervalMs = Math.Max(1, Math.Min(HandshakeRequestIntervalMs, _commandTimeoutMs / 4));
            bool completed;
            var waitedMs = 0;
            do
            {
                await SendUnreliableAsync(
                    [new IpOverUsbCommand(IpOverUsbConstants.CmdHandshake, IpOverUsbConstants.HandshakeTagRequest, _handshake.ToPayload())],
                    cancellationToken).ConfigureAwait(false);
                completed = await TryAwaitHandshakeAsync(requestIntervalMs, cancellationToken).ConfigureAwait(false);
                waitedMs += requestIntervalMs;
            }
            while (!completed && waitedMs < _commandTimeoutMs);

            if (!completed)
            {
                throw new TimeoutException(
                    $"The phone did not answer the IpOverUsb handshake request within the {_commandTimeoutMs} ms wait window.");
            }
        }
        catch
        {
            await StopReaderAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Opens a tunnel stream to a TCP port on the phone: sends a reliable <c>CMD_OPEN</c> for a new stream id, then
    /// writes a SOCKS4 CONNECT (<c>0x04 0x01 port ip 0x00</c>) as stream data and reads the eight-byte reply;
    /// <c>reply[1] == 0x5A</c> means the connection was accepted.
    /// <para>打开通往手机 TCP 端口的隧道流：为新流 ID 发送可靠 <c>CMD_OPEN</c>，随后以流数据写入 SOCKS4 CONNECT
    /// （<c>0x04 0x01 端口 IP 0x00</c>）并读取八字节应答；<c>reply[1] == 0x5A</c> 表示连接被接受。</para>
    /// </summary>
    /// <param name="port">The TCP port on the phone, for example 29817 for Sirep. <para>手机上的 TCP 端口，例如 Sirep 的 29817。</para></param>
    /// <param name="host">The target IPv4 address; the phone's own loopback when <see langword="null"/>. <para>目标 IPv4 地址；为 <see langword="null"/> 时取手机自身回环地址。</para></param>
    /// <param name="cancellationToken">Cancels the open, the CONNECT write and the reply read. <para>取消打开、CONNECT 写入与应答读取。</para></param>
    /// <returns>The accepted tunnel stream; the caller disposes it to send <c>CMD_CLOSE</c>. <para>已接受的隧道流；调用方释放它以发送 <c>CMD_CLOSE</c>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="host"/> is not an IPv4 address. <para><paramref name="host"/> 不是 IPv4 地址。</para></exception>
    /// <exception cref="IpOverUsbException">The phone rejected the SOCKS4 CONNECT. <para>手机拒绝了 SOCKS4 CONNECT。</para></exception>
    /// <exception cref="TimeoutException">The SOCKS4 reply did not arrive within the command timeout. <para>SOCKS4 应答未在命令超时内到达。</para></exception>
    /// <exception cref="IOException">The transport faulted or the stream ended before the reply completed. <para>传输故障或流在应答完成前结束。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task<Stream> OpenStreamAsync(ushort port, IPAddress? host = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var target = host ?? IPAddress.Loopback;
        if (target.AddressFamily != AddressFamily.InterNetwork)
        {
            throw new ArgumentException("The IpOverUsb SOCKS4 CONNECT only supports IPv4 target addresses.", nameof(host));
        }

        var streamId = 0u;
        IpOverUsbStream? stream = null;
        Exception? fault;
        lock (_stateGate)
        {
            fault = _fault;
            if (fault is null)
            {
                _nextStreamId++;
                if (_nextStreamId == 0)
                {
                    _nextStreamId = 1;
                }

                streamId = IpOverUsbConstants.FlipStreamId(_nextStreamId);
                stream = new IpOverUsbStream(this, streamId);
                _streams.Add(streamId, stream);
            }
        }

        if (fault is not null)
        {
            throw new IOException("The IpOverUsb session transport is faulted.", fault);
        }

        var openedStream = stream!;
        try
        {
            await SendReliableAsync(
                [new IpOverUsbCommand(IpOverUsbConstants.CmdOpenStream, streamId, [])],
                cancellationToken).ConfigureAwait(false);
            var connect = new byte[9];
            connect[0] = Socks4Version;
            connect[1] = Socks4ConnectCommand;
            BinaryPrimitives.WriteUInt16BigEndian(connect.AsSpan(2), port);
            target.GetAddressBytes().CopyTo(connect, 4);
            connect[8] = 0;
            await openedStream.WriteAsync(connect, cancellationToken).ConfigureAwait(false);
            var reply = new byte[8];
            using var responseTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            responseTimeout.CancelAfter(_commandTimeoutMs);
            try
            {
                await openedStream.ReadExactlyAsync(reply, responseTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"The phone returned no SOCKS4 reply for port {port} within {_commandTimeoutMs} ms.");
            }

            if (reply[1] != Socks4ConnectAccepted)
            {
                throw new IpOverUsbException($"The phone rejected the SOCKS4 CONNECT to port {port} with reply 0x{Convert.ToHexString(reply)}.");
            }

            return openedStream;
        }
        catch
        {
            RemoveStream(streamId);
            openedStream.MarkEof();
            throw;
        }
    }

    /// <summary>
    /// Closes the tunnel: sends a reliable <c>CMD_CLOSE</c> for every open stream within the close budget, stops the
    /// reader, fails pending waits and releases the session. The USB device session stays owned by the caller.
    /// <para>关闭隧道：在关闭预算内为每个打开的流发送可靠 <c>CMD_CLOSE</c>，停止读取循环，使挂起等待失败并释放会话。
    /// USB 设备会话仍由调用方所有。</para>
    /// </summary>
    /// <returns>A task that completes when the session is closed. <para>会话关闭时完成的任务。</para></returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        var streams = new List<(uint StreamId, IpOverUsbStream Stream)>();
        lock (_stateGate)
        {
            foreach (var pair in _streams)
            {
                streams.Add((pair.Key, pair.Value));
            }
        }

        var readerCts = _readerCts;
        if (readerCts is not null && !readerCts.IsCancellationRequested && streams.Count > 0)
        {
            using var closeTimeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(CloseTimeoutMs));
            foreach (var (streamId, stream) in streams)
            {
                RemoveStream(streamId);
                stream.MarkEof();
                try
                {
                    await SendCloseCommandAsync(streamId, closeTimeout.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
            }
        }
        else
        {
            foreach (var (streamId, stream) in streams)
            {
                RemoveStream(streamId);
                stream.MarkEof();
            }
        }

        if (readerCts is not null)
        {
            readerCts.Cancel();
        }

        var readerTask = _readerTask;
        if (readerTask is not null)
        {
            try
            {
                await readerTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
        }

        Fail(new IOException("The IpOverUsb session was disposed."));
        readerCts?.Dispose();
        _readerCts = null;
        _readerTask = null;
    }

    /// <summary>Sends stream data in reliable <c>CMD_DATA</c> commands no larger than the negotiated connection buffer size. <para>以不超过协商连接缓冲区大小的可靠 <c>CMD_DATA</c> 命令发送流数据。</para></summary>
    /// <param name="streamId">The host-side stream id. <para>主机侧流 ID。</para></param>
    /// <param name="data">Data to send. <para>待发送数据。</para></param>
    /// <param name="cancellationToken">Cancels the send. <para>取消发送。</para></param>
    /// <returns>A task that completes when every chunk is acknowledged. <para>每个分片均被确认时完成的任务。</para></returns>
    internal async ValueTask SendStreamDataAsync(uint streamId, ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        if (data.IsEmpty)
        {
            return;
        }

        var chunkSize = ConnectionBufferSize;
        for (var offset = 0; offset < data.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, data.Length - offset);
            var payload = data.Slice(offset, count).ToArray();
            await SendReliableAsync(
                [new IpOverUsbCommand(IpOverUsbConstants.CmdData, streamId, payload)],
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Removes a stream from the session table. <para>从会话表移除一个流。</para></summary>
    /// <param name="streamId">The host-side stream id. <para>主机侧流 ID。</para></param>
    /// <returns><see langword="true"/> when the stream was still registered. <para>流仍未移除时为 <see langword="true"/>。</para></returns>
    internal bool RemoveStream(uint streamId)
    {
        lock (_stateGate)
        {
            return _streams.Remove(streamId);
        }
    }

    /// <summary>Sends a reliable <c>CMD_CLOSE</c> for one stream. <para>为一个流发送可靠 <c>CMD_CLOSE</c>。</para></summary>
    /// <param name="streamId">The host-side stream id. <para>主机侧流 ID。</para></param>
    /// <param name="cancellationToken">Cancels the send. <para>取消发送。</para></param>
    /// <returns>A task that completes when the close is acknowledged. <para>关闭被确认时完成的任务。</para></returns>
    internal Task SendCloseCommandAsync(uint streamId, CancellationToken cancellationToken)
        => SendReliableAsync([new IpOverUsbCommand(IpOverUsbConstants.CmdCloseStream, streamId, [])], cancellationToken);

    /// <summary>Starts a best-effort <c>CMD_CLOSE</c> for a stream disposed synchronously. <para>为同步释放的流启动尽力而为的 <c>CMD_CLOSE</c>。</para></summary>
    /// <param name="streamId">The host-side stream id. <para>主机侧流 ID。</para></param>
    internal void RequestCloseStream(uint streamId)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _ = SendCloseBestEffortAsync(streamId);
    }

    private async Task SendCloseBestEffortAsync(uint streamId)
    {
        try
        {
            await SendCloseCommandAsync(streamId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private async Task SendDataDeliveredAsync(uint streamId)
    {
        try
        {
            await SendReliableAsync(
                [new IpOverUsbCommand(IpOverUsbConstants.CmdDataDelivered, streamId, [])],
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private async Task SendReliableAsync(IReadOnlyList<IpOverUsbCommand> commands, CancellationToken cancellationToken)
    {
        ThrowIfFaulted();
        await _reliableGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfFaulted();
            var sequence = NextSequence();
            var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_stateGate)
            {
                _pendingAckSequence = sequence;
                _pendingAck = ack;
            }

            var raw = IpOverUsbTransfer.PackTransfer((byte)sequence, commands);
            var attemptTimeout = TimeSpan.FromMilliseconds(Math.Max(1, _commandTimeoutMs / ReliableAttempts));
            try
            {
                for (var attempt = 0; attempt < ReliableAttempts; attempt++)
                {
                    await WriteRawAsync(raw, cancellationToken).ConfigureAwait(false);
                    try
                    {
                        await ack.Task.WaitAsync(attemptTimeout, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                    catch (TimeoutException)
                    {
                    }
                }

                throw new TimeoutException(
                    $"The phone did not acknowledge reliable sequence {sequence} after {ReliableAttempts} attempts.");
            }
            finally
            {
                lock (_stateGate)
                {
                    if (_pendingAckSequence == sequence)
                    {
                        _pendingAckSequence = 0;
                        _pendingAck = null;
                    }
                }
            }
        }
        finally
        {
            _reliableGate.Release();
        }
    }

    private async Task SendUnreliableAsync(IReadOnlyList<IpOverUsbCommand> commands, CancellationToken cancellationToken)
    {
        var raw = IpOverUsbTransfer.PackTransfer(0, commands);
        await WriteRawAsync(raw, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteRawAsync(byte[] raw, CancellationToken cancellationToken)
    {
        ThrowIfFaulted();
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfFaulted();
            var written = await _usb.WriteAsync(raw, raw.Length, _commandTimeoutMs, cancellationToken).ConfigureAwait(false);
            if (written != raw.Length)
            {
                throw new IOException($"The USB backend accepted {written} of {raw.Length} IpOverUsb transfer bytes.");
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private int NextSequence()
    {
        lock (_stateGate)
        {
            _nextSequence = (_nextSequence % 255) + 1;
            return _nextSequence;
        }
    }

    private async Task<bool> TryAwaitHandshakeAsync(int waitMs, CancellationToken cancellationToken)
    {
        try
        {
            await _handshakeCompleted.Task.WaitAsync(TimeSpan.FromMilliseconds(waitMs), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task StopReaderAsync()
    {
        var readerCts = _readerCts;
        if (readerCts is not null)
        {
            readerCts.Cancel();
        }

        var readerTask = _readerTask;
        if (readerTask is null)
        {
            return;
        }

        try
        {
            await readerTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                byte[] raw;
                try
                {
                    raw = await _usb.ReadAsync(IpOverUsbConstants.MaxTransferLength + 1, _readPollTimeoutMs, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (TimeoutException)
                {
                    continue;
                }

                if (raw.Length == 0)
                {
                    continue;
                }

                IpOverUsbTransferFrame frame;
                try
                {
                    frame = IpOverUsbTransfer.UnpackReceivedTransfer(raw);
                }
                catch (InvalidDataException)
                {
                    continue;
                }

                foreach (var command in frame.Commands)
                {
                    await HandleCommandAsync(command).ConfigureAwait(false);
                }

                if (frame.Sequence != 0)
                {
                    await SendUnreliableAsync(
                        [new IpOverUsbCommand(IpOverUsbConstants.CmdAck, frame.Sequence, [])],
                        cancellationToken).ConfigureAwait(false);
                }
            }

            Fail(new IOException("The IpOverUsb session reader stopped."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Fail(new IOException("The IpOverUsb session was closed."));
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    private async Task HandleCommandAsync(IpOverUsbCommand command)
    {
        switch (command.Command)
        {
            case IpOverUsbConstants.CmdAck:
                CompleteAck(command.Tag);
                break;
            case IpOverUsbConstants.CmdHandshake:
                await HandleHandshakeAsync(command.Payload).ConfigureAwait(false);
                break;
            case IpOverUsbConstants.CmdData:
                HandleData(command);
                break;
            case IpOverUsbConstants.CmdCloseStream:
            case IpOverUsbConstants.CmdWriterShutdown:
                HandleStreamClosed(IpOverUsbConstants.FlipStreamId(command.Tag));
                break;
            case IpOverUsbConstants.CmdDataDelivered:
                break;
            default:
                break;
        }
    }

    private async Task HandleHandshakeAsync(byte[] payload)
    {
        var handshake = IpOverUsbHandshake.Parse(payload);
        var connectionBufferSize = handshake.ComputeConnectionBufferSize();
        var reply = false;
        lock (_stateGate)
        {
            _partnerGuid = handshake.PartnerGuid;
            if (!_handshakeReplied)
            {
                _handshakeReplied = true;
                reply = true;
            }
        }

        if (!reply)
        {
            return;
        }

        await SendUnreliableAsync(
            [new IpOverUsbCommand(IpOverUsbConstants.CmdHandshake, IpOverUsbConstants.HandshakeTagReply, _handshake.ToPayload())],
            CancellationToken.None).ConfigureAwait(false);
        lock (_stateGate)
        {
            _connectionBufferSize = connectionBufferSize;
        }

        _handshakeCompleted.TrySetResult();
    }

    private void HandleData(IpOverUsbCommand command)
    {
        var streamId = IpOverUsbConstants.FlipStreamId(command.Tag);
        IpOverUsbStream? stream;
        lock (_stateGate)
        {
            _streams.TryGetValue(streamId, out stream);
        }

        if (stream is null)
        {
            return;
        }

        stream.Feed(command.Payload);
        _ = SendDataDeliveredAsync(streamId);
    }

    private void HandleStreamClosed(uint streamId)
    {
        IpOverUsbStream? stream;
        lock (_stateGate)
        {
            _streams.Remove(streamId, out stream);
        }

        stream?.MarkEof();
    }

    private void CompleteAck(uint tag)
    {
        TaskCompletionSource? ack = null;
        lock (_stateGate)
        {
            if (_pendingAckSequence != 0 && (tag & 0xFF) == (uint)_pendingAckSequence)
            {
                ack = _pendingAck;
                _pendingAck = null;
                _pendingAckSequence = 0;
            }
        }

        ack?.TrySetResult();
    }

    private void Fail(Exception exception)
    {
        TaskCompletionSource? ack;
        IpOverUsbStream[] streams;
        lock (_stateGate)
        {
            _fault ??= exception;
            ack = _pendingAck;
            _pendingAck = null;
            _pendingAckSequence = 0;
            streams = [.. _streams.Values];
            _streams.Clear();
        }

        _handshakeCompleted.TrySetException(exception);
        ack?.TrySetException(exception);
        foreach (var stream in streams)
        {
            stream.MarkFaulted(exception);
        }
    }

    private void ThrowIfFaulted()
    {
        Exception? fault;
        lock (_stateGate)
        {
            fault = _fault;
        }

        if (fault is not null)
        {
            throw new IOException("The IpOverUsb session transport is faulted.", fault);
        }
    }
}

/// <summary>
/// One tunnelled TCP stream of <see cref="IpOverUsbSession"/>. Inbound data buffered by the reader is returned by
/// <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> until the phone closes the stream; writes are chunked
/// reliable <c>CMD_DATA</c> commands. Disposing asynchronously sends <c>CMD_CLOSE</c>; synchronous disposal only
/// starts that close in the background. Streams are not seekable and only support asynchronous reads and writes.
/// <para><see cref="IpOverUsbSession"/> 的一条隧道 TCP 流。读取循环缓存的入站数据由
/// <see cref="ReadAsync(Memory{byte}, CancellationToken)"/> 返回，直到手机关闭该流；写入按连接缓冲区大小分片的
/// 可靠 <c>CMD_DATA</c> 命令发送。异步释放会发送 <c>CMD_CLOSE</c>；同步释放只在后台启动该关闭。流不可定位，
/// 只支持异步读写。</para>
/// </summary>
internal sealed class IpOverUsbStream : Stream
{
    private readonly IpOverUsbSession _session;
    private readonly uint _streamId;
    private readonly Lock _gate = new();
    private readonly Queue<byte[]> _chunks = new();
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _chunkOffset;
    private int _bufferedBytes;
    private bool _eof;
    private Exception? _fault;
    private int _disposeState;

    /// <summary>Initializes a stream bound to one host-side stream id. <para>初始化绑定到一个主机侧流 ID 的流。</para></summary>
    /// <param name="session">The owning session. <para>所属会话。</para></param>
    /// <param name="streamId">The host-side stream id with bit 31 set. <para>bit 31 置位的主机侧流 ID。</para></param>
    internal IpOverUsbStream(IpOverUsbSession session, uint streamId)
    {
        _session = session;
        _streamId = streamId;
    }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => true;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException("IpOverUsb streams are not seekable.");

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException("IpOverUsb streams are not seekable.");
        set => throw new NotSupportedException("IpOverUsb streams are not seekable.");
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("IpOverUsb streams only support asynchronous reads.");

    /// <inheritdoc/>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>
    /// Reads buffered inbound bytes, waiting until data arrives, the phone closes the stream (returns 0) or the
    /// read is cancelled. A faulted session makes the read throw <see cref="IOException"/> once buffered data is drained.
    /// <para>读取缓存的入站字节，等待数据到达、手机关闭流（返回 0）或读取被取消。会话故障时，缓存的入站数据读完后
    /// 读取会抛出 <see cref="IOException"/>。</para>
    /// </summary>
    /// <param name="buffer">Destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns>The number of bytes read, or 0 at the end of the stream. <para>读取的字节数，流结束时为 0。</para></returns>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0)
        {
            return 0;
        }

        while (true)
        {
            Task wait;
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
                if (_bufferedBytes > 0)
                {
                    return CopyFromBuffer(buffer.Span);
                }

                if (_eof)
                {
                    return 0;
                }

                if (_fault is not null)
                {
                    throw new IOException("The IpOverUsb session faulted while this stream was being read.", _fault);
                }

                wait = _signal.Task;
            }

            await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
        => throw new NotSupportedException("IpOverUsb streams only support asynchronous writes.");

    /// <inheritdoc/>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>
    /// Sends data as reliable <c>CMD_DATA</c> commands, split at the negotiated connection buffer size and
    /// acknowledged one chunk at a time.
    /// <para>按协商连接缓冲区大小拆分数据，逐片以可靠 <c>CMD_DATA</c> 命令发送并确认。</para>
    /// </summary>
    /// <param name="buffer">Data to send. <para>待发送数据。</para></param>
    /// <param name="cancellationToken">Cancels the send. <para>取消发送。</para></param>
    /// <returns>A task that completes when every chunk is acknowledged. <para>每个分片均被确认时完成的任务。</para></returns>
    /// <exception cref="ObjectDisposedException">The stream was disposed. <para>流已释放。</para></exception>
    /// <exception cref="IOException">The phone closed the stream or the session faulted. <para>手机关闭了流或会话故障。</para></exception>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
            if (_eof)
            {
                throw new IOException("The phone closed the IpOverUsb stream; no more data can be sent on it.");
            }

            if (_fault is not null)
            {
                throw new IOException("The IpOverUsb session faulted before this stream could send data.", _fault);
            }
        }

        return _session.SendStreamDataAsync(_streamId, buffer, cancellationToken);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("IpOverUsb streams are not seekable.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("IpOverUsb streams are not seekable.");

    /// <summary>
    /// Disposes the stream. Synchronous disposal only starts the reliable <c>CMD_CLOSE</c> in the background; use
    /// <see cref="DisposeAsync"/> when the close must be acknowledged before returning.
    /// <para>释放流。同步释放只在后台启动可靠 <c>CMD_CLOSE</c>；需要在返回前确认关闭时请使用 <see cref="DisposeAsync"/>。</para>
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Stream.Dispose()"/>. <para>由 <see cref="Stream.Dispose()"/> 调用时为 <see langword="true"/>。</para></param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposeState, 1) == 0)
        {
            MarkDisposedLocal();
            if (_session.RemoveStream(_streamId))
            {
                _session.RequestCloseStream(_streamId);
            }
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Removes the stream from the session and waits for the reliable <c>CMD_CLOSE</c> acknowledgement when the
    /// stream was still open.
    /// <para>从会话移除该流，并在流仍打开时等待可靠 <c>CMD_CLOSE</c> 的确认。</para>
    /// </summary>
    /// <returns>A task that completes when the close command is acknowledged or the session is gone. <para>关闭命令被确认或会话已不存在时完成的任务。</para></returns>
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) == 0)
        {
            MarkDisposedLocal();
            if (_session.RemoveStream(_streamId))
            {
                try
                {
                    await _session.SendCloseCommandAsync(_streamId, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Appends inbound data received by the session reader and wakes readers. <para>追加会话读取循环收到的入站数据并唤醒读取方。</para></summary>
    /// <param name="data">Received data; an empty array is ignored. <para>收到的数据；空数组被忽略。</para></param>
    internal void Feed(byte[] data)
    {
        if (data.Length == 0)
        {
            return;
        }

        TaskCompletionSource signal;
        lock (_gate)
        {
            if (_eof || _fault is not null || Volatile.Read(ref _disposeState) != 0)
            {
                return;
            }

            _chunks.Enqueue(data);
            _bufferedBytes += data.Length;
            signal = SignalLocked();
        }

        signal.TrySetResult();
    }

    /// <summary>Marks the stream closed by the phone after buffered data is drained and wakes readers. <para>标记流已被手机关闭（缓存数据读完后生效）并唤醒读取方。</para></summary>
    internal void MarkEof()
    {
        TaskCompletionSource signal;
        lock (_gate)
        {
            if (_eof)
            {
                return;
            }

            _eof = true;
            signal = SignalLocked();
        }

        signal.TrySetResult();
    }

    /// <summary>Marks the stream failed by a session fault and wakes readers. <para>标记流因会话故障而失败并唤醒读取方。</para></summary>
    /// <param name="exception">The fault to surface. <para>要呈现的故障。</para></param>
    internal void MarkFaulted(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        TaskCompletionSource signal;
        lock (_gate)
        {
            _fault ??= exception;
            signal = SignalLocked();
        }

        signal.TrySetResult();
    }

    private void MarkDisposedLocal()
    {
        TaskCompletionSource signal;
        lock (_gate)
        {
            _chunks.Clear();
            _bufferedBytes = 0;
            _chunkOffset = 0;
            signal = SignalLocked();
        }

        signal.TrySetResult();
    }

    private TaskCompletionSource SignalLocked()
    {
        var signal = _signal;
        _signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return signal;
    }

    private int CopyFromBuffer(Span<byte> destination)
    {
        var copied = 0;
        while (copied < destination.Length && _chunks.Count > 0)
        {
            var chunk = _chunks.Peek();
            var available = chunk.Length - _chunkOffset;
            var take = Math.Min(available, destination.Length - copied);
            chunk.AsSpan(_chunkOffset, take).CopyTo(destination[copied..]);
            copied += take;
            _chunkOffset += take;
            _bufferedBytes -= take;
            if (_chunkOffset == chunk.Length)
            {
                _chunks.Dequeue();
                _chunkOffset = 0;
            }
        }

        return copied;
    }
}