using System.Text;
using UotanStudio.Core.IO;
using UotanStudio.Core.Streams;
using UotanStudio.FileSystem.Ext4.Planner;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Paths;

namespace UotanStudio.FileSystem.Ext4.Builder;

/// <summary>
/// Builds raw ext4 filesystem images from a host directory with the in-process layout planner. The layout — superblock, block groups, descriptors, bitmaps, inode tables, extents, journal and special inodes — follows the selected profile; a request outside the supported capability surface is refused rather than approximated.
/// <para>使用进程内布局规划器从宿主目录构建原始 ext4 文件系统镜像。布局（超级块、块组、描述符、位图、inode 表、extent、日志与特殊 inode）遵循所选配置；超出支持能力面的请求会被拒绝，而不是近似处理。</para>
/// </summary>
/// <remarks>The image is always published atomically: a temporary file in the destination directory is fully written and flushed before it replaces the destination, so a failed or cancelled build leaves the previous image untouched. The temporary file and final output must lie outside the source tree, otherwise the build is rejected.
/// <para>镜像一律原子发布：目标同目录的临时文件完整写入并落盘后才替换目标，因此失败或被取消的构建不会改动先前的镜像。临时文件与最终输出必须位于源目录树之外，否则构建被拒绝。</para></remarks>
public sealed class Ext4Builder
{
    /// <summary>Builds an ext4 image from sourceDirectory and returns it as a byte array.
    /// <para>从 sourceDirectory 构建 ext4 镜像并以字节数组返回。</para></summary>
    /// <param name="sourceDirectory">Host directory whose full tree is packed into the image; it must exist. <para>被完整打包进镜像的主机目录；必须存在。</para></param>
    /// <param name="options">Layout options; <see langword="null"/> uses <see cref="Ext4Options"/> defaults. Invalid or unsupported values are rejected. <para>布局选项；<see langword="null"/> 时使用 <see cref="Ext4Options"/> 默认值。非法或不支持的取值会被拒绝。</para></param>
    /// <returns>The complete filesystem image as a single byte array. <para>以单一字节数组返回的完整文件系统镜像。</para></returns>
    [Obsolete("Builds the entire image in memory. Use Build(sourceDirectory, outputPath) or Build(sourceDirectory, Stream) instead.")]
    public static byte[] Build(string sourceDirectory, Ext4Options? options = null)
    {
        var stagingPath = Path.Combine(PathRoots.TempRoot, $"uotan-ext4-{Guid.NewGuid():N}.tmp");
        var effective = Validate(sourceDirectory, options, [stagingPath]);
        using var image = new MemoryStream();
        BuildPlannedStream(sourceDirectory, image, effective, stagingPath);
        if (image.TryGetBuffer(out var buffer) && buffer.Offset == 0 && buffer.Count == buffer.Array!.Length)
        {
            return buffer.Array;
        }

        return [.. buffer];
    }

    /// <summary>Builds an ext4 image from sourceDirectory and writes it to outputPath.
    /// <para>从 sourceDirectory 构建 ext4 镜像并写入 outputPath。</para></summary>
    /// <param name="sourceDirectory">Host directory tree packed into the image; it must exist. <para>被打包的主机目录树；必须存在。</para></param>
    /// <param name="outputPath">Destination image path; written through a temporary file in the same directory and published by an atomic move that overwrites an existing target. The destination and its staging file must lie outside the source tree. <para>目标镜像路径；先写入同目录临时文件，再以覆盖式原子移动发布。目标及其暂存文件必须位于源目录树之外。</para></param>
    /// <param name="options">Layout options; <see langword="null"/> uses <see cref="Ext4Options"/> defaults. Invalid or unsupported values are rejected. <para>布局选项；<see langword="null"/> 时使用 <see cref="Ext4Options"/> 默认值。非法或不支持的取值会被拒绝。</para></param>
    /// <param name="progress">Optional write progress; the planner reports one completed <c>(image length, image length)</c> sample after publication, and <c>null</c> disables reporting. <para>可选写作进度；规划器在发布后报告一次已完成的 <c>(镜像长度, 镜像长度)</c> 样本；<c>null</c> 表示不报告。</para></param>
    public static void Build(string sourceDirectory, string outputPath, Ext4Options? options = null, IProgress<(long Processed, long Total)>? progress = null)
    {
        var fullOutputPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullOutputPath)!;
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        var effective = Validate(sourceDirectory, options, [fullOutputPath, temporaryPath]);
        BuildPlannedPath(sourceDirectory, fullOutputPath, temporaryPath, effective, progress);
    }

    /// <summary>Builds an ext4 image from sourceDirectory and streams it to output.
    /// <para>从 sourceDirectory 构建 ext4 镜像并流式写入 output。</para></summary>
    /// <param name="sourceDirectory">Host directory tree packed into the image; it must exist. <para>被打包的主机目录树；必须存在。</para></param>
    /// <param name="output">Writable stream receiving the image at its current position; ownership stays with the caller. A non-writable stream throws <see cref="ArgumentException"/>. The image is staged in a temporary file outside the source tree and copied exactly into the stream. <para>在当前位置接收镜像的可写流；所有权仍归调用方。流不可写时抛出 <see cref="ArgumentException"/>。镜像先暂存到源目录树之外的临时文件，再精确复制到流中。</para></param>
    /// <param name="options">Layout options; <see langword="null"/> uses <see cref="Ext4Options"/> defaults. Invalid or unsupported values are rejected. <para>布局选项；<see langword="null"/> 时使用 <see cref="Ext4Options"/> 默认值。非法或不支持的取值会被拒绝。</para></param>
    public static void Build(string sourceDirectory, Stream output, Ext4Options? options = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        string[] excludedFiles = output is FileStream fileStream ? [Path.GetFullPath(fileStream.Name)] : [];
        var stagingPath = Path.Combine(PathRoots.TempRoot, $"uotan-ext4-{Guid.NewGuid():N}.tmp");
        var outputPaths = excludedFiles.Append(Path.GetFullPath(stagingPath)).ToArray();
        var effective = Validate(sourceDirectory, options, outputPaths);
        BuildPlannedStream(sourceDirectory, output, effective, stagingPath);
    }

    private static Ext4Options Validate(string sourceDirectory, Ext4Options? options, IReadOnlyCollection<string> outputPaths)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        options ??= new Ext4Options();
        if (options.BlockSize is not (1024 or 2048 or 4096))
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 planner supports 1024, 2048 and 4096-byte blocks; {options.BlockSize} is not supported.");
        }

        if (options.VolumeName is { } volumeName)
        {
            var volumeNameBytes = Encoding.UTF8.GetByteCount(volumeName);
            if (volumeNameBytes > 16)
            {
                throw new InvalidOperationException(
                    $"EXT4 volume name is not representable: {volumeNameBytes} UTF-8 bytes exceed the 16-byte s_volume_name field: '{volumeName}'.");
            }
        }

        if (options.JournalBlocks is { } journalBlocks && (journalBlocks < 1024 || journalBlocks > 10240000))
        {
            throw new ArgumentOutOfRangeException(nameof(options.JournalBlocks), "Journal block count must be between 1024 and 10240000.");
        }

        if (options.RaidStride is { } raidStride && (raidStride < 0 || raidStride > 65535))
        {
            throw new ArgumentOutOfRangeException(nameof(options.RaidStride), "RAID stride must be between 0 and 65535 blocks.");
        }

        if (options.RaidStripeWidth is { } stripeWidth && (stripeWidth < 0 || stripeWidth > uint.MaxValue))
        {
            throw new ArgumentOutOfRangeException(nameof(options.RaidStripeWidth), "RAID stripe width must be between 0 and 4294967295 blocks.");
        }

        if (options.ReservedUid is { } reservedUid && (reservedUid < 0 || reservedUid > 65535))
        {
            throw new ArgumentOutOfRangeException(nameof(options.ReservedUid), "Reserved block user id must be between 0 and 65535.");
        }

        if (options.ReservedGid is { } reservedGid && (reservedGid < 0 || reservedGid > 65535))
        {
            throw new ArgumentOutOfRangeException(nameof(options.ReservedGid), "Reserved block group id must be between 0 and 65535.");
        }

        if (options.FlexBgSize is { } flexBgSize && (flexBgSize < 1 || flexBgSize > 32768 || (flexBgSize & (flexBgSize - 1)) != 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options.FlexBgSize), "The flex_bg size must be a power of two from 1 through 32768.");
        }

        if (options.ReservedBlocksPercent is { } reservedPercent && (double.IsNaN(reservedPercent) || reservedPercent < 0 || reservedPercent > 50))
        {
            throw new ArgumentOutOfRangeException(nameof(options.ReservedBlocksPercent), "Reserved block percentage must be between 0 and 50.");
        }

        var sourceFullPath = Path.GetFullPath(sourceDirectory);
        foreach (var outputPath in outputPaths)
        {
            if (IsPathInsideDirectory(outputPath, sourceFullPath))
            {
                throw new FileSystemUnsupportedFeatureException(
                    $"The EXT4 planner cannot write '{outputPath}' because it lies inside the source directory.");
            }
        }

        if (!Directory.Exists(sourceDirectory))
        {
            throw new DirectoryNotFoundException($"Source directory not found: '{sourceDirectory}'.");
        }

        return options;
    }

    private static bool IsPathInsideDirectory(string candidatePath, string directoryPath)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directoryPath));
        var candidate = Path.GetFullPath(candidatePath);
        if (Path.DirectorySeparatorChar != '/')
        {
            directory = directory.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
            candidate = candidate.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(candidate, directory, comparison))
        {
            return true;
        }

        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, comparison);
    }

    private static Ext4PlannerOptions CreatePlannerOptions(string sourceDirectory, Ext4Options options)
    {
        var plan = FileSystemEditPlan.Current;
        return new Ext4PlannerOptions
        {
            BlockSize = options.BlockSize,
            InodeSize = options.InodeSize,
            Profile = options.Profile,
            Features = options.Features,
            TargetSizeBytes = options.TargetSizeBytes,
            Uuid = options.Uuid ?? (byte[])Ext4PlannerOptions.DefaultUuid.Clone(),
            HashSeed = options.HashSeed ?? (byte[])Ext4PlannerOptions.DefaultHashSeed.Clone(),
            FakeTime = options.BuildTime ?? Ext4PlannerOptions.DefaultFakeTime,
            ReservedBlocksPercent = options.ReservedBlocksPercent ?? 1.0,
            VolumeLabel = options.VolumeName,
            JournalBlocks = options.JournalBlocks ?? 0,
            RaidStride = options.RaidStride ?? 0,
            RaidStripeWidth = options.RaidStripeWidth is { } stripeWidth ? checked((uint)stripeWidth) : 0,
            ReservedUid = checked((ushort)(options.ReservedUid ?? 0)),
            ReservedGid = checked((ushort)(options.ReservedGid ?? 0)),
            FlexBgSize = options.FlexBgSize,
            CopyHostExtendedAttributes = options.CopyHostExtendedAttributes,
            InodesCount = options.InodesCount ?? 0,
            InodeRatio = options.InodeRatio ?? 0,
            FsConfigPath = options.FsConfigPath,
            FileContextsPath = options.FileContextsPath,
            MountPoint = options.MountPoint,
            ExcludePaths = options.ExcludePaths ?? (plan is null ? null : FileSystemPreservation.CollectExt4Exclusions(plan, sourceDirectory)),
            FileXattrs = options.FileXattrs ?? (plan is null ? null : FileSystemPreservation.CollectExt4FileXattrs(plan)),
            FileMetadata = options.FileMetadata ?? (plan is null ? null : FileSystemPreservation.CollectExt4FileMetadata(plan)),
            RenamedHostPaths = options.RenamedHostPaths ?? (plan is null ? null : FileSystemPreservation.CollectExt4RenamedHostPaths(plan, sourceDirectory)),
        };
    }

    private static void ValidatePlannerOptions(Ext4PlannerOptions plannerOptions)
    {
        try
        {
            plannerOptions.Validate();
        }
        catch (NotSupportedException exception)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 planner cannot express this build: {exception.Message}", exception);
        }
    }

    private static void RunPlanner(string sourceDirectory, string outputPath, Ext4PlannerOptions plannerOptions, CancellationToken cancellationToken)
    {
        try
        {
            Ext4PlannerImageBuilder.Build(sourceDirectory, outputPath, plannerOptions, cancellationToken);
        }
        catch (NotSupportedException exception)
        {
            throw new FileSystemUnsupportedFeatureException(
                $"The EXT4 planner cannot express this build: {exception.Message}", exception);
        }
        catch (ArgumentOutOfRangeException exception) when (plannerOptions.InodesCount == 0
            && exception.ParamName == nameof(Ext4PlannerOptions.InodesCount))
        {
            throw new InvalidOperationException(
                $"Requested EXT4 capacity cannot hold the filesystem metadata and content: {exception.Message}", exception);
        }
    }

    private static void BuildPlannedPath(string sourceDirectory, string fullOutputPath, string temporaryPath, Ext4Options options,
        IProgress<(long Processed, long Total)>? progress)
    {
        var plannerOptions = CreatePlannerOptions(sourceDirectory, options);
        ValidatePlannerOptions(plannerOptions);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
        try
        {
            RunPlanner(sourceDirectory, temporaryPath, plannerOptions, options.CancellationToken);
            options.CancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(temporaryPath, fullOutputPath);
            if (progress is not null)
            {
                var length = new FileInfo(fullOutputPath).Length;
                progress.Report((length, length));
            }
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    private static void BuildPlannedStream(string sourceDirectory, Stream output, Ext4Options options, string stagingPath)
    {
        var plannerOptions = CreatePlannerOptions(sourceDirectory, options);
        ValidatePlannerOptions(plannerOptions);
        try
        {
            RunPlanner(sourceDirectory, stagingPath, plannerOptions, options.CancellationToken);
            using var staged = new FileStream(stagingPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            StreamCopy.CopyExactly(staged, output, staged.Length, options.CancellationToken);
            if (output.CanSeek && StreamResize.SupportsResizeWithoutMutation(output))
            {
                output.SetLength(output.Position);
            }
        }
        finally
        {
            try { File.Delete(stagingPath); } catch { }
        }
    }
}