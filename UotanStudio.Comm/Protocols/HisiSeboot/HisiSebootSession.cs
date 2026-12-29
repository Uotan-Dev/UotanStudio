using System.Text;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiSeboot;

/// <summary>
/// Tuning options for a HiSilicon SEBOOT/Ymodem session.
/// <para>海思 SEBOOT/Ymodem 会话的调优选项。</para>
/// </summary>
public sealed record HisiSebootOptions
{
    /// <summary>Gets the start marker written into every outgoing frame.
    /// <para>获取写入每个发送帧的起始标记。</para>
    /// </summary>
    public HisiSebootStartFlag StartFlag { get; init; } = HisiSebootStartFlag.Current;

    /// <summary>Gets the per-operation transport timeout in milliseconds, 1 through 600000.
    /// <para>获取每次传输操作的超时毫秒数，范围 1 至 600000。</para>
    /// </summary>
    public int TimeoutMs { get; init; } = 10000;

    /// <summary>Gets the Ymodem data packet size: 128, 1024, 2048, 4096 or 8192 bytes.
    /// <para>获取 Ymodem 数据包大小：128、1024、2048、4096 或 8192 字节。</para>
    /// </summary>
    public int PacketSize { get; init; } = 1024;

    /// <summary>Gets the number of packet or command retransmissions after the first attempt, 0 through 100.
    /// <para>获取首次尝试之后的包或命令重发次数，范围 0 至 100。</para>
    /// </summary>
    public int Retries { get; init; } = 3;

    /// <summary>Gets the number of handshake writes attempted before timing out, 1 through 1000.
    /// <para>获取超时前尝试的握手写入次数，范围 1 至 1000。</para>
    /// </summary>
    public int HandshakeAttempts { get; init; } = 20;

    /// <summary>Gets the number of idle polls performed while waiting for a device-requested phase, 1 through 1000.
    /// <para>获取等待设备请求阶段时执行的空闲轮询次数，范围 1 至 1000。</para>
    /// </summary>
    public int ReadyAttempts { get; init; } = 30;

    /// <summary>Gets the largest transfer accepted by one flash, erase, read or check operation in bytes.
    /// <para>获取单次烧写、擦除、读取或校验操作接受的最大传输字节数。</para>
    /// </summary>
    public int MaxTransferBytes { get; init; } = 64 * 1024 * 1024;

    /// <summary>Gets the configured baud rate written into the handshake frame.
    /// <para>获取写入握手帧的配置波特率。</para>
    /// </summary>
    public uint BaudRate { get; init; } = 115200;

    /// <summary>Gets the configured data bits written into the handshake frame.
    /// <para>获取写入握手帧的配置数据位。</para>
    /// </summary>
    public byte DataBits { get; init; } = 8;

    /// <summary>Gets the configured stop bits written into the handshake frame.
    /// <para>获取写入握手帧的配置停止位。</para>
    /// </summary>
    public byte StopBits { get; init; } = 1;

    /// <summary>Gets the configured parity code written into the handshake frame.
    /// <para>获取写入握手帧的配置校验码。</para>
    /// </summary>
    public byte Parity { get; init; }

    /// <summary>Gets the configured flow control code written into the handshake frame.
    /// <para>获取写入握手帧的配置流控码。</para>
    /// </summary>
    public byte FlowControl { get; init; }
}

/// <summary>
/// One image to write through the SEBOOT flash download command.
/// <para>经 SEBOOT 闪存下载命令写入的一个镜像。</para>
/// </summary>
public sealed record HisiSebootImage
{
    /// <summary>Gets the printable ASCII file name sent in the Ymodem header.
    /// <para>获取在 Ymodem 文件头中发送的可打印 ASCII 文件名。</para>
    /// </summary>
    public required string FileName { get; init; }

    /// <summary>Gets the flash address the image is written to.
    /// <para>获取镜像写入的闪存地址。</para>
    /// </summary>
    public required uint Address { get; init; }

    /// <summary>Gets the erase size written into the download command.
    /// <para>获取写入下载命令的擦除大小。</para>
    /// </summary>
    public required uint EraseSize { get; init; }

    /// <summary>Gets the exact image length in bytes; 1 through the configured transfer limit.
    /// <para>获取精确的镜像字节长度；范围 1 至配置的传输上限。</para>
    /// </summary>
    public required uint Length { get; init; }

    /// <summary>Gets the image layout selector. <para>获取镜像布局选择。</para></summary>
    public HisiSebootFlashType Type { get; init; } = HisiSebootFlashType.Normal;
}

/// <summary>
/// Result of a completed handshake.
/// <para>已完成握手的结果。</para>
/// </summary>
/// <param name="Stage">The boot stage the handshake targeted. <para>握手针对的启动阶段。</para></param>
/// <param name="BaudRate">The configured baud rate echoed into the handshake frame; the device reply is not parsed for it.
/// <para>写入握手帧中的配置波特率；不会从设备回复中解析该值。</para></param>
/// <param name="DataBits">The configured data bits echoed into the handshake frame; the device reply is not parsed for it.
/// <para>写入握手帧中的配置数据位；不会从设备回复中解析该值。</para></param>
/// <param name="StopBits">The configured stop bits echoed into the handshake frame; the device reply is not parsed for it.
/// <para>写入握手帧中的配置停止位；不会从设备回复中解析该值。</para></param>
/// <param name="Parity">The configured parity code echoed into the handshake frame; the device reply is not parsed for it.
/// <para>写入握手帧中的配置校验码；不会从设备回复中解析该值。</para></param>
/// <param name="FlowControl">The configured flow control code echoed into the handshake frame; the device reply is not parsed for it.
/// <para>写入握手帧中的配置流控码；不会从设备回复中解析该值。</para></param>
/// <param name="Result">The acknowledgement result byte, or zero when the device replied with the letter C.
/// <para>确认结果字节；设备以字母 C 回复时为零。</para></param>
/// <param name="ErrorCode">The acknowledgement error code, or zero when the device replied with the letter C.
/// <para>确认错误码；设备以字母 C 回复时为零。</para></param>
public sealed record HisiSebootHandshake(HisiSebootBootStage Stage, uint BaudRate, byte DataBits, byte StopBits,
    byte Parity, byte FlowControl, byte Result, byte ErrorCode);

/// <summary>
/// Result of a hash check command.
/// <para>校验 hash 命令的结果。</para>
/// </summary>
/// <param name="Hash">The 32-byte SHA-256 reported by the device. <para>设备上报的 32 字节 SHA-256。</para></param>
/// <param name="Matches">Whether <paramref name="Hash"/> equals the caller-supplied expected digest.
/// <para><paramref name="Hash"/> 是否等于调用方给出的期望摘要。</para></param>
public sealed record HisiSebootHashCheck(byte[] Hash, bool Matches);

/// <summary>
/// Drives a HiSilicon SEBOOT/Ymodem link over an already opened transport.
/// <para>在已打开的传输之上驱动海思 SEBOOT/Ymodem 链路。</para>
/// </summary>
/// <remarks>
/// The transport is owned by the caller and is neither disposed nor disconnected by the session. Confirmations,
/// argument checks and cancellation before an operation starts touching the transport are rejected without sending
/// a byte and leave the session state unchanged. Once an operation has started touching the transport, any failure,
/// timeout or cancellation marks the session faulted so a partial transfer is never mistaken for a clean link; call
/// <see cref="Dispose"/> and open a new session before talking to the device again. A successful
/// <see cref="ResetAsync"/> or <see cref="SwitchToDfuAsync"/> also leaves the session faulted because the target
/// restarts or changes mode.
/// <para>传输归调用方所有，会话既不释放也不断开它。确认、参数检查以及在操作开始触及传输之前发生的取消都会在
/// 不发送任何字节的情况下被拒绝，并保持会话状态不变。一旦操作已开始触及传输，任何失败、超时或取消都会把会话
/// 标记为已失效，避免把部分传输误认为干净链路；请调用 <see cref="Dispose"/> 并重新打开会话后再与设备通信。
/// 成功的 <see cref="ResetAsync"/> 或 <see cref="SwitchToDfuAsync"/> 也会因目标重启或切换模式而保持会话失效。</para>
/// </remarks>
public sealed class HisiSebootSession : IDisposable
{
    private const int ReceiveCapacity = 32 * 1024;
    private const int MaxNoiseBytes = 64 * 1024;
    private const int MaxTextResponseBytes = 64 * 1024;
    private const int IdleTextTimeoutMs = 100;
    private const int MaxRepliesPerProgress = 256;
    private const byte AckFailureResult = 0xA5;
    private const byte ControlEtx = 0x03;

    private static readonly byte[] ControlPoll = [ControlEtx];
    private static readonly byte[] ControlCrcRequest = [(byte)HisiSebootYmodemControl.CrcRequest];
    private static readonly byte[] ControlAck = [(byte)HisiSebootYmodemControl.Ack];
    private static readonly byte[] ControlNak = [(byte)HisiSebootYmodemControl.Nak];
    private static readonly byte[] ControlAckRequest = [(byte)HisiSebootYmodemControl.Ack, (byte)HisiSebootYmodemControl.CrcRequest];

    private readonly ICommTransport _transport;
    private readonly HisiSebootOptions _options;
    private readonly ReceiveBuffer _receive = new(ReceiveCapacity);
    private int _busy;
    private volatile bool _disposed;
    private bool _faulted;

    /// <summary>
    /// Creates a session over an already opened transport.
    /// <para>在已打开的传输之上创建会话。</para>
    /// </summary>
    /// <param name="transport">The opened transport; the session never closes it.
    /// <para>已打开的传输；会话不会关闭它。</para></param>
    /// <param name="options">Optional tuning options; defaults are used when omitted.
    /// <para>可选调优选项；省略时使用默认值。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is null.
    /// <para><paramref name="transport"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its supported range.
    /// <para>某个选项超出受支持范围。</para></exception>
    public HisiSebootSession(ICommTransport transport, HisiSebootOptions? options = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _options = options ?? new HisiSebootOptions();
        if (!Enum.IsDefined(_options.StartFlag))
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.StartFlag,
                "The SEBOOT start flag must be Current or Legacy.");
        }

        if (_options.TimeoutMs is < 1 or > 600000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.TimeoutMs,
                "The SEBOOT timeout must be 1 through 600000 milliseconds.");
        }

        if (_options.PacketSize is not (128 or 1024 or 2048 or 4096 or 8192))
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.PacketSize,
                "The Ymodem packet size must be 128, 1024, 2048, 4096 or 8192 bytes.");
        }

        if (_options.Retries is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.Retries,
                "The retry count must be 0 through 100.");
        }

        if (_options.HandshakeAttempts is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.HandshakeAttempts,
                "The handshake attempt count must be 1 through 1000.");
        }

        if (_options.ReadyAttempts is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.ReadyAttempts,
                "The ready poll count must be 1 through 1000.");
        }

        if (_options.MaxTransferBytes is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.MaxTransferBytes,
                "The transfer limit must be positive.");
        }
    }

    /// <summary>Gets the transport this session speaks over. <para>获取本会话使用的传输。</para></summary>
    public ICommTransport Transport => _transport;

    /// <summary>Gets a value indicating whether a failure, timeout or cancellation after an operation started
    /// touching the transport invalidated the session so the link must be reopened before further commands.
    /// <para>获取在操作已开始触及传输之后发生的失败、超时或取消是否已使会话失效，从而在进一步命令之前必须重新打开链路。</para></summary>
    public bool IsFaulted => _faulted;

    /// <summary>
    /// Sends a ROM or loader handshake until the device acknowledges it or the attempts run out.
    /// <para>发送 ROM 或加载器握手，直到设备确认或尝试次数耗尽。</para>
    /// </summary>
    /// <param name="stage">The boot stage being targeted. <para>目标启动阶段。</para></param>
    /// <param name="cancellationToken">Cancels the handshake. <para>取消握手。</para></param>
    /// <returns>The configured line settings echoed by the handshake and the acknowledgement bytes; the device
    /// reply is not parsed for line settings.
    /// <para>由握手回显的配置线路设置与确认字节；不会从设备回复中解析线路设置。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="stage"/> is not defined.
    /// <para><paramref name="stage"/> 未定义。</para></exception>
    /// <exception cref="InvalidOperationException">The session is busy, disposed or faulted.
    /// <para>会话正忙、已释放或已失效。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the handshake or sent an invalid reply.
    /// <para>设备拒绝握手或发送了无效回复。</para></exception>
    /// <exception cref="TimeoutException">No handshake acknowledgement arrived.
    /// <para>未收到握手确认。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task<HisiSebootHandshake> HandshakeAsync(HisiSebootBootStage stage,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(stage))
        {
            throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unknown HiSilicon SEBOOT boot stage.");
        }

        var frame = HisiSebootFrames.Handshake(stage, _options.StartFlag, _options.BaudRate, _options.DataBits,
            _options.StopBits, _options.Parity, _options.FlowControl);
        return await RunAsync(token => HandshakeCoreAsync(stage, frame, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes one image with the flash download command and a Ymodem transfer.
    /// <para>使用闪存下载命令与 Ymodem 传输写入一个镜像。</para>
    /// </summary>
    /// <param name="image">File name, address, erase size, length and layout. <para>文件名、地址、擦除大小、长度与布局。</para></param>
    /// <param name="content">Readable stream positioned at the first image byte; left open.
    /// <para>定位到镜像首字节的可读流；不由会话关闭。</para></param>
    /// <param name="confirmed">Explicit authorization for this flash write; when false no transport byte is sent.
    /// <para>本次闪存写入的明确授权；为 false 时不发送任何传输字节。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the final acknowledgement. <para>最终确认后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, busy, disposed or faulted session.
    /// <para>缺少确认、正忙、已释放或会话已失效。</para></exception>
    /// <exception cref="ArgumentException">The image name or stream is invalid.
    /// <para>镜像名或流无效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The length or range is invalid.
    /// <para>长度或范围无效。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the command or sent an invalid reply.
    /// <para>设备拒绝命令或发送了无效回复。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ended before the declared length.
    /// <para>流在声明长度之前结束。</para></exception>
    /// <exception cref="TimeoutException">An acknowledgement timed out. <para>确认超时。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task FlashImageAsync(HisiSebootImage image, Stream content, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(content));
        }

        ValidateRange(image.Address, image.Length);
        var header = HisiSebootYmodem.EncodeHeader(0, image.FileName, image.Length);
        cancellationToken.ThrowIfCancellationRequested();
        await RunAsync(token => FlashCoreAsync(image, header, content, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes one image read from a file path with the flash download command.
    /// <para>从文件路径读取镜像并使用闪存下载命令写入。</para>
    /// </summary>
    /// <param name="image">File name, address, erase size, length and layout. <para>文件名、地址、擦除大小、长度与布局。</para></param>
    /// <param name="path">The image file path; opened read-only and shared for reading.
    /// <para>镜像文件路径；以只读、共享读方式打开。</para></param>
    /// <param name="confirmed">Explicit authorization for this flash write; when false no transport byte is sent.
    /// <para>本次闪存写入的明确授权；为 false 时不发送任何传输字节。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the final acknowledgement. <para>最终确认后完成的任务。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank. <para><paramref name="path"/> 为空白。</para></exception>
    public async Task FlashImageAsync(HisiSebootImage image, string path, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireConfirmed(confirmed);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(image);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The flash image file does not exist.", path);
        }

        ValidateRange(image.Address, image.Length);
        var header = HisiSebootYmodem.EncodeHeader(0, image.FileName, image.Length);
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });
        await RunAsync(token => FlashCoreAsync(image, header, stream, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Erases the whole flash through the flash download command with erase size <c>0xFFFFFFFF</c>.
    /// <para>使用擦除大小 <c>0xFFFFFFFF</c> 的闪存下载命令擦除整片闪存。</para>
    /// </summary>
    /// <param name="confirmed">Explicit authorization for this erase; when false no transport byte is sent.
    /// <para>本次擦除的明确授权；为 false 时不发送任何传输字节。</para></param>
    /// <param name="cancellationToken">Cancels the erase. <para>取消擦除。</para></param>
    /// <returns>A task completing after the acknowledgement. <para>确认后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, busy, disposed or faulted session.
    /// <para>缺少确认、正忙、已释放或会话已失效。</para></exception>
    /// <exception cref="InvalidDataException">The device rejected the erase or sent an invalid reply.
    /// <para>设备拒绝擦除或发送了无效回复。</para></exception>
    /// <exception cref="TimeoutException">The acknowledgement timed out. <para>确认超时。</para></exception>
    public async Task EraseAllAsync(bool confirmed, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireConfirmed(confirmed);
        var command = HisiSebootFrames.FlashDownload(_options.StartFlag, 0, 0, uint.MaxValue);
        await RunAsync(token => EraseAllCoreAsync(command, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads device memory through the upload command into a caller-provided stream.
    /// <para>通过回传命令把设备内存读入调用方提供的流。</para>
    /// </summary>
    /// <param name="address">The source address. <para>源地址。</para></param>
    /// <param name="length">The byte count; 1 through the configured transfer limit.
    /// <para>字节数；范围 1 至配置的传输上限。</para></param>
    /// <param name="destination">Writable stream receiving the bytes from position zero; left open.
    /// <para>从位置零接收字节的可写流；不由会话关闭。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>A task completing after the final acknowledgement. <para>最终确认后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is null.
    /// <para><paramref name="destination"/> 为空。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is not writable.
    /// <para><paramref name="destination"/> 不可写。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The length or range is invalid.
    /// <para>长度或范围无效。</para></exception>
    /// <exception cref="InvalidDataException">The device protocol flow or declared size was invalid.
    /// <para>设备协议流程或声明大小无效。</para></exception>
    /// <exception cref="TimeoutException">An acknowledgement or packet timed out. <para>确认或数据包超时。</para></exception>
    public async Task ReadMemoryAsync(uint address, uint length, Stream destination,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The destination stream must be writable.", nameof(destination));
        }

        ValidateRange(address, length);
        cancellationToken.ThrowIfCancellationRequested();
        await RunAsync(token => ReadMemoryCoreAsync(address, length, destination, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Reads device memory through the upload command into a new array.
    /// <para>通过回传命令把设备内存读入新数组。</para>
    /// </summary>
    /// <param name="address">The source address. <para>源地址。</para></param>
    /// <param name="length">The byte count; 1 through the configured transfer limit.
    /// <para>字节数；范围 1 至配置的传输上限。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>The received bytes. <para>收到的字节。</para></returns>
    public async Task<byte[]> ReadMemoryAsync(uint address, uint length, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateRange(address, length);
        cancellationToken.ThrowIfCancellationRequested();
        using var buffer = new MemoryStream((int)length);
        await RunAsync(token => ReadMemoryCoreAsync(address, length, buffer, token), cancellationToken)
            .ConfigureAwait(false);
        return buffer.ToArray();
    }

    /// <summary>
    /// Exports device memory through the upload command to a file using a same-directory temporary file and an
    /// atomic replacement.
    /// <para>通过回传命令把设备内存导出到文件，使用同目录临时文件并原子替换。</para>
    /// </summary>
    /// <param name="address">The source address. <para>源地址。</para></param>
    /// <param name="length">The byte count; 1 through the configured transfer limit.
    /// <para>字节数；范围 1 至配置的传输上限。</para></param>
    /// <param name="path">The destination file path; replaced only after a complete transfer.
    /// <para>目标文件路径；仅在完整传输后替换。</para></param>
    /// <param name="cancellationToken">Cancels the export. <para>取消导出。</para></param>
    /// <returns>A task completing after the final acknowledgement and replacement.
    /// <para>最终确认并完成替换后完成的任务。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank. <para><paramref name="path"/> 为空白。</para></exception>
    public async Task ExportMemoryAsync(uint address, uint length, string path,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ValidateRange(address, length);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(directory))
        {
            throw new ArgumentException("The export path must include a directory.", nameof(path));
        }

        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            }))
            {
                await ReadMemoryAsync(address, length, stream, cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }

            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>
    /// Reads an eFuse region and returns the device's text response.
    /// <para>读取 eFuse 区域并返回设备的文本响应。</para>
    /// </summary>
    /// <param name="startBit">The first eFuse bit. <para>起始 eFuse 位。</para></param>
    /// <param name="bitWidth">The number of bits to read. <para>要读取的位数。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>The UTF-8 text response with trailing NUL bytes removed and any leading acknowledgement frame stripped.
    /// <para>UTF-8 文本响应，已去除尾部 NUL 字节并剥离任何前导确认帧。</para></returns>
    /// <exception cref="InvalidDataException">The device rejected the command or the response was too large.
    /// <para>设备拒绝命令或响应过大。</para></exception>
    /// <exception cref="TimeoutException">The response timed out. <para>响应超时。</para></exception>
    public async Task<string> ReadEFuseAsync(ushort startBit, ushort bitWidth,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var command = HisiSebootFrames.ReadEfuse(_options.StartFlag, startBit, bitWidth);
        return await RunAsync(token => ReadEFuseCoreAsync(command, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Requests the device SHA-256 over a flash region and compares it with the expected digest.
    /// <para>请求设备计算闪存区域的 SHA-256 并与期望摘要比较。</para>
    /// </summary>
    /// <param name="address">The region address. <para>区域地址。</para></param>
    /// <param name="length">The region byte count; 1 through the configured transfer limit.
    /// <para>区域字节数；范围 1 至配置的传输上限。</para></param>
    /// <param name="expectedSha256">The 32-byte expected digest. <para>32 字节期望摘要。</para></param>
    /// <param name="cancellationToken">Cancels the exchange. <para>取消交互。</para></param>
    /// <returns>The device hash and whether it matches the expected digest.
    /// <para>设备计算的 hash 以及是否与期望摘要匹配。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="expectedSha256"/> is not 32 bytes.
    /// <para><paramref name="expectedSha256"/> 不是 32 字节。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The length or range is invalid.
    /// <para>长度或范围无效。</para></exception>
    public async Task<HisiSebootHashCheck> CheckHashAsync(uint address, uint length,
        ReadOnlyMemory<byte> expectedSha256, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (expectedSha256.Length != 32)
        {
            throw new ArgumentException("A HiSilicon SEBOOT hash check requires a 32-byte SHA-256 digest.",
                nameof(expectedSha256));
        }

        ValidateRange(address, length);
        var expected = expectedSha256.ToArray();
        var command = HisiSebootFrames.CheckHashRequest(_options.StartFlag, address, length);
        return await RunAsync(token => CheckHashCoreAsync(command, expected, token), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Locks the flash through the lock command.
    /// <para>通过锁定命令锁定闪存。</para>
    /// </summary>
    /// <param name="parameter">The lock parameter word. <para>锁定参数字。</para></param>
    /// <param name="confirmed">Explicit authorization for this persistent operation; when false no transport byte is sent.
    /// <para>本次持久操作的明确授权；为 false 时不发送任何传输字节。</para></param>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <returns>A task completing after the acknowledgement. <para>确认后完成的任务。</para></returns>
    public async Task LockFlashAsync(ushort parameter, bool confirmed, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireConfirmed(confirmed);
        var command = HisiSebootFrames.Lock(_options.StartFlag, parameter);
        await RunAsync(token => LockCoreAsync(command, token), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Resets the device and marks the session faulted because the target restarts.
    /// <para>复位设备并因目标重启而将会话标记为失效。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the command. <para>取消命令。</para></param>
    /// <returns>A task completing after the acknowledgement. <para>确认后完成的任务。</para></returns>
    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var command = HisiSebootFrames.Reset(_options.StartFlag);
        await RunAsync(token => ResetCoreAsync(command, token), cancellationToken, faultedAfterSuccess: true)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Switches the device into or out of DFU mode and marks the session faulted because the link changes mode.
    /// <para>将设备切换到 DFU 模式或从中退出，并因链路改变模式而将会话标记为失效。</para>
    /// </summary>
    /// <param name="flag">The mode flag: <c>0</c> enters DFU, <c>1</c> leaves DFU.
    /// <para>模式标志：<c>0</c> 进入 DFU，<c>1</c> 退出 DFU。</para></param>
    /// <param name="cancellationToken">Cancels the write. <para>取消写入。</para></param>
    /// <returns>A task completing after the frame is written. <para>帧写出后完成的任务。</para></returns>
    public async Task SwitchToDfuAsync(ushort flag = 0, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var command = HisiSebootFrames.SwitchDfu(_options.StartFlag, flag);
        await RunAsync(token => SwitchToDfuCoreAsync(command, token), cancellationToken, faultedAfterSuccess: true)
            .ConfigureAwait(false);
    }

    /// <summary>Invalidates this session without closing the caller-owned transport.
    /// <para>使会话失效，不关闭调用方所有的传输。</para></summary>
    public void Dispose() => _disposed = true;

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken,
        bool faultedAfterSuccess = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException("Another HiSilicon SEBOOT operation is in progress.");
        }

        try
        {
            if (_faulted)
            {
                throw new InvalidOperationException("The HiSilicon SEBOOT session failed. Open a new session.");
            }

            _faulted = true;
            var result = await operation(cancellationToken).ConfigureAwait(false);
            if (!faultedAfterSuccess)
            {
                _faulted = false;
            }

            return result;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken,
        bool faultedAfterSuccess = false)
        => await RunAsync<bool>(async token =>
        {
            await operation(token).ConfigureAwait(false);
            return true;
        }, cancellationToken, faultedAfterSuccess).ConfigureAwait(false);

    private static void RequireConfirmed(bool confirmed)
    {
        if (!confirmed)
        {
            throw ErrorCodeTag.Tag(
                new InvalidOperationException("HiSilicon SEBOOT writes and erases require explicit confirmation."),
                new ErrorCode("comm.hiseboot.unconfirmed"));
        }
    }

    private void ValidateRange(uint address, uint length)
    {
        if (length == 0 || length > (uint)_options.MaxTransferBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length,
                "The transfer length must be positive and within the configured limit.");
        }

        if ((ulong)address + length > 0x1_0000_0000UL)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length,
                "The transfer range overflows the 32-bit address space.");
        }
    }

    private async Task<HisiSebootHandshake> HandshakeCoreAsync(HisiSebootBootStage stage, byte[] frame,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < _options.HandshakeAttempts; attempt++)
        {
            await WriteAsync(frame, 0, frame.Length, cancellationToken).ConfigureAwait(false);
            var replies = 0;
            while (true)
            {
                var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
                if (reply is null)
                {
                    break;
                }

                CountReply(ref replies);
                if (reply.Value.Kind == ReplyKind.Control)
                {
                    if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.CrcRequest)
                    {
                        return new HisiSebootHandshake(stage, _options.BaudRate, _options.DataBits, _options.StopBits,
                            _options.Parity, _options.FlowControl, 0, 0);
                    }

                    continue;
                }

                if (reply.Value.Kind != ReplyKind.Frame)
                {
                    continue;
                }

                var frameReply = reply.Value.Frame!;
                if (frameReply.Type != HisiSebootFrameType.Acknowledge)
                {
                    continue;
                }

                var (result, errorCode) = RequireAcknowledge(frameReply);
                if (result == AckFailureResult)
                {
                    throw DeviceFailure("handshake", errorCode);
                }

                return new HisiSebootHandshake(stage, _options.BaudRate, _options.DataBits, _options.StopBits,
                    _options.Parity, _options.FlowControl, result, errorCode);
            }
        }

        throw Timeout("The HiSilicon SEBOOT handshake timed out.");
    }

    private async Task FlashCoreAsync(HisiSebootImage image, byte[] header, Stream content,
        CancellationToken cancellationToken)
    {
        var command = HisiSebootFrames.FlashDownload(_options.StartFlag, image.Address, image.Length, image.EraseSize,
            image.Type);
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        await WaitForDownloadReadyAsync(cancellationToken).ConfigureAwait(false);
        await SendYmodemPacketAsync(header, "image header", cancellationToken).ConfigureAwait(false);
        var packetSize = _options.PacketSize;
        var buffer = new byte[packetSize];
        long remaining = image.Length;
        var number = (byte)1;
        while (remaining > 0)
        {
            var chunk = (int)Math.Min(packetSize, remaining);
            await ReadExactAsync(content, buffer, chunk, cancellationToken).ConfigureAwait(false);
            var packet = HisiSebootYmodem.EncodeData(number, buffer.AsSpan(0, chunk), packetSize);
            await SendYmodemPacketAsync(packet, "image data", cancellationToken).ConfigureAwait(false);
            remaining -= chunk;
            number = unchecked((byte)(number + 1));
        }

        await SendEotAsync(cancellationToken).ConfigureAwait(false);
        var zeroHeader = HisiSebootYmodem.EncodeZeroHeader();
        await SendYmodemPacketAsync(zeroHeader, "end header", cancellationToken).ConfigureAwait(false);
        await WaitForAckFrameAsync(token => WriteAsync(zeroHeader, 0, zeroHeader.Length, token), "flash completion",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task EraseAllCoreAsync(byte[] command, CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        await WaitForAckFrameAsync(token => WriteAsync(command, 0, command.Length, token), "erase all",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ReadMemoryCoreAsync(uint address, uint length, Stream destination,
        CancellationToken cancellationToken)
    {
        var command = HisiSebootFrames.Upload(_options.StartFlag, address, length);
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        var timeouts = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++timeouts > _options.ReadyAttempts)
                {
                    throw Timeout("The HiSilicon SEBOOT upload command was not acknowledged.");
                }

                await WriteAsync(ControlPoll, 0, ControlPoll.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("upload");
                }

                continue;
            }

            if (reply.Value.Kind != ReplyKind.Frame)
            {
                continue;
            }

            var frame = reply.Value.Frame!;
            if (frame.Type != HisiSebootFrameType.Acknowledge)
            {
                continue;
            }

            var (result, errorCode) = RequireAcknowledge(frame);
            if (result == AckFailureResult)
            {
                throw DeviceFailure("upload", errorCode);
            }

            break;
        }

        await ReceiveUploadHeaderAsync(length, cancellationToken).ConfigureAwait(false);
        await WriteAsync(ControlAckRequest, 0, ControlAckRequest.Length, cancellationToken).ConfigureAwait(false);
        var received = await ReceiveUploadDataAsync(length, destination, cancellationToken).ConfigureAwait(false);
        if (received != length)
        {
            throw ErrorCodeTag.Tag(
                new InvalidDataException($"HiSilicon SEBOOT upload delivered {received} of {length} bytes."),
                new ErrorCode("comm.hiseboot.image_invalid"));
        }
    }

    private async Task ReceiveUploadHeaderAsync(uint length, CancellationToken cancellationToken)
    {
        var timeouts = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++timeouts > _options.ReadyAttempts)
                {
                    throw Timeout("The HiSilicon SEBOOT upload header timed out.");
                }

                await WriteAsync(ControlCrcRequest, 0, ControlCrcRequest.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("upload");
                }

                continue;
            }

            if (reply.Value.Kind == ReplyKind.InvalidYmodem)
            {
                if (++timeouts > _options.Retries)
                {
                    throw AckInvalid("The HiSilicon SEBOOT upload header was corrupted.");
                }

                await WriteAsync(ControlNak, 0, ControlNak.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (reply.Value.Kind != ReplyKind.YmodemPacket)
            {
                continue;
            }

            var packet = reply.Value.Packet!;
            if (!HisiSebootYmodem.TryParseHeaderBlock(packet.Data.Span, out var name, out var declaredSize) ||
                string.IsNullOrEmpty(name))
            {
                throw AckInvalid("The HiSilicon SEBOOT upload header was invalid.");
            }

            if (declaredSize != length)
            {
                throw ErrorCodeTag.Tag(
                    new InvalidDataException(
                        $"The HiSilicon SEBOOT upload header declared {declaredSize} bytes, expected {length}."),
                    new ErrorCode("comm.hiseboot.image_invalid"));
            }

            return;
        }
    }

    private async Task<long> ReceiveUploadDataAsync(uint length, Stream destination,
        CancellationToken cancellationToken)
    {
        long received = 0;
        var expected = (byte)1;
        var failures = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++failures > _options.ReadyAttempts)
                {
                    throw Timeout("The HiSilicon SEBOOT upload data timed out.");
                }

                await WriteAsync(ControlCrcRequest, 0, ControlCrcRequest.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                var control = (HisiSebootYmodemControl)reply.Value.Control;
                if (control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("upload");
                }

                if (control == HisiSebootYmodemControl.Eot)
                {
                    await CompleteUploadAsync(cancellationToken).ConfigureAwait(false);
                    return received;
                }

                continue;
            }

            if (reply.Value.Kind == ReplyKind.InvalidYmodem)
            {
                if (++failures > _options.Retries)
                {
                    throw AckInvalid("A HiSilicon SEBOOT upload data packet was repeatedly corrupted.");
                }

                await WriteAsync(ControlNak, 0, ControlNak.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (reply.Value.Kind != ReplyKind.YmodemPacket)
            {
                continue;
            }

            var packet = reply.Value.Packet!;
            if (packet.IsControl)
            {
                continue;
            }

            if (packet.Number == expected)
            {
                var remaining = (long)length - received;
                var count = (int)Math.Min(packet.Data.Length, Math.Max(0L, remaining));
                if (count > 0)
                {
                    await destination.WriteAsync(packet.Data[..count], cancellationToken).ConfigureAwait(false);
                    received += count;
                }

                await WriteAsync(ControlAck, 0, ControlAck.Length, cancellationToken).ConfigureAwait(false);
                expected = unchecked((byte)(expected + 1));
                failures = 0;
                replies = 0;
                continue;
            }

            if (packet.Number == unchecked((byte)(expected - 1)))
            {
                await WriteAsync(ControlAck, 0, ControlAck.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (++failures > _options.Retries)
            {
                throw AckInvalid("A HiSilicon SEBOOT upload packet had an unexpected sequence number.");
            }

            await WriteAsync(ControlNak, 0, ControlNak.Length, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CompleteUploadAsync(CancellationToken cancellationToken)
    {
        await WriteAsync(ControlCrcRequest, 0, ControlCrcRequest.Length, cancellationToken).ConfigureAwait(false);
        var failures = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++failures > _options.Retries)
                {
                    throw Timeout("The HiSilicon SEBOOT upload completion timed out.");
                }

                await WriteAsync(ControlCrcRequest, 0, ControlCrcRequest.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("upload");
                }

                continue;
            }

            if (reply.Value.Kind == ReplyKind.InvalidYmodem)
            {
                if (++failures > _options.Retries)
                {
                    throw AckInvalid("The HiSilicon SEBOOT upload end header was corrupted.");
                }

                await WriteAsync(ControlNak, 0, ControlNak.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (reply.Value.Kind == ReplyKind.Frame)
            {
                var frame = reply.Value.Frame!;
                if (frame.Type == HisiSebootFrameType.Acknowledge)
                {
                    var (result, errorCode) = RequireAcknowledge(frame);
                    if (result == AckFailureResult)
                    {
                        throw DeviceFailure("upload", errorCode);
                    }
                }

                continue;
            }

            if (reply.Value.Kind == ReplyKind.YmodemPacket)
            {
                var endHeader = reply.Value.Packet!;
                if (!IsZeroEndHeader(endHeader))
                {
                    throw AckInvalid(
                        "The HiSilicon SEBOOT upload end header was not an all-zero 133-byte SOH packet.");
                }

                await WriteAsync(ControlAck, 0, ControlAck.Length, cancellationToken).ConfigureAwait(false);
                break;
            }
        }

        await WaitForAckFrameAsync(null, "upload", cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ReadEFuseCoreAsync(byte[] command, CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        var collected = new List<byte>();
        var first = true;
        while (true)
        {
            if (_receive.Count == 0)
            {
                var timeout = first ? _options.TimeoutMs : Math.Min(_options.TimeoutMs, IdleTextTimeoutMs);
                if (await FillAsync(timeout, cancellationToken).ConfigureAwait(false) == 0)
                {
                    if (first)
                    {
                        throw Timeout("The HiSilicon SEBOOT eFuse read response timed out.");
                    }

                    break;
                }
            }

            first = false;
            if (collected.Count + _receive.Count > MaxTextResponseBytes)
            {
                throw ErrorCodeTag.Tag(
                    new InvalidDataException("The HiSilicon SEBOOT eFuse response exceeded the bounded buffer."),
                    new ErrorCode("comm.hiseboot.image_invalid"));
            }

            collected.AddRange(_receive.Span.ToArray());
            _receive.Consume(_receive.Count);
        }

        var raw = collected.ToArray();
        var offset = 0;
        while (raw.Length - offset >= 4)
        {
            if (HisiSebootFrameCodec.Parse(raw.AsSpan(offset), out var frame, out var consumed) !=
                HisiSebootFrameCodec.ParseStatus.Success)
            {
                break;
            }

            if (frame!.Type != HisiSebootFrameType.Acknowledge)
            {
                break;
            }

            var (result, errorCode) = RequireAcknowledge(frame);
            if (result == AckFailureResult)
            {
                throw DeviceFailure("eFuse read", errorCode);
            }

            offset += consumed;
        }

        return Encoding.UTF8.GetString(raw, offset, raw.Length - offset).TrimEnd('\0');
    }

    private async Task<HisiSebootHashCheck> CheckHashCoreAsync(byte[] command, byte[] expected,
        CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        var timeouts = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++timeouts > _options.ReadyAttempts)
                {
                    throw Timeout("The HiSilicon SEBOOT hash check response timed out.");
                }

                await WriteAsync(ControlPoll, 0, ControlPoll.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("hash check");
                }

                continue;
            }

            if (reply.Value.Kind != ReplyKind.Frame)
            {
                continue;
            }

            var frame = reply.Value.Frame!;
            if (frame.Type == HisiSebootFrameType.Acknowledge)
            {
                var (result, errorCode) = RequireAcknowledge(frame);
                if (result == AckFailureResult)
                {
                    throw DeviceFailure("hash check", errorCode);
                }

                continue;
            }

            if (!HisiSebootFrames.TryReadHashResult(frame, out var hash))
            {
                throw AckInvalid($"Unexpected HiSilicon SEBOOT hash check frame type 0x{(byte)frame.Type:X2}.");
            }

            var matches = hash.AsSpan().SequenceEqual(expected);
            return new HisiSebootHashCheck(hash, matches);
        }
    }

    private async Task LockCoreAsync(byte[] command, CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        await WaitForAckFrameAsync(token => WriteAsync(command, 0, command.Length, token), "flash lock",
            cancellationToken).ConfigureAwait(false);
    }

    private async Task ResetCoreAsync(byte[] command, CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
        await WaitForAckFrameAsync(token => WriteAsync(command, 0, command.Length, token), "reset", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task SwitchToDfuCoreAsync(byte[] command, CancellationToken cancellationToken)
    {
        await WriteAsync(command, 0, command.Length, cancellationToken).ConfigureAwait(false);
    }

    private async Task WaitForDownloadReadyAsync(CancellationToken cancellationToken)
    {
        var timeouts = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (++timeouts > _options.ReadyAttempts)
                {
                    throw Timeout("The HiSilicon SEBOOT download start request timed out.");
                }

                await WriteAsync(ControlPoll, 0, ControlPoll.Length, cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                var control = (HisiSebootYmodemControl)reply.Value.Control;
                if (control == HisiSebootYmodemControl.CrcRequest)
                {
                    return;
                }

                if (control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled("download start");
                }

                continue;
            }

            if (reply.Value.Kind != ReplyKind.Frame)
            {
                continue;
            }

            var frame = reply.Value.Frame!;
            if (frame.Type != HisiSebootFrameType.Acknowledge)
            {
                continue;
            }

            var (result, errorCode) = RequireAcknowledge(frame);
            if (result == AckFailureResult)
            {
                throw DeviceFailure("download", errorCode);
            }
        }
    }

    private async Task SendYmodemPacketAsync(byte[] packet, string what, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            await WriteAsync(packet, 0, packet.Length, cancellationToken).ConfigureAwait(false);
            var response = await WaitForYmodemResponseAsync(cancellationToken).ConfigureAwait(false);
            if (response == HisiSebootYmodemControl.Ack)
            {
                return;
            }

            if (response == HisiSebootYmodemControl.Can)
            {
                throw DeviceCanceled(what);
            }

            if (attempt >= _options.Retries)
            {
                if (response is null)
                {
                    throw Timeout($"The HiSilicon SEBOOT {what} acknowledgement timed out.");
                }

                throw AckInvalid(
                    $"The HiSilicon SEBOOT {what} was answered with 0x{(byte)response.Value:X2} instead of ACK.");
            }

            if (response is not null and not HisiSebootYmodemControl.CrcRequest and not HisiSebootYmodemControl.Nak)
            {
                continue;
            }
        }
    }

    private async Task SendEotAsync(CancellationToken cancellationToken)
    {
        var eot = HisiSebootYmodem.EncodeEot();
        var attempt = 0;
        var replies = 0;
        await WriteAsync(eot, 0, eot.Length, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            var response = await WaitForYmodemResponseAsync(cancellationToken).ConfigureAwait(false);
            if (response is not null)
            {
                CountReply(ref replies);
            }

            if (response == HisiSebootYmodemControl.CrcRequest)
            {
                return;
            }

            if (response == HisiSebootYmodemControl.Can)
            {
                throw DeviceCanceled("end of transfer");
            }

            if (response == HisiSebootYmodemControl.Ack)
            {
                if (++attempt > _options.Retries)
                {
                    throw AckInvalid(
                        "The HiSilicon SEBOOT end-of-transfer was answered with ACK without a CRC request.");
                }

                continue;
            }

            if (attempt >= _options.Retries)
            {
                if (response is null)
                {
                    throw Timeout("The HiSilicon SEBOOT end-of-transfer acknowledgement timed out.");
                }

                throw AckInvalid(
                    $"The HiSilicon SEBOOT end-of-transfer was answered with 0x{(byte)response.Value:X2} instead of C.");
            }

            attempt++;
            await WriteAsync(eot, 0, eot.Length, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<HisiSebootYmodemControl?> WaitForYmodemResponseAsync(CancellationToken cancellationToken)
    {
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                return null;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                return (HisiSebootYmodemControl)reply.Value.Control;
            }

            if (reply.Value.Kind == ReplyKind.Frame &&
                reply.Value.Frame!.Type == HisiSebootFrameType.Acknowledge)
            {
                var (result, errorCode) = RequireAcknowledge(reply.Value.Frame!);
                if (result == AckFailureResult)
                {
                    throw DeviceFailure("transfer", errorCode);
                }
            }
        }
    }

    private async Task WaitForAckFrameAsync(Func<CancellationToken, Task>? resend, string operation,
        CancellationToken cancellationToken)
    {
        var timeouts = 0;
        var replies = 0;
        while (true)
        {
            var reply = await ReadReplyAsync(_options.TimeoutMs, cancellationToken).ConfigureAwait(false);
            if (reply is null)
            {
                if (resend is null || ++timeouts > _options.Retries)
                {
                    throw Timeout($"The HiSilicon SEBOOT {operation} acknowledgement timed out.");
                }

                await resend(cancellationToken).ConfigureAwait(false);
                continue;
            }

            CountReply(ref replies);
            if (reply.Value.Kind == ReplyKind.Control)
            {
                if ((HisiSebootYmodemControl)reply.Value.Control == HisiSebootYmodemControl.Can)
                {
                    throw DeviceCanceled(operation);
                }

                continue;
            }

            if (reply.Value.Kind != ReplyKind.Frame)
            {
                continue;
            }

            var frame = reply.Value.Frame!;
            if (frame.Type != HisiSebootFrameType.Acknowledge)
            {
                continue;
            }

            var (result, errorCode) = RequireAcknowledge(frame);
            if (result == AckFailureResult)
            {
                throw DeviceFailure(operation, errorCode);
            }

            return;
        }
    }

    private static void CountReply(ref int replies)
    {
        if (++replies > MaxRepliesPerProgress)
        {
            throw ReplyBudgetExceeded();
        }
    }

    private static bool IsZeroEndHeader(HisiSebootYmodemPacket packet)
    {
        if (packet.Control != HisiSebootYmodemControl.Soh || packet.PacketSize != 128)
        {
            return false;
        }

        foreach (var value in packet.Data.Span)
        {
            if (value != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static InvalidDataException ReplyBudgetExceeded()
        => ErrorCodeTag.Tag(
            new InvalidDataException("The HiSilicon SEBOOT device sent too many unexpected replies."),
            new ErrorCode("comm.hiseboot.reply_budget"));

    private static async Task ReadExactAsync(Stream source, byte[] buffer, int count,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < count)
        {
            var read = await source.ReadAsync(buffer.AsMemory(offset, count - offset), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
            {
                throw ErrorCodeTag.Tag(
                    new EndOfStreamException("The image stream ended before its declared length."),
                    new ErrorCode("comm.hiseboot.image_invalid"));
            }

            offset += read;
        }
    }

    private async Task WriteAsync(byte[] data, int offset, int length, CancellationToken cancellationToken)
    {
        CheckActive(cancellationToken);
        long written;
        try
        {
            written = await _transport.WriteAsync(data, offset, length, _options.TimeoutMs, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (IOException error) when (ErrorCodeTag.Resolve(error) is null)
        {
            ErrorCodeTag.Tag(error, new ErrorCode("comm.hiseboot.write_failed"));
            throw;
        }

        CheckActive(cancellationToken);
        if (written != length)
        {
            throw ErrorCodeTag.Tag(
                new IOException($"HiSilicon SEBOOT wrote {written} of {length} bytes."),
                new ErrorCode("comm.hiseboot.write_failed"));
        }
    }

    private void CheckActive(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_transport.IsConnected)
        {
            throw new IOException("The HiSilicon SEBOOT transport is disconnected.");
        }
    }

    private async Task<int> FillAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        CheckActive(cancellationToken);
        try
        {
            return await _receive.FillAsync(_transport, timeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException error) when (ErrorCodeTag.Resolve(error) is null)
        {
            ErrorCodeTag.Tag(error, new ErrorCode("comm.hiseboot.transport"));
            throw;
        }
    }

    private async Task<Reply?> ReadReplyAsync(int timeoutMs, CancellationToken cancellationToken)
    {
        var noise = 0;
        while (true)
        {
            if (_receive.Count == 0)
            {
                if (await FillAsync(timeoutMs, cancellationToken).ConfigureAwait(false) == 0)
                {
                    return null;
                }
            }

            var status = TryParseReply(_receive.Span, out var reply, out var consumed, out var invalidSkip);
            if (status == HisiSebootFrameCodec.ParseStatus.Success)
            {
                _receive.Consume(consumed);
                return reply;
            }

            if (status == HisiSebootFrameCodec.ParseStatus.Incomplete)
            {
                if (_receive.IsFull)
                {
                    throw AckInvalid("The HiSilicon SEBOOT receive buffer filled without a complete frame.");
                }

                if (await FillAsync(timeoutMs, cancellationToken).ConfigureAwait(false) == 0)
                {
                    return null;
                }

                continue;
            }

            noise += invalidSkip;
            if (noise > MaxNoiseBytes)
            {
                throw AckInvalid("The HiSilicon SEBOOT link delivered too many unexpected bytes.");
            }

            _receive.Consume(Math.Max(1, invalidSkip));
        }
    }

    private static HisiSebootFrameCodec.ParseStatus TryParseReply(ReadOnlySpan<byte> span, out Reply? reply,
        out int consumed, out int invalidSkip)
    {
        reply = null;
        consumed = 0;
        invalidSkip = 0;
        if (span.IsEmpty)
        {
            return HisiSebootFrameCodec.ParseStatus.Incomplete;
        }

        var first = span[0];
        if (first is 0xEF or 0xC8)
        {
            var frameStatus = HisiSebootFrameCodec.Parse(span, out var frame, out var frameConsumed);
            if (frameStatus == HisiSebootFrameCodec.ParseStatus.Success)
            {
                reply = new Reply(ReplyKind.Frame, frame, null, 0);
                consumed = frameConsumed;
                return HisiSebootFrameCodec.ParseStatus.Success;
            }

            if (frameStatus == HisiSebootFrameCodec.ParseStatus.Incomplete)
            {
                return HisiSebootFrameCodec.ParseStatus.Incomplete;
            }

            invalidSkip = 1;
            return HisiSebootFrameCodec.ParseStatus.Invalid;
        }

        if (HisiSebootYmodem.GetDataLength(first) > 0)
        {
            var ymodemStatus = HisiSebootYmodem.Parse(span, out var packet, out var ymodemConsumed);
            if (ymodemStatus == HisiSebootYmodem.HisiSebootYmodemParseStatus.Success)
            {
                reply = new Reply(ReplyKind.YmodemPacket, null, packet, 0);
                consumed = ymodemConsumed;
                return HisiSebootFrameCodec.ParseStatus.Success;
            }

            if (ymodemStatus == HisiSebootYmodem.HisiSebootYmodemParseStatus.Incomplete)
            {
                return HisiSebootFrameCodec.ParseStatus.Incomplete;
            }

            reply = new Reply(ReplyKind.InvalidYmodem, null, null, 0);
            consumed = Math.Max(1, ymodemConsumed);
            return HisiSebootFrameCodec.ParseStatus.Success;
        }

        if (HisiSebootYmodem.IsControlByte(first))
        {
            reply = new Reply(ReplyKind.Control, null, null, first);
            consumed = 1;
            return HisiSebootFrameCodec.ParseStatus.Success;
        }

        invalidSkip = 1;
        return HisiSebootFrameCodec.ParseStatus.Invalid;
    }

    private static (byte Result, byte ErrorCode) RequireAcknowledge(HisiSebootFrame frame)
    {
        if (!HisiSebootFrames.TryReadAcknowledge(frame, out var result, out var errorCode))
        {
            throw AckInvalid($"Invalid HiSilicon SEBOOT acknowledgement frame type 0x{(byte)frame.Type:X2}.");
        }

        return (result, errorCode);
    }

    private static InvalidDataException AckInvalid(string message)
        => ErrorCodeTag.Tag(new InvalidDataException(message), new ErrorCode("comm.hiseboot.ack_invalid"));

    private static InvalidDataException DeviceFailure(string operation, byte errorCode)
        => ErrorCodeTag.Tag(
            new InvalidDataException(
                $"The HiSilicon SEBOOT device rejected the {operation} with error code 0x{errorCode:X2}."),
            new ErrorCode("comm.hiseboot.device_failed"));

    private static InvalidDataException DeviceCanceled(string operation)
        => ErrorCodeTag.Tag(
            new InvalidDataException($"The HiSilicon SEBOOT device cancelled the {operation}."),
            new ErrorCode("comm.hiseboot.device_canceled"));

    private static TimeoutException Timeout(string message)
        => ErrorCodeTag.Tag(new TimeoutException(message), new ErrorCode("comm.hiseboot.timeout"));

    private enum ReplyKind
    {
        Frame,
        Control,
        YmodemPacket,
        InvalidYmodem,
    }

    private readonly record struct Reply(ReplyKind Kind, HisiSebootFrame? Frame, HisiSebootYmodemPacket? Packet,
        byte Control);

    private sealed class ReceiveBuffer(int capacity)
    {
        private readonly byte[] _buffer = new byte[capacity];
        private int _start;
        private int _count;

        public int Count => _count;

        public bool IsFull => _count == _buffer.Length;

        public ReadOnlySpan<byte> Span => _buffer.AsSpan(_start, _count);

        public void Consume(int count)
        {
            if (count < 0 || count > _count)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            _start += count;
            _count -= count;
            if (_count == 0)
            {
                _start = 0;
            }
        }

        public async Task<int> FillAsync(ICommTransport transport, int timeoutMs, CancellationToken cancellationToken)
        {
            if (_start > 0 && _start + _count == _buffer.Length)
            {
                Array.Copy(_buffer, _start, _buffer, 0, _count);
                _start = 0;
            }

            var free = _buffer.Length - _start - _count;
            if (free == 0)
            {
                throw AckInvalid("The HiSilicon SEBOOT receive buffer is full.");
            }

            int read;
            try
            {
                read = await transport.ReadAsync(_buffer, _start + _count, free, timeoutMs, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                read = 0;
            }

            if (read < 0 || read > free)
            {
                throw AckInvalid("The transport reported an invalid read length.");
            }

            _count += read;
            return read;
        }
    }
}