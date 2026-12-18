using UotanStudio.Core.IO;
using UotanStudio.FileSystem.F2fs.Maintenance;

namespace UotanStudio.FileSystem.F2fs;

/// <summary>
/// Pure managed maintenance operations for raw F2FS images: consistency checking, repair, dumping, capacity resizing,
/// minimization and defragmentation. Every write operation stages its output in a temporary file and publishes it
/// atomically, leaving the destination untouched on failure or cancellation.
/// <para>原始 F2FS 镜像的纯托管维护操作：一致性检查、修复、转储、容量调整、最小化与碎片整理。每个写操作都在临时文件中
/// 暂存输出并原子发布，失败或取消时目标保持不变。</para>
/// </summary>
public static class F2fsImageMaintenance
{
    /// <summary>
    /// Checks an F2FS image file and returns a structured issue report without modifying the file.
    /// <para>检查 F2FS 镜像文件并返回结构化问题报告，不修改文件。</para>
    /// </summary>
    /// <param name="imagePath">Path of the F2FS image to inspect. <para>待检查的 F2FS 镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the scan between bounded units of work. <para>在有限工作单元之间取消扫描。</para></param>
    /// <returns>A task whose result lists every finding plus geometry and checkpoint information when readable.
    /// <para>任务结果列出全部发现，可读时附带几何与检查点信息。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is <see langword="null"/> or whitespace. <para><paramref name="imagePath"/> 为 <see langword="null"/> 或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The image file does not exist. <para>镜像文件不存在。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsCheckReport> CheckAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return CheckCore(stream, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>
    /// Checks an F2FS image held in a seekable stream without taking ownership of or modifying the stream.
    /// <para>检查可定位流中的 F2FS 镜像，不接管或修改该流。</para>
    /// </summary>
    /// <param name="image">Readable, seekable image stream beginning at offset 0. <para>从偏移 0 开始的可读可定位镜像流。</para></param>
    /// <param name="cancellationToken">Cancels the scan between bounded units of work. <para>在有限工作单元之间取消扫描。</para></param>
    /// <returns>A task whose result lists every finding plus geometry and checkpoint information when readable.
    /// <para>任务结果列出全部发现，可读时附带几何与检查点信息。</para></returns>
    /// <exception cref="ArgumentException">The stream is not readable or not seekable. <para>流不可读或不可定位。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsCheckReport> CheckAsync(Stream image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ValidateReadableStream(image);
        return Task.Run(() => CheckCore(image, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Repairs an F2FS image on a staging copy and atomically publishes the result to <paramref name="outputPath"/>.
    /// <para>在暂存副本上修复 F2FS 镜像，并把结果原子发布到 <paramref name="outputPath"/>。</para>
    /// </summary>
    /// <param name="inputPath">Source image; it may equal <paramref name="outputPath"/> because writes happen on a private copy.
    /// <para>源镜像；由于写入发生在私有副本上，可以与 <paramref name="outputPath"/> 相同。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced only after repair and verification finish.
    /// <para>目标镜像路径；仅在修复与验证完成后替换既有文件。</para></param>
    /// <param name="cancellationToken">Cancels the copy, scan and metadata rewrite; the destination is left untouched.
    /// <para>取消复制、扫描与元数据重写；目标保持不变。</para></param>
    /// <returns>A task whose result lists repaired findings and any remaining verification errors.
    /// <para>任务结果列出已修复发现与任何遗留验证错误。</para></returns>
    /// <exception cref="ArgumentException">A path is blank or the source and destination do not denote usable files.
    /// <para>路径为空白，或源与目标不代表可用文件。</para></exception>
    /// <exception cref="FileNotFoundException">The source image does not exist. <para>源镜像不存在。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The image has no usable superblock or checkpoint and cannot be repaired.
    /// <para>镜像没有可用的超级块或检查点，无法修复。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsRepairReport> RepairAsync(string inputPath, string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException($"F2FS image not found: '{inputPath}'.", inputPath);
        }

        return Task.Run(() => RepairCore(inputPath, outputPath, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Dumps geometry, checkpoint, segment, NAT, tree, xattr, compression and quota information from an F2FS image file.
    /// <para>从 F2FS 镜像文件转储几何、检查点、段、NAT、目录树、扩展属性、压缩与配额信息。</para>
    /// </summary>
    /// <param name="imagePath">Path of the F2FS image to inspect. <para>待转储的 F2FS 镜像路径。</para></param>
    /// <param name="cancellationToken">Cancels the dump between bounded units of work. <para>在有限工作单元之间取消转储。</para></param>
    /// <returns>A task whose result is the structured dump report. <para>任务结果为结构化转储报告。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="imagePath"/> is <see langword="null"/> or whitespace. <para><paramref name="imagePath"/> 为 <see langword="null"/> 或空白。</para></exception>
    /// <exception cref="FileNotFoundException">The image file does not exist. <para>镜像文件不存在。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The image has no usable superblock or checkpoint. <para>镜像没有可用的超级块或检查点。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsDumpReport> DumpAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return DumpCore(stream, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>
    /// Dumps an F2FS image held in a seekable stream without taking ownership of or modifying the stream.
    /// <para>转储可定位流中的 F2FS 镜像，不接管或修改该流。</para>
    /// </summary>
    /// <param name="image">Readable, seekable image stream beginning at offset 0. <para>从偏移 0 开始的可读可定位镜像流。</para></param>
    /// <param name="cancellationToken">Cancels the dump between bounded units of work. <para>在有限工作单元之间取消转储。</para></param>
    /// <returns>A task whose result is the structured dump report. <para>任务结果为结构化转储报告。</para></returns>
    /// <exception cref="ArgumentException">The stream is not readable or not seekable. <para>流不可读或不可定位。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The image has no usable superblock or checkpoint. <para>镜像没有可用的超级块或检查点。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsDumpReport> DumpAsync(Stream image, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        ValidateReadableStream(image);
        return Task.Run(() => DumpCore(image, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Resizes an F2FS image to the requested byte size by laying out a complete new filesystem and atomically publishing it.
    /// <para>通过重新布局完整文件系统并原子发布，把 F2FS 镜像调整到请求的字节大小。</para>
    /// </summary>
    /// <param name="inputPath">Source image; it may equal <paramref name="outputPath"/>. <para>源镜像；可以与 <paramref name="outputPath"/> 相同。</para></param>
    /// <param name="outputPath">Destination image path; replaced only after the rebuilt image is complete. <para>目标镜像路径；仅在重建镜像完整后替换。</para></param>
    /// <param name="targetSizeBytes">Requested image size in bytes, a positive multiple of 4096 and at most 16 TiB; it must be large enough for the live data and metadata.
    /// <para>请求的镜像字节大小，须为 4096 的正整数倍且不超过 16 TiB，并足以容纳有效数据与元数据。</para></param>
    /// <param name="repairBeforeResize">When <see langword="true"/>, repairs the source into a private copy before rebuilding. <para>为 <see langword="true"/> 时先在私有副本上修复源镜像再重建。</para></param>
    /// <param name="cancellationToken">Cancels the rebuild; the destination is left untouched. <para>取消重建；目标保持不变。</para></param>
    /// <returns>A task whose result reports the source and resulting geometry plus the block relocation count.
    /// <para>任务结果报告源镜像与结果几何信息以及块重定位数。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="targetSizeBytes"/> is not a positive multiple of 4096 or exceeds 16 TiB.
    /// <para><paramref name="targetSizeBytes"/> 不是 4096 的正整数倍或超过 16 TiB。</para></exception>
    /// <exception cref="FileSystemException">The source needs repair, cannot be laid out at the target size, or is structurally unusable.
    /// <para>源需要修复、无法按目标大小布局，或结构不可用。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsResizeReport> ResizeAsync(string inputPath, string outputPath, long targetSizeBytes,
        bool repairBeforeResize = false, CancellationToken cancellationToken = default)
    {
        ValidatePaths(inputPath, outputPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetSizeBytes);
        if (targetSizeBytes % 4096 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetSizeBytes), "F2FS image size must be a multiple of 4096 bytes.");
        }

        return Task.Run(() =>
        {
            var result = RebuildCore(inputPath, outputPath, targetSizeBytes, repairBeforeResize, minimize: false,
                cancellationToken);
            return new F2fsResizeReport
            {
                Issues = result.Issues,
                OriginalSizeBytes = result.OriginalSizeBytes,
                ResultSizeBytes = result.ResultSizeBytes,
                OriginalSegmentCount = result.OriginalSegmentCount,
                ResultSegmentCount = result.ResultSegmentCount,
                MovedBlocks = result.MovedBlocks,
            };
        }, cancellationToken);
    }

    /// <summary>
    /// Shrinks an F2FS image to the smallest capacity that holds its live blocks and metadata, then atomically publishes it.
    /// <para>把 F2FS 镜像缩小到能够容纳有效块与元数据的最小容量，然后原子发布。</para>
    /// </summary>
    /// <param name="inputPath">Source image; it may equal <paramref name="outputPath"/>. <para>源镜像；可以与 <paramref name="outputPath"/> 相同。</para></param>
    /// <param name="outputPath">Destination image path; replaced only after the minimized image is complete. <para>目标镜像路径；仅在最小化镜像完整后替换。</para></param>
    /// <param name="repairBeforeResize">When <see langword="true"/>, repairs the source into a private copy before minimizing. <para>为 <see langword="true"/> 时先在私有副本上修复源镜像再最小化。</para></param>
    /// <param name="cancellationToken">Cancels the rebuild; the destination is left untouched. <para>取消重建；目标保持不变。</para></param>
    /// <returns>A task whose result reports the resulting minimal size and segment counts.
    /// <para>任务结果报告最小化后的大小与段数。</para></returns>
    /// <exception cref="FileSystemException">The source needs repair or its geometry cannot be minimized.
    /// <para>源需要修复或其几何无法最小化。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsResizeReport> MinimizeAsync(string inputPath, string outputPath,
        bool repairBeforeResize = false, CancellationToken cancellationToken = default)
    {
        ValidatePaths(inputPath, outputPath);
        return Task.Run(() =>
        {
            var result = RebuildCore(inputPath, outputPath, targetSizeBytes: null, repairBeforeResize, minimize: true,
                cancellationToken);
            return new F2fsResizeReport
            {
                Issues = result.Issues,
                OriginalSizeBytes = result.OriginalSizeBytes,
                ResultSizeBytes = result.ResultSizeBytes,
                OriginalSegmentCount = result.OriginalSegmentCount,
                ResultSegmentCount = result.ResultSegmentCount,
                MovedBlocks = result.MovedBlocks,
            };
        }, cancellationToken);
    }

    /// <summary>
    /// Compacts an F2FS image in place at the same capacity: live blocks are rewritten contiguously at the front of the
    /// main area and all metadata is regenerated, then the result is atomically published.
    /// <para>在相同容量下压缩 F2FS 镜像：把有效块连续重写到主区域前部并重建全部元数据，然后原子发布结果。</para>
    /// </summary>
    /// <param name="inputPath">Source image; it may equal <paramref name="outputPath"/>. <para>源镜像；可以与 <paramref name="outputPath"/> 相同。</para></param>
    /// <param name="outputPath">Destination image path; replaced only after the compacted image is complete. <para>目标镜像路径；仅在压缩镜像完整后替换。</para></param>
    /// <param name="repairBeforeResize">When <see langword="true"/>, repairs the source into a private copy before compaction. <para>为 <see langword="true"/> 时先在私有副本上修复源镜像再压缩。</para></param>
    /// <param name="cancellationToken">Cancels the rebuild; the destination is left untouched. <para>取消重建；目标保持不变。</para></param>
    /// <returns>A task whose result reports relocated blocks and reclaimed segments. <para>任务结果报告重定位块数与回收段数。</para></returns>
    /// <exception cref="FileSystemException">The source needs repair or cannot be rebuilt at its capacity.
    /// <para>源需要修复或无法按原容量重建。</para></exception>
    /// <exception cref="OperationCanceledException">The token was cancelled. <para>令牌已取消。</para></exception>
    public static Task<F2fsDefragmentReport> DefragmentAsync(string inputPath, string outputPath,
        bool repairBeforeResize = false, CancellationToken cancellationToken = default)
    {
        ValidatePaths(inputPath, outputPath);
        return Task.Run(() =>
        {
            var result = RebuildCore(inputPath, outputPath, targetSizeBytes: null, repairBeforeResize, minimize: false,
                cancellationToken, defragment: true);
            return new F2fsDefragmentReport
            {
                Issues = result.Issues,
                SizeBytes = result.ResultSizeBytes,
                MovedBlocks = result.MovedBlocks,
                ReclaimedSegments = result.ReclaimedSegments,
            };
        }, cancellationToken);
    }

    private static void ValidatePaths(string inputPath, string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException($"F2FS image not found: '{inputPath}'.", inputPath);
        }
    }

    private static void ValidateReadableStream(Stream stream)
    {
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("F2FS maintenance stream must be readable and seekable.", nameof(stream));
        }
    }

    private static F2fsCheckReport CheckCore(Stream stream, CancellationToken cancellationToken)
    {
        var issues = new F2fsIssueCollector();
        var volume = F2fsMaintenanceVolume.Open(stream, writable: false, issues);
        if (volume.HasUsableSuperblock && volume.HasUsableCheckpoint)
        {
            F2fsMaintenanceScanner.Scan(volume, issues, repair: false, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new F2fsCheckReport
        {
            Issues = issues.ToPublic(),
            Geometry = volume.Geometry?.ToPublic(),
            Checkpoint = volume.Checkpoint is null ? null : F2fsMaintenanceReports.BuildCheckpointInfo(volume),
        };
    }

    private static F2fsDumpReport DumpCore(Stream stream, CancellationToken cancellationToken)
    {
        var issues = new F2fsIssueCollector();
        var volume = F2fsMaintenanceVolume.Open(stream, writable: false, issues);
        if (!volume.HasUsableSuperblock || !volume.HasUsableCheckpoint)
        {
            throw new FileSystemCorruptedException("F2FS image does not contain a usable superblock and checkpoint.");
        }

        return F2fsMaintenanceDumper.Dump(volume, issues, cancellationToken);
    }

    private static F2fsRepairReport RepairCore(string inputPath, string outputPath, CancellationToken cancellationToken)
    {
        var source = Path.GetFullPath(inputPath);
        var destination = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(destination) ?? ".";
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
                       FileOptions.SequentialScan))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                       FileOptions.SequentialScan))
            {
                var buffer = new byte[65536];
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var read = input.Read(buffer, 0, buffer.Length);
                    if (read <= 0)
                    {
                        break;
                    }

                    output.Write(buffer, 0, read);
                }

                output.Flush(flushToDisk: true);
            }

            var issues = new F2fsIssueCollector();
            bool changed;
            using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var volume = F2fsMaintenanceVolume.Open(stream, writable: true, issues);
                if (!volume.HasUsableSuperblock || !volume.HasUsableCheckpoint)
                {
                    throw new FileSystemCorruptedException(
                        "F2FS image has no usable superblock or checkpoint and cannot be repaired.");
                }

                var model = F2fsMaintenanceScanner.Scan(volume, issues, repair: true, cancellationToken);
                changed = issues.Items.Count > 0 || volume.SuperblockNeedsRewrite || volume.CheckpointNeedsRewrite;
                if (changed)
                {
                    F2fsMaintenanceRepairer.Run(volume, issues, model, cancellationToken);
                }

                stream.Flush(flushToDisk: true);
            }

            if (changed)
            {
                var verification = new F2fsIssueCollector();
                using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    CheckCore(stream, verification, cancellationToken);
                }

                foreach (var item in verification.Items)
                {
                    if (item.Severity == F2fsMaintenanceSeverity.Error && !item.Repaired)
                    {
                        issues.Add(item.Area, item.Code, item.Severity, item.Message, item.Path, item.Inode, item.Block,
                            item.Segment);
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(temporary, destination);
            return new F2fsRepairReport
            {
                Issues = issues.ToPublic(),
                Changed = changed,
            };
        }
        finally
        {
            try
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
            catch (IOException)
            {
            }
        }
    }

    private static void CheckCore(Stream stream, F2fsIssueCollector issues, CancellationToken cancellationToken)
    {
        var volume = F2fsMaintenanceVolume.Open(stream, writable: false, issues);
        if (volume.HasUsableSuperblock && volume.HasUsableCheckpoint)
        {
            F2fsMaintenanceScanner.Scan(volume, issues, repair: false, cancellationToken);
        }
    }

    private sealed record RebuildOutcome(IReadOnlyList<F2fsMaintenanceIssue> Issues, long OriginalSizeBytes,
        long ResultSizeBytes, uint OriginalSegmentCount, uint ResultSegmentCount, int MovedBlocks, int ReclaimedSegments);

    private static RebuildOutcome RebuildCore(string inputPath, string outputPath, long? targetSizeBytes,
        bool repairBeforeResize, bool minimize, CancellationToken cancellationToken, bool defragment = false)
    {
        var sourcePath = Path.GetFullPath(inputPath);
        var destinationPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(destinationPath) ?? ".";
        Directory.CreateDirectory(outputDirectory);
        var staged = Path.Combine(outputDirectory, $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");
        string? repairedSource = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (repairBeforeResize)
            {
                repairedSource = Path.Combine(Path.GetTempPath(), $"uotan-f2fs-repair-{Guid.NewGuid():N}.img");
                var repairReport = RepairCore(sourcePath, repairedSource, cancellationToken);
                if (!repairReport.IsClean)
                {
                    throw new FileSystemCorruptedException(
                        "F2FS image still has errors after repair and cannot be resized.");
                }

                sourcePath = repairedSource;
            }

            var issues = new F2fsIssueCollector();
            RebuildOutcome outcome;
            using (var sourceStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var volume = F2fsMaintenanceVolume.Open(sourceStream, writable: false, issues);
                if (!volume.HasUsableSuperblock || !volume.HasUsableCheckpoint)
                {
                    throw new FileSystemCorruptedException(
                        "F2FS image has no usable superblock and checkpoint and cannot be resized.");
                }

                var model = F2fsMaintenanceScanner.Scan(volume, issues, repair: false, cancellationToken);
                var firstError = issues.Items.FirstOrDefault(static item =>
                    item.Severity == F2fsMaintenanceSeverity.Error && !item.Repaired);
                if (firstError is not null)
                {
                    throw new FileSystemCorruptedException(
                        $"F2FS image requires repair before resize: {firstError.Code}: {firstError.Message}");
                }

                var geometry = volume.Geometry!;
                var dataBlocks = model.Blocks.Values.Count(static use => !use.IsNode);
                var nodeBlocks = model.Blocks.Values.Count(static use => use.IsNode);
                long target;
                if (targetSizeBytes is { } explicitTarget)
                {
                    target = explicitTarget;
                }
                else if (minimize)
                {
                    target = F2fsMaintenanceRebuilder.FindMinimalLayoutSize(volume, dataBlocks, nodeBlocks,
                        model.CompressedBlockExtra, cancellationToken);
                }
                else if (defragment)
                {
                    target = checked((long)geometry.DeclaredImageBytes);
                }
                else
                {
                    target = sourceStream.Length;
                }

                cancellationToken.ThrowIfCancellationRequested();
                using (var destination = new FileStream(staged, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    var result = F2fsMaintenanceRebuilder.Rebuild(volume, model, destination, target, cancellationToken);
                    destination.Flush(flushToDisk: true);
                    outcome = new RebuildOutcome(issues.ToPublic(), sourceStream.Length, result.ImageBytes,
                        geometry.Superblock.SegmentCountMain, result.SegmentCountMain, result.MovedBlocks,
                        result.ReclaimedSegments);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(staged, destinationPath);
            return outcome;
        }
        finally
        {
            try
            {
                if (File.Exists(staged))
                {
                    File.Delete(staged);
                }
            }
            catch (IOException)
            {
            }

            if (repairedSource is not null)
            {
                try
                {
                    if (File.Exists(repairedSource))
                    {
                        File.Delete(repairedSource);
                    }
                }
                catch (IOException)
                {
                }
            }
        }
    }
}