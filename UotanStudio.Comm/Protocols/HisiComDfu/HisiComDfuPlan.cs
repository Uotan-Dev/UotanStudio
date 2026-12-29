using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Diagnostics;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

/// <summary>
/// One firmware image and its content source for a HiSilicon COM→DFU burn.
/// <para>海思 COM→DFU 烧写中的一个固件镜像及其内容来源。</para>
/// </summary>
public sealed class HisiComDfuImage
{
    private readonly Func<CancellationToken, ValueTask<Stream>> _openContent;

    private HisiComDfuImage(HisiSebootImage image, long contentLength,
        Func<CancellationToken, ValueTask<Stream>> openContent)
    {
        Image = image;
        ContentLength = contentLength;
        _openContent = openContent;
    }

    /// <summary>
    /// Gets the flash address, erase size, declared length and layout of the image. The file name is carried for
    /// parity with the SEBOOT session and is unused by the DFU transport.
    /// <para>获取镜像的闪存地址、擦除大小、声明长度与布局。文件名仅为与 SEBOOT 会话保持一致而携带，DFU 传输不使用。</para>
    /// </summary>
    public HisiSebootImage Image { get; }

    /// <summary>
    /// Gets the number of content bytes available from the source; never less than
    /// <see cref="HisiSebootImage.Length"/>. <para>获取内容来源可提供的字节数；始终不少于 <see cref="HisiSebootImage.Length"/>。</para>
    /// </summary>
    public long ContentLength { get; }

    /// <summary>
    /// Creates an image backed by an in-memory byte array that must match the declared image length exactly.
    /// <para>创建由内存字节数组支撑的镜像；数组长度必须与声明的镜像长度完全一致。</para>
    /// </summary>
    /// <param name="image">The image metadata. <para>镜像元数据。</para></param>
    /// <param name="content">The exact image bytes. <para>精确的镜像字节。</para></param>
    /// <returns>The image source. <para>镜像来源。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.
    /// <para><paramref name="image"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">The image length is zero or its range overflows the 32-bit address
    /// space. <para>镜像长度为零，或其范围溢出 32 位地址空间。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="content"/> length differs from the declared image length.
    /// <para><paramref name="content"/> 长度与声明的镜像长度不同。</para></exception>
    public static HisiComDfuImage FromBytes(HisiSebootImage image, ReadOnlyMemory<byte> content)
    {
        HisiDfuValidation.ValidateImageMetadata(image);
        if ((ulong)content.Length != image.Length)
        {
            throw new ArgumentException(
                $"The image content is {content.Length} bytes, but the declared image length is {image.Length} bytes.",
                nameof(content));
        }

        var bytes = content.ToArray();
        return new HisiComDfuImage(image, bytes.Length,
            _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));
    }

    /// <summary>
    /// Creates an image backed by a file. The file is opened read-only per operation and must contain at least the
    /// declared image length; bytes beyond that length are not sent.
    /// <para>创建由文件支撑的镜像。每次操作以只读方式打开文件，文件至少包含声明的镜像长度；超出该长度的字节不会发送。</para>
    /// </summary>
    /// <param name="image">The image metadata. <para>镜像元数据。</para></param>
    /// <param name="path">The image file path. <para>镜像文件路径。</para></param>
    /// <returns>The image source. <para>镜像来源。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> is <see langword="null"/>.
    /// <para><paramref name="image"/> 为空。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="path"/> is blank. <para><paramref name="path"/> 为空白。</para></exception>
    /// <exception cref="FileNotFoundException">The file does not exist. <para>文件不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file is shorter than the declared image length.
    /// <para>文件短于声明的镜像长度。</para></exception>
    public static HisiComDfuImage FromFile(HisiSebootImage image, string path)
    {
        HisiDfuValidation.ValidateImageMetadata(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The HiSilicon image file does not exist.", fullPath);
        }

        var length = new FileInfo(fullPath).Length;
        if (length < image.Length)
        {
            throw ErrorCodeTag.Tag(
                new InvalidDataException(
                    $"The image file is {length} bytes, shorter than the declared {image.Length} bytes."),
                new ErrorCode(HisiDfuValidation.ImageInvalidErrorCode));
        }

        return new HisiComDfuImage(image, length, cancellationToken => OpenFileAsync(fullPath, cancellationToken));
    }

    /// <summary>
    /// Creates an image backed by a caller-supplied stream factory. The orchestrator disposes each stream returned by
    /// the factory and reads at most the declared image length from it.
    /// <para>创建由调用方提供的流工厂支撑的镜像。编排器释放工厂返回的每个流，并最多读取声明的镜像长度。</para>
    /// </summary>
    /// <param name="image">The image metadata. <para>镜像元数据。</para></param>
    /// <param name="contentLength">The content bytes the factory can supply; must be at least the declared image length.
    /// <para>工厂可提供的字节数；必须不少于声明的镜像长度。</para></param>
    /// <param name="openContent">Factory producing a readable stream positioned at the first image byte.
    /// <para>产生定位到镜像首字节的可读流的工厂。</para></param>
    /// <returns>The image source. <para>镜像来源。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="image"/> or <paramref name="openContent"/> is
    /// <see langword="null"/>. <para><paramref name="image"/> 或 <paramref name="openContent"/> 为空。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="contentLength"/> is shorter than the declared
    /// image length. <para><paramref name="contentLength"/> 短于声明的镜像长度。</para></exception>
    public static HisiComDfuImage FromStream(HisiSebootImage image, long contentLength,
        Func<CancellationToken, ValueTask<Stream>> openContent)
    {
        HisiDfuValidation.ValidateImageMetadata(image);
        ArgumentNullException.ThrowIfNull(openContent);
        if (contentLength < image.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(contentLength), contentLength,
                "The content length must not be shorter than the declared image length.");
        }

        return new HisiComDfuImage(image, contentLength, openContent);
    }

    internal ValueTask<Stream> OpenContentAsync(CancellationToken cancellationToken) => _openContent(cancellationToken);

    private static ValueTask<Stream> OpenFileAsync(string fullPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stream = new FileStream(fullPath, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        });
        return ValueTask.FromResult<Stream>(stream);
    }
}

/// <summary>
/// The ordered two-stage burn plan: the loader image written while the SEBOOT session is active, then the DFU images
/// written after the switch frame.
/// <para>有序的两阶段烧写计划：在 SEBOOT 会话活动时写入 loader 镜像，随后在切换帧之后写入 DFU 镜像。</para>
/// </summary>
public sealed record HisiComDfuPlan
{
    /// <summary>
    /// Gets the loader image written through <see cref="HisiSebootSession.FlashImageAsync(HisiSebootImage, Stream, bool, CancellationToken)"/>
    /// before the switch to DFU.
    /// <para>获取在切换到 DFU 之前经 <see cref="HisiSebootSession.FlashImageAsync(HisiSebootImage, Stream, bool, CancellationToken)"/>
    /// 写入的 loader 镜像。</para>
    /// </summary>
    public required HisiComDfuImage Loader { get; init; }

    /// <summary>
    /// Gets the images written over DFU in order after the switch; empty when only the handoff is requested.
    /// <para>获取切换后按顺序经 DFU 写入的镜像；仅请求交接时为空。</para>
    /// </summary>
    public IReadOnlyList<HisiComDfuImage> Images { get; init; } = [];

    /// <summary>
    /// Gets the DFU transfer size in bytes that the DFU session opened for the second phase is expected to negotiate.
    /// Required when <see cref="Images"/> is non-empty so every DFU image's block count and address range can be
    /// validated before the loader is written and the switch frame is sent. The declared value must not exceed the
    /// transfer size the opened session ultimately negotiates.
    /// <para>获取第二阶段打开的 DFU 会话预期协商的传输大小（字节）。<see cref="Images"/> 非空时必需，以便在写入 loader
    /// 与发送切换帧之前校验每个 DFU 镜像的块数与地址范围。声明值不得大于最终打开的会话协商出的传输大小。</para>
    /// </summary>
    public int? DfuTransferSize { get; init; }

    /// <summary>
    /// Gets the mode flag carried by the SEBOOT switch-to-DFU frame (<c>0</c> enters DFU, <c>1</c> leaves it).
    /// <para>获取 SEBOOT 切换 DFU 帧携带的模式标志（<c>0</c> 进入 DFU，<c>1</c> 退出）。</para>
    /// </summary>
    public ushort SwitchFlag { get; init; }
}

/// <summary>
/// Result of the COM-side phase: the loader was written and the switch-to-DFU frame was sent, so the caller may open
/// the DFU session next.
/// <para>COM 侧阶段的结果：loader 已写入且切换 DFU 帧已发送，调用方随后可以打开 DFU 会话。</para>
/// </summary>
public sealed record HisiComDfuHandoffResult
{
    /// <summary>Gets the loader image metadata that was written. <para>获取已写入的 loader 镜像元数据。</para></summary>
    public required HisiSebootImage Loader { get; init; }

    /// <summary>Gets a value indicating that the loader image was written and acknowledged by the SEBOOT session.
    /// <para>获取 SEBOOT 会话是否已写入并确认 loader 镜像。</para></summary>
    public required bool LoaderWritten { get; init; }

    /// <summary>Gets a value indicating that the switch-to-DFU frame was written. <para>获取是否已写出切换 DFU 帧。</para></summary>
    public required bool SwitchSent { get; init; }

    /// <summary>Gets the mode flag carried by the switch-to-DFU frame. <para>获取切换 DFU 帧携带的模式标志。</para></summary>
    public required ushort SwitchFlag { get; init; }
}

/// <summary>
/// Result of the DFU-side phase: how many images and payload bytes were written through the DFU session.
/// <para>DFU 侧阶段的结果：经 DFU 会话写入的镜像数量与负载字节数。</para>
/// </summary>
public sealed record HisiDfuPhaseResult
{
    /// <summary>Gets the number of images fully written over DFU. <para>获取经 DFU 完整写入的镜像数量。</para></summary>
    public required int ImagesWritten { get; init; }

    /// <summary>Gets the total image payload bytes written over DFU, excluding command frames and padding.
    /// <para>获取经 DFU 写入的镜像负载总字节数，不含命令帧与补零。</para></summary>
    public required long BytesWritten { get; init; }
}

/// <summary>
/// Result of a complete two-stage COM→DFU burn.
/// <para>完整两阶段 COM→DFU 烧写的结果。</para>
/// </summary>
public sealed record HisiComDfuResult
{
    /// <summary>Gets the COM-side handoff outcome. <para>获取 COM 侧交接结果。</para></summary>
    public required HisiComDfuHandoffResult Handoff { get; init; }

    /// <summary>Gets the DFU-side write outcome. <para>获取 DFU 侧写入结果。</para></summary>
    public required HisiDfuPhaseResult DfuPhase { get; init; }

    /// <summary>Gets a value indicating whether a DFU session was opened after the handoff; false when the plan had no
    /// DFU images. <para>获取交接后是否打开了 DFU 会话；计划中没有 DFU 镜像时为 false。</para></summary>
    public required bool DfuSessionOpened { get; init; }
}