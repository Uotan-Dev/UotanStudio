using UotanStudio.Core;

namespace UotanStudio.Firmware.Formats;

/// <summary>
/// Base class for firmware format handlers, carrying the members every format answers the same way so an
/// implementation only declares what actually differs: the format name, whether a file belongs to it, and the
/// operations the format supports. A handler that cannot perform an operation inherits the unsupported default,
/// which fails loudly with a stable error code instead of silently returning an empty outcome.
/// <para>固件格式处理器的基类，集中承载每个格式回答方式相同的成员，使实现只需声明真正不同的部分：格式名、文件是否
/// 属于该格式、以及该格式支持的操作。无法执行某项操作的处理器继承“不支持”的默认实现，以稳定错误码显式失败，而不是
/// 静默返回空结果。</para>
/// </summary>
public abstract class FormatHandlerBase : IFormatHandler
{
    /// <inheritdoc/>
    public abstract string FormatName { get; }

    /// <summary>
    /// Lower-case file extensions, without the leading dot, that this handler claims for fast lookup.
    /// <para>本处理器声明的小写、不含前导点的文件扩展名，用于快速查找。</para>
    /// </summary>
    /// <value>The claimed extensions; empty by default, which makes detection rely on content only.
    /// <para>所声明的扩展名；默认为空，此时识别只依赖内容。</para></value>
    public virtual IReadOnlyList<string> FileExtensions => [];

    /// <inheritdoc/>
    public abstract bool CanHandle(string filePath);

    /// <summary>
    /// Reads format metadata without unpacking. Formats that publish no metadata inherit the unsupported default.
    /// <para>读取格式元数据而不解包。不提供元数据的格式继承“不支持”的默认实现。</para>
    /// </summary>
    /// <param name="filePath">Path to the firmware file to inspect. <para>待检查的固件文件路径。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消本次读取。</para></param>
    /// <returns>Never returns; the default throws. <para>默认实现不返回，直接抛出。</para></returns>
    /// <exception cref="NotSupportedException">The format publishes no metadata.
    /// <para>该格式不提供元数据。</para></exception>
    public virtual Task<FirmwareOpResult> ReadMetadataAsync(string filePath, CancellationToken cancellationToken = default)
        => throw Unsupported("metadata", FormatName);

    /// <summary>
    /// Unpacks the firmware file to the output directory. Formats that keep their payload in place inherit the
    /// unsupported default.
    /// <para>把固件文件解包到输出目录。载荷原地保留的格式继承“不支持”的默认实现。</para>
    /// </summary>
    /// <param name="filePath">Path to the firmware file being unpacked. <para>被解包的固件文件路径。</para></param>
    /// <param name="outputDirectory">Destination directory. <para>目标目录。</para></param>
    /// <param name="options">Extraction limits and overwrite policy. <para>解包限制与覆盖策略。</para></param>
    /// <param name="cancellationToken">Cancels the extraction. <para>取消解包。</para></param>
    /// <returns>Never returns; the default throws. <para>默认实现不返回，直接抛出。</para></returns>
    /// <exception cref="NotSupportedException">The format cannot be unpacked.
    /// <para>该格式无法解包。</para></exception>
    public virtual Task<FirmwareOpResult> UnpackAsync(string filePath, string outputDirectory,
        UnpackOptions? options = null, CancellationToken cancellationToken = default)
        => throw Unsupported("unpack", FormatName);

    /// <summary>
    /// Packs input into an output file. Read-only formats inherit the unsupported default.
    /// <para>把输入打包为输出文件。只读格式继承“不支持”的默认实现。</para>
    /// </summary>
    /// <param name="inputPath">Source directory or file, format-specific. <para>源目录或文件，依格式而定。</para></param>
    /// <param name="outputPath">Destination file. <para>目标文件。</para></param>
    /// <param name="cancellationToken">Cancels the pack. <para>取消打包。</para></param>
    /// <returns>Never returns; the default throws. <para>默认实现不返回，直接抛出。</para></returns>
    /// <exception cref="NotSupportedException">The format cannot be packed.
    /// <para>该格式无法打包。</para></exception>
    public virtual Task<FirmwareOpResult> PackAsync(string inputPath, string outputPath, CancellationToken cancellationToken = default)
        => throw Unsupported("pack", FormatName);

    /// <summary>
    /// Builds the failure an unsupported operation raises, carrying the stable error code
    /// <c>firmware.format.operation-unsupported</c> so callers can branch on it.
    /// <para>构造不支持的操作所抛出的失败，携带稳定错误码 <c>firmware.format.operation-unsupported</c>，供调用方按码分支。</para>
    /// </summary>
    /// <param name="operation">Operation name that the format does not support. <para>该格式不支持的操名。</para></param>
    /// <param name="formatName">Format that declined the operation. <para>拒绝该操作的格式。</para></param>
    /// <returns>The exception to throw. <para>待抛出的异常。</para></returns>
    protected static NotSupportedException Unsupported(string operation, string formatName)
        => new($"firmware.format.operation-unsupported: format '{formatName}' does not support {operation}.");
}

/// <summary>
/// Base class for handlers that only read: detection, metadata and unpacking, never packing. It states that
/// restriction in the type itself so a caller can tell a read-only format from a packable one without probing.
/// <para>只读处理器的基类：检测、元数据与解包，从不打包。该限制由类型本身声明，使调用方无需试探即可区分只读格式与
/// 可打包格式。</para>
/// </summary>
public abstract class ReadonlyFormatHandlerBase : FormatHandlerBase, IReadonlyFormatHandler
{
}

/// <summary>
/// Base class for handlers that can also pack. Packing is not implemented here; a derived format overrides
/// <see cref="FormatHandlerBase.PackAsync"/> with its own encoder.
/// <para>可打包处理器的基类。打包不在此实现，派生格式用自己的编码器重写
/// <see cref="FormatHandlerBase.PackAsync"/>。</para>
/// </summary>
public abstract class PackableFormatHandlerBase : FormatHandlerBase
{
}