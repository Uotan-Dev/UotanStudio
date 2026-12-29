using System.Net;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Windows Phone IpOverUsb device session over one opened Lumia normal-mode IpOverUsb bulk interface. Opening completes
/// the phone handshake and starts the tunnel reader; <see cref="ReadInfoAsync"/> reports the phone's handshake
/// identity and probes Sirep on port 29817 and CoreCon on port 6791 over separate tunnelled streams.
/// <para>运行在一个已打开的 Lumia 正常模式 IpOverUsb 批量接口上的 Windows Phone IpOverUsb 设备会话。打开时完成手机
/// 握手并启动隧道读取循环；<see cref="ReadInfoAsync"/> 报告手机握手身份，并分别经独立的隧道流探测 29817 端口的
/// Sirep 与 6791 端口的 CoreCon。</para>
/// </summary>
/// <remarks>
/// The session borrows the USB session owned by the caller or the lease and never disposes it; disposing this session
/// closes the tunnel and stops its reader. Each optional probe has its own bounded wait: a refused, timed-out or
/// malformed Sirep or CoreCon attempt only clears that probe's fields and records an English diagnostic in its status
/// string, while caller cancellation propagates. No probe launches a process or writes a file on the phone.
/// <para>会话借用调用方或租约拥有的 USB 会话，绝不释放它；释放本会话会关闭隧道并停止读取循环。每项可选探测有各自
/// 的有界等待：Sirep 或 CoreCon 被拒绝、超时或应答畸形时，只清空该探测的字段并在其状态字符串中记录英文诊断，
/// 调用方取消则向上传播。任何探测都不在手机上启动进程或写入文件。</para>
/// </remarks>
public sealed class IpOverUsbDeviceSession : IAsyncDisposable, IDisposable
{
    internal const int DefaultProbeTimeoutMs = 4000;

    internal const int DefaultSirepReplyTimeoutMs = 2000;

    private const int ProbeStreamCloseTimeoutMs = 1000;
    private const int MaximumStatusLength = 240;
    private const int MaximumCoreConBodyLength = 4096;
    private const ushort SirepPort = 29817;

    private readonly IpOverUsbSession _session;
    private readonly int _probeTimeoutMs;
    private readonly int _sirepReplyTimeoutMs;
    private int _disposed;

    private IpOverUsbDeviceSession(IpOverUsbSession session, int probeTimeoutMs, int sirepReplyTimeoutMs)
    {
        _session = session;
        _probeTimeoutMs = probeTimeoutMs;
        _sirepReplyTimeoutMs = sirepReplyTimeoutMs;
    }

    /// <summary>
    /// Opens the tunnel over an already-opened IpOverUsb USB interface, runs the phone handshake and starts the
    /// background reader. A failed handshake disposes the tunnel before the failure propagates; the USB session
    /// stays owned by the caller.
    /// <para>在已打开的 IpOverUsb USB 接口上打开隧道，完成手机握手并启动后台读取循环。握手失败时先释放隧道再让
    /// 失败向上传播；USB 会话仍归调用方所有。</para>
    /// </summary>
    /// <param name="usb">The opened IpOverUsb USB session; this session never disposes it. <para>已打开的 IpOverUsb USB 会话；本会话绝不释放它。</para></param>
    /// <param name="cancellationToken">Cancels the handshake wait; the tunnel is disposed before cancellation propagates. <para>取消握手等待；取消向上传播前会先释放隧道。</para></param>
    /// <returns>The ready tunnel session. <para>就绪的隧道会话。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="usb"/> is <see langword="null"/>. <para><paramref name="usb"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="TimeoutException">No phone handshake arrived within the wait window. <para>等待窗口内未收到手机握手。</para></exception>
    /// <exception cref="IOException">The USB transport failed before the handshake completed. <para>握手完成前 USB 传输失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal static Task<IpOverUsbDeviceSession> OpenAsync(IUsbDeviceSession usb, CancellationToken cancellationToken = default)
        => OpenAsync(usb, IpOverUsbSession.DefaultCommandTimeoutMs, DefaultProbeTimeoutMs, cancellationToken);

    /// <summary>
    /// Opens the tunnel with explicit command and probe timeouts. <para>使用显式命令与探测超时打开隧道。</para>
    /// </summary>
    /// <param name="usb">The opened IpOverUsb USB session; this session never disposes it. <para>已打开的 IpOverUsb USB 会话；本会话绝不释放它。</para></param>
    /// <param name="commandTimeoutMs">Handshake window, reliable-send and SOCKS4 reply timeout in milliseconds. <para>握手等待窗口、可靠发送与 SOCKS4 应答的超时（毫秒）。</para></param>
    /// <param name="probeTimeoutMs">Bounded wait for one optional Sirep or CoreCon probe in milliseconds. <para>单项可选 Sirep 或 CoreCon 探测的有界等待（毫秒）。</para></param>
    /// <param name="cancellationToken">Cancels the handshake wait. <para>取消握手等待。</para></param>
    /// <returns>The ready tunnel session. <para>就绪的隧道会话。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="usb"/> is <see langword="null"/>. <para><paramref name="usb"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A timeout is not positive. <para>某个超时不是正数。</para></exception>
    /// <exception cref="TimeoutException">No phone handshake arrived within the wait window. <para>等待窗口内未收到手机握手。</para></exception>
    /// <exception cref="IOException">The USB transport failed before the handshake completed. <para>握手完成前 USB 传输失败。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    internal static async Task<IpOverUsbDeviceSession> OpenAsync(IUsbDeviceSession usb, int commandTimeoutMs,
        int probeTimeoutMs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(usb);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(commandTimeoutMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(probeTimeoutMs);
        cancellationToken.ThrowIfCancellationRequested();
        var tunnel = new IpOverUsbSession(usb, commandTimeoutMs);
        try
        {
            await tunnel.StartAsync(cancellationToken).ConfigureAwait(false);
            return new IpOverUsbDeviceSession(tunnel, probeTimeoutMs, Math.Min(probeTimeoutMs, DefaultSirepReplyTimeoutMs));
        }
        catch
        {
            await tunnel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Reports the phone's handshake partner GUID and negotiated connection buffer size, then probes Sirep and
    /// CoreCon concurrently over separate tunnel streams so one slow service does not delay the other's result. A
    /// failed or unavailable probe leaves only its own fields at their defaults and records an English diagnostic in
    /// its status string; the call itself still returns.
    /// <para>报告手机握手的伙伴 GUID 与协商连接缓冲区大小，随后经独立隧道流并发探测 Sirep 与 CoreCon，使某个响应缓慢的
    /// 服务不会拖延另一项的结果。探测失败或不可用时只让其自身字段保持默认值，并在其状态字符串中记录英文诊断；调用本身
    /// 仍会返回。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the probes; a signaled token propagates. <para>取消探测；令牌触发时向上传播。</para></param>
    /// <returns>The collected facts and probe diagnostics. <para>收集到的事实与探测诊断。</para></returns>
    /// <exception cref="IOException">The handshake had not completed when the read began. <para>开始读取时握手尚未完成。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled. <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="ObjectDisposedException">The session was disposed. <para>会话已释放。</para></exception>
    public async Task<IpOverUsbDeviceInfo> ReadInfoAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var partnerGuid = _session.PartnerGuid
            ?? throw new IOException("The IpOverUsb handshake has not completed; no phone partner GUID is available.");
        var info = new IpOverUsbDeviceInfo
        {
            PartnerGuid = partnerGuid,
            ConnectionBufferSize = _session.ConnectionBufferSize,
        };
        await Task.WhenAll(ProbeSirepAsync(info, cancellationToken), ProbeCoreConAsync(info, cancellationToken))
            .ConfigureAwait(false);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return info;
    }

    /// <summary>Downloads a file from a running CoreCon service within 60 seconds and atomically replaces the
    /// destination only after a complete, size-checked transfer.
    /// <para>在 60 秒内从已运行的 CoreCon 服务下载文件，仅在接收完整并核对大小后原子替换目标。</para></summary>
    /// <param name="remotePath">A phone path under SharedData, APPID_INSTALL or APPID_ISOROOT with a braced product
    /// GUID, or the default app account’s APPDATA directory.
    /// <para>手机端 SharedData、带花括号产品 GUID 的 APPID_INSTALL 或 APPID_ISOROOT，或默认应用账户 APPDATA 下的文件路径。</para></param>
    /// <param name="destinationPath">Local file in an existing directory. <para>已有目录中的本地文件。</para></param>
    /// <param name="maximumBytes">Inclusive byte limit, zero for empty files only. <para>允许的最大字节数，零仅允许空文件。</para></param>
    /// <param name="cancellationToken">Cancels the transfer before commit. <para>提交前取消传输。</para></param>
    /// <returns>The verified file size in bytes. <para>经核验的文件字节数。</para></returns>
    /// <exception cref="ArgumentException">A path or limit is invalid. <para>路径或上限无效。</para></exception>
    /// <exception cref="InvalidDataException">Invalid reply or size limit exceeded. <para>响应无效或大小超限。</para></exception>
    /// <exception cref="IOException">The device or local file operation failed. <para>设备或本地文件操作失败。</para></exception>
    /// <exception cref="TimeoutException">The transfer timed out. <para>传输超时。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled. <para>调用方取消了传输。</para></exception>
    public async Task<long> ReceiveFileAsync(string remotePath, string destinationPath, long maximumBytes = 64 * 1024 * 1024,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var destination = Path.GetFullPath(destinationPath);
        var request = CoreConFileReceiver.BuildStartRequest(remotePath);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        Stream? stream = null;
        try
        {
            stream = await _session.OpenStreamCoreAsync(CoreConProtocol.DefaultPort, IPAddress.Loopback, boundedReceive: true, timeout.Token)
                .ConfigureAwait(false);
            await HandshakeCoreConAsync(stream, timeout.Token).ConfigureAwait(false);
            return await CoreConFileReceiver.ReceiveAsync(stream, request, destination, maximumBytes, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException exception) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The CoreCon file transfer exceeded 60 seconds.", exception);
        }
        finally
        {
            if (stream is not null)
            {
                await CloseProbeStreamAsync(stream).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Closes the tunnel and stops its reader, blocking until the bounded tunnel teardown returns. The borrowed USB
    /// session stays owned by the caller.
    /// <para>关闭隧道并停止读取循环，阻塞到有界隧道清理返回为止。借用的 USB 会话仍归调用方所有。</para>
    /// </summary>
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Closes the tunnel and stops its reader at most once. The borrowed USB session stays owned by the caller.
    /// <para>至多一次地关闭隧道并停止读取循环。借用的 USB 会话仍归调用方所有。</para>
    /// </summary>
    /// <returns>A task that completes when the tunnel teardown returns. <para>隧道清理返回时完成的任务。</para></returns>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        return _session.DisposeAsync();
    }

    private async Task ProbeSirepAsync(IpOverUsbDeviceInfo info, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_probeTimeoutMs);
        Stream? stream = null;
        var stage = "opening the tunnel stream";
        var waitMs = _probeTimeoutMs;
        try
        {
            stream = await _session.OpenStreamAsync(SirepPort, IPAddress.Loopback, timeout.Token).ConfigureAwait(false);
            stage = "waiting for the Eci0 reply";
            waitMs = _sirepReplyTimeoutMs;
            timeout.CancelAfter(Timeout.Infinite);
            var client = new SirepClient(stream, waitMs);
            await client.ConnectAsync(SirepProtocol.DefaultClientId, cancellationToken).ConfigureAwait(false);
            info.SirepConnected = true;
            info.SirepStatus = $"Sirep Eci0 accepted on port {SirepPort}.";
        }
        catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            info.SirepConnected = false;
            info.SirepStatus = $"The Sirep probe timed out after {waitMs} ms while {stage}.";
        }
        catch (Exception exception) when (exception is not ObjectDisposedException)
        {
            info.SirepConnected = false;
            info.SirepStatus = DescribeProbeFailure("Sirep", exception);
        }
        finally
        {
            if (stream is not null)
            {
                await CloseProbeStreamAsync(stream).ConfigureAwait(false);
            }
        }
    }

    private async Task ProbeCoreConAsync(IpOverUsbDeviceInfo info, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_probeTimeoutMs);
        Stream? stream = null;
        var stage = "opening the tunnel stream";
        try
        {
            stream = await _session.OpenStreamAsync((ushort)CoreConProtocol.DefaultPort, IPAddress.Loopback, timeout.Token)
                .ConfigureAwait(false);
            stage = "completing the CoreCon handshake";
            await HandshakeCoreConAsync(stream, timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(CoreConProtocol.BuildGetSystemInfoMessage(), timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            stage = "waiting for the system information reply";
            var headerBytes = new byte[CoreConProtocol.HeaderLength];
            await stream.ReadExactlyAsync(headerBytes, timeout.Token).ConfigureAwait(false);
            var header = CoreConProtocol.ParseHeader(headerBytes);
            var bodyLength = header.GetReplyBodyLength();
            if (bodyLength > MaximumCoreConBodyLength)
            {
                throw new InvalidDataException(
                    $"The CoreCon system information reply body of {bodyLength} bytes exceeds the {MaximumCoreConBodyLength}-byte probe limit.");
            }

            var reply = new byte[CoreConProtocol.HeaderLength + bodyLength];
            headerBytes.CopyTo(reply, 0);
            if (bodyLength > 0)
            {
                await stream.ReadExactlyAsync(reply.AsMemory(CoreConProtocol.HeaderLength, bodyLength), timeout.Token)
                    .ConfigureAwait(false);
            }

            var message = CoreConProtocol.ParseReply(reply);
            if (message.Header.Command != CoreConProtocol.GetSystemInfoCommand)
            {
                throw new InvalidDataException(
                    $"Expected a CoreCon command {CoreConProtocol.GetSystemInfoCommand} reply; received command {message.Header.Command}.");
            }

            CoreConProtocol.ThrowIfFailed(message.Header.Command, message.Header.HResult);
            var system = CoreConProtocol.ParseSystemInfoReply(message.Body);
            info.CoreConAvailable = true;
            info.OsMajor = system.OsMajor;
            info.OsMinor = system.OsMinor;
            info.OsBuild = system.OsBuild;
            info.CpuArchitecture = system.CpuArchitecture;
            info.CoreConStatus = $"CoreCon system information accepted on port {CoreConProtocol.DefaultPort}.";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            info.CoreConAvailable = false;
            info.CoreConStatus = $"The CoreCon probe timed out after {_probeTimeoutMs} ms while {stage}.";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ObjectDisposedException)
        {
            throw;
        }
        catch (Exception exception)
        {
            info.CoreConAvailable = false;
            info.CoreConStatus = DescribeProbeFailure("CoreCon", exception);
        }
        finally
        {
            if (stream is not null)
            {
                await CloseProbeStreamAsync(stream).ConfigureAwait(false);
            }
        }
    }

    private static async Task HandshakeCoreConAsync(Stream stream, CancellationToken cancellationToken)
    {
        var transportByte = await ReadSingleByteAsync(stream, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(CoreConProtocol.BuildTransportHandshake(transportByte), cancellationToken)
            .ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        var clientByte = await ReadSingleByteAsync(stream, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(CoreConProtocol.BuildClientHandshakeReply(clientByte), cancellationToken)
            .ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte> ReadSingleByteAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[1];
        await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer[0];
    }

    private static async Task CloseProbeStreamAsync(Stream stream)
    {
        try
        {
            await stream.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(ProbeStreamCloseTimeoutMs))
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
        catch (Exception)
        {
        }
    }

    private static string DescribeProbeFailure(string probe, Exception exception)
    {
        var detail = string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
        var message = $"{probe} probe failed: {detail}";
        return message.Length <= MaximumStatusLength ? message : message[..MaximumStatusLength];
    }
}