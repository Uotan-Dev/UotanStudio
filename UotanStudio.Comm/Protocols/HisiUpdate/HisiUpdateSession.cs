using System.Buffers.Binary;
using System.Diagnostics;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Compress;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Diagnostics;
using UotanStudio.Hash.Crc16X25;

namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Bounded session for the HiSilicon USB Update (DLOAD/UAPP) protocol over one already-opened transport.
/// <para>运行在一个已打开传输之上的麒麟 USB Update（DLOAD/UAPP）协议有界会话。</para>
/// </summary>
/// <remarks>
/// The session borrows the transport and never disposes it. One operation runs at a time. Every entry point that writes
/// to the device or changes session state requires <c>confirmed</c>: an unconfirmed call, an invalid argument or a
/// precondition failure is rejected before any byte is written and leaves the session state unchanged. Once a confirmed
/// operation has passed its preconditions and started device I/O, any transport failure, timeout, protocol error,
/// truncation or cancellation invalidates the session; every later confirmed call throws an
/// <see cref="InvalidOperationException"/> carrying <c>comm.hisiupdate.session_invalid</c> and the caller must open a new
/// lease and session.
/// <para>会话借用传输且绝不释放它；同一时间只运行一个操作。所有会写入设备或改变会话状态的入口都要求
/// <c>confirmed</c>：未确认、参数无效或前置条件不满足的调用在任何字节写出前被拒绝，且会话状态不变。已确认操作
/// 通过前置条件并开始设备 I/O 后，任何传输失败、超时、协议错误、流截断或取消都会使会话失效；此后所有已确认调用
/// 都会抛出携带 <c>comm.hisiupdate.session_invalid</c> 的 <see cref="InvalidOperationException"/>，调用方必须用新
/// 的租约和会话重开。</para>
/// <para>The handshake uses the reference trailing-delimiter-only frame (no leading <c>0x7E</c>) and accepts a response
/// containing the fixed reply prefix; other commands use ordinary frames, require the exact success frame
/// <c>7E 02 6A D3 7E</c>, treat a frame beginning with <c>0x7E 0x03</c> as a device error, and are bounded by
/// <see cref="HisiUpdateSessionOptions.MaximumResponseBytes"/> and the configured command timeout. Partition writes
/// normalize the raw header, send blocks of <see cref="HisiUpdateConstants.PartitionBlockSize"/> raw bytes compressed
/// with zlib through <c>CompressionService</c>, and use the header's little-endian file sequence plus the block address
/// written big-endian in every data command.</para>
/// <para>握手使用参考中仅带尾部定界符的帧（没有前导 <c>0x7E</c>），并接受包含固定应答前缀的响应；其他命令使用普通
/// 帧，要求精确的成功帧 <c>7E 02 6A D3 7E</c>，把以 <c>0x7E 0x03</c> 开头的帧视为设备错误，并受
/// <see cref="HisiUpdateSessionOptions.MaximumResponseBytes"/> 与配置的命令超时约束。分区写入会规范化原始头部，
/// 以 <see cref="HisiUpdateConstants.PartitionBlockSize"/> 原始字节为块经 <c>CompressionService</c> 做 zlib 压缩，
/// 并在每条数据命令中把头部的小端文件序号加块地址后按大端写入。</para>
/// </remarks>
public sealed class HisiUpdateSession : IDisposable
{
    private readonly ICommTransport _transport;
    private readonly HisiUpdateSessionOptions _options;
    private readonly CompressionOptions _compressionOptions;
    private readonly byte[] _responseBuffer;
    private int _busy;
    private int _state;
    private volatile bool _disposed;

    internal HisiUpdateSession(ICommTransport transport, HisiUpdateSessionOptions? options = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        var effective = (options ?? new HisiUpdateSessionOptions()).Clone();
        effective.Validate();
        _options = effective;
        _compressionOptions = new CompressionOptions { Level = effective.CompressionLevel };
        _responseBuffer = new byte[effective.MaximumResponseBytes];
    }

    /// <summary>
    /// Gets the current lifecycle state; a disposed session always reports <see cref="HisiUpdateSessionState.Disposed"/>.
    /// <para>获取当前生命周期状态；已释放的会话始终报告 <see cref="HisiUpdateSessionState.Disposed"/>。</para>
    /// </summary>
    public HisiUpdateSessionState State => _disposed
        ? HisiUpdateSessionState.Disposed
        : (HisiUpdateSessionState)Volatile.Read(ref _state);

    /// <summary>
    /// Sends the handshake command up to the configured number of attempts and enters the ready state after the device
    /// returns the fixed reply prefix.
    /// <para>按配置次数发送握手命令，并在设备返回固定应答前缀后进入就绪状态。</para>
    /// </summary>
    /// <param name="confirmed">Explicit authorization to send the handshake frame. <para>明确授权发送握手帧。</para></param>
    /// <param name="cancellationToken">Cancels the attempt loop and any pending transfer. <para>取消尝试循环与挂起的传输。</para></param>
    /// <returns>A task completing after the first accepted handshake reply. <para>收到首个被接受的握手应答后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The call is unconfirmed, another operation is running, the session was invalidated or its handshake was already completed.
    /// <para>调用未确认、另一操作正在运行、会话已失效，或握手已经完成。</para></exception>
    /// <exception cref="InvalidDataException">Replies arrived on every attempt without the expected prefix, or a reply exceeded the response limit.
    /// <para>每次尝试都有应答但都不含期望前缀，或应答超过响应上限。</para></exception>
    /// <exception cref="TimeoutException">No reply arrived within the configured attempts and read budget. <para>在配置的尝试次数与读取预算内没有收到应答。</para></exception>
    /// <exception cref="IOException">The transport write or read failed or the transport is disconnected. <para>传输写入或读取失败，或传输已断开。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task HandshakeAsync(bool confirmed, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed)
        {
            throw Unconfirmed();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw Busy();
        }

        try
        {
            var state = Volatile.Read(ref _state);
            if (state == (int)HisiUpdateSessionState.Invalidated)
            {
                throw SessionInvalid();
            }

            if (state != (int)HisiUpdateSessionState.Created)
            {
                throw ErrorCodeTag.Tag(new InvalidOperationException("The USB Update handshake has already been completed."),
                    new ErrorCode(HisiUpdateErrorCodes.StateInvalid));
            }

            try
            {
                await HandshakeCoreAsync(cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _state, (int)HisiUpdateSessionState.Ready);
            }
            catch
            {
                Invalidate();
                throw;
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>
    /// Sends the package unlock command carrying the 8-byte unlock code and waits for the success response.
    /// <para>发送携带 8 字节解锁码的安装包解锁命令，并等待成功响应。</para>
    /// </summary>
    /// <param name="unlockCode">Exactly 8 bytes of unlock code. <para>恰好 8 字节的解锁码。</para></param>
    /// <param name="confirmed">Explicit authorization to send the unlock command. <para>明确授权发送解锁命令。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the success response. <para>收到成功响应后完成的任务。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="unlockCode"/> is not exactly 8 bytes. <para><paramref name="unlockCode"/> 不是恰好 8 字节。</para></exception>
    /// <exception cref="InvalidOperationException">The call is unconfirmed, the session is busy, not ready or invalidated. <para>调用未确认、会话忙碌、未就绪或已失效。</para></exception>
    /// <exception cref="InvalidDataException">The device reported an error, returned an unexpected or malformed response, or exceeded the response limit.
    /// <para>设备报告错误、返回意外或畸形响应，或超过响应上限。</para></exception>
    /// <exception cref="TimeoutException">The response did not arrive in time. <para>响应未在时限内到达。</para></exception>
    /// <exception cref="IOException">The transport write or read failed or the transport is disconnected. <para>传输写入或读取失败，或传输已断开。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task SendUnlockCodeAsync(ReadOnlyMemory<byte> unlockCode, bool confirmed, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed)
        {
            throw Unconfirmed();
        }

        if (unlockCode.Length != HisiUpdateConstants.UnlockCodeLength)
        {
            throw new ArgumentException($"The unlock code must be exactly {HisiUpdateConstants.UnlockCodeLength} bytes.", nameof(unlockCode));
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw Busy();
        }

        try
        {
            EnsureReady();
            var command = HisiUpdateCommands.CreateUnlockCommand(unlockCode.Span);
            try
            {
                await SendCommandAsync(command, _options.UnlockTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                Invalidate();
                throw;
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>
    /// Writes one partition image as header, compressed data blocks and tail commands. The stream is read from its current
    /// position for exactly <paramref name="imageLength"/> bytes and left open.
    /// <para>按分区头、压缩数据块与分区尾命令写入一个分区镜像。从流的当前位置恰好读取
    /// <paramref name="imageLength"/> 字节，并保持流打开。</para>
    /// </summary>
    /// <param name="rawHeader">Raw partition header; bytes 92 and 93 are cleared and a trailing zero is appended for both the header and tail commands.
    /// <para>原始分区头；分区头与分区尾命令都会把字节 92 与 93 清零并在末尾追加一个零字节。</para></param>
    /// <param name="image">Readable image stream left open on return. <para>可读镜像流，返回后保持打开。</para></param>
    /// <param name="imageLength">Exact image length in bytes, 1 through <see cref="uint.MaxValue"/>. <para>精确镜像字节数，范围为 1 至 <see cref="uint.MaxValue"/>。</para></param>
    /// <param name="confirmed">Explicit authorization to write the partition. <para>明确授权写入分区。</para></param>
    /// <param name="progress">Optional receiver of cumulative bytes sent after each data block. <para>可选接收方，在每块数据发送后收到累计已发送字节数。</para></param>
    /// <param name="cancellationToken">Cancels block reads and transfers. <para>取消块读取与传输。</para></param>
    /// <returns>A task completing after the tail command receives the success response. <para>分区尾命令收到成功响应后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>. <para><paramref name="image"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="image"/> is unreadable or <paramref name="rawHeader"/> is empty. <para><paramref name="image"/> 不可读或 <paramref name="rawHeader"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rawHeader"/> exceeds the maximum header length or <paramref name="imageLength"/> is outside its range. <para><paramref name="rawHeader"/> 超过最大头部长度，或 <paramref name="imageLength"/> 超出范围。</para></exception>
    /// <exception cref="InvalidOperationException">The call is unconfirmed, the session is busy, not ready or invalidated. <para>调用未确认、会话忙碌、未就绪或已失效。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ended before <paramref name="imageLength"/> bytes were read; the error code is <c>comm.hisiupdate.stream_truncated</c>.
    /// <para>流在读取 <paramref name="imageLength"/> 字节前结束；错误码为 <c>comm.hisiupdate.stream_truncated</c>。</para></exception>
    /// <exception cref="InvalidDataException">A device response was an error, unexpected, malformed or oversized. <para>设备响应为错误、意外、畸形或超限。</para></exception>
    /// <exception cref="TimeoutException">A command response did not arrive in time. <para>命令响应未在时限内到达。</para></exception>
    /// <exception cref="IOException">The transport write or read failed or the transport is disconnected. <para>传输写入或读取失败，或传输已断开。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task WritePartitionAsync(ReadOnlyMemory<byte> rawHeader, Stream image, long imageLength, bool confirmed,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed)
        {
            throw Unconfirmed();
        }

        ArgumentNullException.ThrowIfNull(image);
        if (!image.CanRead)
        {
            throw new ArgumentException("The partition image stream must be readable.", nameof(image));
        }

        if (rawHeader.IsEmpty)
        {
            throw new ArgumentException("The partition header must not be empty.", nameof(rawHeader));
        }

        if (rawHeader.Length > HisiUpdateConstants.MaximumHeaderBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(rawHeader),
                $"The partition header must not exceed {HisiUpdateConstants.MaximumHeaderBytes} bytes.");
        }

        if (imageLength <= 0 || imageLength > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(imageLength),
                $"The partition image length must be between 1 and {uint.MaxValue} bytes.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw Busy();
        }

        try
        {
            EnsureReady();
            var fileSequence = HisiUpdatePartitionHeader.ReadFileSequence(rawHeader.Span);
            var headerCommand = HisiUpdateCommands.CreatePartitionHeaderCommand(rawHeader.Span);
            var tailCommand = HisiUpdateCommands.CreatePartitionTailCommand(rawHeader.Span);
            var tailTimeoutMilliseconds = ComputeTailTimeoutMilliseconds(imageLength);
            try
            {
                await WritePartitionCoreAsync(fileSequence, headerCommand, tailCommand, image, imageLength, tailTimeoutMilliseconds,
                    progress, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                Invalidate();
                throw;
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>
    /// Sends the reboot command (<c>0x0A</c>) and waits for the success response.
    /// <para>发送重启命令（<c>0x0A</c>）并等待成功响应。</para>
    /// </summary>
    /// <param name="confirmed">Explicit authorization to send the reboot command. <para>明确授权发送重启命令。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the success response. <para>收到成功响应后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The call is unconfirmed, the session is busy, not ready or invalidated. <para>调用未确认、会话忙碌、未就绪或已失效。</para></exception>
    /// <exception cref="InvalidDataException">The device reported an error, returned an unexpected or malformed response, or exceeded the response limit. <para>设备报告错误、返回意外或畸形响应，或超过响应上限。</para></exception>
    /// <exception cref="TimeoutException">The response did not arrive in time. <para>响应未在时限内到达。</para></exception>
    /// <exception cref="IOException">The transport write or read failed or the transport is disconnected. <para>传输写入或读取失败，或传输已断开。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public Task RebootAsync(bool confirmed, CancellationToken cancellationToken = default) =>
        SendRebootCommandAsync(force: false, confirmed, cancellationToken);

    /// <summary>
    /// Sends the force-reboot command (<c>0x32</c>) and waits for the success response.
    /// <para>发送强制重启命令（<c>0x32</c>）并等待成功响应。</para>
    /// </summary>
    /// <param name="confirmed">Explicit authorization to send the force-reboot command. <para>明确授权发送强制重启命令。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the success response. <para>收到成功响应后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">The call is unconfirmed, the session is busy, not ready or invalidated. <para>调用未确认、会话忙碌、未就绪或已失效。</para></exception>
    /// <exception cref="InvalidDataException">The device reported an error, returned an unexpected or malformed response, or exceeded the response limit. <para>设备报告错误、返回意外或畸形响应，或超过响应上限。</para></exception>
    /// <exception cref="TimeoutException">The response did not arrive in time. <para>响应未在时限内到达。</para></exception>
    /// <exception cref="IOException">The transport write or read failed or the transport is disconnected. <para>传输写入或读取失败，或传输已断开。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public Task ForceRebootAsync(bool confirmed, CancellationToken cancellationToken = default) =>
        SendRebootCommandAsync(force: true, confirmed, cancellationToken);

    /// <summary>
    /// Invalidates this session without disposing the lease-owned transport; repeated calls are harmless.
    /// <para>使会话失效但不释放租约所有的传输；重复调用无副作用。</para>
    /// </summary>
    public void Dispose() => _disposed = true;

    private async Task HandshakeCoreAsync(CancellationToken cancellationToken)
    {
        var command = HisiUpdateCommands.CreateHandshakeCommand();
        var receivedAny = false;
        for (var attempt = 1; attempt <= _options.HandshakeAttempts; attempt++)
        {
            CheckActive(cancellationToken);
            await WriteAllAsync(command, _options.WriteTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            await DelayAsync(_options.HandshakeSettleDelayMilliseconds, cancellationToken).ConfigureAwait(false);
            var (matched, received) = await ReadHandshakeResponseAsync(cancellationToken).ConfigureAwait(false);
            receivedAny |= received > 0;
            if (matched)
            {
                return;
            }

            if (attempt < _options.HandshakeAttempts)
            {
                await DelayAsync(_options.HandshakeRetryDelayMilliseconds, cancellationToken).ConfigureAwait(false);
            }
        }

        if (receivedAny)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The device did not answer the USB Update handshake with the expected prefix."),
                new ErrorCode(HisiUpdateErrorCodes.HandshakeFailed));
        }

        throw ErrorCodeTag.Tag(new TimeoutException("The device did not answer the USB Update handshake within the allowed attempts."),
            new ErrorCode(HisiUpdateErrorCodes.Timeout));
    }

    private async Task<(bool Matched, int Received)> ReadHandshakeResponseAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var total = 0;
        while (true)
        {
            CheckActive(cancellationToken);
            var elapsedMilliseconds = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var remaining = _options.HandshakeResponseTimeoutMilliseconds - elapsedMilliseconds;
            if (remaining <= 0)
            {
                return (false, total);
            }

            var read = 0;
            try
            {
                read = await ReadChunkAsync(_responseBuffer, total, _responseBuffer.Length - total, remaining, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return (false, total);
            }

            if (read == 0)
            {
                return (false, total);
            }

            total += read;
            if (_responseBuffer.AsSpan(0, total).IndexOf(HisiUpdateCommands.HandshakeReplyPrefix) >= 0)
            {
                return (true, total);
            }

            if (total == _responseBuffer.Length)
            {
                throw ResponseTooLong("handshake");
            }
        }
    }

    private async Task WritePartitionCoreAsync(uint fileSequence, byte[] headerCommand, byte[] tailCommand, Stream image, long imageLength,
        int tailTimeoutMilliseconds, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        CheckActive(cancellationToken);
        await SendCommandAsync(headerCommand, _options.HeaderTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
        var reusableLength = (int)Math.Min(HisiUpdateConstants.PartitionBlockSize, imageLength);
        var reusableBlock = new byte[reusableLength];
        var remaining = imageLength;
        var address = 0u;
        var transferred = 0L;
        while (remaining > 0)
        {
            var blockLength = (int)Math.Min(HisiUpdateConstants.PartitionBlockSize, remaining);
            var block = blockLength == reusableBlock.Length ? reusableBlock : new byte[blockLength];
            await ReadBlockAsync(image, block, cancellationToken).ConfigureAwait(false);
            var compressed = CompressionService.Compress(block, CompressionFormat.Zlib, _compressionOptions);
            var command = HisiUpdateCommands.CreatePartitionDataCommand(fileSequence, address, blockLength, compressed);
            var timeoutMilliseconds = ComputeDataTimeoutMilliseconds(compressed.Length);
            await SendCommandAsync(command, timeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            address = unchecked(address + (uint)blockLength);
            remaining -= blockLength;
            transferred += blockLength;
            progress?.Report(transferred);
        }

        await SendCommandAsync(tailCommand, tailTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendCommandAsync(byte[] command, int responseTimeoutMilliseconds, CancellationToken cancellationToken)
    {
        CheckActive(cancellationToken);
        await WriteAllAsync(command, _options.WriteTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
        var (start, length) = await ReadResponseFrameAsync(responseTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
        ClassifyResponse(_responseBuffer.AsSpan(start, length));
        await DelayAsync(_options.CommandSettleDelayMilliseconds, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(int Start, int Length)> ReadResponseFrameAsync(int timeoutMilliseconds, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var total = 0;
        while (true)
        {
            CheckActive(cancellationToken);
            var elapsedMilliseconds = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var remaining = timeoutMilliseconds - elapsedMilliseconds;
            if (remaining <= 0)
            {
                throw TimeoutExceptionFor(timeoutMilliseconds);
            }

            var read = await ReadChunkAsync(_responseBuffer, total, _responseBuffer.Length - total, remaining, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw TimeoutExceptionFor(timeoutMilliseconds);
            }

            total += read;
            var buffered = _responseBuffer.AsSpan(0, total);
            var start = buffered.IndexOf(HisiUpdateConstants.FrameDelimiter);
            if (start < 0)
            {
                if (total == _responseBuffer.Length)
                {
                    throw ResponseTooLong("command");
                }

                continue;
            }

            var closingOffset = buffered[(start + 1)..].IndexOf(HisiUpdateConstants.FrameDelimiter);
            if (closingOffset < 0)
            {
                if (total == _responseBuffer.Length)
                {
                    throw ResponseTooLong("command");
                }

                continue;
            }

            var closing = start + 1 + closingOffset;
            return (start, closing - start + 1);
        }
    }

    private async Task WriteAllAsync(byte[] data, int timeoutMilliseconds, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            CheckActive(cancellationToken);
            var count = Math.Min(HisiUpdateConstants.MaximumWriteChunkBytes, data.Length - offset);
            long written;
            try
            {
                written = await _transport.WriteAsync(data, offset, count, timeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException error) when (ErrorCodeTag.Resolve(error) is null)
            {
                throw ErrorCodeTag.Tag(new TimeoutException($"The USB Update transport write timed out after {timeoutMilliseconds} ms.", error),
                    new ErrorCode(HisiUpdateErrorCodes.Timeout));
            }
            catch (IOException error) when (ErrorCodeTag.Resolve(error) is null)
            {
                throw ErrorCodeTag.Tag(new IOException("The USB Update transport write failed.", error),
                    new ErrorCode(HisiUpdateErrorCodes.WriteFailed));
            }

            if (written <= 0 || written > count)
            {
                throw ErrorCodeTag.Tag(new IOException($"The USB Update transport wrote {written} of {count} bytes."),
                    new ErrorCode(HisiUpdateErrorCodes.WriteFailed));
            }

            offset += (int)written;
        }
    }

    private async Task<int> ReadChunkAsync(byte[] buffer, int offset, int length, int timeoutMilliseconds, CancellationToken cancellationToken)
    {
        if (length <= 0)
        {
            return 0;
        }

        int read;
        try
        {
            read = await _transport.ReadAsync(buffer, offset, length, timeoutMilliseconds, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException error) when (ErrorCodeTag.Resolve(error) is null)
        {
            throw ErrorCodeTag.Tag(new TimeoutException($"The USB Update transport read timed out after {timeoutMilliseconds} ms.", error),
                new ErrorCode(HisiUpdateErrorCodes.Timeout));
        }
        catch (IOException error) when (ErrorCodeTag.Resolve(error) is null)
        {
            throw ErrorCodeTag.Tag(new IOException("The USB Update transport read failed.", error),
                new ErrorCode(HisiUpdateErrorCodes.ReadFailed));
        }

        if (read < 0 || read > length)
        {
            throw ErrorCodeTag.Tag(new IOException($"The USB Update transport reported {read} bytes for a {length}-byte read."),
                new ErrorCode(HisiUpdateErrorCodes.ReadFailed));
        }

        return read;
    }

    private static async Task ReadBlockAsync(Stream image, byte[] block, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < block.Length)
        {
            var read = await image.ReadAsync(block.AsMemory(offset, block.Length - offset), cancellationToken).ConfigureAwait(false);
            if (read <= 0)
            {
                throw ErrorCodeTag.Tag(new EndOfStreamException("The partition image stream ended before the declared length."),
                    new ErrorCode(HisiUpdateErrorCodes.StreamTruncated));
            }

            offset += read;
        }
    }

    private static void ClassifyResponse(ReadOnlySpan<byte> frame)
    {
        var inner = frame[1..^1];
        if (inner.IsEmpty)
        {
            throw ResponseInvalid($"The USB Update response frame is empty: {FormatHex(inner)}.", null);
        }

        if (inner[0] == HisiUpdateConstants.DeviceErrorStatus)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException($"The USB Update device reported error 0x03: {FormatHex(inner)}."),
                new ErrorCode(HisiUpdateErrorCodes.DeviceError));
        }

        byte[] decoded;
        try
        {
            decoded = HisiUpdateFrameCodec.Unescape(inner);
        }
        catch (InvalidDataException error)
        {
            throw ResponseInvalid($"The USB Update response frame is not valid escaped data: {FormatHex(inner)}.", error);
        }

        if (decoded.Length != 3 || decoded[0] != HisiUpdateConstants.SuccessStatus)
        {
            throw ResponseInvalid($"The USB Update response frame is not the expected success frame: {FormatHex(inner)}.", null);
        }

        var expected = BinaryPrimitives.ReadUInt16LittleEndian(decoded.AsSpan(1));
        var actual = Crc16X25.Compute(decoded.AsSpan(0, 1));
        if (expected != actual)
        {
            throw ResponseInvalid($"The USB Update response checksum 0x{expected:X4} does not match 0x{actual:X4}: {FormatHex(inner)}.", null);
        }
    }

    private void EnsureReady()
    {
        var state = Volatile.Read(ref _state);
        if (state == (int)HisiUpdateSessionState.Invalidated)
        {
            throw SessionInvalid();
        }

        if (state != (int)HisiUpdateSessionState.Ready)
        {
            throw ErrorCodeTag.Tag(new InvalidOperationException("The USB Update session is not ready; complete the handshake first."),
                new ErrorCode(HisiUpdateErrorCodes.NotReady));
        }
    }

    private async Task SendRebootCommandAsync(bool force, bool confirmed, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!confirmed)
        {
            throw Unconfirmed();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw Busy();
        }

        try
        {
            EnsureReady();
            var command = force ? HisiUpdateCommands.CreateForceRebootCommand() : HisiUpdateCommands.CreateRebootCommand();
            try
            {
                await SendCommandAsync(command, _options.RebootTimeoutMilliseconds, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                Invalidate();
                throw;
            }
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private void CheckActive(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_transport.IsConnected)
        {
            throw ErrorCodeTag.Tag(new IOException("The USB Update transport is disconnected."),
                new ErrorCode(HisiUpdateErrorCodes.Disconnected));
        }
    }

    private int ComputeDataTimeoutMilliseconds(int compressedLength)
    {
        var megabytes = compressedLength / 1024.0 / 1024.0;
        var seconds = Math.Clamp(megabytes * 1.5, _options.MinimumDataTimeoutMilliseconds / 1000.0, _options.MaximumDataTimeoutMilliseconds / 1000.0);
        return (int)(seconds * 1000.0);
    }

    private int ComputeTailTimeoutMilliseconds(long imageLength)
    {
        var megabytes = imageLength / 1024.0 / 1024.0;
        var milliseconds = Math.Clamp(_options.TailBaseTimeoutMilliseconds + (megabytes * 100.0),
            (double)_options.MinimumTailTimeoutMilliseconds, _options.MaximumTailTimeoutMilliseconds);
        return (int)milliseconds;
    }

    private void Invalidate()
    {
        if (!_disposed)
        {
            Volatile.Write(ref _state, (int)HisiUpdateSessionState.Invalidated);
        }
    }

    private static Task DelayAsync(int milliseconds, CancellationToken cancellationToken) =>
        milliseconds > 0 ? Task.Delay(milliseconds, cancellationToken) : Task.CompletedTask;

    private static TimeoutException TimeoutExceptionFor(int responseTimeoutMilliseconds) =>
        ErrorCodeTag.Tag(new TimeoutException($"The USB Update device did not return a response within {responseTimeoutMilliseconds} ms."),
            new ErrorCode(HisiUpdateErrorCodes.Timeout));

    private InvalidDataException ResponseTooLong(string stage) =>
        ErrorCodeTag.Tag(new InvalidDataException($"The USB Update {stage} response exceeded the {_options.MaximumResponseBytes}-byte limit."),
            new ErrorCode(HisiUpdateErrorCodes.ResponseTooLong));

    private static InvalidDataException ResponseInvalid(string message, Exception? innerException) =>
        ErrorCodeTag.Tag(innerException is null ? new InvalidDataException(message) : new InvalidDataException(message, innerException),
            new ErrorCode(HisiUpdateErrorCodes.ResponseInvalid));

    private static string FormatHex(ReadOnlySpan<byte> data) =>
        Convert.ToHexString(data[..Math.Min(data.Length, 32)]);

    private static InvalidOperationException Unconfirmed() =>
        ErrorCodeTag.Tag(new InvalidOperationException("The USB Update operation requires explicit confirmation."),
            new ErrorCode(HisiUpdateErrorCodes.Unconfirmed));

    private static InvalidOperationException Busy() =>
        ErrorCodeTag.Tag(new InvalidOperationException("Another USB Update operation is already in progress."),
            new ErrorCode(HisiUpdateErrorCodes.Busy));

    private static InvalidOperationException SessionInvalid() =>
        ErrorCodeTag.Tag(new InvalidOperationException("The USB Update session was invalidated; open a new lease and session."),
            new ErrorCode(HisiUpdateErrorCodes.SessionInvalid));
}