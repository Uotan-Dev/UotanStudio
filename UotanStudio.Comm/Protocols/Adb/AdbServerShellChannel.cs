using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Diagnostics;

namespace UotanStudio.Comm.Protocols.Adb;

/// <summary>
/// Supplies a byte stream for one service on an already transported adb server connection.
/// <para>在已建立传输的 adb server 连接上为单个 service 提供字节流。</para>
/// </summary>
internal interface IAdbServerServiceSource
{
    /// <summary>
    /// Opens one service request on the shared transport; the returned stream is owned by the caller but never
    /// closes the shared transport.
    /// <para>在共享传输上打开一个 service 请求；返回的流由调用方持有，但绝不关闭共享传输。</para>
    /// </summary>
    /// <param name="service">The raw ADB service name, such as <c>shell,v2:id</c>.
    /// <para>原始 ADB 服务名，如 <c>shell,v2:id</c>。</para></param>
    /// <returns>A service-scoped byte stream. <para>仅限该 service 的字节流。</para></returns>
    Stream Open(string service);
}

/// <summary>
/// A reusable shell channel over one <c>host:transport:</c> connection to the server-owned target. Shell
/// commands are serialized and each one opens its own service stream on that connection, so repeated commands
/// do not pay for a new <see cref="System.Net.Sockets.TcpClient"/> or its connect timeout. The target identity
/// comes only from the <c>AdbServerServices</c> instance that created the channel; no routing decision is made
/// here and no direct USB session is ever opened.
/// <para>基于到 server 所持有目标的单条 <c>host:transport:</c> 连接的可复用 shell 通道。命令被严格串行化，每条命令
/// 在该连接上打开自己的 service 流，因此重复命令无需新建 <see cref="System.Net.Sockets.TcpClient"/> 或承担其连接
/// 超时。目标身份只来自创建本通道的 <c>AdbServerServices</c> 实例；此处不做任何路由决策，也绝不打开直连 USB 会话。</para>
/// </summary>
public sealed class AdbServerShellChannel : IAsyncDisposable, IAdbServerServiceSource
{
    /// <summary>Default per-read and gate-wait budget, matching <c>AdbSession.ExecuteCommand</c>.
    /// <para>默认的单次读取与闸门等待预算，与 <c>AdbSession.ExecuteCommand</c> 一致。</para></summary>
    private const int DefaultTimeoutMs = 30000;

    /// <summary>Upper bound on bytes drained after a completed service before the next request is written.
    /// <para>service 完成后、下一条请求写出之前允许排空的字节上限。</para></summary>
    private const int DrainLimitBytes = 64 * 1024;

    private readonly Stream _transport;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationToken _activeCancellation;
    private int _broken;
    private int _disposed;

    /// <summary>
    /// Wraps an already transported adb server socket; the channel owns and disposes it.
    /// <para>包装一条已完成传输升级的 adb server 套接字；通道持有并负责释放它。</para>
    /// </summary>
    /// <param name="transport">The connected transport stream.<para>已连接的传输流。</para></param>
    internal AdbServerShellChannel(Stream transport)
        => _transport = transport ?? throw new ArgumentNullException(nameof(transport));

    /// <summary>
    /// Gets whether the channel can still open another shell service. A cancelled, timed-out or faulted
    /// command leaves the byte stream at an unknown service boundary and marks the channel unusable.
    /// <para>获取通道是否仍可打开下一条 shell service。被取消、超时或故障的命令会使字节流停留在未知的 service
    /// 边界上，从而把通道标记为不可用。</para>
    /// </summary>
    /// <value><see langword="true"/> while the channel is open and no command broke the stream.
    /// <para>通道未释放且没有命令破坏字节流时为 <see langword="true"/>。</para></value>
    public bool IsUsable => Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _broken) == 0;

    /// <summary>
    /// Runs one shell command to completion and returns its combined output, normalized like
    /// <c>AdbServerServices.RunShellAsync</c>.
    /// <para>运行一条 shell 命令直至结束，并返回按 <c>AdbServerServices.RunShellAsync</c> 规则归一化的合并输出。</para>
    /// </summary>
    /// <param name="command">The shell command text.<para>shell 命令文本。</para></param>
    /// <param name="cancellationToken">Cancels the command; a cancelled command invalidates the channel.
    /// <para>取消命令；被取消的命令会使通道失效。</para></param>
    /// <returns>UTF-8 output with CRLF normalized to LF and trailing newlines trimmed.
    /// <para>UTF-8 输出，CRLF 已归一化为 LF，尾部换行已去除。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="command"/> is blank.
    /// <para><paramref name="command"/> 为空。</para></exception>
    /// <exception cref="IOException">The service request failed or the channel is no longer usable.
    /// <para>service 请求失败，或通道已不可用。</para></exception>
    /// <exception cref="TimeoutException">A read or the gate wait exceeded its budget.
    /// <para>读取或闸门等待超过预算。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public ValueTask<string> RunShellAsync(string command, CancellationToken cancellationToken = default)
        => RunShellAsync(command, DefaultTimeoutMs, cancellationToken);

    /// <summary>
    /// Runs one shell command with an explicit per-read budget.
    /// <para>以显式的单次读取预算运行一条 shell 命令。</para>
    /// </summary>
    /// <param name="command">The shell command text.<para>shell 命令文本。</para></param>
    /// <param name="timeoutMs">Per-read wait in milliseconds; also bounds the wait for the channel gate.
    /// <para>单次读取的等待毫秒数，同时限制通道闸门的等待。</para></param>
    /// <param name="cancellationToken">Cancels the command.<para>取消命令。</para></param>
    /// <returns>The normalized command output.<para>归一化后的命令输出。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="command"/> is blank.
    /// <para><paramref name="command"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 不是正数。</para></exception>
    /// <exception cref="IOException">The service request failed or the channel is no longer usable.
    /// <para>service 请求失败，或通道已不可用。</para></exception>
    /// <exception cref="TimeoutException">A read or the gate wait exceeded its budget.
    /// <para>读取或闸门等待超过预算。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public async ValueTask<string> RunShellAsync(string command, int timeoutMs, CancellationToken cancellationToken)
    {
        var result = await ExecuteCommandAsync(command, timeoutMs, cancellationToken).ConfigureAwait(false);
        var text = Encoding.UTF8.GetString(result.Stdout);
        if (result.Stderr.Length > 0)
        {
            text += Encoding.UTF8.GetString(result.Stderr);
        }

        return text.Replace("\r\n", "\n").TrimEnd('\n');
    }

    /// <summary>
    /// Executes one shell command on the shared transport and returns its stdout, stderr and exit code.
    /// <para>在共享传输上执行一条 shell 命令，并返回其 stdout、stderr 和退出码。</para>
    /// </summary>
    /// <param name="command">The shell command text.<para>shell 命令文本。</para></param>
    /// <param name="cancellationToken">Cancels the command.<para>取消命令。</para></param>
    /// <returns>The shell result.<para>shell 执行结果。</para></returns>
    /// <exception cref="IOException">The channel is no longer usable.<para>通道已不可用。</para></exception>
    /// <exception cref="TimeoutException">A read or the gate wait exceeded its budget.
    /// <para>读取或闸门等待超过预算。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public ValueTask<ShellResult> ExecuteCommandAsync(string command, CancellationToken cancellationToken = default)
        => ExecuteCommandAsync(command, DefaultTimeoutMs, cancellationToken);

    /// <summary>
    /// Executes one shell command with an explicit per-read budget, reusing the existing shell v2 client.
    /// <para>以显式的单次读取预算执行一条 shell 命令，复用现有的 shell v2 客户端。</para>
    /// </summary>
    /// <param name="command">The shell command text.<para>shell 命令文本。</para></param>
    /// <param name="timeoutMs">Per-read wait in milliseconds; also bounds the wait for the channel gate.
    /// <para>单次读取的等待毫秒数，同时限制通道闸门的等待。</para></param>
    /// <param name="cancellationToken">Cancels the command.<para>取消命令。</para></param>
    /// <returns>The shell result.<para>shell 执行结果。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="command"/> is blank.
    /// <para><paramref name="command"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is not positive.
    /// <para><paramref name="timeoutMs"/> 不是正数。</para></exception>
    /// <exception cref="IOException">The channel is no longer usable.<para>通道已不可用。</para></exception>
    /// <exception cref="TimeoutException">A read or the gate wait exceeded its budget.
    /// <para>读取或闸门等待超过预算。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public async ValueTask<ShellResult> ExecuteCommandAsync(string command, int timeoutMs, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeoutMs, 1);
        ThrowIfUnavailable();

        using var gateWait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        gateWait.CancelAfter(timeoutMs);
        var entered = false;
        try
        {
            await _gate.WaitAsync(gateWait.Token).ConfigureAwait(false);
            entered = true;
            ThrowIfUnavailable();
            _activeCancellation = cancellationToken;

            using var connection = new AdbConnection(this);
            connection.Connect();
            var shell = new AdbShellClient(connection, command);
            var result = await shell.ExecuteAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !entered)
        {
            throw new TimeoutException($"ADB shell channel gate wait exceeded {timeoutMs} ms.");
        }
        catch (TimeoutException) when (cancellationToken.IsCancellationRequested && entered)
        {
            Invalidate();
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException) when (entered)
        {
            Invalidate();
            throw;
        }
        catch (Exception) when (entered)
        {
            Invalidate();
            throw;
        }
        finally
        {
            if (entered)
            {
                _activeCancellation = default;
                await DrainAfterServiceAsync().ConfigureAwait(false);
                _gate.Release();
            }
        }
    }

    /// <summary>
    /// Opens one service request on the shared transport. Called by <see cref="AdbConnection"/> under the
    /// command gate, so no other command can read or write the transport while the request is in flight.
    /// <para>在共享传输上打开一个 service 请求。由 <see cref="AdbConnection"/> 在命令闸门内调用，因此请求进行中
    /// 不会有其他命令读写该传输。</para>
    /// </summary>
    /// <param name="service">The raw service name.<para>原始 service 名称。</para></param>
    /// <returns>A service-scoped stream that does not own the transport.
    /// <para>不持有传输的、仅限该 service 的流。</para></returns>
    Stream IAdbServerServiceSource.Open(string service)
    {
        ThrowIfUnavailable();
        try
        {
            AdbServerServices.RequestAsync(_transport, service, _activeCancellation)
                .GetAwaiter().GetResult();
            return new ChannelServiceStream(this);
        }
        catch (Exception)
        {
            Invalidate();
            throw;
        }
    }

    /// <summary>Reads service bytes under the command's cancellation token.
    /// <para>在命令的取消令牌下读取 service 字节。</para></summary>
    /// <param name="buffer">The destination buffer.<para>目标缓冲区。</para></param>
    /// <param name="cancellationToken">The command token.<para>命令令牌。</para></param>
    /// <returns>The bytes read, or zero at the end of the service.
    /// <para>读到的字节数；service 结束时为零。</para></returns>
    internal async ValueTask<int> ReadServiceAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        try
        {
            return await _transport.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Invalidate();
            throw;
        }
        catch (Exception)
        {
            Invalidate();
            throw;
        }
    }

    /// <summary>Writes service bytes under the command's cancellation token.
    /// <para>在命令的取消令牌下写入 service 字节。</para></summary>
    /// <param name="data">The bytes to write.<para>待写入字节。</para></param>
    /// <param name="cancellationToken">The command token.<para>命令令牌。</para></param>
    internal async ValueTask WriteServiceAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        try
        {
            await _transport.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Invalidate();
            throw;
        }
        catch (Exception)
        {
            Invalidate();
            throw;
        }
    }

    /// <summary>
    /// Discards bytes already queued after a finished service so they cannot be parsed as the next request's
    /// reply. A peer that keeps sending past the cap leaves the boundary unknown and breaks the channel.
    /// <para>丢弃已结束 service 之后已排队的字节，防止它们被当作下一条请求的应答。对端持续发送超过上限时，
    /// 边界不再可靠，通道随即失效。</para></summary>
    private async ValueTask DrainAfterServiceAsync()
    {
        if (Volatile.Read(ref _broken) != 0)
        {
            return;
        }

        try
        {
            var buffer = new byte[4096];
            var drained = 0;
            while (_transport is NetworkStream network && network.DataAvailable && drained < DrainLimitBytes)
            {
                var count = await _transport.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false);
                if (count <= 0)
                {
                    Invalidate();
                    return;
                }

                drained += count;
            }

            if (drained >= DrainLimitBytes)
            {
                Invalidate();
            }
        }
        catch (Exception)
        {
            Invalidate();
        }
    }

    private void Invalidate()
    {
        if (Interlocked.CompareExchange(ref _broken, 1, 0) == 0)
        {
            CommTrace.State("adb-shell-channel",
                "Channel invalidated: an incomplete shell service left the server socket at an unknown boundary.");
        }
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Volatile.Read(ref _broken) != 0)
        {
            throw new IOException("The ADB server shell channel was invalidated by a cancelled, timed-out or failed command.");
        }
    }

    /// <summary>
    /// Closes the shared transport once, after any in-flight command has left the gate.
    /// <para>在在途命令退出闸门后，一次性关闭共享传输。</para></summary>
    /// <returns>A task completing after the transport is disposed.<para>传输释放后完成的任务。</para></returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.CompareExchange(ref _disposed, 1, 0) != 0)
        {
            return;
        }

        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// A non-owning byte view over one service on the shared transport. Disposing it ends only this service;
    /// the transport and the channel gate stay alive for the next command.
    /// <para>共享传输上单个 service 的非拥有字节视图。释放它只结束该 service；传输与通道闸门为下一条命令保留。</para>
    /// </summary>
    /// <param name="owner">The owning channel.<para>所属通道。</para></param>
    private sealed class ChannelServiceStream(AdbServerShellChannel owner) : Stream
    {
        private bool _disposed;

        /// <summary>Gets whether reads are supported. <para>获取是否支持读取。</para></summary>
        /// <value><see langword="true"/>. <para>为 <see langword="true"/>。</para></value>
        public override bool CanRead => true;

        /// <summary>Gets whether seeking is supported. <para>获取是否支持定位。</para></summary>
        /// <value><see langword="false"/>. <para>为 <see langword="false"/>。</para></value>
        public override bool CanSeek => false;

        /// <summary>Gets whether writes are supported. <para>获取是否支持写入。</para></summary>
        /// <value><see langword="true"/>. <para>为 <see langword="true"/>。</para></value>
        public override bool CanWrite => true;

        /// <summary>Gets whether timeout properties are honoured. <para>获取是否遵循超时属性。</para></summary>
        /// <value><see langword="true"/>. <para>为 <see langword="true"/>。</para></value>
        public override bool CanTimeout => true;

        /// <summary>Gets or sets the read timeout; deadlines are actually enforced by the command token.
        /// <para>获取或设置读取超时；实际期限由命令令牌强制执行。</para></summary>
        /// <value>The stored timeout in milliseconds.<para>保存的毫秒级超时。</para></value>
        public override int ReadTimeout { get; set; } = Timeout.Infinite;

        /// <summary>Gets or sets the write timeout; deadlines are actually enforced by the command token.
        /// <para>获取或设置写入超时；实际期限由命令令牌强制执行。</para></summary>
        /// <value>The stored timeout in milliseconds.<para>保存的毫秒级超时。</para></value>
        public override int WriteTimeout { get; set; } = Timeout.Infinite;

        /// <summary>Not supported for a service stream. <para>service 流不支持。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override long Length => throw new NotSupportedException();

        /// <summary>Not supported for a service stream. <para>service 流不支持。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <summary>Synchronous reads are not used by the shell client. <para>shell 客户端不使用同步读取。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>Synchronous reads are not used by the shell client. <para>shell 客户端不使用同步读取。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override int Read(Span<byte> buffer) => throw new NotSupportedException();

        /// <summary>Reads service bytes asynchronously. <para>异步读取 service 字节。</para></summary>
        /// <param name="buffer">The destination buffer.<para>目标缓冲区。</para></param>
        /// <param name="cancellationToken">The command token.<para>命令令牌。</para></param>
        /// <returns>The bytes read, or zero at the end of the service.
        /// <para>读到的字节数；service 结束时为零。</para></returns>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => owner.ReadServiceAsync(buffer, cancellationToken);

        /// <summary>Synchronous writes are not used by the shell client. <para>shell 客户端不使用同步写入。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        /// <summary>Synchronous writes are not used by the shell client. <para>shell 客户端不使用同步写入。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();

        /// <summary>Writes service bytes asynchronously. <para>异步写入 service 字节。</para></summary>
        /// <param name="buffer">The bytes to write.<para>待写入字节。</para></param>
        /// <param name="cancellationToken">The command token.<para>命令令牌。</para></param>
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => owner.WriteServiceAsync(buffer, cancellationToken);

        /// <summary>Does nothing; writes reach the transport immediately.
        /// <para>不执行操作；写入即时到达传输。</para></summary>
        public override void Flush() { }

        /// <summary>Completes immediately. <para>立即完成。</para></summary>
        /// <param name="cancellationToken">Unused token. <para>未使用的令牌。</para></param>
        /// <returns>A completed task. <para>已完成的任务。</para></returns>
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        /// <summary>Not supported. <para>不支持。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        /// <summary>Not supported. <para>不支持。</para></summary>
        /// <exception cref="NotSupportedException">Always. <para>总是抛出。</para></exception>
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <summary>Ends this service without disposing the shared transport.
        /// <para>结束本 service，而不释放共享传输。</para></summary>
        /// <param name="disposing">When <see langword="true"/>, managed state is released.
        /// <para>为 <see langword="true"/> 时释放托管状态。</para></param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
            }

            base.Dispose(disposing);
        }

        /// <summary>Ends this service without disposing the shared transport.
        /// <para>结束本 service，而不释放共享传输。</para></summary>
        /// <returns>A completed value task. <para>已完成的值任务。</para></returns>
        public override ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}