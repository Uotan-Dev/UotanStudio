using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

/// <summary>
/// Writes HiSilicon flash content over an opened USB DFU session using SEBOOT download frames, covering the DFU
/// phase of the COM→DFU burn sequence.
/// <para>在已打开的 USB DFU 会话上使用 SEBOOT 下载帧写入海思闪存内容，覆盖 COM→DFU 烧写序列的 DFU 阶段。</para>
/// </summary>
/// <remarks>
/// This session borrows the <see cref="DfuDeviceSession"/> and never disposes it. Writes and erases require explicit
/// confirmation before any byte reaches the device. A failed or cancelled write marks the session faulted; open a new
/// DFU session before talking to the device again. Response frames for read commands are not retrieved here because
/// they arrive over <c>DFU_UPLOAD</c>, which the caller can drive on the same <see cref="DfuDeviceSession"/>. HID DFU is
/// outside this layer.
/// <para>本会话借用 <see cref="DfuDeviceSession"/> 且绝不释放它。写入与擦除在任何字节到达设备之前都要求明确确认。
/// 失败或取消的写入会把会话标记为失效；请重新打开 DFU 会话后再与设备通信。读命令的响应帧经 <c>DFU_UPLOAD</c>
/// 到达，本会话不代为读取，调用方可在同一 <see cref="DfuDeviceSession"/> 上驱动。HID DFU 不在本层范围内。</para>
/// </remarks>
public sealed class HisiDfuSession
{
    private readonly DfuDeviceSession _session;
    private readonly HisiDfuOptions _options;
    private readonly HisiDfuTransfer _transfer;
    private int _busy;
    private volatile bool _faulted;

    /// <summary>
    /// Creates a session over an opened DFU session.
    /// <para>在已打开的 DFU 会话上创建会话。</para>
    /// </summary>
    /// <param name="session">The opened DFU session; borrowed and never disposed by this session.
    /// <para>已打开的 DFU 会话；本会话借用且绝不释放。</para></param>
    /// <param name="options">Tuning options, or <see langword="null"/> for defaults.
    /// <para>调优选项；默认值时为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is <see langword="null"/>.
    /// <para><paramref name="session"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">An option value is outside its supported range.
    /// <para>某个选项超出受支持范围。</para></exception>
    public HisiDfuSession(DfuDeviceSession session, HisiDfuOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        _options = options ?? new HisiDfuOptions();
        if (!Enum.IsDefined(_options.StartFlag))
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.StartFlag,
                "The SEBOOT start marker is not defined.");
        }

        if (_options.MaxImageBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options), _options.MaxImageBytes,
                "The maximum image size must be positive.");
        }

        _session = session;
        _transfer = new HisiDfuTransfer(session);
    }

    /// <summary>
    /// Gets the negotiated DFU transfer size in bytes used to pad command frames and split image payloads.
    /// <para>获取用于补零命令帧并切分镜像负载的协商 DFU 传输大小（字节）。</para>
    /// </summary>
    public int TransferSize => _session.TransferSize;

    /// <summary>
    /// Gets a value indicating whether the session must be replaced by a freshly opened DFU session before further use.
    /// <para>获取在进一步使用之前是否必须用重新打开的 DFU 会话替换本会话。</para>
    /// </summary>
    public bool IsFaulted => _faulted;

    /// <summary>
    /// Writes one flash image through a SEBOOT flash download frame followed by the image payload.
    /// <para>通过 SEBOOT 闪存下载帧及其后的镜像负载写入一个闪存镜像。</para>
    /// </summary>
    /// <param name="image">Flash address, erase size, length and layout; the file name is unused over DFU.
    /// <para>闪存地址、擦除大小、长度与布局；文件名在 DFU 上不使用。</para></param>
    /// <param name="content">Readable stream positioned at the first image byte; left open.
    /// <para>定位到镜像首字节的可读流；不被关闭。</para></param>
    /// <param name="confirmed">Explicit authorization for this flash write; when false no device I/O occurs.
    /// <para>本次闪存写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after manifestation finishes or reports <c>dfuMANIFEST-WAIT-RESET</c>.
    /// <para>生效完成或报告 <c>dfuMANIFEST-WAIT-RESET</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> or <paramref name="content"/> is
    /// <see langword="null"/>. <para><paramref name="image"/> 或 <paramref name="content"/> 为空。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="content"/> is not readable.
    /// <para><paramref name="content"/> 不可读。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The image range, length or block count is invalid.
    /// <para>镜像范围、长度或块数无效。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ended before the declared image length.
    /// <para>流在声明的镜像长度之前结束。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected DFU state.
    /// <para>设备上报错误或意外 DFU 状态。</para></exception>
    /// <exception cref="TimeoutException">A status poll or manifestation wait timed out.
    /// <para>状态轮询或生效等待超时。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task FlashImageAsync(HisiSebootImage image, Stream content, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(content);
        HisiDfuValidation.ValidateImageForTransfer(image, _session.TransferSize, _options.MaxImageBytes);
        if (!content.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(content));
        }

        var frame = HisiSebootFrames.FlashDownload(_options.StartFlag, image.Address, image.Length,
            image.EraseSize, image.Type);
        return RunAsync(token => _transfer.WriteImageAsync(frame, content, image.Length, confirmed: true,
            progress: null, token), cancellationToken);
    }

    /// <summary>
    /// Writes one flash image read from a file through a SEBOOT flash download frame.
    /// <para>从文件读取镜像并通过 SEBOOT 闪存下载帧写入一个闪存镜像。</para>
    /// </summary>
    /// <param name="image">Flash address, erase size, length and layout; the file name is unused over DFU.
    /// <para>闪存地址、擦除大小、长度与布局；文件名在 DFU 上不使用。</para></param>
    /// <param name="path">The image file path; opened read-only and shared for reading.
    /// <para>镜像文件路径；以只读、共享读方式打开。</para></param>
    /// <param name="confirmed">Explicit authorization for this flash write; when false no device I/O occurs.
    /// <para>本次闪存写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after manifestation finishes or reports <c>dfuMANIFEST-WAIT-RESET</c>.
    /// <para>生效完成或报告 <c>dfuMANIFEST-WAIT-RESET</c> 后完成的任务。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank. <para><paramref name="path"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file does not exist. <para>文件不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is shorter than the declared image length.
    /// <para>文件短于声明的镜像长度。</para></exception>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    public Task FlashImageAsync(HisiSebootImage image, string path, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        HisiDfuValidation.ValidateImageForTransfer(image, _session.TransferSize, _options.MaxImageBytes);
        return FlashFileCoreAsync(image, path, cancellationToken);
    }

    /// <summary>
    /// Writes an arbitrary SEBOOT image-download frame and its payload, covering OTP/eFuse (<c>0xC3</c>),
    /// factory (<c>0x78</c>), version (<c>0x69</c>) and NV (<c>0x4B</c>) downloads besides flash (<c>0xD2</c>).
    /// <para>写入任意 SEBOOT 镜像下载帧及其负载，除闪存（<c>0xD2</c>）外还覆盖 OTP/eFuse（<c>0xC3</c>）、出厂
    /// （<c>0x78</c>）、版本（<c>0x69</c>）与 NV（<c>0x4B</c>）下载。</para>
    /// </summary>
    /// <param name="encodedFrame">A complete valid SEBOOT download frame, at most the negotiated transfer size.
    /// <para>完整有效的 SEBOOT 下载帧，最多为协商的传输大小。</para></param>
    /// <param name="content">Readable stream positioned at the first image byte; left open.
    /// <para>定位到镜像首字节的可读流；不被关闭。</para></param>
    /// <param name="length">Exact image byte count following the frame. <para>帧之后的精确镜像字节数。</para></param>
    /// <param name="confirmed">Explicit authorization for this device write; when false no device I/O occurs.
    /// <para>本次设备写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="progress">Optional sink receiving cumulative payload bytes after each data block.
    /// <para>可选进度接收器，每发送一个数据块后接收累计负载字节数。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after manifestation finishes or reports <c>dfuMANIFEST-WAIT-RESET</c>.
    /// <para>生效完成或报告 <c>dfuMANIFEST-WAIT-RESET</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="encodedFrame"/> is not a valid image-download frame or
    /// <paramref name="content"/> is not readable. <para><paramref name="encodedFrame"/> 不是有效的镜像下载帧，或
    /// <paramref name="content"/> 不可读。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The frame does not fit the transfer size or the image length is
    /// out of range. <para>帧超出传输大小，或镜像长度超出范围。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ended before <paramref name="length"/> bytes.
    /// <para>流在 <paramref name="length"/> 字节之前结束。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected DFU state.
    /// <para>设备上报错误或意外 DFU 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task WriteImageAsync(ReadOnlyMemory<byte> encodedFrame, Stream content, long length, bool confirmed,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(content);
        HisiDfuValidation.ValidateImageLengthForTransfer(length, _session.TransferSize, _options.MaxImageBytes);
        HisiDfuValidation.ValidateDownloadFrame(encodedFrame.Span);
        if (!content.CanRead)
        {
            throw new ArgumentException("The image stream must be readable.", nameof(content));
        }

        return RunAsync(token => _transfer.WriteImageAsync(encodedFrame, content, length, confirmed: true,
            progress, token), cancellationToken);
    }

    /// <summary>
    /// Sends one SEBOOT command frame as a single zero-padded DFU block and waits for <c>dfuDNLOAD-IDLE</c>. The
    /// response to a read command such as check-hash (<c>0xB5</c>) or memory upload (<c>0xB4</c>) arrives over
    /// <c>DFU_UPLOAD</c> and is not read by this method.
    /// <para>把一条 SEBOOT 命令帧作为单个补零 DFU 块发送并等待 <c>dfuDNLOAD-IDLE</c>。校验 hash（<c>0xB5</c>）或
    /// 内存回传（<c>0xB4</c>）等读命令的响应经 <c>DFU_UPLOAD</c> 到达，本方法不读取。</para>
    /// </summary>
    /// <param name="type">The SEBOOT frame type. <para>SEBOOT 帧类型。</para></param>
    /// <param name="payload">Frame payload, at most 2048 bytes. <para>帧负载，最多 2048 字节。</para></param>
    /// <param name="confirmed">Explicit authorization for this device write; when false no device I/O occurs.
    /// <para>本次设备写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the command block reports <c>dfuDNLOAD-IDLE</c>.
    /// <para>命令块报告 <c>dfuDNLOAD-IDLE</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="type"/> is not defined or
    /// <paramref name="payload"/> exceeds 2048 bytes. <para><paramref name="type"/> 未定义或
    /// <paramref name="payload"/> 超过 2048 字节。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected DFU state.
    /// <para>设备上报错误或意外 DFU 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task SendCommandAsync(HisiSebootFrameType type, ReadOnlyMemory<byte> payload, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown HiSilicon SEBOOT frame type.");
        }

        var frame = HisiSebootFrameCodec.Encode(_options.StartFlag, type, payload.Span);
        return RunAsync(token => _transfer.SendFrameAsync(frame, confirmed: true, token), cancellationToken);
    }

    /// <summary>
    /// Erases the whole flash with the SEBOOT flash download command carrying erase size <c>0xFFFFFFFF</c>, sent as a
    /// single DFU block without a zero-length completion packet.
    /// <para>使用携带擦除大小 <c>0xFFFFFFFF</c> 的 SEBOOT 闪存下载命令擦除整片闪存，作为单个 DFU 块发送且不附带零长结束包。</para>
    /// </summary>
    /// <param name="confirmed">Explicit authorization for this erase; when false no device I/O occurs.
    /// <para>本次擦除的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>A task completing after the command block reports <c>dfuDNLOAD-IDLE</c>.
    /// <para>命令块报告 <c>dfuDNLOAD-IDLE</c> 后完成的任务。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected DFU state.
    /// <para>设备上报错误或意外 DFU 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task EraseAllAsync(bool confirmed, CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        var frame = HisiSebootFrames.FlashDownload(_options.StartFlag, 0, 0, uint.MaxValue);
        return RunAsync(token => _transfer.SendFrameAsync(frame, confirmed: true, token), cancellationToken);
    }

    private async Task FlashFileCoreAsync(HisiSebootImage image, string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The HiSilicon flash image file does not exist.", path);
        }

        await using var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });
        if (stream.Length < image.Length)
        {
            throw ErrorCodeTag.Tag(
                new InvalidDataException(
                    $"The image file is {stream.Length} bytes, shorter than the declared {image.Length} bytes."),
                new ErrorCode(HisiDfuValidation.ImageInvalidErrorCode));
        }

        await FlashImageAsync(image, stream, confirmed: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            throw new InvalidOperationException("Another HiSilicon DFU operation is in progress.");
        }

        try
        {
            if (_faulted)
            {
                throw new InvalidOperationException("The HiSilicon DFU session failed. Open a new DFU session.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            _faulted = true;
            await operation(cancellationToken).ConfigureAwait(false);
            _faulted = false;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }
}