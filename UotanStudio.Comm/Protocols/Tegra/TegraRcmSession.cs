using System.Buffers.Binary;
using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Tegra;

/// <summary>
/// Speaks the NVIDIA Tegra recovery mode (RCM, USB APX) protocol over one bulk transport: it queries the boot
/// ROM version words, synchronises the link and downloads the miniloader that turns the boot ROM into the nv3p
/// endpoint.
/// <para>在一条批量传输之上讲 NVIDIA Tegra 恢复模式（RCM，USB APX）协议：查询 boot ROM 的版本字、同步链路，
/// 并下载把 boot ROM 变成 nv3p 端点的 miniloader。</para>
/// </summary>
/// <remarks>
/// Every host message carries the zero-key AES-CMAC the vendor tool computes over the signed region, so the download
/// sends the same integrity marker as <c>tegrarcm</c>. The session never produces an RSA-PSS signature: that needs
/// private key material the host has to supply, and the vendor tool also leaves the RSA fields zeroed when no key
/// file is passed. A device in a secure operating mode therefore still rejects a download whose image requires an RSA
/// signature.
/// <para>每条主机消息都携带厂商工具对签名区计算的零密钥 AES-CMAC，因此下载发送与 <c>tegrarcm</c> 相同的完整性标记。
/// 本会话绝不生成 RSA-PSS 签名：那需要主机提供的私钥材料，而厂商工具在未传密钥文件时同样把 RSA 字段留为零。因此，
/// 运行在安全模式下的设备仍会拒绝需要 RSA 签名的镜像下载。</para>
/// </remarks>
public sealed class TegraRcmSession : IDisposable, ITegraDistinctSession
{
    string ITegraDistinctSession.SessionIdentity => "rcm";

    /// <summary>Default per-read timeout in milliseconds.
    /// <para>默认的每次读取超时时间（毫秒）。</para></summary>
    public const int DefaultTimeoutMs = 10_000;

    private readonly int _timeoutMs;
    private bool _disposed;

    /// <summary>
    /// Initializes a session over an already-opened transport.
    /// <para>在已打开的传输之上初始化会话。</para>
    /// </summary>
    /// <param name="transport">The transport the session runs on; the session never disposes it.
    /// <para>会话所使用的传输；会话绝不释放它。</para></param>
    /// <param name="timeoutMs">Optional per-read timeout; defaults to <see cref="DefaultTimeoutMs"/>.
    /// <para>可选的每次读取超时；默认取 <see cref="DefaultTimeoutMs"/>。</para></param>
    public TegraRcmSession(ICommTransport transport, int? timeoutMs = null)
    {
        Transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _timeoutMs = timeoutMs ?? DefaultTimeoutMs;
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_timeoutMs);
    }

    /// <summary>The protocol name this session speaks. <para>本会话所讲的协议名。</para></summary>
    /// <value>The constant <c>tegra</c>. <para>常量 <c>tegra</c>。</para></value>
    public string ProtocolName => "tegra";

    /// <summary>The transport the session runs on. <para>会话所使用的传输。</para></summary>
    /// <value>The transport supplied at construction. <para>构造时传入的传输。</para></value>
    public ICommTransport Transport { get; }

    /// <summary>Whether the session is usable. <para>会话是否可用。</para></summary>
    /// <value><see langword="true"/> while undisposed and the transport reports a connection.
    /// <para>会话未释放且传输报告已连接时为 <see langword="true"/>。</para></value>
    public bool IsConnected => !_disposed && Transport.IsConnected;

    /// <summary>
    /// Reads the RCM protocol version the boot ROM speaks (<c>RCM_CMD_QUERY_RCM_VERSION</c>).
    /// <para>读取 boot ROM 所讲的 RCM 协议版本（<c>RCM_CMD_QUERY_RCM_VERSION</c>）。</para>
    /// </summary>
    /// <param name="chip">The target generation, which selects the message layout.
    /// <para>目标代际，用于选择消息布局。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The packed version word. <para>打包后的版本字。</para></returns>
    public Task<uint> QueryRcmVersionAsync(TegraChip chip, CancellationToken cancellationToken = default)
        => SendQueryAsync(chip, TegraRcmOpcode.QueryRcmVersion, cancellationToken);

    /// <summary>
    /// Reads the boot ROM version (<c>RCM_CMD_QUERY_BR_VERSION</c>).
    /// <para>读取 boot ROM 版本（<c>RCM_CMD_QUERY_BR_VERSION</c>）。</para>
    /// </summary>
    /// <param name="chip">The target generation. <para>目标代际。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The packed boot ROM version word. <para>打包后的 boot ROM 版本字。</para></returns>
    public Task<uint> QueryBrVersionAsync(TegraChip chip, CancellationToken cancellationToken = default)
        => SendQueryAsync(chip, TegraRcmOpcode.QueryBootRomVersion, cancellationToken);

    /// <summary>
    /// Reads the boot device version (<c>RCM_CMD_QUERY_BD_VERSION</c>).
    /// <para>读取引导设备版本（<c>RCM_CMD_QUERY_BD_VERSION</c>）。</para>
    /// </summary>
    /// <param name="chip">The target generation. <para>目标代际。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The packed boot device version word. <para>打包后的引导设备版本字。</para></returns>
    public Task<uint> QueryBdVersionAsync(TegraChip chip, CancellationToken cancellationToken = default)
        => SendQueryAsync(chip, TegraRcmOpcode.QueryBootDeviceVersion, cancellationToken);

    /// <summary>
    /// Sends the synchronisation command (<c>RCM_CMD_SYNC</c>).
    /// <para>发送同步命令（<c>RCM_CMD_SYNC</c>）。</para>
    /// </summary>
    /// <param name="chip">The target generation. <para>目标代际。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消本次交互。</para></param>
    /// <returns>The status word the device answered. <para>设备应答的状态字。</para></returns>
    public async Task<uint> SyncAsync(TegraChip chip, CancellationToken cancellationToken = default)
    {
        var reply = await SendAsync(chip, TegraRcmOpcode.Sync, ReadOnlyMemory<byte>.Empty,
            ReadOnlyMemory<byte>.Empty, cancellationToken).ConfigureAwait(false);
        return reply.Value;
    }

    /// <summary>
    /// Downloads the miniloader (<c>RCM_CMD_DL_MINILOADER</c>) as one RCM message whose args carry the entry
    /// address, which turns the boot ROM into the nv3p endpoint.
    /// <para>以单条 RCM 消息下载 miniloader（<c>RCM_CMD_DL_MINILOADER</c>），其 <c>args</c> 携带入口地址，把 boot ROM
    /// 变成 nv3p 端点。</para>
    /// </summary>
    /// <param name="miniloader">The complete miniloader image, sent in a single message.
    /// <para>完整的 miniloader 镜像，作为单条消息发送。</para></param>
    /// <param name="chip">The target generation. <para>目标代际。</para></param>
    /// <param name="entryAddress">The entry address written as the first four bytes of the message args, which
    /// the boot ROM jumps to; the vendor defaults are <see cref="TegraConstants.GetDefaultMiniloaderEntryAddress"/>.
    /// <para>写入消息 <c>args</c> 前四字节的入口地址，boot ROM 会跳转到该地址；厂商默认值见
    /// <see cref="TegraConstants.GetDefaultMiniloaderEntryAddress"/>。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the download. <para>取消本次下载。</para></param>
    /// <returns>A task that completes when the whole image was written and acknowledged.
    /// <para>整个镜像写出并得到应答时结束的任务。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="miniloader"/> is empty or larger than
    /// <see cref="TegraRcmMessage.MaximumPayloadLength"/>, or <paramref name="chip"/> is
    /// <see cref="TegraChip.Unknown"/>. <para><paramref name="miniloader"/> 为空或超过
    /// <see cref="TegraRcmMessage.MaximumPayloadLength"/>，或 <paramref name="chip"/> 为
    /// <see cref="TegraChip.Unknown"/>。</para></exception>
    /// <exception cref="TegraProtocolException">The device refused the download with a non-zero status.
    /// <para>设备以非零状态拒绝本次下载。</para></exception>
    public async Task DownloadMiniloaderAsync(
        ReadOnlyMemory<byte> miniloader,
        TegraChip chip,
        uint entryAddress,
        IProgress<TegraRcmProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (miniloader.IsEmpty)
        {
            throw new ArgumentException("The miniloader image is empty.", nameof(miniloader));
        }

        var total = miniloader.Length;
        progress?.Report(new TegraRcmProgress("download", 0, total,
            $"Downloading {total} bytes of miniloader."));

        var arguments = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(arguments, entryAddress);
        var reply = await SendAsync(chip, TegraRcmOpcode.DownloadMiniloader, miniloader, arguments, cancellationToken)
            .ConfigureAwait(false);
        ThrowIfStatusError(reply, "The device refused the miniloader download");
        progress?.Report(new TegraRcmProgress("download", total, total,
            $"Downloaded {total} of {total} miniloader bytes."));

        progress?.Report(new TegraRcmProgress("done", total, total, "Miniloader download complete."));
    }

    /// <summary>Releases the session without disposing the transport it was given.
    /// <para>释放会话但不释放在构造时传入的传输。</para></summary>
    public void Dispose() => _disposed = true;

    private async Task<uint> SendQueryAsync(TegraChip chip, TegraRcmOpcode opcode,
        CancellationToken cancellationToken)
    {
        var reply = await SendAsync(chip, opcode, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty,
            cancellationToken).ConfigureAwait(false);
        if (reply.Length == TegraRcmReply.ErrorRecordLength)
        {
            ThrowIfStatusError(reply, $"The device refused the {opcode} query");
        }

        return reply.Value;
    }

    private async Task<TegraRcmReply> SendAsync(
        TegraChip chip,
        TegraRcmOpcode opcode,
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> args,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var frame = await TegraRcmProtocol.CreateAsync(chip, opcode, args, payload, cancellationToken)
            .ConfigureAwait(false);
        if (frame.Length > TegraRcmProtocol.MaximumFrameLength)
        {
            throw new InvalidOperationException(
                $"The RCM frame is {frame.Length} bytes, above the {TegraRcmProtocol.MaximumFrameLength}-byte limit.");
        }

        var written = Transport.Write(frame, 0, frame.Length, _timeoutMs);
        if (written != frame.Length)
        {
            throw new IOException($"The transport accepted {written} of {frame.Length} RCM frame bytes.");
        }

        return await TegraRcmProtocol.ReadResponseAsync(ReadAsync, _timeoutMs, cancellationToken)
            .ConfigureAwait(false);
    }

    private ValueTask<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
        CancellationToken cancellationToken)
        => new(Transport.ReadAsync(buffer, offset, length, timeoutMs, cancellationToken));

    private static void ThrowIfStatusError(TegraRcmReply reply, string context)
    {
        if (reply.Value == 0)
        {
            return;
        }

        throw new TegraProtocolException($"{context}: the device answered status 0x{reply.Value:X8}.",
            reply.Value, null);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}