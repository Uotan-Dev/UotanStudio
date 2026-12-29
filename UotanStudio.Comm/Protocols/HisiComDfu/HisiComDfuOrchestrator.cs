using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

/// <summary>
/// Protocol-layer orchestrator for the HiSilicon COM→DFU two-stage burn: writes the loader over the already opened
/// SEBOOT session, sends the switch-to-DFU frame, then writes the remaining images over a DFU session and treats the
/// handoff as a hard boundary.
/// <para>海思 COM→DFU 两阶段烧写的协议层编排器：在已打开的 SEBOOT 会话上写入 loader，发送切换 DFU 帧，随后在 DFU
/// 会话上写入剩余镜像，并把交接视为不可越过的边界。</para>
/// </summary>
/// <remarks>
/// The orchestrator is a pure protocol layer and never re-enumerates USB devices. Callers supply either an already
/// opened <see cref="DfuDeviceSession"/> to <see cref="WriteDfuImagesAsync"/> or a connector delegate that opens the
/// DFU session after the device re-appears in DFU mode. A loader failure or cancellation never sends the switch frame,
/// and a switch failure or cancellation never invokes the DFU connector. Every write and erase requires explicit
/// confirmation; an unconfirmed call performs no device I/O. HID DFU is outside this layer.
/// <para>本编排器是纯协议层，绝不自动重枚举 USB 设备。调用方可向 <see cref="WriteDfuImagesAsync"/> 提供已打开的
/// <see cref="DfuDeviceSession"/>，或提供在设备以 DFU 模式重新出现后打开 DFU 会话的连接委托。loader 失败或取消绝不会
/// 发送切换帧；切换失败或取消绝不会调用 DFU 连接委托。所有写入与擦除都要求明确确认；未确认调用不产生任何设备 I/O。
/// HID DFU 不在本层范围内。</para>
/// </remarks>
public sealed class HisiComDfuOrchestrator
{
    private readonly HisiSebootSession _sebootSession;
    private readonly Func<CancellationToken, Task<DfuDeviceSession>>? _openDfuSession;
    private readonly HisiDfuOptions _dfuOptions;

    /// <summary>
    /// Creates an orchestrator over an opened SEBOOT session.
    /// <para>在已打开的 SEBOOT 会话上创建编排器。</para>
    /// </summary>
    /// <param name="sebootSession">The opened SEBOOT session used for the loader and the switch frame; borrowed and
    /// never disposed. <para>用于写入 loader 与切换帧的已打开 SEBOOT 会话；借用且绝不释放。</para></param>
    /// <param name="openDfuSession">Optional connector invoked after the switch to obtain a newly opened DFU session,
    /// or <see langword="null"/> when the caller drives the DFU phase through <see cref="WriteDfuImagesAsync"/>.
    /// <para>可选连接委托，在切换后调用以取得新打开的 DFU 会话；调用方经 <see cref="WriteDfuImagesAsync"/> 驱动
    /// DFU 阶段时为空。</para></param>
    /// <param name="dfuOptions">Options for DFU image writes, or <see langword="null"/> for defaults.
    /// <para>DFU 镜像写入选项；默认值时为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="sebootSession"/> is <see langword="null"/>.
    /// <para><paramref name="sebootSession"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A DFU option is outside its supported range.
    /// <para>某个 DFU 选项超出受支持范围。</para></exception>
    public HisiComDfuOrchestrator(HisiSebootSession sebootSession,
        Func<CancellationToken, Task<DfuDeviceSession>>? openDfuSession = null, HisiDfuOptions? dfuOptions = null)
    {
        ArgumentNullException.ThrowIfNull(sebootSession);
        _sebootSession = sebootSession;
        _openDfuSession = openDfuSession;
        _dfuOptions = dfuOptions ?? new HisiDfuOptions();
        if (!Enum.IsDefined(_dfuOptions.StartFlag))
        {
            throw new ArgumentOutOfRangeException(nameof(dfuOptions), _dfuOptions.StartFlag,
                "The SEBOOT start marker is not defined.");
        }

        if (_dfuOptions.MaxImageBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dfuOptions), _dfuOptions.MaxImageBytes,
                "The maximum image size must be positive.");
        }
    }

    /// <summary>
    /// Writes the loader over SEBOOT and then sends the switch-to-DFU frame, returning only after the handoff frame
    /// was accepted. A loader failure or cancellation propagates before the switch frame is written; a switch failure
    /// propagates after the loader was written and leaves the SEBOOT session faulted.
    /// <para>经 SEBOOT 写入 loader 后发送切换 DFU 帧，仅在交接帧写出后返回。loader 失败或取消在切换帧写出前传播；
    /// 切换失败在 loader 已写入后传播，并使 SEBOOT 会话失效。</para>
    /// This single-loader overload has no DFU images to inspect; callers continuing with a DFU phase must validate
    /// their images through <see cref="WriteDfuImagesAsync"/> or use the plan overload, which prechecks every image
    /// before any loader I/O.
    /// <para>此单 loader 重载没有可检查的 DFU 镜像；继续执行 DFU 阶段的调用方必须经 <see cref="WriteDfuImagesAsync"/>
    /// 校验镜像，或使用会在任何 loader I/O 之前预检全部镜像的计划重载。</para>
    /// </summary>
    /// <param name="loader">The loader image and content source. <para>loader 镜像及其内容来源。</para></param>
    /// <param name="confirmed">Explicit authorization for the loader write and the switch; when false no device I/O
    /// occurs. <para>loader 写入与切换的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="switchFlag">The switch frame mode flag: <c>0</c> enters DFU. <para>切换帧模式标志：<c>0</c> 进入 DFU。</para></param>
    /// <param name="cancellationToken">Cancels between the loader write and the switch, or during either.
    /// <para>在 loader 写入与切换之间或任一步骤期间取消。</para></param>
    /// <returns>The handoff outcome identifying the written loader and switch flag.
    /// <para>标识已写入 loader 与切换标志的交接结果。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation. <para>缺少确认。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="loader"/> is <see langword="null"/>.
    /// <para><paramref name="loader"/> 为空。</para></exception>
    /// <exception cref="EndOfStreamException">The loader content is shorter than the declared image length.
    /// <para>loader 内容短于声明的镜像长度。</para></exception>
    /// <exception cref="InvalidDataException">The SEBOOT device rejected the loader.
    /// <para>SEBOOT 设备拒绝 loader。</para></exception>
    /// <exception cref="IOException">The link failed while writing the loader or the switch frame.
    /// <para>写入 loader 或切换帧时链路失败。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task<HisiComDfuHandoffResult> WriteLoaderAndSwitchToDfuAsync(HisiComDfuImage loader, bool confirmed,
        ushort switchFlag = 0, CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(loader);
        HisiDfuValidation.ValidateImageMetadata(loader.Image);
        RequireContentLength(loader);
        return HandoffCoreAsync(loader, switchFlag, cancellationToken);
    }

    /// <summary>
    /// Validates the complete plan, including every DFU image's block count and address range against
    /// <see cref="HisiComDfuPlan.DfuTransferSize"/>, then writes the loader and sends the switch-to-DFU frame. No DFU
    /// session is opened and no DFU image is written by this method; an invalid plan fails before any SEBOOT I/O.
    /// <para>校验完整计划，包括按 <see cref="HisiComDfuPlan.DfuTransferSize"/> 校验每个 DFU 镜像的块数与地址范围，随后
    /// 写入 loader 并发送切换 DFU 帧。本方法不打开 DFU 会话也不写 DFU 镜像；无效计划在任何 SEBOOT I/O 之前失败。</para>
    /// </summary>
    /// <param name="plan">The plan whose loader is written and whose DFU images are validated for the later phase.
    /// <para>要写入其 loader 并为其 DFU 镜像做后续阶段预检的计划。</para></param>
    /// <param name="confirmed">Explicit authorization for the loader write and the switch; when false no device I/O
    /// occurs. <para>loader 写入与切换的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels between the loader write and the switch, or during either.
    /// <para>在 loader 写入与切换之间或任一步骤期间取消。</para></param>
    /// <returns>The handoff outcome identifying the written loader and switch flag.
    /// <para>标识已写入 loader 与切换标志的交接结果。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, or DFU images without a declared
    /// <see cref="HisiComDfuPlan.DfuTransferSize"/>. <para>缺少确认，或存在 DFU 镜像但未声明
    /// <see cref="HisiComDfuPlan.DfuTransferSize"/>。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/>, its loader or an image is
    /// <see langword="null"/>. <para><paramref name="plan"/>、其 loader 或某个镜像为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">An image length, range or block count is invalid for the declared
    /// DFU transfer size. <para>镜像长度、范围或块数对声明的 DFU 传输大小无效。</para></exception>
    /// <exception cref="EndOfStreamException">Content is shorter than its declared image length.
    /// <para>内容短于声明的镜像长度。</para></exception>
    /// <exception cref="IOException">The link failed while writing the loader or the switch frame.
    /// <para>写入 loader 或切换帧时链路失败。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public Task<HisiComDfuHandoffResult> WriteLoaderAndSwitchToDfuAsync(HisiComDfuPlan plan, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(plan);
        ValidatePlan(plan, _dfuOptions.MaxImageBytes);
        return HandoffCoreAsync(plan.Loader, plan.SwitchFlag, cancellationToken);
    }

    /// <summary>
    /// Writes the supplied images in order over an already opened DFU session, without disposing that session.
    /// All image metadata and block counts are validated against the session's transfer size before the first byte is
    /// sent, so an invalid image list performs no DFU I/O.
    /// <para>在已打开的 DFU 会话上按顺序写入给定镜像，不释放该会话。所有镜像的元数据与块数都会在发送第一个字节之前
    /// 按会话传输大小校验，因此无效的镜像列表不会产生任何 DFU I/O。</para>
    /// </summary>
    /// <param name="dfuSession">The opened DFU session; borrowed and left open. <para>已打开的 DFU 会话；借用且保持打开。</para></param>
    /// <param name="images">Images to write in order after the handoff. <para>交接后按顺序写入的镜像。</para></param>
    /// <param name="confirmed">Explicit authorization for these DFU writes; when false no device I/O occurs.
    /// <para>这些 DFU 写入的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels between blocks and images. <para>在块与镜像之间取消。</para></param>
    /// <returns>The number of images and payload bytes written over DFU.
    /// <para>经 DFU 写入的镜像数量与负载字节数。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, another operation in progress, or a faulted
    /// session. <para>缺少确认、另一操作正在进行或会话已失效。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="dfuSession"/> or <paramref name="images"/> is
    /// <see langword="null"/>. <para><paramref name="dfuSession"/> 或 <paramref name="images"/> 为空。</para></exception>
    /// <exception cref="ArgumentException">The list contains a null image or a content source shorter than the declared
    /// image length. <para>列表包含空镜像，或内容来源短于声明的镜像长度。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">An image length, range or block count is invalid for the DFU
    /// session. <para>镜像长度、范围或块数对该 DFU 会话无效。</para></exception>
    /// <exception cref="EndOfStreamException">An image stream ended before its declared length.
    /// <para>镜像流在声明的长度之前结束。</para></exception>
    /// <exception cref="DfuProtocolException">The device reported an error or an unexpected DFU state.
    /// <para>设备上报错误或意外 DFU 状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task<HisiDfuPhaseResult> WriteDfuImagesAsync(DfuDeviceSession dfuSession,
        IReadOnlyList<HisiComDfuImage> images, bool confirmed, CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(dfuSession);
        ArgumentNullException.ThrowIfNull(images);
        var session = new HisiDfuSession(dfuSession, _dfuOptions);
        var validated = ValidateDfuImages(images, session.TransferSize, _dfuOptions.MaxImageBytes);
        cancellationToken.ThrowIfCancellationRequested();
        long bytesWritten = 0;
        var imagesWritten = 0;
        foreach (var image in validated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using (var stream = await image.OpenContentAsync(cancellationToken).ConfigureAwait(false))
            {
                EnsureContentLength(image, stream);
                await session.FlashImageAsync(image.Image, stream, confirmed: true, cancellationToken)
                    .ConfigureAwait(false);
            }

            bytesWritten += image.Image.Length;
            imagesWritten++;
        }

        return new HisiDfuPhaseResult { ImagesWritten = imagesWritten, BytesWritten = bytesWritten };
    }

    /// <summary>
    /// Runs the complete two-stage burn: loader and switch over SEBOOT, then all DFU images over a DFU session
    /// supplied by the configured connector. The orchestrator disposes the session returned by the connector. With no
    /// DFU images the connector is not invoked; with DFU images and no connector the call fails before any write.
    /// Every DFU image's block count and address range is prechecked against
    /// <see cref="HisiComDfuPlan.DfuTransferSize"/> before the loader is written or the switch is sent; the opened DFU
    /// session must negotiate at least that declared transfer size.
    /// <para>执行完整两阶段烧写：经 SEBOOT 写入 loader 并切换，随后在配置的连接委托提供的 DFU 会话上写入全部 DFU 镜像。
    /// 编排器释放连接委托返回的会话。没有 DFU 镜像时不调用连接委托；有 DFU 镜像但没有连接委托时在任何写入前失败。
    /// 每个 DFU 镜像的块数与地址范围都会在写入 loader 或发送切换帧之前按 <see cref="HisiComDfuPlan.DfuTransferSize"/>
    /// 预检；打开的 DFU 会话协商出的传输大小必须不小于该声明值。</para>
    /// </summary>
    /// <param name="plan">The ordered loader and DFU image plan; <see cref="HisiComDfuPlan.DfuTransferSize"/> is
    /// required when it contains DFU images. <para>有序的 loader 与 DFU 镜像计划；包含 DFU 镜像时必须提供
    /// <see cref="HisiComDfuPlan.DfuTransferSize"/>。</para></param>
    /// <param name="confirmed">Explicit authorization for every write and the switch; when false no device I/O occurs.
    /// <para>所有写入与切换的明确授权；为 false 时不产生任何设备 I/O。</para></param>
    /// <param name="cancellationToken">Cancels before or during either phase; cancellation after the switch stops before
    /// the DFU connector is invoked. <para>在任一阶段之前或期间取消；切换后的取消会在调用 DFU 连接委托前停止。</para></param>
    /// <returns>The handoff outcome and the DFU phase counts. <para>交接结果与 DFU 阶段计数。</para></returns>
    /// <exception cref="InvalidOperationException">Missing confirmation, DFU images without a declared transfer size
    /// or connector, a declared transfer size larger than the opened session's, or a connector that returned
    /// <see langword="null"/>. <para>缺少确认、存在 DFU 镜像但未声明传输大小或没有连接委托、声明传输大小大于已打开
    /// 会话的传输大小，或连接委托返回空。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/>, its loader or an image is <see langword="null"/>.
    /// <para><paramref name="plan"/>、其 loader 或某个镜像为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">An image length, range or block count is invalid.
    /// <para>镜像长度、范围或块数无效。</para></exception>
    /// <exception cref="EndOfStreamException">Content is shorter than its declared image length.
    /// <para>内容短于声明的镜像长度。</para></exception>
    /// <exception cref="DfuProtocolException">The DFU device reported an error or an unexpected state.
    /// <para>DFU 设备上报错误或意外状态。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested. <para>请求已取消。</para></exception>
    public async Task<HisiComDfuResult> ExecuteAsync(HisiComDfuPlan plan, bool confirmed,
        CancellationToken cancellationToken = default)
    {
        HisiDfuValidation.RequireConfirmed(confirmed);
        ArgumentNullException.ThrowIfNull(plan);
        ValidatePlan(plan, _dfuOptions.MaxImageBytes);
        var images = plan.Images;

        if (images.Count > 0 && _openDfuSession is null)
        {
            throw new InvalidOperationException(
                "The plan contains DFU images, but the orchestrator has no DFU session connector.");
        }

        var handoff = await HandoffCoreAsync(plan.Loader, plan.SwitchFlag, cancellationToken)
            .ConfigureAwait(false);
        if (images.Count == 0)
        {
            return new HisiComDfuResult
            {
                Handoff = handoff,
                DfuPhase = new HisiDfuPhaseResult { ImagesWritten = 0, BytesWritten = 0 },
                DfuSessionOpened = false,
            };
        }

        cancellationToken.ThrowIfCancellationRequested();
        var dfuSession = await _openDfuSession!(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The DFU session connector returned null.");
        try
        {
            var declaredTransferSize = plan.DfuTransferSize!.Value;
            if (dfuSession.TransferSize < declaredTransferSize)
            {
                throw new InvalidOperationException(
                    $"The opened DFU session negotiated a transfer size of {dfuSession.TransferSize} bytes, smaller than the plan's declared {declaredTransferSize} bytes.");
            }

            var phase = await WriteDfuImagesAsync(dfuSession, images, confirmed: true, cancellationToken)
                .ConfigureAwait(false);
            return new HisiComDfuResult { Handoff = handoff, DfuPhase = phase, DfuSessionOpened = true };
        }
        finally
        {
            await dfuSession.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<HisiComDfuHandoffResult> HandoffCoreAsync(HisiComDfuImage loader, ushort switchFlag,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using (var stream = await loader.OpenContentAsync(cancellationToken).ConfigureAwait(false))
        {
            EnsureContentLength(loader, stream);
            await _sebootSession.FlashImageAsync(loader.Image, stream, confirmed: true, cancellationToken)
                .ConfigureAwait(false);
        }

        await _sebootSession.SwitchToDfuAsync(switchFlag, cancellationToken).ConfigureAwait(false);
        return new HisiComDfuHandoffResult
        {
            Loader = loader.Image,
            LoaderWritten = true,
            SwitchSent = true,
            SwitchFlag = switchFlag,
        };
    }

    private static HisiComDfuImage[] ValidateDfuImages(IReadOnlyList<HisiComDfuImage> images, int transferSize,
        int maxImageBytes)
    {
        var validated = new HisiComDfuImage[images.Count];
        for (var index = 0; index < images.Count; index++)
        {
            var image = images[index];
            ArgumentNullException.ThrowIfNull(image);
            HisiDfuValidation.ValidateImageForTransfer(image.Image, transferSize, maxImageBytes);
            RequireContentLength(image);
            validated[index] = image;
        }

        return validated;
    }

    private static void ValidatePlan(HisiComDfuPlan plan, int maxImageBytes)
    {
        var loader = plan.Loader ?? throw new ArgumentNullException(nameof(plan), "The plan loader is null.");
        var images = plan.Images ?? throw new ArgumentNullException(nameof(plan), "The plan image list is null.");
        HisiDfuValidation.ValidateImageMetadata(loader.Image);
        RequireContentLength(loader);
        if (images.Count == 0)
        {
            return;
        }

        if (plan.DfuTransferSize is not int transferSize)
        {
            throw new InvalidOperationException(
                "The plan contains DFU images but does not declare DfuTransferSize, so block counts cannot be validated before the loader write and switch.");
        }

        foreach (var image in images)
        {
            ArgumentNullException.ThrowIfNull(image);
            HisiDfuValidation.ValidateImageForTransfer(image.Image, transferSize, maxImageBytes);
            RequireContentLength(image);
        }
    }

    private static void RequireContentLength(HisiComDfuImage image)
    {
        if (image.ContentLength < image.Image.Length)
        {
            throw new ArgumentException(
                $"The image content is {image.ContentLength} bytes, shorter than the declared {image.Image.Length} bytes.",
                nameof(image));
        }
    }

    private static void EnsureContentLength(HisiComDfuImage image, Stream stream)
    {
        if (stream.CanSeek && stream.Length < image.Image.Length)
        {
            throw ErrorCodeTag.Tag(
                new EndOfStreamException(
                    $"The image content is {stream.Length} bytes, shorter than the declared {image.Image.Length} bytes."),
                new ErrorCode(HisiDfuValidation.ImageInvalidErrorCode));
        }
    }
}