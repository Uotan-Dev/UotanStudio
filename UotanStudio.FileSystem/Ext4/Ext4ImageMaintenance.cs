using UotanStudio.FileSystem.Ext4.Maintenance;

namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Managed maintenance operations for raw or Android-sparse EXT4 images: consistency checking, repair on a private copy, structured dump, minimization and resizing. Every write is staged in a private file beside the destination and published only after the operation completes and verifies, so a failure or cancellation leaves the previous destination untouched. No external process is started.
/// <para>面向原始或 Android 稀疏 EXT4 镜像的托管维护操作：一致性检查、私有副本修复、结构化转储、最小化与容量调整。所有写入先落在目标同目录的私有暂存文件中，仅在操作完成并验证通过后发布，因此失败或取消不会改动先前的目标文件。操作不启动任何外部进程。</para>
/// </summary>
public static class Ext4ImageMaintenance
{
    /// <summary>Checks a raw or Android-sparse EXT4 image without modifying it.
    /// <para>检查原始或 Android 稀疏 EXT4 镜像且不修改输入。</para></summary>
    /// <param name="inputPath">Path of the source image; Android sparse containers are read through the registered sparse-container bridge. A missing file throws <see cref="FileNotFoundException"/>. <para>源镜像路径；Android 稀疏容器通过已注册的稀疏容器桥接读取。文件不存在时抛出 <see cref="FileNotFoundException"/>。</para></param>
    /// <param name="options">Finding budget, traversal bounds and progress sink; <see langword="null"/> uses defaults. <para>发现数量预算、遍历边界与进度接收器；<see langword="null"/> 使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels the check; cancellation throws <see cref="OperationCanceledException"/> and no destination is written. <para>取消检查；取消抛出 <see cref="OperationCanceledException"/>，不写入任何目标。</para></param>
    /// <returns>A structured check result listing every issue with severity, category, path or inode context and repair state. <para>结构化检查结果，列出每条发现的严重级别、分类、路径或 inode 上下文与修复状态。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image is too small, does not contain an EXT4 superblock, or its core geometry or descriptor table is unreadable. <para>镜像过小、不含 EXT4 超级块，或核心几何与描述符表不可读。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables features this maintenance implementation cannot process, such as <c>meta_bg</c> or <c>bigalloc</c>. <para>镜像启用了本维护实现无法处理的特性，例如 <c>meta_bg</c> 或 <c>bigalloc</c>。</para></exception>
    public static Task<Ext4MaintenanceCheckResult> CheckAsync(string inputPath, Ext4MaintenanceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var handle = Ext4MaintenanceImageSource.OpenReadable(inputPath);
            using var volume = Ext4MaintenanceVolume.Open(handle.Stream, writable: false, leaveOpen: true);
            var outcome = Ext4MaintenanceChecker.Run(volume, options, repair: false, cancellationToken);
            return new Ext4MaintenanceCheckResult
            {
                IsClean = outcome.IsClean,
                Issues = outcome.Issues,
                ErrorCount = outcome.ErrorCount,
                WarningCount = outcome.WarningCount,
                RepairedCount = outcome.RepairedCount,
                Summary = $"EXT4 check found {outcome.ErrorCount} errors and {outcome.WarningCount} warnings across {outcome.Issues.Count} findings.",
            };
        }, cancellationToken);
    }

    /// <summary>Repairs a raw or Android-sparse EXT4 image on a private copy and atomically publishes the result.
    /// <para>在私有副本上修复原始或 Android 稀疏 EXT4 镜像并原子发布结果。</para></summary>
    /// <param name="inputPath">Path of the source image; Android sparse containers are converted to raw before repair. <para>源镜像路径；Android 稀疏容器在修复前转换为原始镜像。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced atomically only after the repair completes and verifies. The destination may equal the source path. <para>目标镜像路径；已存在文件仅在修复完成并验证通过后被原子替换。目标路径可与源路径相同。</para></param>
    /// <param name="options">Finding budget, traversal bounds and progress sink; <see langword="null"/> uses defaults. <para>发现数量预算、遍历边界与进度接收器；<see langword="null"/> 使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels the repair; cancellation leaves the destination untouched and removes staging files. <para>取消修复；取消保持目标不变并清理暂存文件。</para></param>
    /// <returns>Repair findings with per-issue repair markers plus the remaining findings from the verification pass. <para>带逐条修复标记的修复发现，以及验证阶段仍然存在的发现。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image cannot be opened as EXT4. <para>镜像无法作为 EXT4 打开。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables unsupported maintenance features. <para>镜像启用了不支持的维护特性。</para></exception>
    public static Task<Ext4MaintenanceRepairResult> RepairAsync(string inputPath, string outputPath,
        Ext4MaintenanceOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var staged = Ext4MaintenanceImageSource.StageRawCopy(inputPath, outputPath, cancellationToken);
            try
            {
                List<Ext4MaintenanceIssue> issues;
                int repairedCount;
                using (var stream = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 65536))
                using (var volume = Ext4MaintenanceVolume.Open(stream, writable: true, leaveOpen: true))
                {
                    var outcome = Ext4MaintenanceChecker.Run(volume, options, repair: true, cancellationToken);
                    issues = outcome.Issues;
                    repairedCount = outcome.RepairedCount;
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var remaining = VerifyStaged(staged, options, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                Ext4MaintenanceImageSource.Publish(staged, outputPath);
                return new Ext4MaintenanceRepairResult
                {
                    IsClean = remaining.IsClean,
                    Issues = issues,
                    RemainingIssues = remaining.Issues,
                    RepairedCount = repairedCount,
                    Summary = $"EXT4 repair applied {repairedCount} fixes; verification found {remaining.ErrorCount} errors.",
                };
            }
            finally
            {
                Ext4MaintenanceImageSource.TryDelete(staged);
            }
        }, cancellationToken);
    }

    /// <summary>Dumps geometry, block groups, usage statistics and per-inode attributes, extents, xattrs and directory entries.
    /// <para>转储几何、块组、使用统计，以及逐 inode 的属性、extent、扩展属性与目录项。</para></summary>
    /// <param name="inputPath">Path of the source image; raw and Android-sparse inputs are accepted. <para>源镜像路径；接受原始与 Android 稀疏输入。</para></param>
    /// <param name="options">Traversal bounds, xattr value toggle and progress sink; <see langword="null"/> uses defaults. <para>遍历边界、扩展属性值开关与进度接收器；<see langword="null"/> 使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels the dump. <para>取消转储。</para></param>
    /// <returns>A structured dump containing geometry, groups, statistics and inode records. <para>包含几何、块组、统计与 inode 记录的结构化转储结果。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image cannot be opened as EXT4. <para>镜像无法作为 EXT4 打开。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables unsupported maintenance features. <para>镜像启用了不支持的维护特性。</para></exception>
    public static Task<Ext4MaintenanceDumpResult> DumpAsync(string inputPath, Ext4MaintenanceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var handle = Ext4MaintenanceImageSource.OpenReadable(inputPath);
            using var volume = Ext4MaintenanceVolume.Open(handle.Stream, writable: false, leaveOpen: true);
            return Ext4MaintenanceDumper.Run(volume, options, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Shrinks a raw or Android-sparse EXT4 image to its minimum block count and publishes the result.
    /// <para>将原始或 Android 稀疏 EXT4 镜像缩小到最小块数并发布结果。</para></summary>
    /// <param name="inputPath">Path of the source image. <para>源镜像路径。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced atomically on success and kept on failure or cancellation. <para>目标镜像路径；成功时原子替换已存在文件，失败或取消时保持不变。</para></param>
    /// <param name="repairBeforeResize">When <see langword="true"/>, repairs the private copy first and requires a clean result before resizing. <para>为 <see langword="true"/> 时先修复私有副本，并要求修复后结果干净才继续调整。</para></param>
    /// <param name="cancellationToken">Cancels staging, repair or resizing; the destination is left untouched. <para>取消暂存、修复或容量调整；目标保持不变。</para></param>
    /// <returns>The original and resulting block counts and verification findings. <para>原始与结果块数及验证发现。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image is invalid, the pre-resize check fails, or verification of the result fails. <para>镜像非法、调整前检查失败，或结果验证失败。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables features this resizer cannot process. <para>镜像启用了本调整器无法处理的特性。</para></exception>
    public static Task<Ext4MaintenanceResizeResult> MinimizeAsync(string inputPath, string outputPath,
        bool repairBeforeResize = false, CancellationToken cancellationToken = default)
        => MinimizeAsync(inputPath, outputPath, repairBeforeResize, null, cancellationToken);

    /// <summary>Shrinks a raw or Android-sparse EXT4 image to its minimum block count and publishes the result with explicit options.
    /// <para>使用显式选项将原始或 Android 稀疏 EXT4 镜像缩小到最小块数并发布结果。</para></summary>
    /// <param name="inputPath">Path of the source image. <para>源镜像路径。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced atomically on success and kept on failure or cancellation. <para>目标镜像路径；成功时原子替换已存在文件，失败或取消时保持不变。</para></param>
    /// <param name="repairBeforeResize">When <see langword="true"/>, repairs the private copy first and requires a clean result before resizing. <para>为 <see langword="true"/> 时先修复私有副本，并要求修复后结果干净才继续调整。</para></param>
    /// <param name="options">Finding budget, traversal bounds and progress sink; <see langword="null"/> uses defaults. <para>发现数量预算、遍历边界与进度接收器；<see langword="null"/> 使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels staging, repair or resizing; the destination is left untouched. <para>取消暂存、修复或容量调整；目标保持不变。</para></param>
    /// <returns>The original and resulting block counts and verification findings. <para>原始与结果块数及验证发现。</para></returns>
    /// <exception cref="FileSystemCorruptedException">The image is invalid, the pre-resize check fails, or verification of the result fails. <para>镜像非法、调整前检查失败，或结果验证失败。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables features this resizer cannot process. <para>镜像启用了本调整器无法处理的特性。</para></exception>
    public static Task<Ext4MaintenanceResizeResult> MinimizeAsync(string inputPath, string outputPath,
        bool repairBeforeResize, Ext4MaintenanceOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var staged = Ext4MaintenanceImageSource.StageRawCopy(inputPath, outputPath, cancellationToken);
            try
            {
                long originalBlocks;
                long originalSizeBytes;
                long resultBlocks;
                using (var stream = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 65536))
                using (var volume = Ext4MaintenanceVolume.Open(stream, writable: true, leaveOpen: true))
                {
                    originalBlocks = (long)volume.Superblock.BlocksCount;
                    originalSizeBytes = checked(originalBlocks * volume.BlockSize);
                    if (repairBeforeResize)
                    {
                        var repaired = Ext4MaintenanceChecker.Run(volume, options, repair: true, cancellationToken);
                        if (!repaired.IsClean)
                        {
                            throw new FileSystemCorruptedException(
                                $"EXT4 repair before minimization left {repaired.UnrepairedErrorCount} errors.");
                        }
                    }
                    else
                    {
                        var checkedResult = Ext4MaintenanceChecker.Run(volume, options, repair: false, cancellationToken);
                        if (!checkedResult.IsClean)
                        {
                            throw new FileSystemCorruptedException(
                                $"EXT4 check before minimization reported {checkedResult.UnrepairedErrorCount} errors.");
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    options.Progress?.Report(new Ext4MaintenanceProgress { Stage = "resize", Processed = 0, Total = 1 });
                    cancellationToken.ThrowIfCancellationRequested();
                    Ext4MaintenanceResizer.ShrinkToMinimum(volume, cancellationToken);
                    resultBlocks = (long)volume.Superblock.BlocksCount;
                    cancellationToken.ThrowIfCancellationRequested();
                    options.Progress?.Report(new Ext4MaintenanceProgress { Stage = "resize", Processed = 1, Total = 1 });
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var verification = VerifyStaged(staged, options, cancellationToken);
                if (!verification.IsClean)
                {
                    throw new FileSystemCorruptedException(
                        $"EXT4 minimization result failed verification with {verification.ErrorCount} errors.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                Ext4MaintenanceImageSource.Publish(staged, outputPath);
                var resultSizeBytes = checked(resultBlocks * (originalSizeBytes / originalBlocks));
                return new Ext4MaintenanceResizeResult
                {
                    OriginalBlockCount = originalBlocks,
                    ResultBlockCount = resultBlocks,
                    OriginalSizeBytes = originalSizeBytes,
                    ResultSizeBytes = resultSizeBytes,
                    Issues = verification.Issues,
                    IsClean = verification.IsClean,
                    Summary = $"EXT4 minimized from {originalBlocks} to {resultBlocks} blocks ({resultSizeBytes} bytes).",
                };
            }
            finally
            {
                Ext4MaintenanceImageSource.TryDelete(staged);
            }
        }, cancellationToken);
    }

    /// <summary>Resizes a raw or Android-sparse EXT4 image to an exact byte size, growing or shrinking as needed, and publishes the result.
    /// <para>将原始或 Android 稀疏 EXT4 镜像调整到精确字节大小（按需扩容或缩容）并发布结果。</para></summary>
    /// <param name="inputPath">Path of the source image. <para>源镜像路径。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced atomically on success and kept on failure or cancellation. <para>目标镜像路径；成功时原子替换已存在文件，失败或取消时保持不变。</para></param>
    /// <param name="targetSizeBytes">Requested filesystem size in bytes; must be positive and a multiple of the image block size. <para>请求的文件系统大小（字节）；必须为正且为镜像块大小的整数倍。</para></param>
    /// <param name="cancellationToken">Cancels staging or resizing; the destination is left untouched. <para>取消暂存或容量调整；目标保持不变。</para></param>
    /// <returns>The original and resulting block counts and verification findings. <para>原始与结果块数及验证发现。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="targetSizeBytes"/> is not a multiple of the filesystem block size. <para><paramref name="targetSizeBytes"/> 不是文件系统块大小的整数倍。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The image is invalid, the pre-resize check fails, the requested size is below the minimum, or verification fails. <para>镜像非法、调整前检查失败、请求大小低于最小值，或验证失败。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables features this resizer cannot process. <para>镜像启用了本调整器无法处理的特性。</para></exception>
    public static Task<Ext4MaintenanceResizeResult> ResizeAsync(string inputPath, string outputPath, long targetSizeBytes,
        CancellationToken cancellationToken = default)
        => ResizeAsync(inputPath, outputPath, targetSizeBytes, null, cancellationToken);

    /// <summary>Resizes a raw or Android-sparse EXT4 image to an exact byte size with explicit options.
    /// <para>使用显式选项将原始或 Android 稀疏 EXT4 镜像调整到精确字节大小。</para></summary>
    /// <param name="inputPath">Path of the source image. <para>源镜像路径。</para></param>
    /// <param name="outputPath">Destination image path; an existing file is replaced atomically on success and kept on failure or cancellation. <para>目标镜像路径；成功时原子替换已存在文件，失败或取消时保持不变。</para></param>
    /// <param name="targetSizeBytes">Requested filesystem size in bytes; must be positive and a multiple of the image block size. <para>请求的文件系统大小（字节）；必须为正且为镜像块大小的整数倍。</para></param>
    /// <param name="options">Finding budget, traversal bounds and progress sink; <see langword="null"/> uses defaults. <para>发现数量预算、遍历边界与进度接收器；<see langword="null"/> 使用默认值。</para></param>
    /// <param name="cancellationToken">Cancels staging or resizing; the destination is left untouched. <para>取消暂存或容量调整；目标保持不变。</para></param>
    /// <returns>The original and resulting block counts and verification findings. <para>原始与结果块数及验证发现。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="targetSizeBytes"/> is not a multiple of the filesystem block size. <para><paramref name="targetSizeBytes"/> 不是文件系统块大小的整数倍。</para></exception>
    /// <exception cref="FileSystemCorruptedException">The image is invalid, the pre-resize check fails, the requested size is below the minimum, or verification fails. <para>镜像非法、调整前检查失败、请求大小低于最小值，或验证失败。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">The image enables features this resizer cannot process. <para>镜像启用了本调整器无法处理的特性。</para></exception>
    public static Task<Ext4MaintenanceResizeResult> ResizeAsync(string inputPath, string outputPath, long targetSizeBytes,
        Ext4MaintenanceOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetSizeBytes);
        options ??= new Ext4MaintenanceOptions();
        options.Validate();
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var staged = Ext4MaintenanceImageSource.StageRawCopy(inputPath, outputPath, cancellationToken);
            try
            {
                long originalBlocks;
                long originalSizeBytes;
                long resultBlocks;
                int blockSize;
                using (var stream = new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 65536))
                using (var volume = Ext4MaintenanceVolume.Open(stream, writable: true, leaveOpen: true))
                {
                    blockSize = volume.BlockSize;
                    if (targetSizeBytes % blockSize != 0)
                    {
                        throw new ArgumentException("Target size must be a multiple of the filesystem block size.",
                            nameof(targetSizeBytes));
                    }

                    originalBlocks = (long)volume.Superblock.BlocksCount;
                    originalSizeBytes = checked(originalBlocks * blockSize);
                    var targetBlocks = targetSizeBytes / blockSize;
                    var checkedResult = Ext4MaintenanceChecker.Run(volume, options, repair: false, cancellationToken);
                    if (!checkedResult.IsClean)
                    {
                        throw new FileSystemCorruptedException(
                            $"EXT4 check before resizing reported {checkedResult.UnrepairedErrorCount} errors.");
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    options.Progress?.Report(new Ext4MaintenanceProgress { Stage = "resize", Processed = 0, Total = 1 });
                    cancellationToken.ThrowIfCancellationRequested();
                    Ext4MaintenanceResizer.ResizeTo(volume, targetBlocks, cancellationToken);
                    resultBlocks = (long)volume.Superblock.BlocksCount;
                    cancellationToken.ThrowIfCancellationRequested();
                    options.Progress?.Report(new Ext4MaintenanceProgress { Stage = "resize", Processed = 1, Total = 1 });
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var verification = VerifyStaged(staged, options, cancellationToken);
                if (!verification.IsClean)
                {
                    throw new FileSystemCorruptedException(
                        $"EXT4 resize result failed verification with {verification.ErrorCount} errors.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                Ext4MaintenanceImageSource.Publish(staged, outputPath);
                var resultSizeBytes = checked(resultBlocks * blockSize);
                return new Ext4MaintenanceResizeResult
                {
                    OriginalBlockCount = originalBlocks,
                    ResultBlockCount = resultBlocks,
                    OriginalSizeBytes = originalSizeBytes,
                    ResultSizeBytes = resultSizeBytes,
                    Issues = verification.Issues,
                    IsClean = verification.IsClean,
                    Summary = $"EXT4 resized from {originalBlocks} to {resultBlocks} blocks ({resultSizeBytes} bytes).",
                };
            }
            finally
            {
                Ext4MaintenanceImageSource.TryDelete(staged);
            }
        }, cancellationToken);
    }

    private static Ext4MaintenanceCheckOutcome VerifyStaged(string stagedPath, Ext4MaintenanceOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = new FileStream(stagedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536);
        using var volume = Ext4MaintenanceVolume.Open(stream, writable: false, leaveOpen: true);
        return Ext4MaintenanceChecker.Run(volume, options, repair: false, cancellationToken);
    }
}