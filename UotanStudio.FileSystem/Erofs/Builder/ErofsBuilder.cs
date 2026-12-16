using UotanStudio.Core.IO;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.Erofs.Builder;

/// <summary>
/// Packs a host directory into an EROFS image through the layout planner: every overload publishes exactly what
/// the planner assembles, and a request outside its capability surface is refused rather than approximated.
/// <para>经布局规划器把宿主目录打包为 EROFS 镜像：每个重载发布的正是规划器装配出的镜像，
/// 超出其能力面的请求会被拒绝，而不是被近似处理。</para>
/// </summary>
/// <remarks>The image is always published atomically: a temporary file in the destination directory is fully
/// written and flushed before it replaces the destination, so a failed or cancelled build leaves the previous
/// image untouched. <para>镜像一律原子发布：目标同目录的临时文件完整写入并落盘后才替换目标，因此失败或被取消的
/// 构建不会改动先前的镜像。</para></remarks>
public sealed class ErofsBuilder
{
    /// <summary>Atomically packs a directory to a path by building and flushing a temporary file in the destination directory before replacing the destination.
    /// <para>将目录原子打包到指定路径。</para>
    /// </summary>
    /// <param name="directoryPath">Existing directory whose tree becomes the image root; the temporary and final output files are excluded from the collected tree.
    /// <para>作为镜像根目录的现存目录；收集目录树时会排除临时文件与最终输出文件。</para></param>
    /// <param name="outputPath">Destination image path, replaced only after the temporary file is fully written and flushed to disk; an existing file is overwritten.
    /// <para>目标镜像路径；仅在临时文件完整写入并落盘后才替换目标，已存在的文件会被覆盖。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <param name="progress">Optional reporter receiving the build progress; the planner assembles the image
    /// without a payload measurement, so the report carries a completed <c>(0, 0)</c> once the image is published.
    /// <para>可选的进度回调；规划器装配镜像时不做负载计量，因此镜像发布后上报一次已完成的
    /// <c>(0, 0)</c>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="outputPath"/> is <see langword="null"/>.
    /// <para><paramref name="outputPath"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directoryPath"/> does not exist.
    /// <para><paramref name="directoryPath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected a build value as invalid.
    /// <para>规划器判定某个构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    public void Build(string directoryPath, string outputPath, ErofsOptions? options = null,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        BuildPlanned(directoryPath, fullOutputPath, outputDirectory, temporaryPath, options);
        progress?.Report((0, 0));
    }

    /// <summary>Packs a directory starting at the output stream's current position.
    /// <para>将目录打包为 erofs 镜像并从输出流当前 Position 写入。</para>
    /// </summary>
    /// <param name="directoryPath">Existing directory whose tree becomes the image root.
    /// <para>作为镜像根目录的现存目录。</para></param>
    /// <param name="output">Writable stream; the image is assembled in a temporary file and copied into it from
    /// its current position. The caller keeps ownership and must flush or close it.
    /// <para>可写流；镜像在临时文件中装配后从其当前位置拷入。流的所有权仍归调用方，需自行刷新或关闭。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="output"/> cannot be written.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directoryPath"/> does not exist.
    /// <para><paramref name="directoryPath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected a build value as invalid.
    /// <para>规划器判定某个构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    public void Build(string directoryPath, Stream output, ErofsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        BuildPlannedStream(directoryPath, output, options);
    }

    /// <summary>
    /// Streams an EROFS image into <paramref name="output"/> and reports the same completed measurement as the
    /// path overload, so the rebuild optimizer and the preserved-rebuild path can follow a stream-target build.
    /// <para>把 EROFS 镜像流式写入 <paramref name="output"/>，并上报与路径重载相同的完成计量，使重建优化器与
    /// 保留重建路径能够跟踪以流为目标的构建。</para>
    /// </summary>
    /// <param name="directoryPath">Source tree root. <para>源目录树根。</para></param>
    /// <param name="output">Destination stream; written from its current position. <para>目标流；从其当前位置开始写入。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <param name="progress">Reporter receiving the completed <c>(0, 0)</c> measurement; may be
    /// <see langword="null"/>. <para>接收已完成 <c>(0, 0)</c> 计量的回调；可为 <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="output"/> cannot be written.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directoryPath"/> does not exist.
    /// <para><paramref name="directoryPath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected a build value as invalid.
    /// <para>规划器判定某个构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    internal void Build(string directoryPath, Stream output, ErofsOptions? options,
        IProgress<(long Processed, long Total)>? progress)
    {
        ArgumentNullException.ThrowIfNull(output);
        BuildPlannedStream(directoryPath, output, options);
        progress?.Report((0, 0));
    }

    /// <summary>Builds the image with the planner and publishes it atomically.
    /// <para>用规划器构建镜像并原子发布。</para></summary>
    /// <param name="directoryPath">Host directory that becomes the image root. <para>作为镜像根的宿主目录。</para></param>
    /// <param name="fullOutputPath">Final destination. <para>最终目标路径。</para></param>
    /// <param name="outputDirectory">Directory of the destination. <para>目标所在目录。</para></param>
    /// <param name="temporaryPath">Temporary file in the destination directory. <para>目标同目录下的临时文件。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directoryPath"/> does not exist.
    /// <para><paramref name="directoryPath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected a build value as invalid.
    /// <para>规划器判定某个构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    private static void BuildPlanned(string directoryPath, string fullOutputPath, string outputDirectory,
        string temporaryPath, ErofsOptions? options)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(directoryPath);
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"The EROFS source directory '{directoryPath}' does not exist.");
        }

        Directory.CreateDirectory(outputDirectory);
        try
        {
            var effective = options ?? new ErofsOptions();
            ThrowIfFailed(ErofsPlannerImageBuilder.Build(directoryPath, temporaryPath, effective), effective);
            AtomicPublish.Publish(temporaryPath, fullOutputPath);
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    /// <summary>Builds the image into a stream by staging it in a temporary file and copying it into the target.
    /// <para>构建镜像到流：先把镜像落到临时文件，再复制进流。</para></summary>
    /// <param name="directoryPath">Source tree root. <para>源目录树根。</para></param>
    /// <param name="output">Destination stream, written from its current position. <para>目标流，从其当前位置写入。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <exception cref="ArgumentException"><paramref name="output"/> cannot be written.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="directoryPath"/> does not exist.
    /// <para><paramref name="directoryPath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected a build value as invalid.
    /// <para>规划器判定某个构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    private static void BuildPlannedStream(string directoryPath, Stream output, ErofsOptions? options)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(directoryPath);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"The EROFS source directory '{directoryPath}' does not exist.");
        }

        var stagingPath = Path.Combine(PathRoots.TempRoot, $"uotan-erofs-{Guid.NewGuid():N}.tmp");
        try
        {
            var effective = options ?? new ErofsOptions();
            ThrowIfFailed(ErofsPlannerImageBuilder.Build(directoryPath, stagingPath, effective), effective);
            using var staged = new FileStream(stagingPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            staged.CopyTo(output);
            output.Flush();
        }
        finally
        {
            try { File.Delete(stagingPath); } catch { }
        }
    }

    /// <summary>
    /// Translates one planner status into the exception the caller contract promises: a request the planner cannot
    /// express is reported as <see cref="FileSystemUnsupportedFeatureException"/>, a value the planner rejects as
    /// invalid is an <see cref="ArgumentException"/>, a corrupted on-disk structure is a
    /// <see cref="FileSystemCorruptedException"/>, and every other failure stays an
    /// <see cref="InvalidOperationException"/> that names the status.
    /// <para>把一个规划器状态翻译成调用方契约所承诺的异常：规划器无法表达的请求报告为
    /// <see cref="FileSystemUnsupportedFeatureException"/>，被判定为非法取值的参数为
    /// <see cref="ArgumentException"/>，盘上结构损坏为 <see cref="FileSystemCorruptedException"/>，其余失败保持为
    /// 携带该状态的 <see cref="InvalidOperationException"/>。</para>
    /// </summary>
    /// <param name="status">Status returned by <see cref="ErofsPlannerImageBuilder.Build"/>.
    /// <para><see cref="ErofsPlannerImageBuilder.Build"/> 返回的状态。</para></param>
    /// <param name="options">Options of the failed build; its recorded warnings become the readable reason.
    /// <para>失败构建的选项；其记录的警告成为可读原因。</para></param>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the request.
    /// <para>规划器无法表达该请求。</para></exception>
    /// <exception cref="ArgumentException">The planner rejected one of the values as invalid.
    /// <para>规划器判定某个取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The planned structure is inconsistent.
    /// <para>规划出的结构不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for any other reason.
    /// <para>规划器因其他原因失败。</para></exception>
    private static void ThrowIfFailed(int status, ErofsOptions options)
    {
        if (status == ErofsPlannerStatus.Success)
        {
            return;
        }

        var reason = options.BuildWarnings is { Count: > 0 } warnings
            ? $" {warnings.Last()}"
            : string.Empty;
        switch (status)
        {
            case ErofsPlannerStatus.NotSupported:
                throw new FileSystemUnsupportedFeatureException(
                    $"The EROFS planner cannot express this request (status {status}).{reason}");
            case ErofsPlannerStatus.InvalidArgument:
                throw new ArgumentException(
                    $"The EROFS planner rejected a build value as invalid (status {status}).{reason}");
            case ErofsPlannerStatus.Corrupted:
                throw new FileSystemCorruptedException(
                    $"The EROFS planner found an inconsistent structure (status {status}).{reason}");
            default:
                throw new InvalidOperationException(
                    $"The EROFS planner failed with status {status}.{reason}");
        }
    }
}