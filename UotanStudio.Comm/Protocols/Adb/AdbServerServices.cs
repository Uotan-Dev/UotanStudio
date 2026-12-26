using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Routing;

namespace UotanStudio.Comm.Protocols.Adb;

/// <summary>
/// Bounded ADB smart-socket service access through an already running local adb server.
/// <para>通过已在运行的本地 adb server 进行受限的 ADB 服务访问。</para>
/// </summary>
/// <param name="serial">The server-side serial identifying the target device; device-scoped calls
/// require it to be non-blank. <para>标识目标设备的 server 侧 serial；设备级调用要求它非空。</para></param>
/// <param name="host">The adb server host to connect to. <para>要连接的 adb server 主机。</para></param>
/// <param name="port">The adb server TCP port; <see langword="null"/> uses the port resolved from
/// <c>ADB_SERVER_SOCKET</c>, <c>ANDROID_ADB_SERVER_PORT</c> or 5037.
/// <para>adb server 的 TCP 端口；<see langword="null"/> 使用由 <c>ADB_SERVER_SOCKET</c>、
/// <c>ANDROID_ADB_SERVER_PORT</c> 或 5037 解析出的端口。</para></param>
public sealed class AdbServerServices(string serial, string host = "127.0.0.1", int? port = null)
{
    private readonly int _port = port ?? DebugBridgeEndpoints.AdbServerPort;

    /// <summary>Oldest adb server protocol version accepted by this client (A_VERSION_MIN, 0x001F).
    /// <para>本客户端接受的最旧 adb server 协议版本（A_VERSION_MIN，0x001F）。</para></summary>
    private const int MinimumServerVersion = 0x001F;

    /// <summary>Byte window size used while streaming shell output, doubling up to the line ceiling.
    /// <para>流式读取 shell 输出时使用的字节窗口大小，按两倍增长直到行上限。</para></summary>
    private const int ShellLineWindowBytes = 8192;

    /// <summary>Ceiling for one unterminated shell output line; a device that never emits a newline is refused.
    /// <para>单个未结尾 shell 输出行的上限；从不换行的设备会被拒绝。</para></summary>
    private const int MaximumShellLineBytes = 1024 * 1024;

    /// <summary>Gets the protocol version reported by the adb server queried most recently in this process, or
    /// <see langword="null"/> before the first answer. It is recorded for diagnostics only; a rejected server is
    /// never restarted automatically.
    /// <para>获取本进程最近查询的 adb server 报告的协议版本；首次应答前为 <see langword="null"/>。该值仅用于诊断，
    /// 被拒绝的 server 绝不会被自动重启。</para></summary>
    /// <value>The parsed <c>host:version</c> value, or <see langword="null"/> when no server answered yet.
    /// <para>解析出的 <c>host:version</c> 值；尚无 server 应答时为 <see langword="null"/>。</para></value>
    internal static int? LastServerVersion { get; private set; }

    /// <summary>How long an answered <c>host:version</c> is reused per endpoint before the probe runs again.
    /// <para>每个端点在重新探测之前复用已应答 <c>host:version</c> 的时长。</para></summary>
    private const long VersionReuseMilliseconds = 60_000;

    /// <summary>Answered server versions keyed by <c>host:port</c> with the tick count they were read at.
    /// <para>按 <c>host:port</c> 保存的已应答 server 版本与其读取时的计数值。</para></summary>
    private static readonly ConcurrentDictionary<string, (int Version, long Ticks)> ServerVersions = new(StringComparer.Ordinal);

    /// <summary>
    /// Lists server-managed targets without selecting a device transport.
    /// <para>列出 server 管理的目标，不选择设备传输通道。</para>
    /// </summary>
    /// <returns>One entry per non-empty device line reported by <c>host:devices-l</c>, keeping its transport descriptor.
    /// <para>对应 <c>host:devices-l</c> 报告的每条非空设备行，并保留其传输描述符。</para></returns>
    /// <remarks>
    /// The server closes a control connection after answering one host request, so the version probe and the
    /// device listing each use their own connection; only a transport upgrade keeps the socket open. The
    /// version probe therefore costs a connect of its own on every listing, and because that version only
    /// changes when the server process is replaced, a recently answered endpoint reuses its answer instead
    /// of re-connecting.
    /// <para>server 应答一条 host 请求后即关闭该控制连接，因此版本探测与设备列表各用一条独立连接；
    /// 只有传输升级会保持套接字打开。版本探测因此每次列表都要自付一次连接开销，而 server 版本只在
    /// server 进程被替换时才会变化，所以最近已应答的端点会复用其应答，而不是重新连接。</para>
    /// </remarks>
    /// <exception cref="IOException">The device list length is invalid, the server connection failed, or the server
    /// version is unreadable or older than the supported minimum. <para>设备列表长度非法、server 连接失败，或 server
    /// 版本不可读、低于支持的最低版本。</para></exception>
    public IReadOnlyList<AdbTargetInfo> ListTargets()
    {
        var versionKey = string.Concat(host, ":", _port.ToString(CultureInfo.InvariantCulture));
        if (ServerVersions.TryGetValue(versionKey, out var known) &&
            Environment.TickCount64 - known.Ticks < VersionReuseMilliseconds)
        {
            LastServerVersion = known.Version;
        }
        else
        {
            using var versionStream = OpenControlStream();
            var version = RequestServerVersion(versionStream);
            LastServerVersion = version;
            ServerVersions[versionKey] = (version, Environment.TickCount64);
        }

        using var stream = OpenControlStream();
        Request(stream, "host:devices-l");
        Span<byte> lengthBytes = stackalloc byte[4];
        ReadExactly(stream, lengthBytes, "host:devices-l");
        if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var length) || length is < 0 or > 1048576)
            throw new IOException("Invalid ADB device list length.");
        var bytes = new byte[length];
        ReadExactly(stream, bytes, "host:devices-l");
        return AdbTargetInfo.Parse(Encoding.UTF8.GetString(bytes));
    }

    /// <summary>
    /// Asks a freshly connected server for <c>host:version</c> and validates the reply, so an incompatible or
    /// non-adb endpoint produces a diagnosable error instead of a misparsed device list. The server is never
    /// restarted here. <para>向刚连接的 server 询问 <c>host:version</c> 并校验应答，使版本不兼容或非 adb 端点给出
    /// 可诊断错误，而不是被误解析的设备列表。此处绝不重启 server。</para>
    /// </summary>
    /// <param name="stream">The control socket positioned at the start of a request.
    /// <para>处于请求起始位置的控制套接字。</para></param>
    /// <returns>The protocol version the server reported. <para>server 报告的协议版本。</para></returns>
    /// <exception cref="IOException">The reply is not a four-digit hexadecimal version, or the server is older than
    /// <see cref="MinimumServerVersion"/>. <para>应答不是四位十六进制版本，或 server 早于 <see cref="MinimumServerVersion"/>。</para></exception>
    private static int RequestServerVersion(Stream stream)
    {
        Request(stream, "host:version");
        Span<byte> lengthBytes = stackalloc byte[4];
        ReadExactly(stream, lengthBytes, "host:version");
        if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                out var length) || length != 4)
        {
            throw new IOException(
                "Invalid ADB server version length; the endpoint on this port does not speak the adb server protocol.");
        }

        Span<byte> versionBytes = stackalloc byte[4];
        ReadExactly(stream, versionBytes, "host:version");
        if (!int.TryParse(Encoding.ASCII.GetString(versionBytes), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                out var version))
        {
            throw new IOException("Invalid ADB server version reply.");
        }

        if (version < MinimumServerVersion)
        {
            throw new IOException(
                $"ADB server version 0x{version:X4} is older than the supported minimum 0x{MinimumServerVersion:X4}.");
        }

        return version;
    }

    /// <summary>
    /// Opens an owned byte stream to a service on the explicitly selected device.
    /// <para>在显式选定的设备上打开一个由接收方持有的字节服务流。</para>
    /// </summary>
    /// <param name="service">The raw ADB service name, such as <c>shell:id</c> or <c>sync:</c>.
    /// <para>原始 ADB 服务名，如 <c>shell:id</c> 或 <c>sync:</c>。</para></param>
    /// <returns>A stream positioned after the OKAY handshake; its receiver owns and must dispose it.
    /// <para>定位在 OKAY 握手之后的流；由接收方持有并必须由其释放。</para></returns>
    /// <exception cref="ArgumentException">The instance <c>serial</c> is blank.
    /// <para>实例的 <c>serial</c> 为空。</para></exception>
    /// <exception cref="IOException">The server rejected the transport or service request.
    /// <para>server 拒绝了传输或服务请求。</para></exception>
    public Stream Open(string service)
    {
        var stream = OpenTransport();
        try { Request(stream, service); return stream; }
        catch { stream.Dispose(); throw; }
    }

    /// <summary>
    /// Opens one reusable shell channel on the exact server-owned target of this instance: a single
    /// <c>host:transport:</c> handshake, after which each command writes its own service request on the same
    /// socket instead of opening a new <see cref="TcpClient"/>. No target is re-listed and no direct USB route
    /// is considered here.
    /// <para>在本实例精确指定的 server 目标上打开一条可复用 shell 通道：只做一次 <c>host:transport:</c> 握手，
    /// 其后每条命令在同一套接字上写自己的 service 请求，而不再新建 <see cref="TcpClient"/>。此处不重新列举目标，
    /// 也不考虑任何直连 USB 路由。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the connect and transport handshake; the connect is bounded to
    /// three seconds. <para>取消连接与传输握手；连接有三秒上限。</para></param>
    /// <returns>An owned channel; the caller must dispose it, preferably with <c>await using</c>.
    /// <para>由调用方持有的通道；调用方必须释放，建议使用 <c>await using</c>。</para></returns>
    /// <exception cref="ArgumentException">The instance <c>serial</c> is blank.
    /// <para>实例的 <c>serial</c> 为空。</para></exception>
    /// <exception cref="IOException">The server rejected the transport request or the connection failed.
    /// <para>server 拒绝传输请求或连接失败。</para></exception>
    /// <exception cref="TimeoutException">The connect or handshake exceeded three seconds.
    /// <para>连接或握手超过三秒。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public async ValueTask<AdbServerShellChannel> OpenShellChannelAsync(CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var stream = await OpenHostStreamAsync(host, _port, timeout.Token).ConfigureAwait(false);
            try
            {
                await RequestAsync(stream, "host:transport:" + serial, timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                stream.Dispose();
                throw;
            }

            return new AdbServerShellChannel(stream);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ADB server shell channel connect exceeded 3 seconds.");
        }
    }

    /// <summary>Runs a device shell command to completion and returns its interleaved stdout/stderr text.
    /// <para>运行设备 shell 命令直至结束，返回其 stdout/stderr 交织的文本。</para></summary>
    /// <param name="command">The shell command string sent as <c>shell:</c> plus this text.
    /// <para>以 <c>shell:</c> 前缀加上该文本发送的 shell 命令字符串。</para></param>
    /// <param name="cancellationToken">Cancels connection, request and response reads.
    /// <para>取消连接、请求与响应读取。</para></param>
    /// <returns>The UTF-8 decoded output with CRLF normalized to LF and trailing newlines trimmed.
    /// <para>UTF-8 解码后的输出，CRLF 已归一化为 LF 并去除尾部换行。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="command"/> is blank.
    /// <para><paramref name="command"/> 为空。</para></exception>
    /// <exception cref="IOException">The adb server reported FAIL for the transport or service request.
    /// <para>adb server 对传输或服务请求返回 FAIL。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled before completion.
    /// <para>令牌在完成前被取消。</para></exception>
    public async Task<string> RunShellAsync(string command, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        using var stream = await OpenServiceAsync("shell:" + command, cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        return text.Replace("\r\n", "\n").TrimEnd('\n');
    }

    /// <summary>Streams device shell output line by line; <paramref name="onLine"/> returning <c>false</c> stops early.
    /// <para>逐行流式读取设备 shell 输出；<paramref name="onLine"/> 返回 <c>false</c> 时提前停止。</para></summary>
    /// <remarks>
    /// Lines are split on <c>'\n'</c> only, so a bare <c>'\r'</c> progress rewrite stays inside its line
    /// until the server emits the newline that ends it.
    /// <para>行只按 <c>'\n'</c> 切分，因此裸 <c>'\r'</c> 的进度改写会留在同一行内，直到 server 发出
    /// 结束该行的换行符。</para>
    /// </remarks>
    /// <param name="command">The shell command string sent as <c>shell:</c> plus this text.
    /// <para>以 <c>shell:</c> 前缀加上该文本发送的 shell 命令字符串。</para></param>
    /// <param name="onLine">Invoked once per decoded line; returning <c>false</c> stops the stream.
    /// <para>每解码一行调用一次；返回 <c>false</c> 即停止流式读取。</para></param>
    /// <param name="cancellationToken">Checked before each read; a read interrupted by an <see cref="IOException"/> after cancellation ends the loop instead of throwing.
    /// <para>每次读取前检查；取消后以 <see cref="IOException"/> 形式结束的读取会退出循环而不抛出。</para></param>
    /// <exception cref="ArgumentException"><paramref name="command"/> is blank.
    /// <para><paramref name="command"/> 为空。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="onLine"/> is <c>null</c>.
    /// <para><paramref name="onLine"/> 为 <c>null</c>。</para></exception>
    /// <exception cref="IOException">The adb server reported FAIL for the transport or service request, or one
    /// unterminated output line exceeds <see cref="MaximumShellLineBytes"/> bytes.
    /// <para>adb server 对传输或服务请求返回 FAIL，或单个未结尾的输出行超过
    /// <see cref="MaximumShellLineBytes"/> 字节。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled.
    /// <para>令牌被取消。</para></exception>
    public async Task StreamShellAsync(string command, Func<string, bool> onLine, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        ArgumentNullException.ThrowIfNull(onLine);
        using var stream = await OpenServiceAsync("shell:" + command, cancellationToken).ConfigureAwait(false);
        var window = new byte[ShellLineWindowBytes];
        var held = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (held == window.Length)
            {
                if (held >= MaximumShellLineBytes)
                {
                    throw new IOException(
                        $"ADB shell output line exceeds the {MaximumShellLineBytes} byte limit.");
                }

                var grown = new byte[checked(window.Length * 2)];
                Buffer.BlockCopy(window, 0, grown, 0, held);
                window = grown;
            }

            int count;
            try
            {
                count = await stream.ReadAsync(window.AsMemory(held, window.Length - held), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (IOException) when (cancellationToken.IsCancellationRequested) { break; }
            if (count <= 0) break;

            var available = held + count;
            var start = 0;
            while (true)
            {
                var newline = Array.IndexOf(window, (byte)'\n', start, available - start);
                if (newline < 0) break;
                var line = Encoding.UTF8.GetString(window, start, newline - start).TrimEnd('\r');
                start = newline + 1;
                if (!onLine(line)) return;
            }

            held = available - start;
            if (held > 0)
            {
                Buffer.BlockCopy(window, start, window, 0, held);
            }
        }

        if (held > 0) onLine(Encoding.UTF8.GetString(window, 0, held));
    }

    /// <summary>
    /// Stops a local adb server over its control socket. Only a listening endpoint is contacted.
    /// <para>通过控制套接字停止本地 adb server。只会联系处于监听状态的端点。</para>
    /// </summary>
    /// <param name="host">The adb server host. <para>adb server 主机。</para></param>
    /// <param name="port">The adb server TCP port. <para>adb server 的 TCP 端口。</para></param>
    /// <param name="cancellationToken">Cancels connecting and <c>host:kill</c> processing.
    /// <para>取消连接与 <c>host:kill</c> 交互。</para></param>
    /// <exception cref="IOException">The server reported FAIL or sent an invalid status.
    /// <para>server 返回 FAIL 或发送了非法状态。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled before completion.
    /// <para>令牌在完成前被取消。</para></exception>
    public static async Task KillAsync(string host, int port, CancellationToken cancellationToken = default)
    {
        using var stream = await OpenHostStreamAsync(host, port, cancellationToken).ConfigureAwait(false);
        await RequestAsync(stream, "host:kill", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Pairs one network device with a one-time password through an existing ADB server, so the server stores the pairing credentials instead of this process.
    /// <para>通过已运行的 ADB server 用一次性密码与单个网络设备配对，使配对凭据由 server 保存而不是本进程。</para></summary>
    /// <param name="host">The device address the pairing service advertisement resolved to.
    /// <para>配对服务广播解析出的设备地址。</para></param>
    /// <param name="pairingPort">The pairing port carried by that advertisement.
    /// <para>该广播携带的配对端口。</para></param>
    /// <param name="password">The one-time pairing password shown with the QR code.
    /// <para>二维码旁显示的一次性配对密码。</para></param>
    /// <param name="serverHost">The adb server host.<para>adb server 主机。</para></param>
    /// <param name="serverPort">The adb server TCP port; <see langword="null"/> uses the port resolved from
    /// <c>ADB_SERVER_SOCKET</c>, <c>ANDROID_ADB_SERVER_PORT</c> or 5037.
    /// <para>adb server 的 TCP 端口；<see langword="null"/> 使用由 <c>ADB_SERVER_SOCKET</c>、
    /// <c>ANDROID_ADB_SERVER_PORT</c> 或 5037 解析出的端口。</para></param>
    /// <param name="cancellationToken">Cancels connecting and <c>host:pair:</c> processing.
    /// <para>取消连接与 <c>host:pair:</c> 交互。</para></param>
    /// <returns>The server's pairing result, which begins with <c>Successfully paired</c> once the device accepted the password.
    /// <para>server 返回的配对结果；设备接受密码后以 <c>Successfully paired</c> 开头。</para></returns>
    /// <exception cref="ArgumentException">The device host or the password is blank, or the password contains
    /// <c>':'</c>. <para>设备主机或密码为空，或密码包含 <c>':'</c>。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The pairing port is outside 1-65535.
    /// <para>配对端口不在 1-65535 之内。</para></exception>
    /// <exception cref="IOException">The server rejected the pairing request, reported no success, or reported
    /// that its pairing client could not be created or started; the last case uses
    /// <see cref="AdbServerPairingClientException"/>.
    /// <para>server 拒绝了配对请求、未报告成功，或报告其配对客户端无法创建或启动；最后一种情况使用
    /// <see cref="AdbServerPairingClientException"/>。</para></exception>
    /// <exception cref="TimeoutException">The exchange exceeded the 30 second network default.
    /// <para>交互超过 30 秒网络默认期限。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled before completion.
    /// <para>令牌在完成前被取消。</para></exception>
    public static async Task<string> PairAsync(string host, int pairingPort, string password,
        string serverHost = "127.0.0.1", int? serverPort = null, CancellationToken cancellationToken = default)
    {
        serverPort ??= DebugBridgeEndpoints.AdbServerPort;
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        if (pairingPort is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(pairingPort));
        }

        if (password.Contains(':'))
        {
            throw new ArgumentException("The pairing password must not contain ':'.", nameof(password));
        }

        var response = await RunPairCommandAsync(
                "host:pair:" + password + ":" +
                DebugBridgeNetworkAddress.FormatEndpoint(host, pairingPort),
                serverHost, serverPort.Value, cancellationToken).ConfigureAwait(false);
        if (!response.StartsWith("Successfully paired", StringComparison.OrdinalIgnoreCase))
        {
            throw PairingFailure(response);
        }

        return response;
    }

    /// <summary>
    /// Connects one network device through an existing ADB server and checks its response.
    /// <para>通过已运行的 ADB server 连接单个网络设备，并检查响应结果。</para>
    /// </summary>
    /// <param name="address">The explicit device host and port.<para>显式设备主机与端口。</para></param>
    /// <param name="host">The ADB server host.<para>ADB server 主机。</para></param>
    /// <param name="port">The ADB server port.<para>ADB server 端口。</para></param>
    /// <param name="cancellationToken">Cancels the exchange.<para>取消协议交互。</para></param>
    /// <returns>The server's connection result.<para>server 返回的连接结果。</para></returns>
    /// <exception cref="ArgumentException">The address is invalid.<para>地址无效。</para></exception>
    /// <exception cref="IOException">The server did not report a successful connection.<para>server 未报告连接成功。</para></exception>
    public static async Task<string> ConnectAsync(string address, string host, int port,
        CancellationToken cancellationToken = default)
    {
        if (!DebugBridgeNetworkAddress.TryNormalize(address, out var target))
        {
            throw new ArgumentException("A device host:port address is required.", nameof(address));
        }

        var response = await RunNetworkCommandAsync("host:connect:" + target, host, port, null, cancellationToken)
            .ConfigureAwait(false);
        if (!response.StartsWith("connected to ", StringComparison.Ordinal) &&
            !response.StartsWith("already connected to ", StringComparison.Ordinal))
        {
            throw new IOException("ADB server: " + response);
        }
        return response;
    }

    /// <summary>Disconnects one network target from the local adb server.
    /// <para>将单个网络目标从本地 adb server 断开。</para></summary>
    /// <param name="serial">Identifies the target by its <c>host:port</c> connect key.
    /// <para>待断开目标的 <c>host:port</c> 连接标识。</para></param>
    /// <param name="host">The adb server host.<para>adb server 主机。</para></param>
    /// <param name="port">The adb server TCP port.<para>adb server 的 TCP 端口。</para></param>
    /// <param name="cancellationToken">Cancels connecting and <c>host:disconnect:</c> processing.
    /// <para>取消连接与 <c>host:disconnect:</c> 交互。</para></param>
    /// <exception cref="ArgumentException"><paramref name="serial"/> is blank.
    /// <para><paramref name="serial"/> 为空。</para></exception>
    /// <exception cref="IOException">The server reported FAIL or sent an invalid status.
    /// <para>server 返回 FAIL 或发送了非法状态。</para></exception>
    public static async Task DisconnectAsync(string serial, string host, int port, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var response = await RunNetworkCommandAsync("host:disconnect:" + serial, host, port, null, cancellationToken)
            .ConfigureAwait(false);
        if (!response.StartsWith("disconnected ", StringComparison.Ordinal))
        {
            throw new IOException("ADB server: " + response);
        }
    }

    /// <summary>
    /// Runs one host-level command over the control socket and returns its payload text, with
    /// a deadline covering connect, request and response.
    /// <para>通过控制套接字执行一条 host 级命令并返回其应答文本，期限覆盖连接、请求与响应。</para>
    /// </summary>
    /// <param name="command">The raw host command, such as <c>host:mdns:services</c>.
    /// <para>原始 host 命令，如 <c>host:mdns:services</c>。</para></param>
    /// <param name="host">The adb server host. <para>adb server 主机。</para></param>
    /// <param name="port">The adb server TCP port. <para>adb server 的 TCP 端口。</para></param>
    /// <param name="timeout">Deadline for connect, request and response; the 30 second network
    /// default applies when <c>null</c>. <para>连接、请求与响应的期限；为 <c>null</c> 时使用 30 秒网络默认值。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消协议交互。</para></param>
    /// <returns>The decoded, trimmed payload. <para>解码并去除首尾空白后的应答文本。</para></returns>
    /// <exception cref="IOException">The server reported FAIL or sent an invalid status.
    /// <para>server 返回 FAIL 或发送了非法状态。</para></exception>
    /// <exception cref="TimeoutException">The exchange exceeded <paramref name="timeout"/>.
    /// <para>交互超过 <paramref name="timeout"/>。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled.
    /// <para>令牌被取消。</para></exception>
    internal static Task<string> RunHostCommandAsync(string command, string host, int port, TimeSpan? timeout,
        CancellationToken cancellationToken = default) =>
        RunNetworkCommandAsync(command, host, port, timeout, cancellationToken);

    /// <summary>
    /// Runs one <c>host:pair:</c> request and returns its pairing result text, covering the extra frame the
    /// server may add after the request acknowledgement: an explicit <c>OKAY</c>/<c>FAIL</c> status is followed
    /// by a length and its payload, while a bare four-digit length is read as the payload length directly.
    /// <para>执行一条 <c>host:pair:</c> 请求并返回其配对结果文本，覆盖 server 在请求确认之后可能追加的帧：
    /// 显式 <c>OKAY</c>/<c>FAIL</c> 状态后跟长度与负载，而裸四位长度则直接作为负载长度读取。</para>
    /// </summary>
    /// <param name="command">The complete <c>host:pair:</c> command text. <para>完整的 <c>host:pair:</c> 命令文本。</para></param>
    /// <param name="host">The adb server host. <para>adb server 主机。</para></param>
    /// <param name="port">The adb server TCP port. <para>adb server 的 TCP 端口。</para></param>
    /// <param name="cancellationToken">Cancels connecting and the exchange. <para>取消连接与交互。</para></param>
    /// <returns>The decoded result text, trimmed. <para>解码并去除首尾空白后的结果文本。</para></returns>
    /// <exception cref="IOException">The reply framing is invalid or the server reported a pairing failure.
    /// <para>应答帧结构非法，或 server 报告配对失败。</para></exception>
    /// <exception cref="TimeoutException">The exchange exceeded the 30 second network default.
    /// <para>交互超过 30 秒网络默认期限。</para></exception>
    /// <exception cref="OperationCanceledException">The token was canceled. <para>令牌被取消。</para></exception>
    private static async Task<string> RunPairCommandAsync(string command, string host, int port,
        CancellationToken cancellationToken)
    {
        var deadline = TimeSpan.FromSeconds(30);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(deadline);
        try
        {
            using var stream = await OpenHostStreamAsync(host, port, linked.Token).ConfigureAwait(false);
            await RequestAsync(stream, command, linked.Token).ConfigureAwait(false);
            var header = new byte[4];
            await ReadExactlyAsync(stream, header, command, linked.Token).ConfigureAwait(false);
            if (header.AsSpan().SequenceEqual("FAIL"u8))
            {
                var failure = await ReadLengthPrefixedTextAsync(stream, command, linked.Token).ConfigureAwait(false);
                throw PairingFailure(failure);
            }

            return header.AsSpan().SequenceEqual("OKAY"u8)
                ? await ReadLengthPrefixedTextAsync(stream, command, linked.Token).ConfigureAwait(false)
                : await ReadPrefixedTextAsync(stream, header, command, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ADB network operation exceeded " +
                deadline.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture) + " seconds.");
        }
    }

    /// <summary>
    /// Classifies a pairing failure reported by the server. Only a client that never started leaves the device
    /// untouched, so that case is distinguishable for a caller that can pair in-process instead.
    /// <para>对 server 报告的配对失败分类。只有从未启动的客户端没有接触设备，因此该情况可被「能在进程内配对」
    /// 的调用方区分出来。</para>
    /// </summary>
    /// <param name="response">The server's failure text. <para>server 的失败文本。</para></param>
    /// <returns>The exception to throw. <para>待抛出的异常。</para></returns>
    private static Exception PairingFailure(string response) =>
        response.Contains("unable to start pairing client", StringComparison.OrdinalIgnoreCase) ||
        response.Contains("unable to create pairing client", StringComparison.OrdinalIgnoreCase)
            ? new AdbServerPairingClientException("ADB server: " + response)
            : new IOException("ADB server: " + response);

    private static async Task<string> ReadLengthPrefixedTextAsync(Stream stream, string request,
        CancellationToken cancellationToken)
    {
        var header = new byte[4];
        await ReadExactlyAsync(stream, header, request, cancellationToken).ConfigureAwait(false);
        return await ReadPrefixedTextAsync(stream, header, request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadPrefixedTextAsync(Stream stream, byte[] lengthBytes, string request,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out var length) || length is < 0 or > 65535)
        {
            throw new IOException("Invalid ADB server response length.");
        }

        var bytes = new byte[length];
        await ReadExactlyAsync(stream, bytes, request, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes).Trim();
    }

    private static async Task<string> RunNetworkCommandAsync(string command, string host, int port,
        TimeSpan? timeout, CancellationToken cancellationToken)
    {
        var deadline = timeout ?? TimeSpan.FromSeconds(30);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(deadline);
        try
        {
            using var stream = await OpenHostStreamAsync(host, port, linked.Token).ConfigureAwait(false);
            await RequestAsync(stream, command, linked.Token).ConfigureAwait(false);
            var header = new byte[4];
            await ReadExactlyAsync(stream, header, command, linked.Token).ConfigureAwait(false);
            if (header.AsSpan().SequenceEqual("FAIL"u8))
            {
                await ReadExactlyAsync(stream, header, command, linked.Token).ConfigureAwait(false);
                if (!int.TryParse(Encoding.ASCII.GetString(header), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var failLength) || failLength is < 0 or > 65535)
                {
                    throw new IOException("Invalid ADB server failure length.");
                }

                var failure = new byte[failLength];
                await ReadExactlyAsync(stream, failure, command, linked.Token).ConfigureAwait(false);
                throw new IOException("ADB server: " + Encoding.UTF8.GetString(failure));
            }

            if (!int.TryParse(Encoding.ASCII.GetString(header), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out var length) || length is < 0 or > 65535)
            {
                throw new IOException("Invalid ADB server response length.");
            }
            var bytes = new byte[length];
            await ReadExactlyAsync(stream, bytes, command, linked.Token).ConfigureAwait(false);
            return Encoding.UTF8.GetString(bytes).Trim();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ADB network operation exceeded " +
                deadline.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture) + " seconds.");
        }
    }

    private async Task<Stream> OpenServiceAsync(string service, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var stream = await OpenHostStreamAsync(host, _port, cancellationToken).ConfigureAwait(false);
        try
        {
            await RequestAsync(stream, "host:transport:" + serial, cancellationToken).ConfigureAwait(false);
            await RequestAsync(stream, service, cancellationToken).ConfigureAwait(false);
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    internal static async Task<Stream> OpenHostStreamAsync(string host, int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            var stream = client.GetStream();
            stream.ReadTimeout = 10000;
            stream.WriteTimeout = 10000;
            return stream;
        }
        catch { client.Dispose(); throw; }
    }

    internal static async Task RequestAsync(Stream stream, string request, CancellationToken cancellationToken)
    {
        var (poolBuffer, frame) = BuildFrame(request);
        try
        {
            await stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(poolBuffer);
        }

        var status = new byte[4];
        await ReadExactlyAsync(stream, status, request, cancellationToken).ConfigureAwait(false);
        if (status.AsSpan().SequenceEqual("OKAY"u8)) return;
        if (!status.AsSpan().SequenceEqual("FAIL"u8)) throw new IOException("Invalid ADB server status.");
        await ReadExactlyAsync(stream, status, request, cancellationToken).ConfigureAwait(false);
        if (!int.TryParse(Encoding.ASCII.GetString(status), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                out var length) || length is < 0 or > 65535)
        {
            throw new IOException("Invalid ADB server failure length.");
        }

        var message = new byte[length];
        await ReadExactlyAsync(stream, message, request, cancellationToken).ConfigureAwait(false);
        throw new IOException("ADB server: " + Encoding.UTF8.GetString(message));
    }

    /// <summary>
    /// Reads exactly the requested bytes from a control socket and reports a closed or faulted connection
    /// as an <see cref="IOException"/> naming the request, instead of a bare
    /// <see cref="EndOfStreamException"/> that cannot be attributed to a protocol step.
    /// <para>从控制套接字精确读取所需字节；连接关闭或故障时抛出带请求名的 <see cref="IOException"/>，
    /// 而不是无法定位协议步骤的裸 <see cref="EndOfStreamException"/>。</para>
    /// </summary>
    /// <param name="stream">The control socket positioned at the reply bytes.
    /// <para>定位在应答字节处的控制套接字。</para></param>
    /// <param name="buffer">The destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="request">The host request whose reply is being read.
    /// <para>正在读取其应答的 host 请求。</para></param>
    /// <exception cref="IOException">The peer closed the connection or the read failed.
    /// <para>对端关闭连接或读取失败。</para></exception>
    private static void ReadExactly(Stream stream, Span<byte> buffer, string request)
    {
        try
        {
            stream.ReadExactly(buffer);
        }
        catch (EndOfStreamException ex)
        {
            throw new IOException($"ADB server closed the connection without replying to '{request}'.", ex);
        }
        catch (IOException ex)
        {
            throw new IOException($"ADB server connection failed while reading the reply to '{request}'.", ex);
        }
    }

    /// <summary>
    /// Async form of <see cref="ReadExactly(Stream, Span{byte}, string)"/>.
    /// <para><see cref="ReadExactly(Stream, Span{byte}, string)"/> 的异步形式。</para>
    /// </summary>
    /// <param name="stream">The control socket positioned at the reply bytes.
    /// <para>定位在应答字节处的控制套接字。</para></param>
    /// <param name="buffer">The destination buffer. <para>目标缓冲区。</para></param>
    /// <param name="request">The host request whose reply is being read.
    /// <para>正在读取其应答的 host 请求。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>A task that completes after the buffer is filled.
    /// <para>缓冲区读满后完成的任务。</para></returns>
    /// <exception cref="IOException">The peer closed the connection or the read failed.
    /// <para>对端关闭连接或读取失败。</para></exception>
    private static async Task ReadExactlyAsync(Stream stream, Memory<byte> buffer, string request,
        CancellationToken cancellationToken)
    {
        try
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (EndOfStreamException ex)
        {
            throw new IOException($"ADB server closed the connection without replying to '{request}'.", ex);
        }
        catch (IOException ex)
        {
            throw new IOException($"ADB server connection failed while reading the reply to '{request}'.", ex);
        }
    }

    /// <summary>
    /// Checks the selected target without opening a device service.
    /// <para>检查所选目标，但不打开设备服务。</para>
    /// </summary>
    /// <exception cref="ArgumentException">The <c>serial</c> of this instance is blank.
    /// <para>本实例的 <c>serial</c> 为空。</para></exception>
    /// <exception cref="IOException">The server rejected the transport request or the connection failed.
    /// <para>server 拒绝传输请求或连接失败。</para></exception>
    public void ValidateTarget()
    {
        using var stream = OpenTransport();
    }

    private Stream OpenTransport()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var stream = OpenControlStream();
        try
        {
            Request(stream, "host:transport:" + serial);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Opens one bounded control connection to the server. Each host request needs its own connection
    /// because the server closes the socket after replying; only <c>host:transport:</c> upgrades it.
    /// <para>打开一条受期限约束的 server 控制连接。每条 host 请求都需要独立连接，因为 server 应答后即
    /// 关闭套接字；只有 <c>host:transport:</c> 会把它升级为设备传输。</para>
    /// </summary>
    /// <returns>A connected stream owning its socket; the caller disposes it.
    /// <para>持有自身套接字的已连接流；由调用方释放。</para></returns>
    private Stream OpenControlStream()
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            client.ConnectAsync(host, _port, timeout.Token).AsTask().GetAwaiter().GetResult();
            var stream = client.GetStream();
            stream.ReadTimeout = 10000;
            stream.WriteTimeout = 10000;
            return stream;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    /// <summary>Pushes a local file using the ADB sync protocol and checks the device's final status. The remote path is sent with mode bits 0644 and the DONE marker carries the current UTC time.
    /// <para>使用 ADB sync 协议推送本地文件并检查设备的最终状态。远端路径按模式位 0644 发送， DONE 标记携带当前 UTC 时间。</para></summary>
    /// <param name="localPath">Path of the existing local file to upload.
    /// <para>待上传的现有本地文件路径。</para></param>
    /// <param name="remotePath">Destination path on the device, sent verbatim as UTF-8.
    /// <para>设备上的目标路径，按 UTF-8 原样发送。</para></param>
    /// <exception cref="FileNotFoundException">The local file does not exist.
    /// <para>本地文件不存在。</para></exception>
    /// <exception cref="IOException">The device reported FAIL for the sync operation.
    /// <para>设备对该 sync 操作返回 FAIL。</para></exception>
    /// <exception cref="InvalidDataException">The UTF-8 path including the mode exceeds 1024 bytes.
    /// <para>含模式字段的 UTF-8 路径超过 1024 字节。</para></exception>
    public void Push(string localPath, string remotePath)
    {
        var sendTarget = AdbSyncClient.EncodeRequestPath(remotePath, ",33188");
        using Stream stream = Open("sync:");
        using var input = File.OpenRead(localPath);
        Send(stream, "SEND", sendTarget);
        var buffer = new byte[65536];
        int count;
        while ((count = input.Read(buffer)) != 0) Send(stream, "DATA", buffer.AsSpan(0, count));
        Span<byte> header = stackalloc byte[8];
        "DONE"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], checked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        stream.Write(header);
        stream.ReadExactly(header);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (header[..4].SequenceEqual("OKAY"u8) && length == 0) return;
        if (!header[..4].SequenceEqual("FAIL"u8) || length > 65536) throw new IOException("Invalid ADB sync response.");
        var message = new byte[(int)length]; stream.ReadExactly(message);
        throw new IOException(Encoding.UTF8.GetString(message));
    }
    private static void Send(Stream stream, string id, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        Encoding.ASCII.GetBytes(id, header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], (uint)data.Length);
        stream.Write(header); stream.Write(data);
    }
    private static void Request(Stream stream, string request)
    {
        var (poolBuffer, frame) = BuildFrame(request);
        try
        {
            stream.Write(frame.Span);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(poolBuffer);
        }

        Span<byte> status = stackalloc byte[4];
        ReadExactly(stream, status, request);
        if (status.SequenceEqual("OKAY"u8)) return;
        if (!status.SequenceEqual("FAIL"u8)) throw new IOException("Invalid ADB server status.");
        ReadExactly(stream, status, request);
        if (!int.TryParse(Encoding.ASCII.GetString(status), NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                out var length) || length is < 0 or > 65535)
        {
            throw new IOException("Invalid ADB server failure length.");
        }

        var message = new byte[length];
        ReadExactly(stream, message, request);
        throw new IOException("ADB server: " + Encoding.UTF8.GetString(message));
    }

    /// <summary>
    /// Encodes one adb server request frame: the UTF-8 request text preceded by its byte length as four uppercase
    /// hex digits, assembled in a single pooled buffer so the writer issues one write and allocates nothing.
    /// <para>编码一个 adb server 请求帧：UTF-8 请求文本前缀其字节长度的 4 位大写十六进制数字，整体组装在单个池化
    /// 缓冲区中，使写手只发出一次写入且不产生分配。</para></summary>
    /// <param name="request">The raw service text, such as <c>host:devices-l</c>.
    /// <para>原始服务文本，例如 <c>host:devices-l</c>。</para></param>
    /// <returns>The rented buffer and the exact frame slice to write; the caller must return the buffer.
    /// <para>租用的缓冲区与需要写出的精确帧切片；调用方必须归还缓冲区。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">The encoded request exceeds the 65535 byte adb server limit.
    /// <para>编码后的请求超过 adb server 的 65535 字节上限。</para></exception>
    private static (byte[] Buffer, Memory<byte> Frame) BuildFrame(string request)
    {
        var byteCount = Encoding.UTF8.GetByteCount(request);
        if (byteCount > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }

        var buffer = ArrayPool<byte>.Shared.Rent(checked(byteCount + 4));
        var frame = buffer.AsMemory(0, byteCount + 4);
        WriteHexLength(frame.Span, byteCount);
        Encoding.UTF8.GetBytes(request, frame.Span[4..]);
        return (buffer, frame);
    }

    /// <summary>
    /// Writes <paramref name="length"/> as exactly four uppercase hexadecimal ASCII digits, most significant first,
    /// which is the framing adb server uses for its request and reply lengths.
    /// <para>将 <paramref name="length"/> 写成精确的 4 位大写十六进制 ASCII 数字，高位在前，即 adb server 用于
    /// 请求与应答长度的分帧格式。</para></summary>
    /// <param name="destination">At least four bytes; only the first four are written.
    /// <para>至少 4 个字节；只写入前 4 个。</para></param>
    /// <param name="length">The value to encode; callers bound it to 65535. <para>待编码值；调用方将其限制在 65535 以内。</para></param>
    private static void WriteHexLength(Span<byte> destination, int length)
    {
        var value = (uint)length;
        for (var index = 3; index >= 0; index--)
        {
            var digit = value & 0xF;
            destination[index] = (byte)(digit < 10 ? '0' + digit : 'A' + (digit - 10));
            value >>= 4;
        }
    }
}

/// <summary>
/// Raised when the adb server reports that it could not create or start its pairing client, so its pairing
/// attempt never reached the device. The caller may complete the same pairing in-process with this host's key.
/// <para>adb server 报告无法创建或启动其配对客户端，因此它的配对尝试从未到达设备。调用方可用本主机的密钥在
/// 进程内完成同一次配对。</para>
/// </summary>
internal sealed class AdbServerPairingClientException(string message) : IOException(message);

/// <summary>
/// Preserves unread bytes when adapting ADB packet chunks to a byte-oriented stream.
/// <para>在把 ADB 数据包块适配为面向字节的流时保留未读字节。</para>
/// </summary>
/// <param name="stream">The ADB packet stream to adapt. <para>要适配的 ADB 包流。</para></param>
internal sealed class AdbServiceStream(Contracts.IAdbStream stream) : Stream
{
    private bool _disposed;
    private byte[]? _pending;
    private int _offset;
    private readonly Stream? _socketStream = stream as Stream;
    /// <summary>
    /// Gets or sets the synchronous read timeout in milliseconds.
    /// <para>获取或设置同步读取的毫秒级超时。</para>
    /// </summary>
    /// <value>The timeout in milliseconds, defaulting to 10000. <para>毫秒级超时时长，默认为 10000。</para></value>
    public override int ReadTimeout { get; set; } = 10000;
    /// <summary>
    /// Gets whether read and write operations honour a timeout.
    /// <para>获取读写操作是否遵循超时设置。</para>
    /// </summary>
    /// <value><c>true</c>; this stream applies read and write timeouts. <para>为 <c>true</c>；该流应用读写超时。</para></value>
    public override bool CanTimeout => true;
    /// <summary>
    /// Gets whether the stream supports reading.
    /// <para>获取该流是否支持读取。</para>
    /// </summary>
    /// <value><c>true</c>; chunk bytes can be read. <para>为 <c>true</c>；可以读取块字节。</para></value>
    public override bool CanRead => true;
    /// <summary>
    /// Gets whether the stream supports seeking.
    /// <para>获取该流是否支持定位。</para>
    /// </summary>
    /// <value><c>false</c>; packet chunks cannot be seeked. <para>为 <c>false</c>；数据包块不可定位。</para></value>
    public override bool CanSeek => false;
    /// <summary>
    /// Gets whether the stream supports writing.
    /// <para>获取该流是否支持写入。</para>
    /// </summary>
    /// <value><c>true</c>; payloads can be written. <para>为 <c>true</c>；可以写入负载。</para></value>
    public override bool CanWrite => true;
    /// <summary>
    /// Gets the stream length, which a packet chunk stream does not define.
    /// <para>获取流长度，而包块流并不定义该概念。</para>
    /// </summary>
    /// <value>Never available; the getter always throws. <para>永远不可用；读取该属性总是抛出异常。</para></value>
    /// <exception cref="NotSupportedException">The length of a packet chunk stream is undefined.
    /// <para>包块流的长度未定义。</para></exception>
    public override long Length => throw new NotSupportedException();
    /// <summary>
    /// Gets or sets the stream position, which a packet chunk stream does not define.
    /// <para>获取或设置流位置，而包块流并不定义该概念。</para>
    /// </summary>
    /// <value>Never available; both accessors always throw. <para>永远不可用；两个访问器总是抛出异常。</para></value>
    /// <exception cref="NotSupportedException">The position of a packet chunk stream is undefined.
    /// <para>包块流的位置未定义。</para></exception>
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    /// <summary>
    /// Reads bytes from the buffered chunk queue into an array region.
    /// <para>把缓冲块队列中的字节读入数组区间。</para>
    /// </summary>
    /// <param name="buffer">The destination array. <para>目标数组。</para></param>
    /// <param name="offset">The start index within the array. <para>数组内的起始下标。</para></param>
    /// <param name="count">The maximum number of bytes to copy. <para>最多拷入的字节数。</para></param>
    /// <returns>The number of bytes copied, or 0 at end of stream. <para>拷入的字节数；流结束时为 0。</para></returns>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    /// <summary>
    /// Reads bytes from the buffered chunk queue into a span.
    /// <para>把缓冲块队列中的字节读入 Span。</para>
    /// </summary>
    /// <param name="destination">The span receiving the bytes. <para>接收字节的目标区间。</para></param>
    /// <returns>The number of bytes copied, or 0 at end of stream. <para>拷入的字节数；流结束时为 0。</para></returns>
    public override int Read(Span<byte> destination)
    {
        if (destination.IsEmpty) return 0;
        if (_pending is null)
        {
            _pending = ReadChunkBlocking();
            if (_pending is null)
            {
                if (stream.IsFaulted) throw new IOException("ADB stream faulted.", stream.Fault);
                if (!stream.IsClosed) throw new TimeoutException("ADB service read timed out.");
                return 0;
            }

            _offset = 0;
        }

        return ConsumePending(destination);
    }
    /// <summary>
    /// Asynchronously reads bytes from the buffered chunk queue into a memory region.
    /// <para>异步把缓冲块队列中的字节读入 Memory 区间。</para>
    /// </summary>
    /// <param name="buffer">The destination memory region. <para>目标 Memory 区间。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>A value task yielding the bytes copied, or 0 at end of stream.
    /// <para>给出拷入字节数的值任务；流结束时为 0。</para></returns>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty) return 0;
        if (_pending is null)
        {
            _pending = await ReadChunkAsync(cancellationToken).ConfigureAwait(false);
            if (_pending is null)
            {
                if (stream.IsFaulted) throw new IOException("ADB stream faulted.", stream.Fault);
                if (!stream.IsClosed) throw new TimeoutException("ADB service read timed out.");
                return 0;
            }

            _offset = 0;
        }

        return ConsumePending(buffer);
    }
    /// <summary>
    /// Writes the array region to the underlying packet stream.
    /// <para>将数组区间写入底层包流。</para>
    /// </summary>
    /// <param name="buffer">The source array. <para>源数组。</para></param>
    /// <param name="offset">The start index within the array. <para>数组内的起始下标。</para></param>
    /// <param name="count">The number of bytes to write. <para>要写入的字节数。</para></param>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (count == 0) return;
        WriteBlocking(offset == 0 && count == buffer.Length ? buffer : buffer.AsSpan(offset, count).ToArray());
    }
    /// <summary>
    /// Writes a span payload to the underlying packet stream.
    /// <para>将 Span 负载写入底层包流。</para>
    /// </summary>
    /// <param name="buffer">The bytes to write. <para>要写入的字节。</para></param>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (buffer.IsEmpty) return;
        WriteBlocking(Exact(buffer));
    }
    /// <summary>
    /// Writes a payload through the packet stream without parking a thread.
    /// <para>经由包流写入负载而不阻塞线程。</para>
    /// </summary>
    /// <param name="buffer">The bytes to write. <para>要写入的字节。</para></param>
    /// <param name="cancellationToken">Cancels the write. <para>取消本次写入。</para></param>
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        => stream.WriteAsync(buffer, cancellationToken);
    /// <summary>
    /// Does nothing; writes reach the packet stream immediately.
    /// <para>不执行操作；写入即时到达包流。</para>
    /// </summary>
    public override void Flush() { }
    /// <summary>
    /// Completes immediately; writes reach the packet stream synchronously.
    /// <para>立即完成；写入同步到达包流。</para>
    /// </summary>
    /// <param name="cancellationToken">Unused cancellation token. <para>未使用的取消令牌。</para></param>
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    /// <summary>
    /// Not supported; a packet chunk stream cannot seek.
    /// <para>不支持；包块流无法定位。</para>
    /// </summary>
    /// <param name="offset">Ignored seek offset. <para>被忽略的定位偏移。</para></param>
    /// <param name="origin">Ignored seek origin. <para>被忽略的定位起点。</para></param>
    /// <returns>Never returns; the call always throws. <para>永不返回；调用总是抛出异常。</para></returns>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <summary>
    /// Not supported; a packet chunk stream has no fixed length.
    /// <para>不支持；包块流没有固定长度。</para>
    /// </summary>
    /// <param name="value">Ignored requested length. <para>被忽略的请求长度。</para></param>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <summary>
    /// Releases the underlying packet stream once.
    /// <para>一次性释放底层包流。</para>
    /// </summary>
    /// <param name="disposing">When <c>true</c>, managed resources are released. <para>为 <c>true</c> 时释放托管资源。</para></param>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed) { _disposed = true; stream.Dispose(); }
        base.Dispose(disposing);
    }
    /// <summary>
    /// Asynchronously releases the underlying packet stream once.
    /// <para>异步一次性释放底层包流。</para>
    /// </summary>
    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            await stream.DisposeAsync().ConfigureAwait(false);
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Copies buffered chunk bytes into the destination and forgets the chunk once it is consumed.
    /// <para>把已缓冲的块字节拷入目标，并在用完后丢弃该块。</para></summary>
    /// <param name="destination">The span receiving the bytes. <para>接收字节的目标区间。</para></param>
    /// <returns>The number of bytes copied. <para>拷入的字节数。</para></returns>
    private int ConsumePending(Span<byte> destination)
    {
        var count = Math.Min(destination.Length, _pending!.Length - _offset);
        _pending.AsSpan(_offset, count).CopyTo(destination);
        _offset += count;
        if (_offset == _pending.Length) _pending = null;
        return count;
    }

    /// <summary>Memory form of the span overload. <para>Span 重载的 Memory 形式。</para></summary>
    /// <param name="destination">The memory receiving the bytes. <para>接收字节的目标 Memory 区间。</para></param>
    /// <returns>The number of bytes copied. <para>拷入的字节数。</para></returns>
    private int ConsumePending(Memory<byte> destination)
    {
        var count = Math.Min(destination.Length, _pending!.Length - _offset);
        _pending.AsMemory(_offset, count).CopyTo(destination);
        _offset += count;
        if (_offset == _pending.Length) _pending = null;
        return count;
    }

    /// <summary>Reads one packet chunk with the stream's own synchronous wait.
    /// <para>用流自身的同步等待读取一个数据包块。</para></summary>
    /// <returns>The next chunk bytes, or <c>null</c> when the stream is closed. <para>下一个块的字节；流已关闭时为 <c>null</c>。</para></returns>
    private byte[]? ReadChunkBlocking()
    {
        if (stream is AdbStream direct)
        {
            return direct.Read(ReadTimeout);
        }

        try
        {
            var socket = _socketStream ?? throw new InvalidOperationException("ADB server service stream is not a socket stream.");
            socket.ReadTimeout = ReadTimeout;
            Span<byte> lengthBytes = stackalloc byte[4];
            socket.ReadExactly(lengthBytes);
            if (!int.TryParse(Encoding.ASCII.GetString(lengthBytes), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out var length) || length < 0)
            {
                throw new IOException("Invalid ADB server service chunk length.");
            }

            var payload = new byte[length];
            socket.ReadExactly(payload);
            return payload;
        }
        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
        {
            throw new TimeoutException("ADB service read timed out.", ex);
        }
    }

    /// <summary>Reads one packet chunk asynchronously, honouring <see cref="ReadTimeout"/> as a deadline.
    /// <para>异步读取一个数据包块，并把 <see cref="ReadTimeout"/> 当作期限执行。</para></summary>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>The next chunk bytes, or <c>null</c> when the stream is closed. <para>下一个块的字节；流已关闭时为 <c>null</c>。</para></returns>
    private async ValueTask<byte[]?> ReadChunkAsync(CancellationToken cancellationToken)
    {
        using var deadline = Deadline(cancellationToken);
        try
        {
            return await stream.ReadAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return stream.IsClosed ? null : throw new TimeoutException("ADB service read timed out.");
        }
    }

    /// <summary>Builds the read deadline token source, leaving it unbounded when timeout checking is disabled.
    /// <para>构造读取期限的令牌源；关闭超时检查时不设期限。</para></summary>
    /// <param name="cancellationToken">The token the deadline source links to. <para>期限令牌源链接的令牌。</para></param>
    /// <returns>A linked source cancelled after the read timeout, or unbounded. <para>读取超时后取消的链接令牌源，或不限期限的令牌源。</para></returns>
    private CancellationTokenSource Deadline(CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (ReadTimeout > 0) linked.CancelAfter(ReadTimeout);
        return linked;
    }

    /// <summary>Copies a span payload into a new exact-size array.
    /// <para>把 Span 负载拷入新的恰好长度数组。</para></summary>
    /// <param name="buffer">The span to copy. <para>待拷贝的 Span。</para></param>
    /// <returns>A new array holding the same bytes. <para>持有相同字节的新数组。</para></returns>
    private static byte[] Exact(ReadOnlySpan<byte> buffer)
    {
        var payload = new byte[buffer.Length];
        buffer.CopyTo(payload);
        return payload;
    }

    /// <summary>Writes a payload with the stream's own synchronous write path.
    /// <para>用流自身的同步写入路径写出负载。</para></summary>
    /// <param name="payload">The bytes to write. <para>要写入的字节。</para></param>
    private void WriteBlocking(byte[] payload)
    {
        if (stream is AdbStream direct)
        {
            direct.Write(payload);
            return;
        }

        if (_socketStream is not { } socket)
        {
            throw new InvalidOperationException("ADB server service stream is not a socket stream.");
        }

        socket.Write(payload);
    }
}