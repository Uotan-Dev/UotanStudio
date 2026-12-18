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

    /// <summary>Packs a tar archive, optionally wrapped in a supported compressed container, into an image at <paramref name="outputPath"/>, publishing the
    /// result atomically through a temporary file in the destination directory.
    /// <para>把 tar 归档（可用受支持的压缩容器包装）打包为 <paramref name="outputPath"/> 处的镜像，并经目标同目录的临时文件原子发布结果。</para></summary>
    /// <param name="tarPath">Existing uncompressed tar archive; its entry metadata becomes the image manifest and each
    /// regular file body is streamed into a temporary extraction tree. <para>现存的未压缩 tar 归档；其条目元数据成为镜像
    /// 清单，每个常规文件正文流式写入临时展开目录树。</para></param>
    /// <param name="outputPath">Destination image path, replaced only after the temporary image is complete.
    /// <para>目标镜像路径；仅在临时镜像完整后才替换。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <param name="progress">Optional reporter receiving the completed <c>(0, 0)</c> measurement.
    /// <para>可选的回调，在镜像发布后接收一次已完成的 <c>(0, 0)</c> 计量。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="tarPath"/> or <paramref name="outputPath"/> is
    /// <see langword="null"/> when it must not be. <para><paramref name="tarPath"/> 或 <paramref name="outputPath"/> 为
    /// <see langword="null"/> 时抛出（按其契约）。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="tarPath"/> does not exist.
    /// <para><paramref name="tarPath"/> 不存在。</para></exception>
    /// <exception cref="InvalidDataException">The archive is malformed or uses an unsupported entry form.
    /// <para>归档格式非法或使用了不支持的条目形式。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    public void BuildFromTar(string tarPath, string outputPath, ErofsOptions? options = null,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentException.ThrowIfNullOrEmpty(tarPath);
        if (!File.Exists(tarPath))
        {
            throw new FileNotFoundException($"The EROFS tar source '{tarPath}' does not exist.", tarPath);
        }

        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        Directory.CreateDirectory(outputDirectory);
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        using var input = new FileStream(tarPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.SequentialScan);
        BuildFromTarStaged(input, fullOutputPath, temporaryPath, null, options);
        progress?.Report((0, 0));
    }

    /// <summary>Packs a tar archive, optionally wrapped in a supported compressed container, read from a stream into an image at <paramref name="outputPath"/>.
    /// <para>把从流读取的未压缩 tar 归档打包为 <paramref name="outputPath"/> 处的镜像。</para></summary>
    /// <param name="tar">Readable stream positioned at the first header block; the caller keeps ownership and the stream
    /// does not need to be seekable. <para>定位在首个头部块的可读流；所有权归调用方，流不需要可寻址。</para></param>
    /// <param name="outputPath">Destination image path. <para>目标镜像路径。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <param name="progress">Optional reporter receiving the completed <c>(0, 0)</c> measurement.
    /// <para>可选的回调，在镜像发布后接收一次已完成的 <c>(0, 0)</c> 计量。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="outputPath"/> is <see langword="null"/>.
    /// <para><paramref name="outputPath"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The archive is malformed or uses an unsupported entry form.
    /// <para>归档格式非法或使用了不支持的条目形式。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The planner cannot express the requested layout or
    /// feature. <para>规划器无法表达所请求的布局或特性。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    public void BuildFromTar(Stream tar, string outputPath, ErofsOptions? options = null,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(tar);
        ArgumentNullException.ThrowIfNull(outputPath);
        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        Directory.CreateDirectory(outputDirectory);
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        BuildFromTarStaged(tar, fullOutputPath, temporaryPath, null, options);
        progress?.Report((0, 0));
    }

    /// <summary>Packs a tar archive file, optionally wrapped in a supported compressed container, into an image written to a stream from its current position.
    /// <para>把未压缩 tar 归档文件打包为镜像，并从流当前位置写入。</para></summary>
    /// <param name="tarPath">Existing uncompressed tar archive. <para>现存的未压缩 tar 归档。</para></param>
    /// <param name="output">Writable destination stream owned by the caller. <para>调用方持有的可写目标流。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="tarPath"/> does not exist.
    /// <para><paramref name="tarPath"/> 不存在。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="output"/> cannot be written.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    public void BuildFromTar(string tarPath, Stream output, ErofsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrEmpty(tarPath);
        if (!File.Exists(tarPath))
        {
            throw new FileNotFoundException($"The EROFS tar source '{tarPath}' does not exist.", tarPath);
        }

        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        using var input = new FileStream(tarPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.SequentialScan);
        BuildFromTarStaged(input, null, null, output, options);
    }

    /// <summary>Packs a tar archive, optionally wrapped in a supported compressed container, read from a stream into an image written to another stream from its
    /// current position. <para>把从流读取的未压缩 tar 归档打包为镜像，并从另一条流的当前位置写入。</para></summary>
    /// <param name="tar">Readable tar stream; the caller keeps ownership. <para>可读 tar 流；所有权归调用方。</para></param>
    /// <param name="output">Writable destination stream; the caller keeps ownership.
    /// <para>可写目标流；所有权归调用方。</para></param>
    /// <param name="options">Build options; <see langword="null"/> uses validated defaults.
    /// <para>构建选项；为 <see langword="null"/> 时使用经校验的默认值。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="tar"/> or <paramref name="output"/> is
    /// <see langword="null"/>. <para><paramref name="tar"/> 或 <paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="output"/> cannot be written.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    public void BuildFromTar(Stream tar, Stream output, ErofsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(tar);
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        BuildFromTarStaged(tar, null, null, output, options);
    }

    /// <summary>Rebuilds an existing EROFS image in place by overlaying a host directory onto the image tree, then
    /// replacing the image atomically. The previous image is read completely and its unchanged entries keep their
    /// recorded kind, identity, permissions, timestamp, link target, device number, hard-link grouping and attributes;
    /// overlay entries are merged as directories, replace files or links, and whiteout markers remove base entries.
    /// The new image is a complete fresh image, not an append to the existing image.
    /// <para>通过把宿主目录覆盖到镜像目录树上，再原子替换镜像来原地重建现有 EROFS 镜像。原镜像被完整读取，未变条目保留其记录的
    /// 类型、身份、权限、时间戳、链接目标、设备号、硬链接归组与属性；覆盖条目按目录合并、替换文件或链接，whiteout 标记
    /// 移除基础条目。新镜像是完整的新镜像，不是对原镜像的追加。</para></summary>
    /// <param name="sourceDirectory">Existing host directory holding the overlay entries. <para>承载覆盖条目的现存宿主目录。</para></param>
    /// <param name="imagePath">Existing single-device EROFS image replaced in place only after the new image is
    /// complete. <para>现存单设备 EROFS 镜像；仅在新镜像完整后才原地替换。</para></param>
    /// <param name="options">Build options for the new image; <see langword="null"/> uses validated defaults. Its
    /// <see cref="ErofsOptions.SourceEntries"/> and <see cref="ErofsOptions.SourceHostPaths"/> must be unset, and
    /// <see cref="ErofsOptions.AufsWhiteouts"/> enables the <c>.wh.</c> marker vocabulary in the overlay directory.
    /// <para>新镜像的构建选项；为 <see langword="null"/> 时使用经校验的默认值。其
    /// <see cref="ErofsOptions.SourceEntries"/> 与 <see cref="ErofsOptions.SourceHostPaths"/> 必须未设置；
    /// <see cref="ErofsOptions.AufsWhiteouts"/> 启用覆盖目录中的 <c>.wh.</c> 标记词汇。</para></param>
    /// <param name="progress">Optional reporter receiving the completed <c>(0, 0)</c> measurement.
    /// <para>可选的回调，在镜像发布后接收一次已完成的 <c>(0, 0)</c> 计量。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="sourceDirectory"/> or <paramref name="imagePath"/> is
    /// <see langword="null"/>. <para><paramref name="sourceDirectory"/> 或 <paramref name="imagePath"/> 为
    /// <see langword="null"/>。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="sourceDirectory"/> does not exist.
    /// <para><paramref name="sourceDirectory"/> 不存在。</para></exception>
    /// <exception cref="FileNotFoundException"><paramref name="imagePath"/> does not exist.
    /// <para><paramref name="imagePath"/> 不存在。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image declares extra devices, or the planner
    /// cannot express the requested layout or feature. <para>镜像声明了额外设备，或规划器无法表达请求的布局或特性。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> already carries a source manifest, or the
    /// planner rejected a build value. <para><paramref name="options"/> 已携带源清单，或规划器判定构建取值非法。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The source image metadata is inconsistent.
    /// <para>源镜像元数据不一致。</para></exception>
    /// <exception cref="InvalidOperationException">The planner failed for another reason; the message names its
    /// status. <para>规划器因其他原因失败；消息给出其状态。</para></exception>
    public void BuildIncremental(string sourceDirectory, string imagePath, ErofsOptions? options = null,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        ArgumentNullException.ThrowIfNull(imagePath);
        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException($"The EROFS overlay directory '{sourceDirectory}' does not exist.");
        }

        var fullImagePath = Path.GetFullPath(imagePath);
        if (!File.Exists(fullImagePath))
        {
            throw new FileNotFoundException($"The EROFS image to update '{imagePath}' does not exist.", imagePath);
        }

        if (ErofsFormatHandler.ReadExtraDeviceCount(fullImagePath) > 0)
        {
            throw new FileSystemUnsupportedFeatureException(
                "An incremental in-place rebuild requires a single-device EROFS source image.");
        }

        var effective = options ?? new ErofsOptions();
        if (effective.SourceEntries is not null || effective.SourceHostPaths is not null)
        {
            throw new ArgumentException(
                "An incremental rebuild builds its own source manifest; clear SourceEntries and SourceHostPaths first.",
                nameof(options));
        }

        var staged = ErofsIncrementalSource.Stage(fullImagePath, sourceDirectory, effective,
            effective.CancellationToken);
        var outputDirectory = Path.GetDirectoryName(fullImagePath)!;
        var temporaryPath = Path.Combine(outputDirectory,
            $".{Path.GetFileName(fullImagePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            effective.SourceEntries = staged.Entries;
            effective.SourceHostPaths = null;
            ThrowIfFailed(ErofsPlannerImageBuilder.Build(staged.TreeRoot, temporaryPath, effective), effective);
            AtomicPublish.Publish(temporaryPath, fullImagePath);
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
            ErofsIncrementalSource.TryDeleteDirectory(staged.TemporaryRoot);
        }

        progress?.Report((0, 0));
    }

    private static void BuildFromTarStaged(Stream tar, string? fullOutputPath, string? temporaryPath,
        Stream? output, ErofsOptions? options)
    {
        var effective = options ?? new ErofsOptions();
        var extractionRoot = Path.Combine(PathRoots.TempRoot, $"uotan-erofs-tar-{Guid.NewGuid():N}");
        Directory.CreateDirectory(extractionRoot);
        var stagedImage = temporaryPath
            ?? Path.Combine(PathRoots.TempRoot, $"uotan-erofs-tar-{Guid.NewGuid():N}.img");
        try
        {
            try
            {
                using var tarInput = ErofsTarSource.Open(tar);
                var entries = ErofsTarSource.Extract(tarInput.Tar, extractionRoot, effective.HardDereference,
                    effective.AufsWhiteouts, effective.CancellationToken, out var volumeName);
                if (string.IsNullOrEmpty(effective.VolumeName) && !string.IsNullOrEmpty(volumeName))
                {
                    effective.VolumeName = volumeName;
                }

                effective.SourceEntries = entries;
                effective.SourceHostPaths = null;
                ThrowIfFailed(ErofsPlannerImageBuilder.Build(extractionRoot, stagedImage, effective), effective);
                if (fullOutputPath is not null)
                {
                    AtomicPublish.Publish(stagedImage, fullOutputPath);
                }
                else
                {
                    using var staged = new FileStream(stagedImage, FileMode.Open, FileAccess.Read, FileShare.Read,
                        65536, FileOptions.SequentialScan);
                    staged.CopyTo(output!);
                    output!.Flush();
                }
            }
            finally
            {
                try { File.Delete(stagedImage); } catch { }
            }
        }
        finally
        {
            ErofsIncrementalSource.TryDeleteDirectory(extractionRoot);
        }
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