using System.Buffers;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Abstractions;



namespace UotanStudio.Comm.Protocols.Adb;

/// <summary>
/// Represents an ADB connection over a device transport: CNXN handshake, authentication,
/// message dispatch loop, stream multiplexing, and the TLS upgrade when the peer answers CNXN with A_STLS.
/// <para>基于设备传输的 ADB 连接：CNXN 握手、认证、消息分发循环、流复用，以及对端用 A_STLS 应答 CNXN 时的 TLS 升级。</para>
/// </summary>
internal sealed class AdbConnection : IDisposable
{
    /// <summary>Deadline applied to one transport step: queueing for the send gate, writing a frame, or waiting for
    /// the next readable bytes. A read that keeps making progress resets this deadline per arrival.
    /// <para>单个传输步骤的期限：排队等待发送闸门、写出一帧，或等待下一批可读字节。持续有进展的读取会按每次
    /// 到达重置该期限。</para></summary>
    private const int TransportDeadlineMs = 5000;

    /// <summary>Deadline for the continuation of a frame that already started arriving before the peer banner; shorter
    /// than the general transport deadline so the one bounded resynchronization triggered by a stalled handshake frame
    /// still fits inside the caller's handshake wait.
    /// <para>横幅到达前已开始到达的帧的续帧期限；比通用传输期限短，使由握手帧停顿触发的唯一一次有界重同步仍能落在
    /// 调用方的握手等待之内。</para></summary>
    private const int HandshakeContinuationDeadlineMs = 3000;

    /// <summary>Largest frame read directly into its result array instead of through a pooled staging buffer.
    /// <para>直接读入结果数组、而不经池化暂存缓冲的最大帧长度。</para></summary>
    private const int DirectFrameReadThreshold = 64 * 1024;

    /// <summary>Empty reads one idle frame header wait absorbs before it reports the link unusable.
    /// <para>空闲帧头等待在报告链路不可用之前吸收的空读取次数。</para></summary>
    /// <remarks>A direct USB pipe returns a zero-byte read both for a healthy idle link and for a failed bulk transfer
    /// that the backend collapsed into <c>UsbChunkResult.Error</c>; the count keeps the first case waiting while
    /// bounding the second, and the pause below keeps either one from spinning the loop.
    /// <para>直连 USB 管道在健康空闲链路和后端折叠为 <c>UsbChunkResult.Error</c> 的失败批量传输上都会返回零字节读取；
    /// 该上限让前者继续等待、同时约束后者，下面的停顿使两种情况都不会空转循环。</para></remarks>
    private const int MaximumIdleEmptyReads = 64;

    /// <summary>Pause between two empty reads of an idle frame header wait, so a backend that answers instantly cannot
    /// burn the whole retry budget before the peer produces the header.
    /// <para>空闲帧头等待两次空读取之间的停顿，使瞬间返回的后端无法在对端产出帧头之前耗光整段重试预算。</para></summary>
    private const int IdleEmptyReadPauseMs = 20;

    /// <summary>Number of inbound frames decoded on this connection, used to keep the first frame's raw header at
    /// debug level and the rest at trace level.
    /// <para>本连接已解码的入站帧数量；用于让首帧的原始头部落在 debug 级别、其余落在 trace 级别。</para>
    /// </summary>
    private int _inboundMessageCount;

    /// <summary>Set once a rejected first inbound frame triggered the one bounded handshake resynchronization.
    /// <para>首个入站帧被拒并触发唯一一次有界握手重同步后置位。</para>
    /// </summary>
    private int _handshakeResyncUsed;

    /// <summary>Bytes read during the handshake resynchronization scan that follow a located frame header, handed
    /// out before the transport on the next reads so the tail of a frame crossing the scan boundary is never lost.
    /// <para>握手重同步扫描中定位到帧头之后读到的字节；后续读取先于传输消费它们，使跨扫描边界的帧尾部不丢失。</para>
    /// </summary>
    private byte[]? _pendingCarry;

    /// <summary>Read offset inside <see cref="_pendingCarry"/>. <para><see cref="_pendingCarry"/> 内的读取偏移。</para></summary>
    private int _pendingCarryOffset;

    /// <summary>Unconsumed byte count inside <see cref="_pendingCarry"/>. <para><see cref="_pendingCarry"/> 内未消费的字节数。</para></summary>
    private int _pendingCarryCount;

    /// <summary>How long <see cref="Dispose"/> waits for the dispatch loop to observe the shutdown.
    /// <para><see cref="Dispose"/> 等待分发循环观察到关停信号的时长。</para></summary>
    private static readonly TimeSpan MessageLoopJoinBudget = TimeSpan.FromSeconds(2);

    private readonly IReadOnlyList<AdbAuthentication> _authentications;
    private readonly AdbServerServices? _server;
    private readonly IAdbServerServiceSource? _serverChannel;
    private readonly ICommTransport? _transport;
    /// <summary>Optional zero-length-packet writer of a USB ADB transport; null for other links.
    /// <para>USB ADB 传输可选的零长度包写出能力；其他链路为 null。</para></summary>
    private readonly ICommTransportZeroLengthWrite? _zeroLengthWriter;
    /// <summary>Outbound bulk endpoint packet size of the ADB interface, or zero when it is unknown or the
    /// interface does not publish protocol 1. <para>ADB 接口出站批量端点的包大小；未知或接口未声明协议 1 时为零。</para></summary>
    private readonly int _zeroLengthPacketSize;
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, AdbStream> _streams = [];
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _peerReady = new(0, 1);
    private readonly CancellationTokenSource _loopCancellation = new();
    private uint _nextLocalId = 1;
    private int _peerReadyObserved;
    private bool _connected;
    private bool _disposed;
    private Exception? _loopFault;
    private Task? _messageLoop;

    internal AdbConnection(AdbServerServices server)
    {
        _server = server;
        _authentications = [];
    }

    /// <summary>Creates a connection whose services are opened on one reusable server channel.
    /// <para>创建在单条可复用 server 通道上打开服务的连接。</para></summary>
    /// <param name="channel">The already transported server channel.<para>已完成传输升级的 server 通道。</para></param>
    internal AdbConnection(IAdbServerServiceSource channel)
    {
        _serverChannel = channel ?? throw new ArgumentNullException(nameof(channel));
        _authentications = [];
    }

    /// <summary>Whether services are owned by an external ADB server. <para>服务是否由外部 ADB server 持有。</para></summary>
    /// <value>True when an external ADB server owns the services. <para>外部 ADB server 持有服务时为真。</para></value>
    public bool UsesServer => _server is not null || _serverChannel is not null;

    private int _authKeyIndex;

    /// <summary>
    /// Gets why the message loop stopped, or <c>null</c> while the loop is running.
    /// <para>获取消息循环停止的原因；循环运行时为 <c>null</c>。</para>
    /// </summary>
    /// <value>The captured fault, or <c>null</c> before the loop stops. <para>捕获的故障；循环停止前为 <c>null</c>。</para></value>
    internal Exception? LoopFault => Volatile.Read(ref _loopFault);

    /// <summary>
    /// Gets whether the connection is established and its transport still reports a usable link.
    /// <para>获取连接是否已建立且其传输仍报告可用链路。</para>
    /// </summary>
    /// <value>True when the connection is established and the transport has not faulted.
    /// <para>连接已建立且传输未失效时为真。</para></value>
    public bool IsConnected
    {
        get
        {
            lock (_lock)
            {
                return _connected && (_transport is null || _transport.IsConnected);
            }
        }
    }

    /// <summary>
    /// Gets the peer protocol version.
    /// <para>获取对端协议版本。</para>
    /// </summary>
    /// <value>The version reported by the peer. <para>对端报告的版本。</para></value>
    public uint PeerVersion { get; private set; }

    /// <summary>
    /// Gets the peer max payload size.
    /// <para>获取对端最大负载大小。</para>
    /// </summary>
    /// <value>The max payload size reported by the peer. <para>对端报告的最大负载大小。</para></value>
    public uint PeerMaxPayload { get; private set; }

    /// <summary>
    /// Gets the peer banner / system info.
    /// <para>获取对端横幅 / 系统信息。</para>
    /// </summary>
    /// <value>The banner string, or <c>null</c> before CNXN arrives. <para>横幅字符串；CNXN 到达前为 <c>null</c>。</para></value>
    public string? PeerBanner { get; private set; }

    /// <summary>
    /// Gets the features advertised by the peer.
    /// <para>获取对端宣告的特性。</para>
    /// </summary>
    /// <value>The feature names parsed from the peer banner. <para>从对端横幅解析出的特性名。</para></value>
    public IReadOnlyList<string> PeerFeatures { get; private set; } = [];

    /// <summary>
    /// Gets the underlying transport.
    /// <para>获取底层传输。</para>
    /// </summary>
    /// <value>The transport backing this connection. <para>支撑本连接的传输。</para></value>
    public ICommTransport Transport => _transport ?? throw new NotSupportedException("Server services do not expose a raw daemon transport.");

    /// <summary>
    /// Initializes a new instance of the <see cref="AdbConnection"/> class with a
    /// single authentication identity.
    /// <para>使用单个认证身份初始化 <see cref="AdbConnection"/> 类的新实例。</para>
    /// </summary>
    /// <param name="transport">The device transport. <para>设备传输。</para></param>
    /// <param name="authentication">The RSA authentication identity. <para>RSA 认证身份。</para></param>
    public AdbConnection(ICommTransport transport, AdbAuthentication authentication)
        : this(transport, authentication is null ? [] : [authentication])
    {
    }

    /// <summary>
    /// Initializes a new instance with an ordered list of authentication
    /// identities, tried in order on AUTH token challenges and disposed with
    /// the connection. Index 0 is the user identity, whose public half carries
    /// the RSAPUBLICKEY announcement.
    /// <para>使用有序认证身份列表初始化新实例；AUTH 令牌挑战时按顺序尝试各身份，
    /// 所有身份随连接一起释放。索引 0 是用户身份，其公钥半部用于 RSAPUBLICKEY 通告。</para>
    /// </summary>
    /// <param name="transport">The device transport. <para>设备传输。</para></param>
    /// <param name="authentications">The ordered RSA authentication identities. <para>有序 RSA 认证身份列表。</para></param>
    public AdbConnection(ICommTransport transport, IReadOnlyList<AdbAuthentication> authentications)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _authentications = authentications ?? throw new ArgumentNullException(nameof(authentications));
        if (_authentications.Count == 0)
        {
            throw new ArgumentException("At least one authentication identity is required.", nameof(authentications));
        }

        (_zeroLengthWriter, _zeroLengthPacketSize) = ResolveZeroLengthWrite(_transport);
    }

    /// <summary>
    /// Resolves whether this transport is an ADB USB interface (protocol 1) carrying the published zero-length-packet
    /// capability and a known outbound bulk packet size, so byte writes ending on a packet boundary can be terminated
    /// with a zero-length packet as AOSP adb does.
    /// <para>判定该传输是否为带有已发布零长度包能力且已知出站批量包大小的 ADB USB 接口（协议 1），使落在包边界上的
    /// 字节写入可以像 AOSP adb 一样以零长度包结束。</para>
    /// </summary>
    /// <param name="transport">The connection transport. <para>连接传输。</para></param>
    /// <returns>The writer and packet size, or a null writer and zero size when the behavior does not apply.
    /// <para>写出能力与包大小；不适用时写出能力为 null 且包大小为零。</para></returns>
    private static (ICommTransportZeroLengthWrite? Writer, int PacketSize) ResolveZeroLengthWrite(
        ICommTransport transport)
    {
        if (transport is not ICommTransportZeroLengthWrite writer ||
            !transport.TryGetUsbSession(out var session))
        {
            return (null, 0);
        }

        var info = session.DeviceInfo;
        var endpointOut = session.EndpointOut;
        var protocol = info.InterfaceProtocol
            ?? FindInterfaceProtocol(info.Interfaces, endpointOut)
            ?? FindInterfaceProtocol(info.EnumeratedInterfaces, endpointOut);
        if (protocol != AdbConstants.InterfaceProtocol || endpointOut == 0)
        {
            return (null, 0);
        }

        var packetSize = FindOutboundPacketSize(info.Interfaces, endpointOut);
        if (packetSize <= 0)
        {
            packetSize = FindOutboundPacketSize(info.EnumeratedInterfaces, endpointOut);
        }

        return packetSize > 0 ? (writer, packetSize) : (null, 0);
    }

    /// <summary>
    /// Finds the protocol byte of the interface owning the outbound endpoint, or null when no interface declares it.
    /// <para>查找拥有出站端点的接口的协议字节；没有接口声明时返回 null。</para>
    /// </summary>
    /// <param name="interfaces">Interfaces to inspect. <para>待检查的接口。</para></param>
    /// <param name="endpointOut">The bound outbound endpoint address. <para>已绑定的出站端点地址。</para></param>
    /// <returns>The interface protocol byte, or null. <para>接口协议字节或 null。</para></returns>
    private static byte? FindInterfaceProtocol(IReadOnlyList<UsbInterfaceInfo> interfaces, byte endpointOut)
    {
        foreach (var iface in interfaces)
        {
            foreach (var endpoint in iface.Endpoints)
            {
                if (endpoint.EndpointAddress == endpointOut)
                {
                    return iface.Protocol;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the declared maximum packet size of the bound outbound endpoint among the supplied interfaces.
    /// <para>在给定接口中查找已绑定出站端点声明的最大包大小。</para>
    /// </summary>
    /// <param name="interfaces">Interfaces to inspect. <para>待检查的接口。</para></param>
    /// <param name="endpointOut">The bound outbound endpoint address. <para>已绑定的出站端点地址。</para></param>
    /// <returns>The packet size, or zero when the endpoint is absent or reports none.
    /// <para>包大小；端点缺失或未报告时为零。</para></returns>
    private static int FindOutboundPacketSize(IReadOnlyList<UsbInterfaceInfo> interfaces, byte endpointOut)
    {
        foreach (var iface in interfaces)
        {
            foreach (var endpoint in iface.Endpoints)
            {
                if (endpoint.EndpointAddress == endpointOut && endpoint.MaxPacketSize > 0)
                {
                    return endpoint.MaxPacketSize;
                }
            }
        }

        return 0;
    }

    /// <summary>
    /// Connects to the ADB peer (sends CNXN and starts the message loop).
    /// <para>连接到 ADB 对端（发送 CNXN 并启动消息循环）。</para>
    /// </summary>
    public void Connect()
    {
        if (!TryBeginHandshake())
        {
            return;
        }

        try
        {
            Send(AdbMessaging.BuildConnect());
        }
        catch (Exception ex) when ((ex is System.ComponentModel.Win32Exception or IOException)
            && _transport is UsbDeviceTransport { Session.ResetReenumeratesDevice: false }
            && Volatile.Read(ref _connected))
        {
            _transport.Reset();
            Send(AdbMessaging.BuildConnect());
        }

        StartAfterHandshake();
    }

    /// <summary>
    /// Asynchronously connects to the ADB peer.
    /// <para>异步连接到 ADB 对端。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the handshake write. <para>取消握手写出。</para></param>
    /// <exception cref="ObjectDisposedException">The connection is disposed. <para>连接已被释放。</para></exception>
    /// <exception cref="TimeoutException">The handshake did not reach the transport within the transport
    /// deadline. <para>握手未在传输期限内抵达传输层。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (!TryBeginHandshake())
        {
            return;
        }

        try
        {
            await SendAsync(AdbMessaging.BuildConnect(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when ((ex is System.ComponentModel.Win32Exception or IOException)
            && _transport is UsbDeviceTransport { Session.ResetReenumeratesDevice: false }
            && Volatile.Read(ref _connected))
        {
            _transport.Reset();
            await SendAsync(AdbMessaging.BuildConnect(), cancellationToken).ConfigureAwait(false);
        }

        StartAfterHandshake();
    }

    /// <summary>
    /// Performs the dispose checks, the server-target validation and the USB interface claim.
    /// <para>完成释放检查、server 目标校验与 USB 接口申请。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the CNXN handshake still has to be written.
    /// <para>仍需写出 CNXN 握手时返回 <see langword="true"/>。</para></returns>
    /// <exception cref="ObjectDisposedException">The connection is disposed. <para>连接已被释放。</para></exception>
    private bool TryBeginHandshake()
    {
        lock (_lock)
        {
            if (Volatile.Read(ref _disposed))
            {
                throw new ObjectDisposedException(nameof(AdbConnection));
            }

            if (_connected && _server is null)
            {
                return false;
            }
        }

        if (_server is not null)
        {
            try { _server.ValidateTarget(); }
            catch { lock (_lock) { _connected = false; ResetPeerReady(); } throw; }
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
                _connected = true;
            }

            Volatile.Write(ref _peerReadyObserved, 1);
            Release(_peerReady);
            return false;
        }

        if (_serverChannel is not null)
        {
            lock (_lock)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
                _connected = true;
            }

            Volatile.Write(ref _peerReadyObserved, 1);
            Release(_peerReady);
            return false;
        }

        if (_transport is UsbDeviceTransport directUsb)
        {
            Transports.Usb.Core.UsbAccessPolicy.RequireDirect(0xff, 0x42, 1,
                directUsb.Session.DeviceInfo.SerialNumber);
        }

        return true;
    }

    /// <summary>
    /// Marks the connection usable and starts the dispatch loop after the handshake was written.
    /// <para>握手写出后把连接标记为可用并启动分发循环。</para>
    /// </summary>
    private void StartAfterHandshake()
    {
        lock (_lock)
        {
            _connected = true;
        }

        _authKeyIndex = 0;
        _messageLoop = Task.Factory.StartNew(
            () => MessageLoopAsync(_loopCancellation.Token),
            CancellationToken.None,
            TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach,
            TaskScheduler.Default).Unwrap();
    }

    /// <summary>
    /// Opens a raw service stream with the sustained-output receive budget.
    /// <para>以面向持续产出的接收预算打开裸服务流。</para>
    /// </summary>
    /// <param name="service">The service destination string. <para>服务目标字符串。</para></param>
    /// <returns>An ADB stream. <para>ADB 流。</para></returns>
    public AdbStream OpenStream(string service)
        => OpenStream(service, AdbStream.RawServiceReceiveBudgetBytes, AdbStream.DefaultWritePermitWaitMs);

    /// <summary>
    /// Opens a service stream with an explicit receive budget and write-permit wait.
    /// <para>以显式接收预算与写入许可等待时长打开服务流。</para>
    /// </summary>
    /// <param name="service">The service destination string. <para>服务目标字符串。</para></param>
    /// <param name="receiveBudgetBytes">Queued payload bytes the stream tolerates before faulting.
    /// <para>流在判定故障前可容忍的队列负载字节数。</para></param>
    /// <param name="writePermitWaitMs">Milliseconds a write waits for the previous chunk acknowledgement.
    /// <para>写入等待上一块确认的毫秒数。</para></param>
    /// <returns>An ADB stream. <para>ADB 流。</para></returns>
    internal AdbStream OpenStream(string service, int receiveBudgetBytes, int writePermitWaitMs)
    {
        var stream = RegisterStream(service, receiveBudgetBytes, writePermitWaitMs);
        if (!UsesServer)
        {
            Send(AdbMessaging.BuildOpen(stream.LocalId, service));
        }

        return stream;
    }

    /// <summary>
    /// Opens a protocol-client stream with the shell and sync receive budget.
    /// <para>以 shell/sync 接收预算打开协议客户端流。</para>
    /// </summary>
    /// <param name="service">The service destination string. <para>服务目标字符串。</para></param>
    /// <returns>An ADB stream. <para>ADB 流。</para></returns>
    internal AdbStream OpenProtocolStream(string service)
        => OpenStream(service, AdbStream.ProtocolReceiveBudgetBytes, AdbStream.DefaultWritePermitWaitMs);

    /// <summary>
    /// Opens a protocol-client stream without blocking a thread on the OPEN frame.
    /// <para>打开协议客户端流，等待 OPEN 帧时不占用线程。</para>
    /// </summary>
    /// <param name="service">The service destination string. <para>服务目标字符串。</para></param>
    /// <param name="cancellationToken">Cancels the OPEN write. <para>取消 OPEN 写出。</para></param>
    /// <returns>A task resolving to the opened stream. <para>结果为已打开流的任务。</para></returns>
    /// <exception cref="TimeoutException">The OPEN frame did not reach the transport within the transport
    /// deadline. <para>OPEN 帧未在传输期限内抵达传输层。</para></exception>
    internal async ValueTask<AdbStream> OpenProtocolStreamAsync(string service, CancellationToken cancellationToken)
    {
        var stream = RegisterStream(service, AdbStream.ProtocolReceiveBudgetBytes, AdbStream.DefaultWritePermitWaitMs);
        if (!UsesServer)
        {
            await SendAsync(AdbMessaging.BuildOpen(stream.LocalId, service), cancellationToken).ConfigureAwait(false);
        }

        return stream;
    }

    /// <summary>
    /// Allocates and registers the stream object for a service destination.
    /// <para>为服务目标分配并登记流对象。</para>
    /// </summary>
    /// <param name="service">The service destination string. <para>服务目标字符串。</para></param>
    /// <param name="receiveBudgetBytes">Queued payload bytes tolerated before faulting.
    /// <para>判定故障前可容忍的队列负载字节数。</para></param>
    /// <param name="writePermitWaitMs">Milliseconds a write waits for an acknowledgement.
    /// <para>写入等待确认的毫秒数。</para></param>
    /// <returns>The registered stream. <para>已登记的流。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="service"/> is <see langword="null"/>.
    /// <para><paramref name="service"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The connection has not been established.
    /// <para>连接尚未建立。</para></exception>
    private AdbStream RegisterStream(string service, int receiveBudgetBytes, int writePermitWaitMs)
    {
        ArgumentNullException.ThrowIfNull(service);
        EnsureConnected();

        if (_server is not null)
        {
            var serviceStream = _server.Open(service);
            lock (_lock)
            {
                if (Volatile.Read(ref _disposed))
                {
                    serviceStream.Dispose();
                    throw new ObjectDisposedException(nameof(AdbConnection));
                }

                var id = _nextLocalId++;
                var serverStream = new AdbStream(this, id, serviceStream);
                _streams.Add(id, serverStream);
                return serverStream;
            }
        }

        if (_serverChannel is not null)
        {
            var serviceStream = _serverChannel.Open(service);
            lock (_lock)
            {
                if (Volatile.Read(ref _disposed))
                {
                    serviceStream.Dispose();
                    throw new ObjectDisposedException(nameof(AdbConnection));
                }

                var id = _nextLocalId++;
                var channelStream = new AdbStream(this, id, serviceStream);
                _streams.Add(id, channelStream);
                return channelStream;
            }
        }

        lock (_lock)
        {
            var localId = _nextLocalId++;
            var stream = new AdbStream(this, localId, receiveBudgetBytes, writePermitWaitMs);
            _streams[localId] = stream;
            return stream;
        }
    }

    /// <summary>
    /// Waits for the peer CNXN banner to arrive (handshake complete). A failed message loop releases the wait and
    /// its captured fault is rethrown here, so callers observe the real handshake failure instead of waiting for the
    /// full timeout.
    /// <para>等待对端 CNXN 横幅到达（握手完成）。消息循环失败时会释放等待，并在此重新抛出捕获到的故障，
    /// 使调用方立即看到真实握手失败，而不是等满超时。</para>
    /// </summary>
    /// <param name="timeoutMs">Timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <param name="cancellationToken">Cancels the handshake wait. <para>取消握手等待。</para></param>
    /// <returns><c>true</c> if the peer responded; otherwise, <c>false</c>. <para>对端是否响应。</para></returns>
    /// <exception cref="AdbTlsRequiredException">The peer requires TLS but the transport is plaintext.
    /// <para>对端要求 TLS，但传输为明文。</para></exception>
    /// <exception cref="IOException">The message loop captured an I/O failure before CNXN arrived.
    /// <para>CNXN 到达前消息循环捕获到 I/O 故障。</para></exception>
    /// <exception cref="TimeoutException">The message loop captured a non-I/O failure.
    /// <para>消息循环捕获到非 I/O 故障。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public bool WaitForPeer(int timeoutMs = 10000, CancellationToken cancellationToken = default)
    {
        ThrowIfLoopFaulted();
        if (Volatile.Read(ref _peerReadyObserved) != 0)
        {
            DrainAndObservePeer();
            ThrowIfLoopFaulted();
            return true;
        }

        if (!_peerReady.Wait(timeoutMs, cancellationToken))
        {
            ThrowIfLoopFaulted();
            return false;
        }

        ThrowIfLoopFaulted();
        return Volatile.Read(ref _peerReadyObserved) != 0;
    }

    /// <summary>
    /// Waits for the peer CNXN banner without holding a thread. A failed message loop releases the wait and its
    /// captured fault is rethrown here, exactly as in <see cref="WaitForPeer"/>.
    /// <para>异步等待对端 CNXN 横幅，等待期间不占用线程。消息循环失败时会释放等待，并像
    /// <see cref="WaitForPeer"/> 一样在此重新抛出捕获到的故障。</para>
    /// </summary>
    /// <param name="timeoutMs">Timeout in milliseconds. <para>超时（毫秒）。</para></param>
    /// <param name="cancellationToken">Cancels the handshake wait. <para>取消握手等待。</para></param>
    /// <returns>A task whose result reports whether the peer banner arrived before the deadline.
    /// <para>结果指示对端横幅是否在期限前到达。</para></returns>
    /// <exception cref="AdbTlsRequiredException">The peer requires TLS but the transport is plaintext.
    /// <para>对端要求 TLS，但传输为明文。</para></exception>
    /// <exception cref="IOException">The message loop captured an I/O failure before CNXN arrived.
    /// <para>CNXN 到达前消息循环捕获到 I/O 故障。</para></exception>
    /// <exception cref="TimeoutException">The message loop captured a non-I/O failure.
    /// <para>消息循环捕获到非 I/O 故障。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    public async Task<bool> WaitForPeerAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        ThrowIfLoopFaulted();
        if (Volatile.Read(ref _peerReadyObserved) != 0)
        {
            DrainAndObservePeer();
            ThrowIfLoopFaulted();
            return true;
        }

        if (!await _peerReady.WaitAsync(TimeSpan.FromMilliseconds(timeoutMs), cancellationToken).ConfigureAwait(false))
        {
            ThrowIfLoopFaulted();
            return false;
        }

        ThrowIfLoopFaulted();
        return Volatile.Read(ref _peerReadyObserved) != 0;
    }

    /// <summary>
    /// Rethrows the message loop's captured failure in the handshake shape callers can act on: a plaintext
    /// transport that needs TLS keeps its dedicated exception, an I/O failure stays an <see cref="IOException"/>
    /// carrying the authorization hint for secure transports, and any other failure becomes a
    /// <see cref="TimeoutException"/>.
    /// <para>按调用方可处理的形式重新抛出消息循环捕获的故障：需要 TLS 的明文传输保留专用异常；I/O 故障保持
    /// <see cref="IOException"/> 并为安全传输附带授权提示；其余故障转为 <see cref="TimeoutException"/>。</para>
    /// </summary>
    /// <exception cref="AdbTlsRequiredException">The peer requires TLS but the transport is plaintext.
    /// <para>对端要求 TLS，但传输为明文。</para></exception>
    /// <exception cref="IOException">The captured failure is an I/O failure. <para>捕获的故障是 I/O 故障。</para></exception>
    /// <exception cref="TimeoutException">The captured failure is not an I/O failure.
    /// <para>捕获的故障不是 I/O 故障。</para></exception>
    private string TransportTag => _transport?.GetType().Name ?? "transport";

    private void ThrowIfLoopFaulted()
    {
        if (LoopFault is not { } fault)
        {
            return;
        }

        CommTrace.Error("adb-link", $"handshake fault ({TransportTag}): {fault.GetType().Name}: {fault.Message}");

        if (fault is AdbTlsRequiredException tlsRequired)
        {
            throw tlsRequired;
        }

        if (fault is IOException ioFailure)
        {
            var hint = _transport is Transports.Tcp.AdbTlsTransport
                ? " The device may not have authorized this host's key; re-run pairing or accept its debugging prompt."
                : string.Empty;
            throw new IOException("ADB handshake failed: " + ioFailure.Message + hint, ioFailure);
        }

        throw new TimeoutException("ADB handshake failed: " + fault.Message, fault);
    }

    private bool DrainAndObservePeer()
    {
        _peerReady.Wait(0);
        return true;
    }

    private void ResetPeerReady()
    {
        Volatile.Write(ref _peerReadyObserved, 0);
        while (_peerReady.Wait(0))
        {
        }
    }

    /// <summary>
    /// Writes data to the specified stream on a caller thread that already owns it.
    /// <para>在已持有该流的调用线程上同步向流写入数据。</para>
    /// </summary>
    /// <param name="stream">The target stream. <para>目标流。</para></param>
    /// <param name="data">The data to write. <para>要写入的数据。</para></param>
    /// <exception cref="InvalidOperationException">The stream was not acknowledged by the peer.
    /// <para>对端未确认该流。</para></exception>
    internal void WriteToStream(AdbStream stream, byte[] data)
    {
        EnsureConnected();

        if (stream.RemoteId == 0)
        {
            stream.WaitReady(5000);
        }

        if (stream.RemoteId == 0)
        {
            throw new InvalidOperationException("Stream was not acknowledged by the peer.");
        }

        Send(AdbMessaging.BuildWrite(stream.LocalId, stream.RemoteId, data));
    }

    /// <summary>
    /// Writes one acknowledged chunk of a stream without holding a thread.
    /// <para>异步写入流的一个已确认数据块，等待期间不占用线程。</para>
    /// </summary>
    /// <param name="stream">The target stream. <para>目标流。</para></param>
    /// <param name="data">The chunk payload. <para>块负载。</para></param>
    /// <param name="cancellationToken">Cancels the write. <para>取消写入。</para></param>
    /// <exception cref="InvalidOperationException">The stream was not acknowledged by the peer.
    /// <para>对端未确认该流。</para></exception>
    /// <exception cref="TimeoutException">The OPEN acknowledgement or the transport write exceeded its deadline
    /// while <paramref name="cancellationToken"/> stayed unset.
    /// <para>OPEN 确认或传输写出超过期限，且 <paramref name="cancellationToken"/> 未触发。</para></exception>
    internal async ValueTask WriteToStreamAsync(AdbStream stream, byte[] data, CancellationToken cancellationToken)
    {
        EnsureConnected();

        if (stream.RemoteId == 0)
        {
            await stream.WaitReadyAsync(cancellationToken).ConfigureAwait(false);
            if (stream.RemoteId == 0)
            {
                throw new InvalidOperationException("Stream was not acknowledged by the peer.");
            }
        }

        await SendAsync(AdbMessaging.BuildWrite(stream.LocalId, stream.RemoteId, data), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Closes the specified stream and notifies the peer when the stream was acknowledged.
    /// <para>关闭指定流，并在该流已被确认时通知对端。</para>
    /// </summary>
    /// <param name="stream">The stream to close. <para>要关闭的流。</para></param>
    internal void CloseStream(AdbStream stream)
    {
        if (ForgetStream(stream) && !UsesServer && stream.RemoteId != 0)
        {
            Send(AdbMessaging.BuildClose(stream.LocalId, stream.RemoteId));
        }
    }

    internal bool ForgetStream(AdbStream stream)
    {
        lock (_lock)
        {
            return _streams.Remove(stream.LocalId);
        }
    }

    internal ValueTask AcknowledgeReadAsync(AdbStream stream) =>
        SendAsync(AdbMessaging.BuildOkay(stream.LocalId, stream.RemoteId), _loopCancellation.Token, stream);

    /// <summary>
    /// Closes the specified stream and notifies the peer when the stream was acknowledged, without holding a thread.
    /// <para>异步关闭指定流，并在该流已被确认时通知对端，等待期间不占用线程。</para>
    /// </summary>
    /// <param name="stream">The stream to close. <para>要关闭的流。</para></param>
    internal async ValueTask CloseStreamAsync(AdbStream stream)
    {
        if (ForgetStream(stream) && !UsesServer && stream.RemoteId != 0)
        {
            await SendAsync(AdbMessaging.BuildClose(stream.LocalId, stream.RemoteId), CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Sends a message to the transport from a synchronous boundary.
    /// <para>从同步边界向传输发送一条消息。</para>
    /// </summary>
    /// <param name="message">The message to send. <para>要发送的消息。</para></param>
    /// <exception cref="TimeoutException">The message did not reach the transport within the transport
    /// deadline. <para>消息未在传输期限内抵达传输层。</para></exception>
    /// <exception cref="IOException">The transport accepted fewer bytes than requested; the connection is closed.
    /// <para>传输接受的字节数少于请求值；连接已被关闭。</para></exception>
    private void Send(AdbMessage message)
    {
        if (!_sendLock.Wait(TransportDeadlineMs))
        {
            throw new TimeoutException("ADB transport send queue timed out.");
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
        try
        {
            var header = AdbMessaging.SerializeHeader(message, PeerVersion);
            try
            {
                VerifyWrite(Transport.Write(header, 0, header.Length, TransportDeadlineMs), header.Length);
                WriteZeroLengthPacket(header.Length);

                if (message.Payload is { Length: > 0 } payload)
                {
                    VerifyWrite(Transport.Write(payload, 0, payload.Length, TransportDeadlineMs), payload.Length);
                    WriteZeroLengthPacket(payload.Length);
                }
            }
            catch (Exception ex) when (IsTransportFailure(ex))
            {
                InvalidateFailedTransport(ex);
                throw;
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Sends a message to the transport asynchronously.
    /// <para>异步向传输发送一条消息。</para>
    /// </summary>
    /// <param name="message">The message to send. <para>要发送的消息。</para></param>
    /// <param name="cancellationToken">Cancels the queue wait and both writes. <para>取消排队与两次写入。</para></param>
    /// <param name="ackStream">Suppress a queued OKAY if its stream has closed. <para>流已关闭时丢弃排队的 OKAY。</para></param>
    /// <exception cref="ObjectDisposedException">The connection is disposed. <para>连接已被释放。</para></exception>
    /// <exception cref="TimeoutException">The message did not reach the transport within the transport deadline
    /// while <paramref name="cancellationToken"/> stayed unset.
    /// <para>消息未在传输期限内抵达传输层，且 <paramref name="cancellationToken"/> 未触发。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
    /// <exception cref="IOException">The transport accepted fewer bytes than requested; the connection is closed.
    /// <para>传输接受的字节数少于请求值；连接已被关闭。</para></exception>
    private async ValueTask SendAsync(AdbMessage message, CancellationToken cancellationToken, AdbStream? ackStream = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TransportDeadlineMs);
        var token = deadline.Token;
        try
        {
            await _sendLock.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("ADB transport send queue timed out.");
        }

        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
            if (ackStream is { IsClosed: true })
            {
                return;
            }

            var header = AdbMessaging.SerializeHeader(message, PeerVersion);
            try
            {
                VerifyWrite(
                    await Transport.WriteAsync(header, 0, header.Length, TransportDeadlineMs, token).ConfigureAwait(false),
                    header.Length);
                await WriteZeroLengthPacketAsync(header.Length, token).ConfigureAwait(false);

                if (message.Payload is { Length: > 0 } payload)
                {
                    VerifyWrite(
                        await Transport.WriteAsync(payload, 0, payload.Length, TransportDeadlineMs, token).ConfigureAwait(false),
                        payload.Length);
                    await WriteZeroLengthPacketAsync(payload.Length, token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (IsTransportFailure(ex))
            {
                InvalidateFailedTransport(ex);
                throw;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var stalled = new TimeoutException($"ADB transport write timed out after {TransportDeadlineMs} ms.");
            InvalidateFailedTransport(stalled);
            throw stalled;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Reports whether a completed write of <paramref name="length"/> bytes must be followed by a zero-length packet
    /// on this ADB USB link: the interface is ADB protocol 1, a zero-length writer is available and the write is a
    /// non-empty multiple of the outbound packet size.
    /// <para>报告该 ADB USB 链路上一次长度为 <paramref name="length"/> 字节的写入完成后是否必须补发零长度包：接口为
    /// ADB 协议 1、具备零长度包写出能力，且该写入非空并是出站包大小的整数倍。</para>
    /// </summary>
    /// <param name="length">Bytes accepted by one transport write. <para>一次传输写入接受的字节数。</para></param>
    /// <returns><see langword="true"/> when the terminator is required. <para>需要终止包时为 <see langword="true"/>。</para></returns>
    private bool NeedsZeroLengthPacket(int length) =>
        _zeroLengthWriter is not null && _zeroLengthPacketSize > 0 && length > 0 &&
        length % _zeroLengthPacketSize == 0;

    /// <summary>
    /// Emits the zero-length packet that terminates a boundary-aligned bulk write from a synchronous boundary.
    /// <para>从同步边界发出终止落在包边界上的批量写入的零长度包。</para>
    /// </summary>
    /// <param name="length">Bytes accepted by the write that just completed. <para>刚完成的写入接受的字节数。</para></param>
    /// <exception cref="IOException">The zero-length packet failed and the connection was closed.
    /// <para>零长度包写出失败，连接已被关闭。</para></exception>
    private void WriteZeroLengthPacket(int length)
    {
        if (!NeedsZeroLengthPacket(length))
        {
            return;
        }

        try
        {
            _zeroLengthWriter!.WriteZeroLengthPacketAsync(TransportDeadlineMs, CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsTransportFailure(ex) || ex is InvalidOperationException)
        {
            InvalidateFailedTransport(ex);
            throw;
        }
    }

    /// <summary>
    /// Emits the zero-length packet that terminates a boundary-aligned bulk write without holding a thread.
    /// <para>发出终止落在包边界上的批量写入的零长度包，等待期间不占用线程。</para>
    /// </summary>
    /// <param name="length">Bytes accepted by the write that just completed. <para>刚完成的写入接受的字节数。</para></param>
    /// <param name="cancellationToken">Cancels the terminator wait. <para>取消终止包等待。</para></param>
    /// <returns>A task completing once the terminator was handed to the transport. <para>终止包交给传输后完成的任务。</para></returns>
    /// <exception cref="IOException">The zero-length packet failed and the connection was closed.
    /// <para>零长度包写出失败，连接已被关闭。</para></exception>
    private async ValueTask WriteZeroLengthPacketAsync(int length, CancellationToken cancellationToken)
    {
        if (!NeedsZeroLengthPacket(length))
        {
            return;
        }

        try
        {
            await _zeroLengthWriter!.WriteZeroLengthPacketAsync(TransportDeadlineMs, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex) || ex is InvalidOperationException)
        {
            InvalidateFailedTransport(ex);
            throw;
        }
    }

    /// <summary>
    /// Rejects a transport write that accepted fewer bytes than it was given and tears the connection down, because
    /// the stream is desynchronized once a frame is short written and the remainder must not be appended to it.
    /// <para>拒绝实际写入字节数少于请求值的传输写入并断开连接：帧被短写后流已失步，剩余字节不得再追加进去。</para>
    /// </summary>
    /// <param name="written">The byte count the transport reported. <para>传输报告的写入字节数。</para></param>
    /// <param name="length">The byte count the connection asked for. <para>连接请求写入的字节数。</para></param>
    /// <exception cref="IOException">The transport accepted fewer bytes than requested and the connection was closed.
    /// <para>传输接受的字节数少于请求值，连接已被关闭。</para></exception>
    private void VerifyWrite(long written, int length)
    {
        if (written == length)
        {
            return;
        }

        lock (_lock)
        {
            _connected = false;
            ResetPeerReady();
        }

        try
        {
            _transport?.Dispose();
        }
        catch (Exception)
        {
        }

        throw new IOException($"ADB transport accepted {written} of {length} bytes; the connection was closed.");
    }

    /// <summary>
    /// Decides whether a failure means the transport pipe itself is unusable, instead of only the one command.
    /// <para>判定一次失败是否表示传输管道本身不可用，而不只是这一条命令失败。</para>
    /// </summary>
    /// <param name="exception">The failure raised by the transport.<para>传输抛出的故障。</para></param>
    /// <returns><see langword="true"/> for I/O, timeout, socket-layer and disposal failures.
    /// <para>I/O、超时、套接字层与释放类故障返回 <see langword="true"/>。</para></returns>
    private static bool IsTransportFailure(Exception exception)
        => exception is IOException or TimeoutException or ObjectDisposedException
            or System.ComponentModel.Win32Exception;

    /// <summary>
    /// Takes the connection out of service after a failed transport read or write: the pipe may already hold a partial
    /// frame, so no later command may reuse it. The transport is closed, which faults the dispatch loop and every open
    /// stream, and <see cref="IsConnected"/> reports <see langword="false"/> so a shared or pooled session is rebuilt
    /// instead of writing into a dead connection again. A failure before the handshake completes is left to the connect
    /// path, which owns its own transport reset and retry.
    /// <para>传输读取或写入失败之后让连接停止服务：管道中可能已残留半帧，后续命令不得再复用它。关闭传输会使分发循环
    /// 与所有已打开的流进入故障状态，<see cref="IsConnected"/> 随之为 <see langword="false"/>，共享或池化的会话因此
    /// 重建，而不是继续往已失效的连接里写。握手完成之前的失败留给连接路径处理，它自己负责传输重置与重试。</para>
    /// </summary>
    /// <param name="failure">The failure that ended the transport. <para>终止传输的故障。</para></param>
    private void InvalidateFailedTransport(Exception failure)
    {
        lock (_lock)
        {
            if (!_connected)
            {
                return;
            }

            _connected = false;
            ResetPeerReady();
        }

        CommTrace.Debug("adb-link",
            $"closing the {TransportTag} connection after a transport failure: {failure.GetType().Name}: {failure.Message}");
        try
        {
            _transport?.Dispose();
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Reads the next ADB message from the transport.
    /// <para>从传输读取下一条 ADB 消息。</para>
    /// </summary>
    /// <param name="cancellationToken">Stops the read when the connection shuts down. <para>连接关停时停止读取。</para></param>
    /// <returns>The next message read from the transport. <para>从传输读取的下一条消息。</para></returns>
    /// <exception cref="InvalidDataException">The frame failed header or payload validation.
    /// <para>该帧未通过头部或负载校验。</para></exception>
    /// <exception cref="TimeoutException">A partially received frame made no progress within the transport
    /// deadline. <para>已部分接收的帧在传输期限内没有进展。</para></exception>
    private async ValueTask<AdbMessage> ReadMessageAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (await TryReadFrameAsync(cancellationToken).ConfigureAwait(false) is { } message)
            {
                return message;
            }
        }
    }

    /// <summary>
    /// Reads one inbound frame, or returns <c>null</c> when the bounded handshake resynchronization located the next
    /// valid frame header, in which case the caller reads again and framing resumes on that header.
    /// <para>读取一条入站帧；有界握手重同步已定位下一个合法帧头时返回 <c>null</c>，由调用方重新读取并从该头部继续解析。</para>
    /// </summary>
    /// <param name="cancellationToken">Stops the read when the connection shuts down. <para>连接关停时停止读取。</para></param>
    /// <returns>The next frame, or <c>null</c> after a resynchronization. <para>下一条帧；重同步后为 <c>null</c>。</para></returns>
    private async ValueTask<AdbMessage?> TryReadFrameAsync(CancellationToken cancellationToken)
    {
        var continuationDeadlineMs = Volatile.Read(ref _peerReadyObserved) == 0
            ? HandshakeContinuationDeadlineMs
            : TransportDeadlineMs;
        byte[] header;
        try
        {
            header = await ReadExactAsync(AdbConstants.HeaderSize, continuationDeadlineMs, allowIdle: true,
                cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            if (!await TryResynchronizeHandshakeAsync(rejectedHeader: null, rejectedFrame: null, cancellationToken)
                .ConfigureAwait(false))
            {
                throw;
            }

            return null;
        }

        var sequence = Interlocked.Increment(ref _inboundMessageCount);
        var headerPreview = PayloadPreview.Format(header, AdbConstants.HeaderSize);
        CommTrace.Write(sequence == 1 ? CommLogLevel.Debug : CommLogLevel.Trace, "adb-link",
            $"rx #{sequence} header ({TransportTag}): {headerPreview}");

        (AdbCommand Command, uint Arg0, uint Arg1, uint PayloadLength, uint PayloadCrc) decoded;
        try
        {
            decoded = AdbMessaging.ParseHeader(header);
        }
        catch (InvalidDataException ex)
        {
            CommTrace.Error("adb-link",
                $"rx #{sequence} header rejected ({TransportTag}): {headerPreview} — {ex.Message} " +
                "A plausible command with a wrong magic means the frame started mid-stream; fully foreign bytes mean " +
                "another reader (adb server, a second host handle, or the wrong USB interface) is splitting the stream.");

            if (await TryResynchronizeHandshakeAsync(headerPreview, header, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (await TryResynchronizeFramesAsync($"rejected frame #{sequence} {headerPreview}", cancellationToken)
                .ConfigureAwait(false))
            {
                return null;
            }

            await ProbeForeignStreamAsync(sequence, cancellationToken).ConfigureAwait(false);
            throw;
        }

        var (command, arg0, arg1, payloadLength, payloadCrc) = decoded;
        if (payloadLength > InboundPayloadLimit())
        {
            CommTrace.Error("adb-link",
                $"rx #{sequence} header ({TransportTag}): {headerPreview} — payload length {payloadLength} exceeds the limit {InboundPayloadLimit()}.");
            if (await TryResynchronizeHandshakeAsync(headerPreview, header, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (await TryResynchronizeFramesAsync($"frame #{sequence} with an oversized payload {headerPreview}",
                    cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            await ProbeForeignStreamAsync(sequence, cancellationToken).ConfigureAwait(false);
            throw new InvalidDataException(
                $"ADB payload length {payloadLength} exceeds the peer's negotiated payload limit.");
        }

        byte[]? payload = null;
        if (payloadLength > 0)
        {
            try
            {
                payload = await ReadExactAsync((int)payloadLength, continuationDeadlineMs,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                if (!await TryResynchronizeHandshakeAsync(headerPreview, header, cancellationToken)
                    .ConfigureAwait(false)
                    && !await TryResynchronizeFramesAsync($"frame #{sequence} {command} stalled inside its payload",
                        cancellationToken).ConfigureAwait(false))
                {
                    throw;
                }

                return null;
            }

            CommTrace.Write(CommLogLevel.Trace, "adb-link",
                $"rx #{sequence} {command} payload {payload.Length} B ({TransportTag}).");
            CommTrace.Payload("adb-link", $"rx #{sequence} {command}", payload);
            if (payloadCrc != 0 && payloadCrc != AdbMessaging.ComputeCrc(payload))
            {
                CommTrace.Write(CommLogLevel.Debug, "adb-link",
                    $"rx #{sequence} {command} carries legacy checksum 0x{payloadCrc:X8} that does not match the " +
                    $"payload; the field is not an integrity gate, so the frame is accepted.");
            }
        }

        return new AdbMessage(command, arg0, arg1, payload);
    }

    /// <summary>
    /// Sends one CLSE frame for every open stream, the ADB wire format's own close, and waits at most
    /// <paramref name="timeout"/> for those writes so the device ends the sessions it still believes are open.
    /// <para>为每条已打开的流发送一帧 CLSE（ADB 线协议自身的关闭帧），并最多等待 <paramref name="timeout"/> 让这些
    /// 写入完成，使设备结束它仍认为打开的会话。</para>
    /// </summary>
    /// <param name="timeout">Upper bound on the whole farewell. <para>整段告别的上限。</para></param>
    /// <param name="cancellationToken">Cancels the farewell. <para>取消告别。</para></param>
    /// <returns>A task completing when every close frame was written or the budget expired.
    /// <para>所有关闭帧写出或预算耗尽时完成的任务。</para></returns>
    internal async ValueTask CloseAllStreamsAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        AdbStream[] streams;
        lock (_lock)
        {
            streams = [.. _streams.Values];
        }

        if (streams.Length == 0)
        {
            return;
        }

        var budget = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromMilliseconds(500);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(budget);
        var sent = 0;
        foreach (var stream in streams)
        {
            var remoteId = stream.RemoteId;
            if (remoteId == 0)
            {
                continue;
            }

            try
            {
                await SendAsync(AdbMessaging.BuildClose(stream.LocalId, remoteId), cancellation.Token)
                    .ConfigureAwait(false);
                sent++;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException
                or ObjectDisposedException or InvalidOperationException)
            {
                break;
            }
        }

        CommTrace.Write(CommLogLevel.Info, "adb-link",
            $"shutdown farewell ({TransportTag}): closed {sent} of {streams.Length} stream(s).");
    }

    /// <summary>
    /// Recovers frame alignment once when a pre-banner frame of a direct device link is rejected or stalls mid-frame:
    /// re-sends CNXN and scans the raw inbound stream forward for the next valid handshake frame header instead of
    /// assuming the pipe resumes at a frame boundary. A stale remainder (a previous host session that stopped
    /// mid-frame, bytes still queued in the endpoint when the interface was claimed, or the peer's connect banner read
    /// without its header) desynchronizes the stream before the banner, and the peer's system identity then masquerades
    /// as a foreign service; scanning is the only reliable recovery because bulk pipes on several stacks keep serving
    /// buffered bytes across pipe resets, so "clearing" the pipe cannot realign the stream.
    /// <para>直连设备链路的横幅前帧被拒或中途停顿时恢复一次帧对齐：重发 CNXN 并在原始入站流上向前扫描下一个合法
    /// 握手帧头，而不是假设管道恰好从帧边界继续。上一主机会话停在帧中途、申请接口时端点里仍排着字节、或对端连接
    /// 横幅被少读了一个头部，都会在横幅到达前把流弄错位，对端的系统身份字符串随即伪装成陌生服务；扫描是唯一可靠的
    /// 恢复手段，因为多个栈的批量管道在管道复位后仍会继续吐出已缓冲字节，清管道无法让流重新对齐。</para>
    /// </summary>
    /// <param name="rejectedHeader">Preview of the rejected frame header, or <see langword="null"/> when the frame
    /// stalled instead of being rejected. <para>被拒帧头部的预览文本；帧是中途停顿而非被拒时为
    /// <see langword="null"/>。</para></param>
    /// <param name="rejectedFrame">Raw rejected frame bytes used to recognize the peer's connect banner, or
    /// <see langword="null"/> for a stalled frame. <para>被拒帧的原始字节，用于识别对端连接横幅；停顿帧为
    /// <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Stops the resynchronization when the connection shuts down.
    /// <para>连接关停时停止重同步。</para></param>
    /// <returns><see langword="true"/> when a valid handshake header was located, so the caller reads again and the
    /// framing resumes on the located header. <para>定位到合法握手帧头时返回 <see langword="true"/>，调用方重新
    /// 读取，帧解析从定位到的头部继续。</para></returns>
    private async ValueTask<bool> TryResynchronizeHandshakeAsync(string? rejectedHeader, byte[]? rejectedFrame,
        CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _peerReadyObserved) != 0 || UsesServer || _transport is null ||
            _transport is Transports.Tcp.AdbTlsTransport)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _handshakeResyncUsed, 1, 0) != 0)
        {
            return false;
        }

        var identityNote = rejectedFrame is not null && LooksLikePeerSystemIdentity(rejectedFrame)
            ? " The rejected frame is the peer's CNXN system identity read without its header, so the endpoint is carrying ADB and only the framing is misaligned."
            : string.Empty;
        var trigger = rejectedHeader is null
            ? "an inbound frame stalled mid-frame before the banner and the transport deadline expired"
            : $"first inbound frame {rejectedHeader} is not an ADB frame";
        CommTrace.Error("adb-link",
            $"{DescribeLink()} {trigger};{identityNote} re-sending CNXN once and " +
            "scanning forward for the next valid ADB header instead of assuming the stream resumes at a frame boundary.");

        await SendAsync(AdbMessaging.BuildConnect(), cancellationToken).ConfigureAwait(false);
        return await ScanForHandshakeHeaderAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Bytes one resynchronization scan step reads from the transport at most.
    /// <para>重同步扫描单步最多从传输读取的字节数。</para></summary>
    private const int ResyncScanChunkBytes = 512;

    /// <summary>Total bytes one resynchronization scan may consume before giving up; large enough to cross the peer's
    /// system identity plus one full CNXN repeat. <para>重同步扫描最多消费的总字节数；足够跨过对端系统身份与一次完整 CNXN 重发。</para></summary>
    private const int ResyncScanBudgetBytes = 8192;

    /// <summary>Deadline for one scan step read; short enough to keep the whole scan bounded when the peer is silent.
    /// <para>扫描单步读取的期限；对端静默时保证整段扫描有界。</para></summary>
    private const int ResyncScanReadDeadlineMs = 2000;

    /// <summary>Wall-clock budget of one resynchronization scan; long enough to span the peer's CNXN resend cadence,
    /// observed around one second on real devices. <para>重同步扫描的墙钟预算；覆盖真机上约一秒的对端 CNXN 重发节奏。</para></summary>
    private const int ResyncScanTotalDeadlineMs = 6000;

    /// <summary>
    /// Consumes raw inbound bytes until a valid handshake frame header (CNXN or AUTH with an inverting magic and a
    /// plausible payload length) appears, discarding the misaligned prefix and keeping the located header together
    /// with every byte that follows it for the next framing reads. Read timeouts inside the budget are tolerated
    /// because the peer may pause before re-sending its connect banner.
    /// <para>消费原始入站字节，直到出现合法握手帧头（CNXN 或 AUTH，magic 取反匹配且负载长度合理）为止，丢弃错位
    /// 前缀并把定位到的帧头连同其后全部字节留给后续帧读取。预算内的读取超时可容忍，因为对端重发连接横幅之前可能停顿。</para>
    /// </summary>
    /// <param name="cancellationToken">Stops the scan when the connection shuts down. <para>连接关停时停止扫描。</para></param>
    /// <returns><see langword="true"/> when a header was located and the carry buffer holds its continuation.
    /// <para>定位到帧头且 carry 缓冲持有其后续字节时为 <see langword="true"/>。</para></returns>
    private async ValueTask<bool> ScanForHandshakeHeaderAsync(CancellationToken cancellationToken)
    {
        var totalDeadline = Environment.TickCount64 + ResyncScanTotalDeadlineMs;
        var consumedBytes = 0;
        var window = new byte[AdbConstants.HeaderSize - 1 + ResyncScanChunkBytes];
        var windowCount = 0;
        while (consumedBytes < ResyncScanBudgetBytes && Environment.TickCount64 < totalDeadline)
        {
            var chunk = Math.Min(ResyncScanChunkBytes, ResyncScanBudgetBytes - consumedBytes);
            int received;
            try
            {
                received = await Transport.ReadAsync(window, windowCount, chunk, ResyncScanReadDeadlineMs,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when ((ex is TimeoutException or System.ComponentModel.Win32Exception)
                && Environment.TickCount64 < totalDeadline)
            {
                continue;
            }

            if (received <= 0)
            {
                if (!Transport.IsConnected)
                {
                    return false;
                }

                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                continue;
            }

            windowCount += received;
            consumedBytes += received;
            var headerOffset = FindHandshakeHeaderOffset(window.AsSpan(0, windowCount));
            if (headerOffset < 0)
            {
                var keep = Math.Min(windowCount, AdbConstants.HeaderSize - 1);
                Buffer.BlockCopy(window, windowCount - keep, window, 0, keep);
                windowCount = keep;
                continue;
            }

            var carryCount = windowCount - headerOffset;
            if (carryCount > 0)
            {
                _pendingCarry = new byte[carryCount];
                Buffer.BlockCopy(window, headerOffset, _pendingCarry, 0, carryCount);
                _pendingCarryOffset = 0;
                _pendingCarryCount = carryCount;
            }

            CommTrace.Write(CommLogLevel.Info, "adb-link",
                $"{DescribeLink()} resynchronization found a valid ADB header after {consumedBytes} B of scanned foreign bytes; " +
                "framing resumes on that header.");
            return true;
        }

        CommTrace.Error("adb-link",
            $"{DescribeLink()} resynchronization scanned {consumedBytes} B without finding a valid ADB header; " +
            "treating the endpoint as not carrying ADB.");
        return false;
    }

    /// <summary>
    /// Reports the offset of the first valid handshake frame header inside a byte window, or a negative value when
    /// none is present. Only CNXN and AUTH count, because the peer sends nothing else before the banner; the magic
    /// inversion and the payload-length bound keep payload bytes from being mistaken for headers.
    /// <para>报告字节窗口内第一个合法握手帧头的偏移；没有则为负值。横幅之前对端只发 CNXN 与 AUTH，因此只认这两者；
    /// magic 取反与负载长度上限避免把负载字节误判为帧头。</para>
    /// </summary>
    /// <param name="window">Raw bytes to scan. <para>待扫描的原始字节。</para></param>
    /// <returns>The header offset, or <c>-1</c> when no valid header is present.
    /// <para>帧头偏移；不存在合法帧头时为 <c>-1</c>。</para></returns>
    private int FindHandshakeHeaderOffset(ReadOnlySpan<byte> window)
    {
        for (var offset = 0; offset + AdbConstants.HeaderSize <= window.Length; offset++)
        {
            var candidate = window.Slice(offset, AdbConstants.HeaderSize);
            var command = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate);
            if ((AdbCommand)command is not (AdbCommand.Cnxn or AdbCommand.Auth))
            {
                continue;
            }

            var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate[20..]);
            if ((command ^ 0xFFFFFFFF) != magic)
            {
                continue;
            }

            var payloadLength = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate[12..]);
            if (payloadLength > InboundPayloadLimit())
            {
                continue;
            }

            return offset;
        }

        return -1;
    }

    /// <summary>
    /// Reports whether a rejected frame carries recognizable fragments of the peer's connect banner; adbd's system
    /// identity starts with <c>device::ro.product</c> and always lists <c>features=</c>, and either marker proves the
    /// endpoint itself is carrying ADB data read mid-frame.
    /// <para>判断被拒帧是否携带对端连接横幅的可识别片段；adbd 的系统身份以 <c>device::ro.product</c> 开头且总是列出
    /// <c>features=</c>，任一标记都证明端点承载的是 ADB 数据、只是按帧中段读入。</para>
    /// </summary>
    /// <param name="framePreview">Raw rejected frame bytes. <para>被拒帧的原始字节。</para></param>
    /// <returns><see langword="true"/> when the frame contains a banner fragment.
    /// <para>帧内含有横幅片段时为 <see langword="true"/>。</para></returns>
    private static bool LooksLikePeerSystemIdentity(ReadOnlySpan<byte> framePreview)
        => framePreview.IndexOf("device::"u8) >= 0 || framePreview.IndexOf("features="u8) >= 0;

    /// <summary>
    /// Serves the next framing reads from the bytes the resynchronization scan kept after the located header, so the
    /// tail of a frame that crossed the scan's read boundary is never lost.
    /// <para>让后续帧读取先消费重同步扫描留在定位头部之后的字节，使跨过扫描读取边界的帧尾部不丢失。</para>
    /// </summary>
    /// <param name="buffer">Destination buffer of the pending read. <para>当前读取的目标缓冲区。</para></param>
    /// <param name="totalRead">Bytes already placed into <paramref name="buffer"/>. <para>已放入 <paramref name="buffer"/> 的字节数。</para></param>
    /// <param name="length">Total byte count the pending read needs. <para>当前读取需要的总字节数。</para></param>
    /// <returns>The updated filled count. <para>更新后的已填充字节数。</para></returns>
    private int TakeCarryBytes(byte[] buffer, int totalRead, int length)
    {
        if (_pendingCarry is null || _pendingCarryOffset >= _pendingCarryCount)
        {
            return totalRead;
        }

        var take = Math.Min(length - totalRead, _pendingCarryCount - _pendingCarryOffset);
        Buffer.BlockCopy(_pendingCarry, _pendingCarryOffset, buffer, totalRead, take);
        _pendingCarryOffset += take;
        if (_pendingCarryOffset >= _pendingCarryCount)
        {
            _pendingCarry = null;
            _pendingCarryOffset = 0;
            _pendingCarryCount = 0;
        }

        return totalRead + take;
    }

    /// <summary>Bytes one frame-resynchronization scan step reads from the transport at most.
    /// <para>帧重同步扫描单步最多从传输读取的字节数。</para></summary>
    private const int FrameResyncScanChunkBytes = 512;

    /// <summary>Total bytes one frame-resynchronization scan may discard before giving up; one or two frames of a busy
    /// streaming service fit inside it, so a single lost frame is recovered without hunting through megabytes.
    /// <para>帧重同步扫描最多丢弃的总字节数；繁忙流服务的约一两帧即可容纳，单次丢帧无须翻遍成兆字节。</para></summary>
    private const int FrameResyncScanBudgetBytes = 8192;

    /// <summary>Deadline for one frame-resynchronization scan step.
    /// <para>帧重同步扫描单步的期限。</para></summary>
    private const int FrameResyncScanReadDeadlineMs = 1000;

    /// <summary>Wall-clock budget of one frame-resynchronization scan.
    /// <para>一次帧重同步扫描的墙钟预算。</para></summary>
    private const int FrameResyncScanTotalDeadlineMs = 3000;

    /// <summary>How often one connection may resynchronize an established stream; a link that keeps jumping between
    /// frames is dead rather than momentarily misaligned.
    /// <para>单个连接在已建立的流上允许重同步的次数；反复在帧之间跳跃的链路是失效而不是暂时错位。</para></summary>
    private const int MaximumFrameResyncs = 8;

    /// <summary>Resynchronizations performed on this connection so far.
    /// <para>本连接已执行的重同步次数。</para></summary>
    private int _frameResyncs;

    /// <summary>
    /// Recovers framing after the handshake: discards the misaligned prefix and resumes on the next valid ADB header
    /// instead of faulting a session that the peer only interrupted mid-frame.
    /// <para>握手完成后恢复帧边界：丢弃错位前缀，从下一个合法 ADB 帧头继续，而不是因为对端只在帧中途中断就判整条会话失败。</para>
    /// </summary>
    /// <remarks>
    /// A USB bulk pipe has no message boundary of its own, so a device reboot, an endpoint reset, or a second reader on
    /// the same interface can leave the next read starting inside a payload. Routing such an event to
    /// <see cref="ProbeForeignStreamAsync"/> faults the whole session and tears the transport down; resuming on the next
    /// header costs one frame of the affected stream instead.
    /// <para>USB 批量管道本身没有消息边界，因此设备重启、端点复位或同一接口上的第二个读取者都会让下一次读取从某个负载中间开始。
    /// 把这类事件交给 <see cref="ProbeForeignStreamAsync"/> 会让整条会话失败并拆除传输；从下一个帧头继续只损失受影响流的一帧。</para>
    /// </remarks>
    /// <param name="detail">What the rejected framing looked like, for the trace. <para>被拒帧的描述，用于日志。</para></param>
    /// <param name="cancellationToken">Stops the scan when the connection shuts down. <para>连接关停时停止扫描。</para></param>
    /// <returns><see langword="true"/> when a valid header was located and its continuation is buffered.
    /// <para>定位到合法帧头且其后续字节已缓冲时为 <see langword="true"/>。</para></returns>
    private async ValueTask<bool> TryResynchronizeFramesAsync(string detail, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _peerReadyObserved) == 0 || UsesServer || _transport is null ||
            _transport is Transports.Tcp.AdbTlsTransport)
        {
            return false;
        }

        if (Interlocked.Increment(ref _frameResyncs) > MaximumFrameResyncs)
        {
            return false;
        }

        return await ScanForFrameHeaderAsync(detail, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Consumes inbound bytes until a well-formed ADB header appears, discarding the misaligned prefix and keeping the
    /// located header together with every byte that follows it for the next framing reads.
    /// <para>消费入站字节直到出现格式良好的 ADB 帧头，丢弃错位前缀，并把定位到的帧头及其后全部字节留给后续帧读取。</para>
    /// </summary>
    /// <param name="detail">What the rejected framing looked like, for the trace. <para>被拒帧的描述，用于日志。</para></param>
    /// <param name="cancellationToken">Stops the scan when the connection shuts down. <para>连接关停时停止扫描。</para></param>
    /// <returns><see langword="true"/> when framing resumed on a located header. <para>已在定位到的帧头恢复分帧时为 <see langword="true"/>。</para></returns>
    private async ValueTask<bool> ScanForFrameHeaderAsync(string detail, CancellationToken cancellationToken)
    {
        var totalDeadline = Environment.TickCount64 + FrameResyncScanTotalDeadlineMs;
        var consumedBytes = 0;
        var window = new byte[AdbConstants.HeaderSize - 1 + FrameResyncScanChunkBytes];
        var windowCount = 0;
        while (consumedBytes < FrameResyncScanBudgetBytes && Environment.TickCount64 < totalDeadline)
        {
            var chunk = Math.Min(FrameResyncScanChunkBytes, FrameResyncScanBudgetBytes - consumedBytes);
            int received;
            try
            {
                received = await Transport.ReadAsync(window, windowCount, chunk, FrameResyncScanReadDeadlineMs,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when ((ex is TimeoutException or System.ComponentModel.Win32Exception)
                && Environment.TickCount64 < totalDeadline)
            {
                continue;
            }

            if (received <= 0)
            {
                if (!Transport.IsConnected)
                {
                    return false;
                }

                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                continue;
            }

            windowCount += received;
            consumedBytes += received;
            var headerOffset = FindFrameHeaderOffset(window.AsSpan(0, windowCount));
            if (headerOffset < 0)
            {
                var keep = Math.Min(windowCount, AdbConstants.HeaderSize - 1);
                Buffer.BlockCopy(window, windowCount - keep, window, 0, keep);
                windowCount = keep;
                continue;
            }

            var carryCount = windowCount - headerOffset;
            _pendingCarry = new byte[carryCount];
            Buffer.BlockCopy(window, headerOffset, _pendingCarry, 0, carryCount);
            _pendingCarryOffset = 0;
            _pendingCarryCount = carryCount;

            CommTrace.Error("adb-link",
                $"{DescribeLink()} {detail}; discarded the misaligned prefix after {consumedBytes} B and resumed framing on " +
                "the next valid ADB header, so one lost frame costs that frame instead of the whole session.");
            return true;
        }

        CommTrace.Error("adb-link",
            $"{DescribeLink()} {detail}; no valid ADB header within {consumedBytes} B of scanned bytes, so framing cannot be " +
            "recovered on this link.");
        return false;
    }

    /// <summary>
    /// Reports the offset of the first well-formed ADB frame header inside a byte window, or a negative value when none
    /// is present: the command word must name a real ADB command, its magic must invert it, and the declared payload
    /// length must stay inside the negotiated limit.
    /// <para>报告字节窗口内第一个格式良好的 ADB 帧头偏移，没有则为负值：命令字必须是真实 ADB 命令，magic 必须与之取反匹配，
    /// 且声明的负载长度不得超过协商上限。</para>
    /// </summary>
    /// <param name="window">Raw bytes to scan. <para>待扫描的原始字节。</para></param>
    /// <returns>The header offset, or <c>-1</c> when no valid header is present.
    /// <para>帧头偏移；不存在合法帧头时为 <c>-1</c>。</para></returns>
    private int FindFrameHeaderOffset(ReadOnlySpan<byte> window)
    {
        for (var offset = 0; offset + AdbConstants.HeaderSize <= window.Length; offset++)
        {
            var candidate = window.Slice(offset, AdbConstants.HeaderSize);
            var command = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate);
            if (!IsAdbCommandWord(command))
            {
                continue;
            }

            var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate[20..]);
            if ((command ^ 0xFFFFFFFF) != magic)
            {
                continue;
            }

            var payloadLength = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(candidate[12..]);
            if (payloadLength > InboundPayloadLimit())
            {
                continue;
            }

            return offset;
        }

        return -1;
    }

    /// <summary>
    /// Reports whether a 32-bit word is one of the commands this connection can receive.
    /// <para>判断 32 位字是否为本连接可能收到的命令之一。</para>
    /// </summary>
    /// <param name="word">Command word read little-endian from a candidate header.
    /// <para>从候选头部按小端读出的命令字。</para></param>
    /// <returns><see langword="true"/> for a known ADB command. <para>为已知 ADB 命令时返回 <see langword="true"/>。</para></returns>
    private static bool IsAdbCommandWord(uint word) => (AdbCommand)word switch
    {
        AdbCommand.Auth or AdbCommand.Clse or AdbCommand.Cnxn or AdbCommand.Okay or AdbCommand.Fail or AdbCommand.Open
            or AdbCommand.Stls or AdbCommand.Sync or AdbCommand.Wrte => true,
        _ => false
    };

    /// <summary>
    /// Decides whether the endpoint keeps streaming foreign bytes once the resynchronization scan has failed to locate
    /// a valid frame header: up to three short follow-up reads measure whether data keeps arriving on its own.
    /// Continuous arrivals containing the peer's connect banner mean a second reader is splitting the stream, while
    /// other continuous arrivals mean the bound endpoint carries another service (diagnostics composition, a stopped
    /// adbd, or a second owner), and silence means the first frame was residual data and the link itself is fine. A TLS
    /// transport is not probed: a foreign first frame there cannot be explained by a shared endpoint, and the bounded
    /// probe read would break the record layer of a connection that is already being discarded.
    /// <para>重同步扫描定位不到合法帧头之后，判定端点是在持续流出陌生字节还是别的情况：最多再做三次短读，看数据是否
    /// 自行继续到达。持续到达且含有对端连接横幅片段说明有第二个读取者在拆分字节流；其余持续到达说明绑定的端点承载
    /// 的是别的服务（诊断复合、adbd 未运行，或另一占用方）；静默则说明首帧只是残留数据、链路本身没问题。TLS 传输
    /// 不做该探测：其中的陌生首帧无法用端点共用解释，而带期限的探测读取会破坏本就要丢弃的连接上的记录层。</para>
    /// </summary>
    /// <param name="sequence">The rejected frame's sequence number for the trace.
    /// <para>被拒帧的序号，用于日志。</para></param>
    /// <param name="cancellationToken">Stops the probe when the connection shuts down.
    /// <para>连接关停时停止探测。</para></param>
    private async ValueTask ProbeForeignStreamAsync(int sequence, CancellationToken cancellationToken)
    {
        if (_transport is Transports.Tcp.AdbTlsTransport)
        {
            return;
        }

        const int ProbeCount = 3;
        const int ProbeTimeoutMs = 300;
        var identitySeen = false;
        for (var probe = 1; probe <= ProbeCount; probe++)
        {
            var started = Environment.TickCount64;
            byte[] next;
            try
            {
                next = await ReadExactAsync(AdbConstants.HeaderSize, ProbeTimeoutMs,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                CommTrace.Error("adb-link",
                    $"{DescribeLink()} probe {probe}/{ProbeCount} after rejected frame #{sequence}: no further bytes within " +
                    $"{ProbeTimeoutMs} ms, so the endpoint is idle and the rejected frame was a stale remainder rather than a live service.");
                return;
            }

            var elapsed = Environment.TickCount64 - started;
            if (IsAdbHeader(next))
            {
                CommTrace.Error("adb-link",
                    $"{DescribeLink()} probe {probe}/{ProbeCount} got a valid ADB header after {elapsed} ms " +
                    $"({PayloadPreview.Format(next, AdbConstants.HeaderSize)}); the peer started speaking ADB, but this probe consumed " +
                    "that frame, so the session has to be recreated.");
                return;
            }

            identitySeen |= LooksLikePeerSystemIdentity(next);
            CommTrace.Error("adb-link",
                $"{DescribeLink()} probe {probe}/{ProbeCount}: still foreign after {elapsed} ms — " +
                PayloadPreview.Format(next, AdbConstants.HeaderSize));
        }

        if (identitySeen)
        {
            CommTrace.Error("adb-link",
                $"{DescribeLink()} kept streaming the peer's CNXN system identity without ever producing a valid frame header " +
                "within the scan budget; the device is speaking ADB but its banner frames never complete, which points at " +
                "another reader (adb server, a second host handle) or the wrong USB interface consuming part of the byte stream.");
            return;
        }

        var serverListening = await IsAdbServerListeningAsync().ConfigureAwait(false);
        CommTrace.Error("adb-link",
            $"{DescribeLink()} kept streaming foreign frames at full rate; the bound endpoint is not carrying ADB and the device " +
            "never answered CNXN. " + (serverListening
                ? "An ADB server is listening on 127.0.0.1:5037; Windows allows several handles on one WinUSB interface, so a server " +
                  "that already attached this device splits every frame with this session. Stop it (adb kill-server) or use the server route."
                : "No ADB server is listening, so the endpoint itself is streaming non-ADB data (diagnostics/fastboot composition, or " +
                  "the phone's USB adb function is not active)."));
    }

    /// <summary>
    /// Reports whether an ADB server currently accepts connections on its default endpoint; an inconclusive probe is
    /// treated as "listening" because a shared WinUSB interface is worse than a refused open.
    /// <para>报告 ADB server 是否正在默认端点上接受连接；探测无结论时按"正在监听"处理，因为共用 WinUSB 接口的代价高于
    /// 拒绝一次打开。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the server accepts a connection or the probe was inconclusive.
    /// <para>server 接受连接或探测无结论时为 <see langword="true"/>。</para></returns>
    private static async ValueTask<bool> IsAdbServerListeningAsync()
    {
        try
        {
            return await DebugBridgeRoute.IsListeningAsync(DebugBridgeEndpoints.ServerHost,
                DebugBridgeEndpoints.AdbServerPort).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or OperationCanceledException)
        {
            return true;
        }
    }

    /// <summary>
    /// Renders one interface from the configuration descriptor with its class triple and endpoints.
    /// <para>渲染配置描述符中的一个接口及其类别三元组与端点。</para>
    /// </summary>
    /// <param name="iface">Interface metadata from the configuration descriptor. <para>来自配置描述符的接口元数据。</para></param>
    /// <returns>Text such as <c>#02 FF/42/01 eps [0x86/02/512B, 0x03/02/512B]</c>.
    /// <para>形如 <c>#02 FF/42/01 eps [0x86/02/512B, 0x03/02/512B]</c> 的文本。</para></returns>
    private static string DescribeInterface(UsbInterfaceInfo iface) =>
        $"#{iface.InterfaceNumber:X2} {iface.Class:X2}/{iface.SubClass:X2}/{iface.Protocol:X2} eps [" +
        string.Join(", ", iface.Endpoints.Select(endpoint =>
            $"0x{endpoint.EndpointAddress:X2}/{endpoint.Attributes:X2}/{endpoint.MaxPacketSize}B")) + "]";

    /// <summary>
    /// Reports whether a raw 24-byte header starts a well-formed ADB message.
    /// <para>判断原始 24 字节头部是否构成一条格式正确的 ADB 消息。</para>
    /// </summary>
    /// <param name="header">Candidate header bytes. <para>候选头部字节。</para></param>
    /// <returns><see langword="true"/> when the magic inverts the command word.
    /// <para>magic 与命令字按位取反匹配时为 <see langword="true"/>。</para></returns>
    private static bool IsAdbHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < AdbConstants.HeaderSize)
        {
            return false;
        }

        var command = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(header);
        var magic = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);
        return (command ^ 0xFFFFFFFF) == magic;
    }

    /// <summary>
    /// Describes the link for the trace: the transport type plus, for a direct USB link, the claimed interface and the
    /// bulk endpoints actually in use, which is what distinguishes a desynchronized stream from the wrong endpoints.
    /// <para>为追踪描述链路：传输类型，以及直连 USB 链路上实际使用的接口与批量端点——它正是「流错位」与「端点选错」
    /// 的区别所在。</para>
    /// </summary>
    /// <returns>One-line link description. <para>单行链路描述。</para></returns>
    private string DescribeLink()
    {
        if (_transport is not UsbDeviceTransport usb)
        {
            return TransportTag;
        }

        var info = usb.Session.DeviceInfo;
        var description = $"{TransportTag}[{info.VendorId:X4}:{info.ProductId:X4} " +
            $"iface {info.InterfaceClass:X2}/{info.InterfaceSubClass:X2}/{info.InterfaceProtocol:X2} " +
            $"ep in {usb.Session.EndpointIn:X2} out {usb.Session.EndpointOut:X2} " +
            $"serial {info.SerialNumber ?? "-"}]";
        if (info.EnumeratedInterfaces.Count > 0)
        {
            description += " descriptor interfaces: " + string.Join("; ", info.EnumeratedInterfaces.Select(DescribeInterface));
        }

        return description;
    }

    /// <summary>
    /// Returns the largest inbound payload accepted on this connection: the peer's advertised A_MAX_PAYLOAD capped
    /// at the protocol maximum, or the protocol maximum itself until the peer advertises one.
    /// <para>返回本连接接受的入站负载上限：对端宣告的 A_MAX_PAYLOAD 且不超过协议上限；对端尚未宣告时直接使用协议上限。</para>
    /// </summary>
    /// <returns>The inbound payload ceiling in bytes. <para>入站负载上限（字节）。</para></returns>
    private uint InboundPayloadLimit() => PeerMaxPayload == 0
        ? AdbConstants.MaxPayload
        : Math.Min(PeerMaxPayload, AdbConstants.MaxPayload);

    /// <summary>
    /// Main message dispatch loop running as a long-running task.
    /// <para>以长任务运行的主消息分发循环。</para>
    /// </summary>
    /// <param name="cancellationToken">Stops the loop when the connection is disposed. <para>连接释放时停止循环。</para></param>
    private async Task MessageLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!Volatile.Read(ref _disposed) && !cancellationToken.IsCancellationRequested)
            {
                var message = await ReadMessageAsync(cancellationToken).ConfigureAwait(false);
                switch (message.Command)
                {
                    case AdbCommand.Auth:
                        await HandleAuthAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    case AdbCommand.Cnxn:
                        HandleConnect(message);
                        break;
                    case AdbCommand.Open:
                        await HandleOpenAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    case AdbCommand.Okay:
                        await HandleOkayAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    case AdbCommand.Wrte:
                        await HandleWriteAsync(message).ConfigureAwait(false);
                        break;
                    case AdbCommand.Clse:
                        HandleClose(message);
                        break;
                    case AdbCommand.Fail:
                        await HandleFailAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    case AdbCommand.Stls:
                        await HandleStlsAsync(message, cancellationToken).ConfigureAwait(false);
                        break;
                    case AdbCommand.Sync:
                        break;
                    default:
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            FaultAllStreams(ex);
        }
    }

    /// <summary>
    /// Handles the AUTH handshake from the peer (TOKEN / SIGNATURE / RSAPUBLICKEY).
    /// <para>处理来自对端的 AUTH 握手（TOKEN / SIGNATURE / RSAPUBLICKEY）。</para>
    /// </summary>
    /// <remarks>
    /// Each token is answered with the next identity of the chain and, once the chain is exhausted, the
    /// <c>RSAPUBLICKEY</c> announcement carries the public half of the user identity at index 0, which is
    /// what makes the device show the authorization prompt for this host.
    /// <para>每个令牌用身份链的下一个身份应答；链耗尽后的 <c>RSAPUBLICKEY</c> 通告携带索引 0 处用户身份的
    /// 公钥半部，正是这条通告让设备为本机弹出授权提示。</para>
    /// </remarks>
    /// <param name="message">The AUTH message. <para>AUTH 消息。</para></param>
    /// <param name="cancellationToken">Cancels the reply write. <para>取消应答写出。</para></param>
    private async ValueTask HandleAuthAsync(AdbMessage message, CancellationToken cancellationToken)
    {
        if (_transport is Transports.Tcp.AdbTlsTransport { IsEncrypted: true })
        {
            return;
        }

        switch ((AdbAuthType)message.Arg0)
        {
            case AdbAuthType.Token:
                var token = message.Payload ?? [];
                if (_authKeyIndex < _authentications.Count)
                {
                    var signature = _authentications[_authKeyIndex].SignToken(token);
                    _authKeyIndex++;
                    await SendAsync(AdbMessaging.BuildAuth(AdbAuthType.Signature, signature), cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    var publicKey = _authentications[0].BuildPublicKeyPayload();
                    await SendAsync(AdbMessaging.BuildAuth(AdbAuthType.RsaPublicKey, publicKey), cancellationToken)
                        .ConfigureAwait(false);
                }

                break;

            case AdbAuthType.RsaPublicKey:
                var explicitPublicKey = _authentications[0].BuildPublicKeyPayload();
                await SendAsync(AdbMessaging.BuildAuth(AdbAuthType.RsaPublicKey, explicitPublicKey), cancellationToken)
                    .ConfigureAwait(false);
                break;

            case AdbAuthType.Signature:
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// Handles the CNXN connect message from the peer.
    /// <para>处理来自对端的 CNXN 连接消息。</para>
    /// </summary>
    /// <param name="message">The CNXN message. <para>CNXN 消息。</para></param>
    private void HandleConnect(AdbMessage message)
    {
        PeerVersion = Math.Min(message.Arg0, AdbConstants.ProtocolVersion);
        PeerMaxPayload = Math.Min(message.Arg1, AdbConstants.MaxPayload);
        PeerBanner = message.PayloadAsString();
        PeerFeatures = ParseFeatures(PeerBanner);
        Volatile.Write(ref _peerReadyObserved, 1);
        Release(_peerReady);
    }

    /// <summary>
    /// Handles the peer's A_STLS offer: replies with the 24-byte STLS header carrying our current STLS version and
    /// upgrades the transport to TLS, after which the loop keeps reading ADB messages over the encrypted stream.
    /// The A_STLS offer follows our CNXN on the wire, so a plaintext device simply never sends it.
    /// <para>处理对端的 A_STLS 提议：回复携带本端当前 STLS 版本的 24 字节 STLS 头并把传输升级为 TLS，之后循环继续在
    /// 加密流上读取 ADB 消息。A_STLS 提议在线上跟随本端 CNXN，因此明文设备根本不会发送它。</para>
    /// </summary>
    /// <param name="message">The A_STLS message. <para>A_STLS 消息。</para></param>
    /// <param name="cancellationToken">Cancels the reply write. <para>取消应答写出。</para></param>
    /// <exception cref="AdbTlsRequiredException">The transport is plaintext and cannot provide the requested
    /// TLS upgrade. <para>传输为明文，无法提供所请求的 TLS 升级。</para></exception>
    /// <exception cref="InvalidDataException">The peer requested an STLS version older than
    /// <see cref="AdbConstants.StlsVersionMin"/>. <para>对端请求的 STLS 版本早于
    /// <see cref="AdbConstants.StlsVersionMin"/>。</para></exception>
    /// <exception cref="IOException">The reply write or the TLS handshake failed.
    /// <para>应答写出或 TLS 握手失败。</para></exception>
    private async ValueTask HandleStlsAsync(AdbMessage message, CancellationToken cancellationToken)
    {
        if (_transport is not Transports.Tcp.AdbTlsTransport tls)
        {
            throw new AdbTlsRequiredException(
                "The ADB peer answered with A_STLS, but this transport is plaintext. Reconnect over the secure ADB service.");
        }

        if (message.Arg0 < AdbConstants.StlsVersionMin)
        {
            throw new InvalidDataException($"Unsupported ADB STLS version 0x{message.Arg0:X8}.");
        }

        await SendAsync(new AdbMessage(AdbCommand.Stls, AdbConstants.StlsVersion, 0), cancellationToken)
            .ConfigureAwait(false);
        tls.UpgradeToTls();
    }

    /// <summary>
    /// Handles the OPEN message from the peer.
    /// <para>处理来自对端的 OPEN 消息。</para>
    /// </summary>
    /// <remarks>
    /// An OPEN without a local stream id is ignored, and one asking for delayed acknowledgements is refused because
    /// this host does not advertise that feature; otherwise the stream is registered with the peer's id as its remote
    /// id and acknowledged by an OKAY carrying the new local id.
    /// <para>没有本地流标识的 OPEN 被忽略；请求延迟确认的 OPEN 因本主机未通告该特性而被拒绝；其余情况下以对端的
    /// 标识登记为远端标识并回送携带新本地标识的 OKAY。</para>
    /// </remarks>
    /// <param name="message">The OPEN message. <para>OPEN 消息。</para></param>
    /// <param name="cancellationToken">Cancels the OKAY reply. <para>取消 OKAY 应答。</para></param>
    private async ValueTask HandleOpenAsync(AdbMessage message, CancellationToken cancellationToken)
    {
        if (message.Arg0 == 0)
        {
            return;
        }

        if (message.Arg1 != 0)
        {
            await SendAsync(AdbMessaging.BuildClose(0, message.Arg0), cancellationToken).ConfigureAwait(false);
            return;
        }

        AdbStream stream;
        lock (_lock)
        {
            stream = new AdbStream(this, _nextLocalId++, AdbStream.RawServiceReceiveBudgetBytes,
                AdbStream.DefaultWritePermitWaitMs);
            _streams[stream.LocalId] = stream;
        }

        stream.SetRemoteId(message.Arg0);
        await SendAsync(AdbMessaging.BuildOkay(stream.LocalId, message.Arg0), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles the FAIL message from the peer: a sync or shell service reports a failed request with an ADB FAIL
    /// frame carrying the textual reason, which faults the addressed stream so awaiting callers observe the
    /// device's message instead of a silent close.
    /// <para>处理来自对端的 FAIL 消息：sync 或 shell 服务以携带文本原因的 ADB FAIL 帧报告请求失败，使被寻址的流
    /// 转入故障，等待方观察到设备消息而不是无提示的关闭。</para>
    /// </summary>
    /// <param name="message">The FAIL message.<para>FAIL 消息。</para></param>
    /// <param name="cancellationToken">Cancels the close reply.<para>取消关闭应答。</para></param>
    private async ValueTask HandleFailAsync(AdbMessage message, CancellationToken cancellationToken)
    {
        AdbStream? stream;
        lock (_lock)
        {
            _streams.TryGetValue(message.Arg1, out stream);
        }

        var reason = message.Payload is { Length: > 0 } payload
            ? System.Text.Encoding.UTF8.GetString(payload)
            : "unknown peer failure";
        stream?.MarkFaulted(new IOException($"The device reported a failure: {reason}"));
        await SendAsync(AdbMessaging.BuildClose(message.Arg1, message.Arg0), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles the OKAY message from the peer. A READY whose local id or remote id is zero is ignored, matching AOSP.
    /// A known stream's first OKAY establishes the peer's remote id and opens the initial write window; later OKAYs
    /// carrying that same remote id acknowledge one outstanding WRTE and release one write permit, while a different
    /// remote id is ignored instead of being routed into the stream. An OKAY naming no known stream is answered with
    /// a CLSE for that pair.
    /// <para>处理来自对端的 OKAY 消息。本地标识或远端标识为零的 READY 按 AOSP 忽略。已知流的首个 OKAY 确立对端
    /// 远端标识并打开初始写入窗口；随后携带同一远端标识的 OKAY 确认一个在途 WRTE 并释放一个写入许可，而不同远端
    /// 标识被忽略而不是路由进该流。指向未知流的 OKAY 会以该标识对回应 CLSE。</para>
    /// </summary>
    /// <param name="message">The OKAY message. <para>OKAY 消息。</para></param>
    /// <param name="cancellationToken">Cancels the close reply sent to an unknown stream.
    /// <para>取消向未知流发送的关闭帧。</para></param>
    private async ValueTask HandleOkayAsync(AdbMessage message, CancellationToken cancellationToken)
    {
        if (message.Arg0 == 0 || message.Arg1 == 0)
        {
            return;
        }

        AdbStream? stream;
        lock (_lock)
        {
            _streams.TryGetValue(message.Arg1, out stream);
        }

        if (stream is null)
        {
            await SendAsync(AdbMessaging.BuildClose(message.Arg1, message.Arg0), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (stream.RemoteId == 0)
        {
            stream.SetRemoteId(message.Arg0);
        }
        else if (stream.RemoteId == message.Arg0)
        {
            stream.AcknowledgeWrite();
        }
    }

    /// <summary>
    /// Handles the WRTE message from the peer. A WRTE without both ids, one whose remote id does not match the local
    /// stream's established peer id, or one naming no open local stream is ignored as the protocol requires; an open
    /// stream returns OKAY on consumption, while a rejected payload receives CLSE.
    /// <para>处理来自对端的 WRTE 消息。缺少任一标识、远端标识与本流已确立对端标识不符，或未指向本地已打开流的
    /// WRTE 按协议要求忽略；负载消费后才回送 OKAY，拒收负载则以 CLSE 应答。</para>
    /// </summary>
    /// <param name="message">The WRTE message. <para>WRTE 消息。</para></param>
    private async ValueTask HandleWriteAsync(AdbMessage message)
    {
        if (message.Arg0 == 0 || message.Arg1 == 0)
        {
            return;
        }

        AdbStream? stream;
        lock (_lock)
        {
            _streams.TryGetValue(message.Arg1, out stream);
        }

        if (stream is null || stream.RemoteId == 0 || stream.RemoteId != message.Arg0)
        {
            return;
        }

        if (!stream.TryEnqueueData(message.Payload ?? []))
        {
            await CloseStreamAsync(stream).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles the CLSE message from the peer. The frame is only applied when its arg1 names a locally known stream
    /// and its arg0 either names that stream's peer id or is zero; unknown or foreign ownership is not treated as a
    /// normal close, because a stale CLSE must never end a live stream.
    /// <para>处理来自对端的 CLSE 消息。只有 arg1 指向本地已知的流，且 arg0 指向该流的对端 id 或为零时才应用；
    /// 未知或不属于该流的归属不按正常关闭处理，陈旧的 CLSE 绝不能结束仍在使用的流。</para>
    /// </summary>
    /// <param name="message">The CLSE message. <para>CLSE 消息。</para></param>
    private void HandleClose(AdbMessage message)
    {
        if (message.Arg1 == 0)
        {
            return;
        }

        AdbStream? stream;
        lock (_lock)
        {
            if (!_streams.TryGetValue(message.Arg1, out stream))
            {
                return;
            }

            if (message.Arg0 != 0 && message.Arg0 != stream.RemoteId)
            {
                return;
            }

            _streams.Remove(message.Arg1);
        }

        stream.MarkClosed();
    }

    /// <summary>
    /// Faults all open streams due to an error.
    /// <para>因错误将所有打开的流标记为故障。</para>
    /// </summary>
    /// <param name="ex">The exception. <para>异常。</para></param>
    private void FaultAllStreams(Exception ex)
    {
        AdbStream[] streams;
        Volatile.Write(ref _loopFault, ex);
        lock (_lock)
        {
            streams = [.. _streams.Values];
            _streams.Clear();
            _connected = false;
        }

        Release(_peerReady);

        foreach (var stream in streams)
        {
            stream.MarkFaulted(ex);
        }
    }

    /// <summary>
    /// Parses the features list from the peer banner.
    /// <para>从对端横幅解析特性列表。</para>
    /// </summary>
    /// <param name="banner">The peer banner string. <para>对端横幅字符串。</para></param>
    /// <returns>The parsed feature names. <para>解析出的特性名列表。</para></returns>
    private static IReadOnlyList<string> ParseFeatures(string? banner)
    {
        if (string.IsNullOrEmpty(banner))
        {
            return [];
        }

        var idx = banner.IndexOf("features=", StringComparison.Ordinal);
        if (idx < 0)
        {
            return [];
        }

        var remainder = banner[(idx + "features=".Length)..];
        var end = remainder.IndexOf(';');
        var value = end >= 0 ? remainder[..end] : remainder;
        return [.. value
            .Split([','], StringSplitOptions.RemoveEmptyEntries)
            .Select(feature => feature.Trim())
            .Where(feature => feature.Length > 0)];
    }

    /// <summary>
    /// Reads an exact number of bytes from the transport. Frames within <see cref="DirectFrameReadThreshold"/> are
    /// filled in place, so a small frame is never copied through a second buffer.
    /// <para>从传输精确读取指定字节数。不超过 <see cref="DirectFrameReadThreshold"/> 的帧原地填充，因此小帧不会
    /// 经过第二个缓冲区复制。</para>
    /// </summary>
    /// <param name="length">The number of bytes to read. <para>要读取的字节数。</para></param>
    /// <param name="timeoutMs">Deadline applied once the frame has started arriving. <para>帧开始到达后适用的期限。</para></param>
    /// <param name="allowIdle">Wait for the next frame without a deadline; a frame that stopped mid-way still times out.
    /// <para>等待下一帧时不设期限；中途停止的帧仍会超时。</para></param>
    /// <param name="cancellationToken">Stops the read when the connection shuts down. <para>连接关停时停止读取。</para></param>
    /// <returns>A task resolving to the frame bytes. <para>结果为帧字节的任务。</para></returns>
    /// <exception cref="TimeoutException">A partially received frame made no progress within
    /// <paramref name="timeoutMs"/>. <para>已部分接收的帧在 <paramref name="timeoutMs"/> 内没有进展。</para></exception>
    /// <exception cref="ObjectDisposedException">The connection was disposed mid-read.
    /// <para>读取过程中连接被释放。</para></exception>
    private async ValueTask<byte[]> ReadExactAsync(int length, int timeoutMs, bool allowIdle = false,
        CancellationToken cancellationToken = default)
    {
        if (length <= DirectFrameReadThreshold)
        {
            var frame = new byte[length];
            await ReadExactIntoAsync(frame, length, timeoutMs, allowIdle, cancellationToken).ConfigureAwait(false);
            return frame;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            await ReadExactIntoAsync(buffer, length, timeoutMs, allowIdle, cancellationToken).ConfigureAwait(false);
            var frame = new byte[length];
            Buffer.BlockCopy(buffer, 0, frame, 0, length);
            return frame;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Fills the leading <paramref name="length"/> bytes of a buffer from the transport, keeping the idle-wait rules
    /// of <see cref="ReadExactAsync"/>.
    /// <para>从传输填充缓冲区的前 <paramref name="length"/> 字节，并保持 <see cref="ReadExactAsync"/> 的空闲等待规则。</para>
    /// </summary>
    /// <param name="buffer">Destination buffer; only its first <paramref name="length"/> bytes are written.
    /// <para>目标缓冲区；只写入前 <paramref name="length"/> 字节。</para></param>
    /// <param name="length">Number of bytes to read. <para>要读取的字节数。</para></param>
    /// <param name="timeoutMs">Deadline applied once a frame has started arriving. <para>帧已开始到达后适用的期限。</para></param>
    /// <param name="allowIdle">Wait for the next frame without a deadline. The first byte of a frame must wait
    /// indefinitely because an idle link is healthy and a TLS record layer cannot survive an interrupted read; a frame
    /// that stopped mid-way keeps the deadline, and its expiry faults the transport instead of being retried.
    /// <para>等待下一帧时不设期限。一帧的首字节必须无限等待，因为空闲链路本身健康、而 TLS 记录层无法承受被打断的读取；
    /// 中途停止的帧保留期限，期限到达时让传输失效而不是重试。</para></param>
    /// <param name="cancellationToken">Stops the read when the connection shuts down. <para>连接关停时停止读取。</para></param>
    /// <exception cref="TimeoutException">A partially received frame made no progress within
    /// <paramref name="timeoutMs"/>. <para>已部分接收的帧在 <paramref name="timeoutMs"/> 内没有进展。</para></exception>
    /// <exception cref="ObjectDisposedException">The connection was disposed mid-read.
    /// <para>读取过程中连接被释放。</para></exception>
    private async ValueTask ReadExactIntoAsync(byte[] buffer, int length, int timeoutMs, bool allowIdle,
        CancellationToken cancellationToken)
    {
        var totalRead = 0;
        var emptyReads = 0;
        while (totalRead < length)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
            var servedFromCarry = TakeCarryBytes(buffer, totalRead, length);
            if (servedFromCarry != totalRead)
            {
                totalRead = servedFromCarry;
                emptyReads = 0;
                continue;
            }

            var deadlineMs = allowIdle && totalRead == 0 ? Timeout.Infinite : timeoutMs;
            int n;
            try
            {
                n = await Transport.ReadAsync(buffer, totalRead, length - totalRead, deadlineMs, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsTransportFailure(ex))
            {
                InvalidateFailedTransport(ex);
                throw;
            }

            if (n == 0)
            {
                if (Transport is Transports.Tcp.AdbTcpTransport or Transports.Tcp.AdbTlsTransport ||
                    !Transport.IsConnected)
                {
                    throw new EndOfStreamException("ADB transport closed by the peer.");
                }

                if (allowIdle && totalRead == 0 && !Volatile.Read(ref _disposed))
                {
                    if (++emptyReads > MaximumIdleEmptyReads)
                    {
                        throw new TimeoutException(
                            $"ADB read reported {emptyReads} empty transfers while waiting for the next frame header.");
                    }

                    await Task.Delay(IdleEmptyReadPauseMs, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw new TimeoutException("ADB read timeout");
            }

            emptyReads = 0;
            totalRead += n;
        }
    }

    /// <summary>
    /// Signals a one-shot readiness primitive, ignoring the extra signals a repeated banner cannot use.
    /// <para>触发一次性的就绪原语，并忽略重复横幅无法使用的多余信号。</para>
    /// </summary>
    /// <param name="signal">The primitive to signal. <para>待触发的原语。</para></param>
    private static void Release(SemaphoreSlim signal)
    {
        try
        {
            signal.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    /// <summary>
    /// Ensures the connection is established before performing operations.
    /// <para>确保在执行操作之前已建立连接。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The connection has not been established.
    /// <para>连接尚未建立。</para></exception>
    private void EnsureConnected()
    {
        if (!_connected)
        {
            throw new InvalidOperationException("Connection not established. Call Connect() first.");
        }
    }

    /// <summary>
    /// Releases the transport, streams, authentication identities and loop resources
    /// held by the connection.
    /// <para>释放连接持有的传输、流、认证身份与循环资源。</para>
    /// </summary>
    public void Dispose()
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        Volatile.Write(ref _disposed, true);
        _loopCancellation.Cancel();

        lock (_lock)
        {
            _connected = false;
            ResetPeerReady();
            foreach (var stream in _streams.Values)
            {
                stream.MarkClosed();
            }

            _streams.Clear();
        }

        _transport?.Dispose();

        try
        {
            _ = _messageLoop?.Wait(MessageLoopJoinBudget);
        }
        catch (Exception)
        {
        }

        foreach (var auth in _authentications)
        {
            auth.Dispose();
        }

        _loopCancellation.Dispose();
        GC.SuppressFinalize(this);
    }
}