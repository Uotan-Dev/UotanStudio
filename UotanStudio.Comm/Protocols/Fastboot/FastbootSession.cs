using System.Buffers;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Common;
using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Fastboot;

/// <summary>
/// Implements the fastboot protocol session over a device transport.
/// <para>在设备传输之上实现 fastboot 协议会话。</para>
/// </summary>
public sealed partial class FastbootSession : IProtocolSession
{
    /// <summary>
    /// Frame delimiters: they end an INFO/TEXT payload or a DATA size field, and a run of them after a
    /// frame is padding that belongs to that frame.
    /// <para>帧分隔符：用于结束 INFO/TEXT 负载或 DATA 尺寸字段，帧之后的连续分隔符属于该帧的填充。</para>
    /// </summary>
    private static readonly SearchValues<byte> ResponseDelimiters = SearchValues.Create([(byte)'\0', (byte)'\r', (byte)'\n']);
    private readonly int _timeoutMs;
    private readonly Dictionary<string, string> _varCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _hasSlotCache = new(StringComparer.Ordinal);
    private HashSet<string>? _logicalPartitionsFromMetadata;
    private long? _maxDownloadSize;

    /// <summary>
    /// Bytes the device accepted for the download currently in flight, or 0 while no download is
    /// pending. Set when a DATA frame is accepted and cleared at the terminal frame, so an abandoned
    /// download can be drained with exactly the byte count the bootloader still expects.
    /// <para>设备为当前进行中下载所接受的字节数；无下载待处理时为 0。在接受 DATA 帧时置位，在终止帧处
    /// 清零，使被弃单的下载能按 bootloader 仍在等待的确切字节数排空。</para>
    /// </summary>
    private long _pendingDownloadBytes;

    /// <summary>
    /// Wall-clock budget for the trailing terminal frame drained after an abandoned download. It is
    /// deliberately shorter than the command timeout: the zero padding that precedes it already told
    /// the bootloader the download is complete, so a device that stays silent is treated as lost and
    /// the transport is reset instead of blocking the caller for a full command timeout.
    /// <para>弃单下载后排空尾部终止帧的墙上时间预算。刻意短于命令超时：其前的零填充已经告诉 bootloader
    /// 下载完成，此时仍沉默的设备按丢失处理并重置传输，而不是让调用方阻塞整个命令超时。</para>
    /// </summary>
    private const int AbortDrainTimeoutMs = 5000;

    /// <summary>
    /// Payload bytes received after a terminal frame of the previous response and not yet
    /// consumed. Fastboot replies are packet-framed on the wire, so keeping the remainder
    /// resynchronizes the stream instead of attributing stale bytes to the next command.
    /// <para>上一次响应的终止帧之后收到且尚未消费的负载字节。fastboot 应答在线上是按包成帧的，
    /// 保留余量可以让流重新同步，而不是把过期字节算到下一条命令头上。</para>
    /// </summary>
    private readonly PendingBuffer _pendingBytes = new();

    /// <summary>
    /// Terminal reply a command-write probe already collected for the command now in flight, or
    /// <see langword="null"/> when the caller must wait for a fresh one. A bulk write that the transport
    /// reported as accepting nothing may still have delivered the frame, so the probe answers "did the
    /// device already reply" before the frame is written a second time; when it did, that reply belongs to
    /// the pending command and must be handed to the next <see cref="ReceiveResponse"/> instead of being
    /// waited for all over again (the device will not answer twice).
    /// <para>命令写入探测已为当前进行中的命令收集到的终止应答；调用方必须等待新应答时为
    /// <see langword="null"/>。传输报告未接受任何字节的批量写入仍可能已送达该帧，因此探测在重写该帧之前回答
    /// “设备是否已经应答”。若已应答，该应答属于当前命令，必须交给下一次 <see cref="ReceiveResponse"/>，
    /// 而不是重新等待——设备不会应答两次。</para>
    /// </summary>
    private FastbootResponse? _preReadResponse;

    /// <summary>
    /// Growable byte accumulator for wire framing. Appends copy a whole transport read at once and
    /// decoders slice the buffer directly, so no per-byte list append or whole-buffer copy per UTF-8
    /// decode occurs.
    /// <para>线上组帧用的可增长字节累积器。追加按整次传输读取一次性拷贝，解码直接对缓冲区分片，
    /// 因此不存在逐字节的列表追加或每次 UTF-8 解码的整缓冲拷贝。</para>
    /// </summary>
    private sealed class PendingBuffer
    {
        private byte[] _buffer = new byte[FastbootConstants.ResponseBufferSize * 4];
        private int _length;

        /// <summary>Buffered byte count. <para>已缓冲的字节数。</para></summary>
        /// <value>Bytes currently buffered. <para>当前缓冲的字节数。</para></value>
        public int Count => _length;

        /// <summary>Buffered bytes as one contiguous span. <para>已缓冲字节构成的连续切片。</para></summary>
        /// <value>The buffered prefix of the backing buffer. <para>后备缓冲区的已缓冲前缀。</para></value>
        public ReadOnlySpan<byte> Span => _buffer.AsSpan(0, _length);

        /// <summary>Discards all buffered bytes. <para>丢弃全部已缓冲字节。</para></summary>
        public void Clear() => _length = 0;

        /// <summary>Appends a whole read to the buffer, growing it when needed.
        /// <para>把一次读取整体追加进缓冲区，必要时扩容。</para></summary>
        /// <param name="data">Bytes delivered by one transport read. <para>一次传输读取送达的字节。</para></param>
        /// <exception cref="FastbootException">The read would push the retained bytes past
        /// <see cref="FastbootConstants.MaxPendingResponseBytes"/>.
        /// <para>本次读取会使保留字节超过 <see cref="FastbootConstants.MaxPendingResponseBytes"/>。</para></exception>
        public void Append(ReadOnlySpan<byte> data)
        {
            if (data.Length > FastbootConstants.MaxPendingResponseBytes - _length)
            {
                throw new FastbootException(FastbootResponseState.Fail,
                    $"pending response buffer exceeded {FastbootConstants.MaxPendingResponseBytes} bytes");
            }

            if (_buffer.Length < _length + data.Length)
            {
                var grown = new byte[Math.Max(_buffer.Length * 2, _length + data.Length)];
                _buffer.AsSpan(0, _length).CopyTo(grown);
                _buffer = grown;
            }

            data.CopyTo(_buffer.AsSpan(_length));
            _length += data.Length;
        }

        /// <summary>Removes <paramref name="count"/> leading bytes and shifts the remainder forward.
        /// <para>移除起始 <paramref name="count"/> 个字节并把剩余部分前移。</para></summary>
        /// <param name="count">Number of leading bytes to drop; at most <see cref="Count"/>.
        /// <para>要丢弃的起始字节数；至多 <see cref="Count"/>。</para></param>
        public void RemoveFromStart(int count)
        {
            if (count < 0 || count > _length)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            _buffer.AsSpan(count, _length - count).CopyTo(_buffer);
            _length -= count;
        }
    }

    /// <summary>Upper bound on bytes accumulated for one command's TEXT payload; a device flooding
    /// TEXT frames beyond this fails the command instead of growing the buffer unboundedly.
    /// <para>单条命令 TEXT 负载的累计字节上限；设备发送超过此上限的 TEXT 帧时命令失败，
    /// 而不是无界增长缓冲。</para></summary>
    private const int MaxTextBytes = 4 * 1024 * 1024;

    private bool _disposed;

    /// <summary>
    /// Serializes every exchange on this session. Fastboot is strictly one request in flight, so two
    /// callers sharing a settled lease must never interleave a command frame, payload chunk, or response read.
    /// <para>串行化本会话上的每次交换。fastboot 严格同时只允许一条请求在途，因此共享已稳定租约的两个调用方
    /// 绝不得交错命令帧、负载分块或响应读取。</para>
    /// </summary>
    private readonly Lock _exchangeGate = new();

    private int _usbOutMaxPacketSize = -1;

    /// <summary>Protocol identifier reported to the host layer. <para>上报给宿主层的协议标识符。</para></summary>
    /// <value>Always the literal <c>fastboot</c>. <para>始终为字面量 <c>fastboot</c>。</para></value>
    public string ProtocolName => "fastboot";

    /// <summary>Transport carrying every fastboot command, response and payload exchange. <para>承载所有 fastboot 命令、响应与负载交换的传输。</para></summary>
    /// <value>The transport supplied at construction; the session disposes it together with itself. <para>构造时传入的传输；会话释放时会一并处置它。</para></value>
    public ICommTransport Transport { get; }

    /// <summary>Connection liveness reported to the host layer. <para>上报给宿主层的连接活性。</para></summary>
    /// <value><see langword="true"/> only while the session is not disposed and the underlying transport still reports a live connection. <para>仅在会话未释放且底层传输仍报告连接存活时为 <see langword="true"/>。</para></value>
    public bool IsConnected => !_disposed && Transport.IsConnected;

    /// <summary>
    /// Creates a new fastboot session over the specified transport.
    /// <para>在指定传输上创建新的 fastboot 会话。</para>
    /// </summary>
    internal FastbootSession(ICommTransport transport, int? timeoutMs = null)
    {
        Transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _timeoutMs = timeoutMs ?? FastbootConstants.DefaultResponseTimeoutSeconds * 1000;
    }

    /// <summary>
    /// Sends a raw fastboot command and returns the parsed response.
    /// <para>发送原始 fastboot 命令并返回解析后的响应。</para>
    /// </summary>
    /// <param name="command">Raw command text as sent on the wire (e.g. <c>getvar:product</c>); no validation or framing is added. <para>线上原样发送的命令文本（如 <c>getvar:product</c>）；不追加校验或成帧。</para></param>
    /// <returns>The parsed terminal response; INFO frames encountered while waiting are consumed into its status lines. <para>解析后的终态响应；等待期间遇到的 INFO 帧会被消费进其状态行。</para></returns>
    /// <exception cref="ArgumentException">The encoded command exceeds the fastboot frame length limit. <para>编码后的命令超过 fastboot 帧长度上限。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse ExecuteCommand(string command) => ExecuteCommand(command, CancellationToken.None);

    /// <summary>
    /// Sends a raw fastboot command and returns the parsed response, observing a cancellation token while
    /// waiting for the terminal frame.
    /// <para>发送原始 fastboot 命令并返回解析后的响应；等待终止帧期间会响应取消令牌。</para>
    /// </summary>
    /// <param name="command">Raw command text as sent on the wire (e.g. <c>getvar:product</c>); no validation or framing is added. <para>线上原样发送的命令文本（如 <c>getvar:product</c>）；不追加校验或成帧。</para></param>
    /// <param name="cancellationToken">Cancels the wait for the terminal frame between transport reads; the command frame write itself is bounded by the transfer timeout only. <para>在传输读取之间取消对终止帧的等待；命令帧写入本身仅受传输超时约束。</para></param>
    /// <returns>The parsed terminal response; INFO frames encountered while waiting are consumed into its status lines. <para>解析后的终态响应；等待期间遇到的 INFO 帧会被消费进其状态行。</para></returns>
    /// <exception cref="ArgumentException">The encoded command exceeds the fastboot frame length limit. <para>编码后的命令超过 fastboot 帧长度上限。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled. <para><paramref name="cancellationToken"/> 被取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public FastbootResponse ExecuteCommand(string command, CancellationToken cancellationToken)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        SendCommand(command);
        return ReceiveResponse(cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Sends one raw fastboot command and receives its response under the session exchange gate,
    /// using an explicit response budget.
    /// <para>在会话交换门内发送一条原始 fastboot 命令并接收其响应，且使用显式响应预算。</para>
    /// </summary>
    /// <param name="command">Raw command text as sent on the wire. <para>线上原样发送的命令文本。</para></param>
    /// <param name="responseTimeoutMs">Response deadline in milliseconds; <see langword="null"/> keeps the session timeout.
    /// <para>响应截止时间（毫秒）；为 <see langword="null"/> 时沿用会话超时。</para></param>
    /// <param name="cancellationToken">Cancels the wait for the terminal frame. <para>取消对终止帧的等待。</para></param>
    /// <returns>The parsed terminal response. <para>解析后的终态响应。</para></returns>
    internal FastbootResponse ExecuteCommand(string command, int? responseTimeoutMs, CancellationToken cancellationToken)
    {
        using var exchange = EnterExchange();
        ThrowIfDisposed();
        SendCommand(command);
        return ReceiveResponse(responseTimeoutMs, cancellationToken);
    }

    /// <summary>
    /// Sends a getvar query and returns the variable value, or empty unless the device answers
    /// OKAY: an unknown variable yields no value.
    /// <para>发送 getvar 查询并返回变量值；除设备应答 OKAY 外一律返回空：未知变量没有值。</para>
    /// </summary>
    /// <param name="key">Variable name without the <c>getvar:</c> prefix, matched case-sensitively in the cache. <para>不含 <c>getvar:</c> 前缀的变量名，在缓存中按大小写敏感匹配。</para></param>
    /// <param name="useCache">When <see langword="true"/>, consults and updates the session getvar cache; a non-OKAY reply is never cached. Pass <see langword="false"/> to force a fresh query.
    /// <para>为 <see langword="true"/> 时查询并更新会话 getvar 缓存；非 OKAY 应答绝不写入缓存。传 <see langword="false"/> 强制重新查询。</para></param>
    /// <returns>The reported value, or <see cref="string.Empty"/> when the device answers FAIL, times out, answers DATA or sends an unrecognized status.
    /// <para>设备上报的值；设备回答 FAIL、超时、回答 DATA 或发送无法识别的状态时返回 <see cref="string.Empty"/>。</para></returns>
    /// <exception cref="ObjectDisposedException">The session has been disposed. <para>会话已释放。</para></exception>
    public string GetVariable(string key, bool useCache = true)
    {
        using var exchange = EnterExchange();
        if (useCache && _varCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var response = ExecuteCommand(FastbootConstants.CommandGetVar + key);
        if (response.State != FastbootResponseState.Success)
        {
            return string.Empty;
        }

        var value = response.Info;
        if (useCache)
        {
            _varCache[key] = value;
        }

        return value;
    }

    /// <summary>
    /// Drops every cached getvar answer, slot probe and negotiated max-download-size so commands
    /// that change the device layout cannot leave stale values behind.
    /// <para>清空全部 getvar 应答、槽位探测与已协商的 max-download-size 缓存，使改变设备布局的命令
    /// 不会留下过期值。</para>
    /// </summary>
    internal void InvalidateVariableCache()
    {
        _varCache.Clear();
        _hasSlotCache.Clear();
        _maxDownloadSize = null;
    }

    /// <summary>
    /// Queries all device variables via getvar:all and returns them as a dictionary.
    /// <para>通过 getvar:all 查询所有设备变量并以字典形式返回。</para>
    /// Variables are reported as INFO lines of the form "key: value"; the parsed values are also stored
    /// in the getvar cache.
    /// <para>变量以 "key: value" 形式的 INFO 行上报；解析结果同时写入 getvar 缓存。</para>
    /// </summary>
    /// <returns>Case-sensitive dictionary of every reported variable; on duplicate keys the first occurrence wins.
    /// <para>大小写敏感的变量字典；重复键以首次出现的值为准。</para>
    /// </returns>
    /// <exception cref="FastbootException">The device answered FAIL or the exchange timed out. <para>设备回答 FAIL 或交换超时。</para></exception>
    public Dictionary<string, string> GetAllVariables()
    {
        using var exchange = EnterExchange();
        var response = ExecuteCommand(FastbootConstants.CommandGetVarAll);
        response.ThrowIfFailed();

        _varCache.Clear();
        var dict = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in response.InfoLines)
        {
            var colonIdx = line.LastIndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            var key = line[..colonIdx].Trim();
            var value = line[(colonIdx + 1)..].TrimStart();
            if (!dict.ContainsKey(key))
            {
                dict[key] = value;
                _varCache[key] = value;
            }
        }
        return dict;
    }

    /// <summary>
    /// Tries to query a device variable, returning <c>false</c> on any transport failure.
    /// <para>尝试查询设备变量，传输失败时返回 <c>false</c>。</para>
    /// </summary>
    private bool TryGetVar(string key, out string value)
    {
        try
        {
            value = GetVariable(key, useCache: false);
            return true;
        }
        catch
        {
            value = string.Empty;
            return false;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(FastbootSession));
        }
    }

    /// <summary>
    /// Enters the session-wide exchange gate. The gate is reentrant so a multi-command public operation
    /// keeps its whole exchange sequence atomic while its nested calls acquire and release the same claim.
    /// <para>进入会话级交换门。该门可重入，使多命令公共操作保持整段交换序列原子，而其嵌套调用
    /// 获取并释放同一认领。</para>
    /// </summary>
    /// <returns>The held exchange scope; disposing it releases one claim. <para>持有的交换作用域；释放时归还一次认领。</para></returns>
    private Lock.Scope EnterExchange() => _exchangeGate.EnterScope();

    /// <summary>
    /// Terminates a USB bulk OUT transfer whose byte count ends on a full maximum-size packet.
    /// A bootloader gadget that waits for a short packet cannot complete such a transfer without a
    /// following zero-length packet, so one is emitted whenever the written count is a positive
    /// multiple of the OUT endpoint maximum packet size.
    /// <para>结束以满尺寸最大包结尾的 USB 批量 OUT 传输。等待短包的 bootloader gadget 若没有后续
    /// 零长度包就无法完成这种传输，因此当写入字节数为 OUT 端点最大包长的正整数倍时补发一个零长度包。</para>
    /// </summary>
    /// <param name="transferredBytes">Bytes accepted by the last bulk OUT write. <para>最后一次批量 OUT 写入接受的字节数。</para></param>
    /// <param name="timeoutMs">Timeout for the terminating zero-length packet, in milliseconds. <para>终止零长度包的超时（毫秒）。</para></param>
    private void TerminateUsbBulkTransfer(long transferredBytes, int timeoutMs)
    {
        if (transferredBytes <= 0)
        {
            return;
        }

        var maxPacketSize = GetUsbOutMaxPacketSize();
        if (maxPacketSize <= 0 || transferredBytes % maxPacketSize != 0)
        {
            return;
        }

        if (!Transport.TryGetUsbSession(out var usb))
        {
            return;
        }

        try
        {
            usb.WriteZlp(timeoutMs);
        }
        catch (NotSupportedException)
        {
        }
    }

    /// <summary>
    /// Resolves the bulk OUT endpoint maximum packet size once for this session from the USB
    /// descriptor metadata, or zero when the transport is not a USB session or reports no size.
    /// <para>从 USB 描述符元数据中为本会话解析一次批量 OUT 端点最大包长；传输不是 USB 会话或未报告大小时为零。</para>
    /// </summary>
    /// <returns>The OUT endpoint maximum packet size in bytes, or zero. <para>OUT 端点最大包长（字节），未知时为零。</para></returns>
    private int GetUsbOutMaxPacketSize()
    {
        if (_usbOutMaxPacketSize >= 0)
        {
            return _usbOutMaxPacketSize;
        }

        _usbOutMaxPacketSize = 0;
        if (!Transport.TryGetUsbSession(out var usb) || usb.EndpointOut == 0)
        {
            return _usbOutMaxPacketSize;
        }

        if (TryFindBulkOutMaxPacketSize(usb.DeviceInfo.Interfaces, usb.EndpointOut, out var maxPacketSize) ||
            TryFindBulkOutMaxPacketSize(usb.DeviceInfo.EnumeratedInterfaces, usb.EndpointOut, out maxPacketSize))
        {
            _usbOutMaxPacketSize = maxPacketSize;
        }

        return _usbOutMaxPacketSize;
    }

    private static bool TryFindBulkOutMaxPacketSize(
        IReadOnlyList<UsbInterfaceInfo> interfaces, byte endpointOut, out int maxPacketSize)
    {
        foreach (var iface in interfaces)
        {
            foreach (var endpoint in iface.Endpoints)
            {
                if (endpoint.EndpointAddress == endpointOut &&
                    (endpoint.Attributes & 0x03) == 2 &&
                    endpoint.MaxPacketSize > 0)
                {
                    maxPacketSize = endpoint.MaxPacketSize;
                    return true;
                }
            }
        }

        maxPacketSize = 0;
        return false;
    }

    /// <summary>
    /// Disposes the session and the underlying transport.
    /// <para>释放会话和底层传输。</para>
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Transport.Dispose();
    }
}