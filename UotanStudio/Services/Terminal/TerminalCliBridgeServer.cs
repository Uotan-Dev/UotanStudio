using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace UotanStudio.Services.Terminal;

/// <summary>
/// Context passed to a terminal CLI bridge handler for one intercepted <c>adb</c>, <c>fastboot</c>,
/// or <c>hdc</c> invocation.
/// <para>一次被拦截的 <c>adb</c>、<c>fastboot</c> 或 <c>hdc</c> 调用传给终端 CLI 桥接处理器的上下文。</para>
/// </summary>
internal sealed class TerminalCliInvocation
{
    private readonly Func<byte, ReadOnlyMemory<byte>, CancellationToken, Task> _sendFrame;

    internal TerminalCliInvocation(
        string tool,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Stream standardInput,
        Func<byte, ReadOnlyMemory<byte>, CancellationToken, Task> sendFrame)
    {
        Tool = tool;
        WorkingDirectory = workingDirectory;
        Arguments = arguments;
        StandardInput = standardInput;
        _sendFrame = sendFrame;
        StandardOutput = new FrameWriterStream(TerminalCliBridgeProtocol.FrameStdout, sendFrame);
        StandardError = new FrameWriterStream(TerminalCliBridgeProtocol.FrameStderr, sendFrame);
    }

    internal string Tool { get; }
    internal string WorkingDirectory { get; }
    internal IReadOnlyList<string> Arguments { get; }
    internal Stream StandardInput { get; }
    internal Stream StandardOutput { get; }
    internal Stream StandardError { get; }

    internal Task WriteStdoutAsync(string text, CancellationToken cancellationToken = default)
        => string.IsNullOrEmpty(text)
            ? Task.CompletedTask
            : _sendFrame(TerminalCliBridgeProtocol.FrameStdout, Encoding.UTF8.GetBytes(text), cancellationToken);

    internal Task WriteStdoutLineAsync(string text, CancellationToken cancellationToken = default)
        => WriteStdoutAsync(text + Environment.NewLine, cancellationToken);

    internal Task WriteStderrAsync(string text, CancellationToken cancellationToken = default)
        => string.IsNullOrEmpty(text)
            ? Task.CompletedTask
            : _sendFrame(TerminalCliBridgeProtocol.FrameStderr, Encoding.UTF8.GetBytes(text), cancellationToken);

    internal Task WriteStderrLineAsync(string text, CancellationToken cancellationToken = default)
        => WriteStderrAsync(text + Environment.NewLine, cancellationToken);

    private sealed class FrameWriterStream(
        byte frameType,
        Func<byte, ReadOnlyMemory<byte>, CancellationToken, Task> sendFrame) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (count <= 0)
            {
                return;
            }

            sendFrame(frameType, buffer.AsMemory(offset, count), CancellationToken.None).GetAwaiter().GetResult();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty)
            {
                return;
            }

            await sendFrame(frameType, buffer, cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>
/// Per-host local named-pipe server that receives intercepted <c>adb</c>, <c>fastboot</c>, and
/// <c>hdc</c> commands from integrated terminal shells and executes them in-process against the
/// host's native <c>UotanStudio.Comm</c> device stack.
/// <para>宿主级本地命名管道服务：接收集成终端 Shell 拦截的 <c>adb</c>、<c>fastboot</c> 与 <c>hdc</c> 命令，
/// 并在进程内通过宿主原生的 <c>UotanStudio.Comm</c> 设备栈执行。</para>
/// </summary>
public sealed class TerminalCliBridgeServer : IDisposable
{
    private const string PipeNamePrefix = "UotanStudio.TermCli.";
    private const int RequestTimeoutSeconds = 10;
    private const int ListenerRetryDelayMilliseconds = 200;

    private static readonly Lock SharedGate = new();
    private static TerminalCliBridgeServer? _shared;

    private readonly Func<TerminalCliInvocation, CancellationToken, Task<int>> _handler;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly byte[] _tokenBytes;
    private int _disposed;

    internal TerminalCliBridgeServer(Func<TerminalCliInvocation, CancellationToken, Task<int>> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handler = handler;
        PipeName = PipeNamePrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        _tokenBytes = Encoding.UTF8.GetBytes(Token);
        _ = Task.Run(() => ServeAsync(_shutdown.Token));
    }

    /// <summary>Gets the shared host bridge server, starting it lazily on first terminal spawn.
    /// <para>获取共享的宿主桥接服务，在首次启动终端时惰性启动。</para></summary>
    internal static TerminalCliBridgeServer GetOrStartShared()
    {
        lock (SharedGate)
        {
            if (_shared is not null && Volatile.Read(ref _shared._disposed) == 0)
            {
                return _shared;
            }

            _shared = new TerminalCliBridgeServer((invocation, ct) =>
                TerminalCliCommandDispatcher.ExecuteAsync(
                    new HostTerminalDeviceGateway(App.DeviceMonitor), invocation, ct));
            return _shared;
        }
    }

    /// <summary>Stops and disposes the shared host bridge server when the desktop exits.
    /// <para>桌面退出时停止并释放共享的宿主桥接服务。</para></summary>
    public static void StopShared()
    {
        TerminalCliBridgeServer? instance;
        lock (SharedGate)
        {
            instance = _shared;
            _shared = null;
        }

        instance?.Dispose();
    }

    internal string PipeName { get; }
    internal string Token { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    private async Task ServeAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateServer(PipeName);
                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                var connected = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(connected, token), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                server?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                server?.Dispose();
                if (token.IsCancellationRequested)
                {
                    break;
                }

                LogService.Instance.Write(LogLevel.Debug, "TerminalBridge",
                    $"Terminal CLI bridge listener error: {ex.GetType().Name}: {ex.Message}");
                try
                {
                    await Task.Delay(ListenerRetryDelayMilliseconds, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream stream, CancellationToken shutdownToken)
    {
        await using (stream.ConfigureAwait(false))
        {
            TerminalCliBridgeProtocol.BridgeRequest? request;
            try
            {
                using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
                readTimeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));
                request = await TerminalCliBridgeProtocol.ReadRequestAsync(stream, readTimeout.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            if (request is null || !IsTokenValid(request.Token))
            {
                return;
            }

            using var writeGate = new SemaphoreSlim(1, 1);
            async Task SendFrameAsync(byte frameType, ReadOnlyMemory<byte> payload, CancellationToken ct)
            {
                await writeGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await TerminalCliBridgeProtocol.WriteFrameAsync(stream, frameType, payload, ct).ConfigureAwait(false);
                }
                finally
                {
                    writeGate.Release();
                }
            }

            using var callCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            var stdinChannel = new ShellByteChannel();
            var readPump = Task.Run(async () =>
            {
                try
                {
                    while (!callCts.IsCancellationRequested)
                    {
                        var frame = await TerminalCliBridgeProtocol.ReadFrameAsync(stream, callCts.Token).ConfigureAwait(false);
                        if (frame is null)
                        {
                            stdinChannel.Complete();
                            break;
                        }

                        var (frameType, payload) = frame.Value;
                        if (frameType == TerminalCliBridgeProtocol.FrameStdin)
                        {
                            await stdinChannel.Input.WriteAsync(payload, callCts.Token).ConfigureAwait(false);
                        }
                        else if (frameType == TerminalCliBridgeProtocol.FrameStdinEof)
                        {
                            stdinChannel.Complete();
                        }
                        else if (frameType == TerminalCliBridgeProtocol.FrameCancel)
                        {
                            await callCts.CancelAsync().ConfigureAwait(false);
                            stdinChannel.Complete();
                            break;
                        }
                    }
                }
                catch (Exception)
                {
                    stdinChannel.Complete();
                }
            }, CancellationToken.None);

            var invocation = new TerminalCliInvocation(
                request.Tool,
                request.WorkingDirectory,
                request.Arguments,
                stdinChannel.Output,
                SendFrameAsync);

            int exitCode;
            try
            {
                exitCode = await _handler(invocation, callCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (callCts.IsCancellationRequested)
            {
                exitCode = 130;
            }
            catch (Exception ex)
            {
                exitCode = 1;
                try
                {
                    await invocation.WriteStderrLineAsync($"{request.Tool}: {ex.Message}", CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
            }
            finally
            {
                await callCts.CancelAsync().ConfigureAwait(false);
                stdinChannel.Complete();
            }

            try
            {
                await writeGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                try
                {
                    var exitPayload = new byte[sizeof(int)];
                    BinaryPrimitives.WriteInt32LittleEndian(exitPayload, exitCode);
                    await TerminalCliBridgeProtocol.WriteFrameAsync(
                        stream, TerminalCliBridgeProtocol.FrameExit, exitPayload, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                finally
                {
                    writeGate.Release();
                }
            }
            catch (IOException)
            {
            }

            try
            {
                await readPump.WaitAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }
    }

    private bool IsTokenValid(string candidate)
    {
        var candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return candidateBytes.Length == _tokenBytes.Length
            && CryptographicOperations.FixedTimeEquals(candidateBytes, _tokenBytes);
    }

    private static NamedPipeServerStream CreateServer(string pipeName)
    {
        try
        {
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        }
        catch (PlatformNotSupportedException)
        {
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }
    }
}