using System.Text;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.Core;
using UotanStudio.Firmware.Core.IO;
using UotanStudio.Firmware.Core.Streams;
using UotanStudio.Firmware.Diagnostics;
using UotanStudio.Firmware.FileSystem.F2fs.Models;
using UotanStudio.Firmware.FileSystem.Metadata;
using UotanStudio.Firmware.FileSystem.Native;
using UotanStudio.Firmware.FileSystem.Rebuilding;
using UotanStudio.Hash.F2fsDentryHash;

namespace UotanStudio.Firmware.FileSystem.F2fs;

public sealed partial class F2fsBuilder
{
    private const uint RootIno = 3;
    private const uint NodeIno = 1;
    private const uint MetaIno = 2;
    private const ushort ModeRegularFile = 0x81A4;
    private const ushort ModeDirectory = 0x41ED;
    private const ushort ModeSymbolicLink = 0xA1FF;
    private const uint Segment0Blkaddr = 512;
    private const uint CkptSegments = 2;
    private const int BlocksPerSeg = 512;
    private const uint OverprovSlackSegments = 8;

    private const uint RsvdSegments = 6;

    private const uint OverprovPercent = 5;

    private const int CpPackTotalBlocks = 6;

    private const int CompactDataEntryCap = (F2fsNode.NodeSize - SumFooterSize - 2 * SumJournalSize) / SummarySize;

    private const int SumJournalSize = F2fsNode.NodeSize - SumFooterSize - EntriesInSum * SummarySize;

    private const byte SegTypeHotData = 0;
    private const byte SegTypeWarmData = 1;
    private const byte SegTypeColdData = 2;
    private const byte SegTypeHotNode = 3;
    private const byte SegTypeWarmNode = 4;
    private const byte SegTypeColdNode = 5;

    private const int EntriesInSum = 512;
    private const int SummarySize = 7;
    private const int SumFooterSize = 5;

    private const uint FeatureCompression = 0x0000_2000;

    private const uint FeatureEncryption = 0x0000_0001;

    private const uint FeatureExtraAttr = 0x0000_0008;

    private const uint FeatureProjectQuota = 0x0000_0010;

    private const uint FeatureFlexibleInlineXattr = 0x0000_0040;

    private const uint FeatureQuotaInode = 0x0000_0080;

    private const uint FeatureInodeCrtime = 0x0000_0100;

    private const uint FeatureLostFound = 0x0000_0200;

    private const uint FeatureVerity = 0x0000_0400;

    private const uint FeatureSuperblockChecksum = 0x0000_0800;

    private const uint FeatureCasefold = 0x0000_1000;

    private const uint RebuildFeatureMask = FeatureEncryption | FeatureExtraAttr | FeatureProjectQuota
        | FeatureFlexibleInlineXattr | FeatureQuotaInode | FeatureInodeCrtime | FeatureLostFound
        | FeatureVerity | FeatureSuperblockChecksum | FeatureCasefold | FeatureCompression;

    private const uint CasefoldInodeFlag = 0x4000_0000;

    private const int TotalExtraAttrWords = F2fsInode.TotalExtraAttrWords;

    private const int MaxInlineXattrWords = F2fsInode.MaxInlineXattrWords;

    private const uint MaxDirHashDepth = 63;

    /// <summary>Builds an F2FS image from sourceDirectory and returns it as a byte array.
    /// <para>从 sourceDirectory 构建 f2fs 镜像并以字节数组返回。</para></summary>
    /// <param name="sourceDirectory">Source directory tree whose files, directories and symlinks are embedded in the image.
    /// <para>要写入镜像的源目录树，其中的文件、目录与符号链接都会入图。</para></param>
    /// <param name="options">Layout, sparse and compression options; <see langword="null"/> applies the defaults.
    /// <para>布局、稀疏与压缩选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <returns>The complete F2FS image bytes.<para>完整的 F2FS 镜像字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="sourceDirectory"/> is <see langword="null"/>.
    /// <para><paramref name="sourceDirectory"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">The built image is larger than the maximum byte-array length.
    /// <para>构建出的镜像超过字节数组的最大长度。</para></exception>
    [Obsolete("Loads the entire image into memory. Use Build(sourceDirectory, outputPath) or Build(sourceDirectory, Stream) instead.")]
    public static byte[] Build(string sourceDirectory, F2fsOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        var temporaryPath = Path.Combine(Path.GetTempPath(), $"uotan-f2fs-{Guid.NewGuid():N}.tmp");
        try
        {
            Build(sourceDirectory, temporaryPath, options);
            using var image = new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (image.Length > Array.MaxLength)
            {
                throw new InvalidOperationException($"Image size {image.Length} exceeds the maximum byte-array length.");
            }

            var result = new byte[(int)image.Length];
            image.ReadExactly(result);
            return result;
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    /// <summary>Builds an F2FS image from sourceDirectory and atomically writes it to outputPath (a temporary file in the same directory is flushed first, then moved over the destination).
    /// <para>从 sourceDirectory 构建 f2fs 镜像并原子写入 outputPath （先写同目录临时文件，刷新成功后再覆盖目标）。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed; the destination and staging files are excluded from the scan.
    /// <para>要嵌入的源目录树；目标文件与暂存文件会在扫描时排除。</para></param>
    /// <param name="outputPath">Destination image path; its parent directory is created and an existing file is replaced. With <c>AndroidNativeProfile</c> the native tool chain writes this path instead of the staged build.
    /// <para>目标镜像路径；会自动创建父目录并覆盖已有文件。启用 <c>AndroidNativeProfile</c> 时改由原生工具 写入该路径。</para></param>
    /// <param name="options">Layout, sparse and compression options; <see langword="null"/> applies the defaults.
    /// <para>布局、稀疏与压缩选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <exception cref="ArgumentException"><paramref name="sourceDirectory"/> is blank.
    /// <para><paramref name="sourceDirectory"/> 为空白字符串。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="outputPath"/> is <see langword="null"/>.
    /// <para><paramref name="outputPath"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The source directory does not exist.
    /// <para>源目录不存在。</para></exception>
    /// <exception cref="OperationCanceledException"><c>options.CancellationToken</c> is cancelled before or during the build.
    /// <para><c>options.CancellationToken</c> 在构建前或构建中被取消。</para></exception>
    /// <remarks>This is the explicit synchronous boundary of the F2FS build. The managed pipeline is synchronous code; the AndroidNativeProfile branch waits on the WSL native-tool asynchronous pipeline at this synchronous boundary because the native builder only exposes an asynchronous implementation. Asynchronous callers should use <see cref="BuildAsync"/> instead.
    /// <para>本方法是 F2FS 构建的显式同步边界。托管管线本身是同步代码；由于原生构建器只提供异步实现， AndroidNativeProfile 分支在该同步边界上等待经由 WSL 原生工具的异步管线。异步调用方应改用 <see cref="BuildAsync"/>。</para></remarks>
    public static void Build(string sourceDirectory, string outputPath, F2fsOptions? options = null)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        if (options?.AndroidNativeProfile == true)
        {
            options.Validate();
            AndroidF2fsImageBuilder.BuildAsync(sourceDirectory, outputPath, options.AndroidImageSizeBytes!.Value,
                new NativeFileSystemTools(options.NativeWslDistribution), fsConfigPath: options.FsConfigPath,
                fileContextsPath: options.FileContextsPath, enableCompression: options.EnableCompression,
                compressionAlgorithm: options.CompressionAlgorithm,
                cancellationToken: options.CancellationToken).GetAwaiter().GetResult();
            return;
        }
        BuildManaged(sourceDirectory, outputPath, options);
    }

    /// <summary>
    /// Managed F2FS build path with byte progress for the data planning stage.
    /// <para>带数据规划阶段字节进度的托管 F2FS 构建路径。</para>
    /// </summary>
    internal static void BuildWithProgress(string sourceDirectory, string outputPath, F2fsOptions? options,
        IProgress<(long Processed, long Total)>? progress)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        if (options?.AndroidNativeProfile == true)
        {
            Build(sourceDirectory, outputPath, options);
            return;
        }
        BuildManaged(sourceDirectory, outputPath, options, progress);
    }

    /// <summary>Builds an F2FS image from sourceDirectory and atomically writes it to outputPath.
    /// <para>从 sourceDirectory 构建 f2fs 镜像并原子写入 outputPath。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed; the destination and staging files are excluded from the scan.
    /// <para>要嵌入的源目录树；目标文件与暂存文件会在扫描时排除。</para></param>
    /// <param name="outputPath">Destination image path; its parent directory is created and an existing file is replaced. With <c>AndroidNativeProfile</c> the native tool chain writes this path instead of the staged build.
    /// <para>目标镜像路径；会自动创建父目录并覆盖已有文件。启用 <c>AndroidNativeProfile</c> 时改由原生工具 写入该路径。</para></param>
    /// <param name="options">Layout, sparse and compression options; <see langword="null"/> applies the defaults.
    /// <para>布局、稀疏与压缩选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <returns>A task that completes once the image has been published to <paramref name="outputPath"/>.
    /// <para>任务在镜像发布到 <paramref name="outputPath"/> 后完成。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="sourceDirectory"/> is blank.
    /// <para><paramref name="sourceDirectory"/> 为空白字符串。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="outputPath"/> is <see langword="null"/>.
    /// <para><paramref name="outputPath"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The source directory does not exist.
    /// <para>源目录不存在。</para></exception>
    /// <exception cref="OperationCanceledException"><c>options.CancellationToken</c> is cancelled before or during the build.
    /// <para><c>options.CancellationToken</c> 在构建前或构建中被取消。</para></exception>
    /// <remarks>The AndroidNativeProfile branch directly awaits the WSL native-tool pipeline; the managed pipeline is synchronous CPU and file I/O work executed by this method before the task completes.
    /// <para>AndroidNativeProfile 分支直接等待经由 WSL 原生工具的管线；托管管线是同步的 CPU 与文件 I/O 工作， 由本方法在任务完成前执行。</para></remarks>
    public static async Task BuildAsync(string sourceDirectory, string outputPath, F2fsOptions? options = null)
    {
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentNullException.ThrowIfNull(outputPath);
        if (options?.AndroidNativeProfile == true)
        {
            options.Validate();
            await AndroidF2fsImageBuilder.BuildAsync(sourceDirectory, outputPath, options.AndroidImageSizeBytes!.Value,
                new NativeFileSystemTools(options.NativeWslDistribution), fsConfigPath: options.FsConfigPath,
                fileContextsPath: options.FileContextsPath, enableCompression: options.EnableCompression,
                compressionAlgorithm: options.CompressionAlgorithm,
                cancellationToken: options.CancellationToken).ConfigureAwait(false);
            return;
        }
        BuildManaged(sourceDirectory, outputPath, options);
    }

    /// <summary>Managed (non-native) F2FS build path shared by <see cref="Build(string, string, F2fsOptions?)"/> and <see cref="BuildAsync"/>. <para><see cref="Build(string, string, F2fsOptions?)"/> 与 <see cref="BuildAsync"/> 共用的托管（非本机工具）F2FS 构建路径。</para></summary>
    private static void BuildManaged(string sourceDirectory, string outputPath, F2fsOptions? options,
        IProgress<(long Processed, long Total)>? progress = null)
    {
        var fullOutputPath = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        var temporaryPath = Path.Combine(outputDirectory, $".{Path.GetFileName(fullOutputPath)}.{Guid.NewGuid():N}.tmp");
        Directory.CreateDirectory(outputDirectory);
        var cancellationToken = options?.CancellationToken ?? default;
        cancellationToken.ThrowIfCancellationRequested();
        var root = CollectNodes(Path.GetFullPath(sourceDirectory), [fullOutputPath, temporaryPath], cancellationToken);

        try
        {
            using (var temporary = new FileStream(
                       temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
                       FileOptions.SequentialScan))
            {
                WriteImageCore(root, temporary, 0, freshDestination: true, options, progress);
                cancellationToken.ThrowIfCancellationRequested();
                temporary.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            AtomicPublish.Publish(temporaryPath, fullOutputPath);
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    /// <summary>Builds an F2FS image from sourceDirectory starting at the output stream's current position.
    /// <para>从 sourceDirectory 构建 f2fs 镜像并从输出流当前 Position 写入。</para></summary>
    /// <param name="sourceDirectory">Source directory tree to embed; a <see cref="FileStream"/> output and the staging file are excluded from the scan.
    /// <para>要嵌入的源目录树；输出若为 <see cref="FileStream"/> 以及暂存文件会在扫描时排除。</para></param>
    /// <param name="output">Writable destination stream; the image is written from the current position, and a stream that cannot be resized without mutation receives the image via a temporary staging file.
    /// <para>可写的目标流；镜像从当前 Position 写入，无法无损改长的流经临时暂存文件转写。</para></param>
    /// <param name="options">Layout, sparse and compression options; <see langword="null"/> applies the defaults.
    /// <para>布局、稀疏与压缩选项；为 <see langword="null"/> 时使用默认值。</para></param>
    /// <exception cref="NotSupportedException"><c>options.AndroidNativeProfile</c> is enabled; native builds need a file path.
    /// <para>启用了 <c>options.AndroidNativeProfile</c>；原生构建要求文件输出路径。</para></exception>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is <see langword="null"/>.
    /// <para><paramref name="output"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="output"/> is not writable.
    /// <para><paramref name="output"/> 不可写。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The source directory does not exist.
    /// <para>源目录不存在。</para></exception>
    /// <exception cref="OperationCanceledException"><c>options.CancellationToken</c> is cancelled before or during the build.
    /// <para><c>options.CancellationToken</c> 在构建前或构建中被取消。</para></exception>
    public static void Build(string sourceDirectory, Stream output, F2fsOptions? options = null)
    {
        if (options?.AndroidNativeProfile == true)
        {
            throw ErrorCodeTag.Tag(new NotSupportedException("Android native F2FS builds require a file output path."), FirmwareErrorCodes.FileSystemCorrupted);
        }
        FileSystemPreservation.RejectLossyDirectoryRebuild(sourceDirectory);
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The output stream must be writable.", nameof(output));
        }

        string[] excludedPaths = output is FileStream fileStream
            ? [Path.GetFullPath(fileStream.Name)]
            : [];
        var temporaryPath = Path.Combine(Path.GetTempPath(), $"uotan-f2fs-{Guid.NewGuid():N}.tmp");
        var stagingExclusions = excludedPaths.Append(Path.GetFullPath(temporaryPath)).ToArray();
        var cancellationToken = options?.CancellationToken ?? default;
        cancellationToken.ThrowIfCancellationRequested();
        var root = CollectNodes(Path.GetFullPath(sourceDirectory), stagingExclusions, cancellationToken);
        if (output.CanSeek && StreamResize.SupportsResizeWithoutMutation(output))
        {
            WriteImageCore(root, output, output.Position, freshDestination: false, options);
            return;
        }

        try
        {
            using (var staging = new FileStream(
                       temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16,
                       FileOptions.SequentialScan))
            {
                WriteImageCore(root, staging, 0, freshDestination: true, options);
                staging.Position = 0;
                staging.CopyTo(output);
            }
        }
        finally
        {
            try { File.Delete(temporaryPath); } catch { }
        }
    }

    /// <summary>Applies owner, mode and binary xattr overrides, including SELinux labels, before data/node allocation. <para>在数据块与节点分配之前应用所有者、模式与二进制扩展属性覆盖，其中含 SELinux 标签。</para></summary>
    private static void ApplyFsConfigOverrides(List<BuildNode> ordered, F2fsOptions options)
    {
        if (options.FsConfig is null && options.FileContexts is null
            && options.FsConfigPath is null && options.FileContextsPath is null && options.FileXattrs is null) return;
        var fsConfig = options.FsConfig ??= FileSystemMetadataOverrides.LoadFsConfig(options.FsConfigPath);
        var contexts = options.FileContexts ??= FileSystemMetadataOverrides.LoadFileContexts(options.FileContextsPath);
        foreach (var node in ordered)
        {
            var relative = node.Parent is null ? string.Empty : BuildRelativePath(node);
            var xattrs = options.FileXattrs?.TryGetValue(relative, out var originalXattrs) == true
                ? new Dictionary<string, byte[]>(originalXattrs, StringComparer.Ordinal) : new(StringComparer.Ordinal);
            if (FileSystemMetadataOverrides.TryGetLabel(contexts, relative, out var label))
                xattrs["security.selinux"] = FileSystemMetadataOverrides.ToSelinuxXattrValue(label);
            node.XattrBytes = F2fsXattrs.Encode(xattrs);
            if (!FileSystemMetadataOverrides.TryGetFsConfig(fsConfig, relative, out var entry)) continue;
            node.Uid = entry.Uid;
            node.Gid = entry.Gid;
            node.Mode = (ushort)((node.Mode & InodeTypeBits.FormatMask) | (entry.Mode & 0xFFF));
        }
    }

    /// <summary>
    /// Image-relative path of a node ('/'-separated; root is "").
    /// <para>节点的镜像内相对路径（'/' 分隔；根为 ""）。</para>
    /// </summary>
    private static string BuildRelativePath(BuildNode node)
    {
        var parts = new List<string>();
        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            parts.Add(current.Name);
        }

        parts.Reverse();
        return string.Join('/', parts);
    }

    private static void WriteImageCore(BuildNode root, Stream output, long baseOffset, bool freshDestination,
        F2fsOptions? options, IProgress<(long Processed, long Total)>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        var effective = options ?? new F2fsOptions();
        effective.Validate();
        ValidatePreservedFeatures(effective);
        effective.CancellationToken.ThrowIfCancellationRequested();
        var blockSize = effective.BlockSize;
        using var compressionStaging = new CompressionPayloadStaging();

        var ordered = CollectPreOrder(root!);

        ApplyFsConfigOverrides(ordered, effective);
        if (FileSystemEditPlan.Current is { } editPlan)
            foreach (var node in ordered)
            {
                effective.CancellationToken.ThrowIfCancellationRequested();
                var entry = editPlan.Get(node.FullPath);
                node.SourceMetadata = entry.Metadata;
                node.OriginalInode = entry.Inode;
                node.SemanticFlags = entry.Flags & FileSystemEditPlan.F2fsSemanticFlagMask;
                if ((entry.Mode & InodeTypeBits.FormatMask) == InodeTypeBits.RegularFile) { node.FullPath = editPlan.ContentSource(node.FullPath); node.Size = new FileInfo(node.FullPath).Length; }
                node.Name = FileSystemEditPlan.Name(entry.Path);
                node.Mode = entry.Mode;
                node.Uid = entry.Uid;
                node.Gid = entry.Gid;
                node.IsSymlink = (entry.Mode & InodeTypeBits.FormatMask) == InodeTypeBits.SymbolicLink;
                if (node.IsSymlink) { node.SymlinkTarget = entry.SymlinkTarget ?? ""; node.Size = Encoding.UTF8.GetByteCount(node.SymlinkTarget); }
                node.DeviceId = entry.DeviceId;
                if (node.IsSpecial) node.Size = 0;
                node.XattrBytes = F2fsXattrs.Encode(entry.Xattrs);
            }
        var hardlinks = new List<(BuildNode Alias, BuildNode Canonical)>();
        var canonicalInodes = new Dictionary<ulong, BuildNode>();
        ordered.RemoveAll(node =>
        {
            if (node.IsDirectory || node.OriginalInode == 0) return false;
            if (canonicalInodes.TryAdd(node.OriginalInode, node)) return false;
            var canonical = canonicalInodes[node.OriginalInode];
            canonical.LinkCount++;
            hardlinks.Add((node, canonical));
            return true;
        });
        AssignInodeNumbers(ordered, new HashSet<uint>(effective.QuotaInodes.Select(static quota => quota.Ino)));
        foreach (var (alias, canonical) in hardlinks) alias.Ino = canonical.Ino;
        if (effective.QuotaInodes.Count > 0)
        {
            ordered.AddRange(CreateQuotaInodeNodes(effective));
        }
        var plannedBytes = 0L;
        var progressGate = new Lock();
        var totalPlannedBytes = progress is null
            ? 0L
            : ordered.Where(node => !node.IsDirectory).Sum(node => (long)node.Size);
        var planningFiles = Math.Max(1, Math.Min(FirmwareParallelism.Workers,
            ordered.Count(static node => !node.IsDirectory)));
        FirmwareParallelism.ForEach(ordered, node =>
        {
            effective.CancellationToken.ThrowIfCancellationRequested();
            if (!node.IsDirectory)
            {
                PlanFileData(node, effective, compressionStaging, planningFiles);
            }
            else
            {
                PlanDirectoryBlocks(node);
            }
            if (progress is not null && !node.IsDirectory)
            {
                lock (progressGate)
                {
                    progress.Report((Interlocked.Add(ref plannedBytes, (long)node.Size), totalPlannedBytes));
                }
            }
        });

        var layout = ComputeLayout(ordered, effective);
        effective.CancellationToken.ThrowIfCancellationRequested();
        var plan = AllocateBlocks(ordered, layout);

        var imageBytes = checked(layout.ImageBlocks * blockSize);
        var requiredEnd = checked(baseOffset + imageBytes);
        var oldLength = output.Length;
        if (freshDestination || requiredEnd > oldLength)
        {
            output.SetLength(requiredEnd);
        }

        var nat = new Dictionary<uint, (uint Ino, uint Block)>();
        CollectNatEntries(ordered, nat);

        var metadataFeatures = FeatureExtraAttr | FeatureFlexibleInlineXattr
                | (ordered.Exists(static n => n.SourceMetadata?.ProjectId is not null) ? FeatureProjectQuota : 0u)
                | (ordered.Exists(static n => n.SourceMetadata?.BirthTime is not null) ? FeatureInodeCrtime : 0u);
        var superblock = CreateSuperblock(layout, effective, ordered.Exists(static n => n.IsCompressedFile),
            metadataFeatures);
        WriteSuperblock(output, baseOffset, superblock, blockSize);
        effective.CancellationToken.ThrowIfCancellationRequested();
        var inodeCount = (uint)ordered.Count;
        var validNodeCount = (uint)layout.NodeBlocks;
        WriteCheckpoints(output, baseOffset, layout, plan, validNodeCount, inodeCount);
        WriteSit(output, baseOffset, layout, plan, blockSize);
        WriteNat(output, baseOffset, layout, nat);
        WriteMainArea(output, baseOffset, ordered, blockSize, compressionStaging, effective.CancellationToken);
        effective.CancellationToken.ThrowIfCancellationRequested();
        WriteSsa(output, baseOffset, layout, plan, blockSize);
    }

    private static BuildNode CollectNodes(
        string fullSourcePath,
        IReadOnlyCollection<string> excludedPaths,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(fullSourcePath))
        {
            throw new DirectoryNotFoundException($"Source directory not found: '{fullSourcePath}'.");
        }

        var exclusions = excludedPaths.Count == 0
            ? null
            : new HashSet<string>(
                excludedPaths.Select(Path.GetFullPath),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return CollectNode(fullSourcePath, isRoot: true, exclusions, cancellationToken);
    }

    private static BuildNode CollectNode(
        string fullPath,
        bool isRoot,
        HashSet<string>? excludedPaths,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var attributes = File.GetAttributes(fullPath);
        var name = isRoot ? string.Empty : Path.GetFileName(fullPath);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            var linkTarget = new FileInfo(fullPath).LinkTarget;
            var symlinkNode = new BuildNode
            {
                Name = name,
                FullPath = fullPath,
                IsSymlink = true,
                SymlinkTarget = linkTarget ?? string.Empty,
                Size = Encoding.UTF8.GetByteCount(linkTarget ?? string.Empty),
            };

            SetFilePermissions(symlinkNode, fullPath, isDir: false, isSymlink: true);
            return symlinkNode;
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            var node = new BuildNode { Name = name, IsDirectory = true, FullPath = fullPath };
            SetFilePermissions(node, fullPath, isDir: true, isSymlink: false);
            foreach (var childPath in Directory.EnumerateFileSystemEntries(fullPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (FileSystemEditPlan.Current is { } plan ? !plan.Includes(childPath) : Core.Repacking.RepackMetadata.IsMetadataFile(childPath)) continue;
                var childFullPath = Path.GetFullPath(childPath);
                if (excludedPaths?.Contains(childFullPath) == true)
                {
                    continue;
                }

                var child = CollectNode(childFullPath, isRoot: false, excludedPaths, cancellationToken);
                child.Parent = node;
                node.Children.Add(child);
            }

            return node;
        }

        var info = new FileInfo(fullPath);
        var fileNode = new BuildNode { Name = name, FullPath = fullPath, Size = info.Length };
        SetFilePermissions(fileNode, fullPath, isDir: false, isSymlink: false);
        return fileNode;
    }

    private static void SetFilePermissions(BuildNode node, string fullPath, bool isDir, bool isSymlink)
    {
        if (isSymlink)
        {
            node.Mode = ModeSymbolicLink;
            node.Uid = 0;
            node.Gid = 0;
        }
        else if (isDir)
        {
            node.Mode = ModeDirectory;
            node.Uid = 0;
            node.Gid = 0;
        }
        else
        {
            node.Mode = ModeRegularFile;
            node.Uid = 0;
            node.Gid = 0;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            try
            {
                var unixMode = File.GetUnixFileMode(fullPath);
                if (isSymlink)
                {
                    node.Mode = (ushort)unixMode;
                }
                else
                {

                    var permBits = (ushort)((int)unixMode & 0x0FFF);
                    if (isDir)
                    {
                        node.Mode = (ushort)(InodeTypeBits.Directory | permBits);
                    }
                    else
                    {
                        node.Mode = (ushort)(InodeTypeBits.RegularFile | permBits);
                    }
                }
            }
            catch
            {

            }
        }

        try
        {
            const long TicksPerSecond = TimeSpan.TicksPerSecond;
            const long NanosPerTick = 100;

            var writeUtc = File.GetLastWriteTimeUtc(fullPath);
            var createUtc = File.GetCreationTimeUtc(fullPath);

            var writeEpochTicks = writeUtc.Ticks - DateTime.UnixEpoch.Ticks;
            node.Mtime = Math.Max(0, writeEpochTicks / TicksPerSecond);
            node.MtimeNsec = (uint)(Math.Max(0, writeEpochTicks % TicksPerSecond) * NanosPerTick);

            var createEpochTicks = createUtc.Ticks - DateTime.UnixEpoch.Ticks;
            node.Ctime = Math.Max(0, createEpochTicks / TicksPerSecond);
            node.CtimeNsec = (uint)(Math.Max(0, createEpochTicks % TicksPerSecond) * NanosPerTick);
        }
        catch
        {
            node.Mtime = 0;
            node.Ctime = 0;
        }
    }

    private static List<BuildNode> CollectPreOrder(BuildNode root)
    {
        var result = new List<BuildNode>();
        result.Add(root);
        foreach (var child in root.Children)
        {
            CollectPreOrderCore(child, result);
        }

        return result;
    }

    private static void CollectPreOrderCore(BuildNode node, List<BuildNode> result)
    {
        result.Add(node);
        foreach (var child in node.Children)
        {
            CollectPreOrderCore(child, result);
        }
    }

    private static void AssignInodeNumbers(List<BuildNode> ordered, IReadOnlySet<uint> reservedInodes)
    {
        var nextIno = RootIno;
        foreach (var node in ordered)
        {
            while (reservedInodes.Contains(nextIno))
            {
                nextIno++;
            }

            node.Ino = nextIno++;
            if (nextIno == 0)
            {
                throw new InvalidOperationException("F2FS inode number space exhausted.");
            }
        }
    }

    /// <summary>
    /// Rejects preserved features whose backing structures this writer cannot reproduce, instead of
    /// advertising a bit whose content would be silently lost.
    /// <para>拒绝本写入器无法复现其支撑结构的保留特性，而不是声明一个内容会被静默丢失的特性位。</para>
    /// </summary>
    /// <param name="options">Effective build options carrying the captured source feature word.
    /// <para>携带已采集源特性字的生效构建选项。</para></param>
    /// <exception cref="FileSystemUnsupportedFeatureException">The source declared casefold directories or verity
    /// files, whose lookup hashes or Merkle metadata are not extracted.
    /// <para>源声明了大小写折叠目录或 verity 文件，而其查找哈希或 Merkle 元数据未解包。</para></exception>
    private static void ValidatePreservedFeatures(F2fsOptions options)
    {
        if (options.SourceFeature is not { } sourceFeature)
        {
            return;
        }

        if ((sourceFeature & FeatureCasefold) != 0 && options.CasefoldDirectoriesPresent)
        {
            throw new FileSystemUnsupportedFeatureException(
                "F2FS casefold directories cannot be rebuilt: their on-disk lookup hashes depend on the " +
                "casefolding operation and are not replayed by this writer.");
        }

        if ((sourceFeature & FeatureVerity) != 0 && options.VerityContentPresent)
        {
            throw new FileSystemUnsupportedFeatureException(
                "F2FS verity files cannot be rebuilt: their Merkle tree blocks live outside the file size and " +
                "are not extracted by this writer.");
        }
    }

    /// <summary>
    /// Creates the hidden quota inodes the superblock references: regular files with no directory entry,
    /// no parent and the captured quota data as content.
    /// <para>创建超级块引用的隐藏 quota inode：无目录条目、无父目录、以采集的配额数据为内容的常规文件。</para>
    /// </summary>
    /// <param name="options">Build options carrying quota inode records captured from the source.
    /// <para>携带从源采集的 quota inode 记录的构建选项。</para></param>
    /// <returns>One build node per recorded quota inode, in type order.
    /// <para>按类型顺序为每个已记录的 quota inode 返回一个构建节点。</para></returns>
    /// <exception cref="FileSystemCorruptedException">A quota type or inode number is duplicated or collides
    /// with the reserved superblock inodes.
    /// <para>配额类型或 inode 号重复，或与保留的超级块 inode 冲突。</para></exception>
    private static List<BuildNode> CreateQuotaInodeNodes(F2fsOptions options)
    {
        var nodes = new List<BuildNode>(options.QuotaInodes.Count);
        var seenTypes = new HashSet<int>();
        var seenNumbers = new HashSet<uint>();
        foreach (var quota in options.QuotaInodes)
        {
            if (quota.Type is < 0 or > 2 || !seenTypes.Add(quota.Type))
            {
                throw new FileSystemCorruptedException($"Invalid F2FS quota type {quota.Type}.");
            }

            if (quota.Ino <= RootIno || !seenNumbers.Add(quota.Ino))
            {
                throw new FileSystemCorruptedException($"Invalid F2FS quota inode number {quota.Ino}.");
            }

            var metadata = quota.Metadata;
            nodes.Add(new BuildNode
            {
                Name = string.Empty,
                FullPath = string.Empty,
                Ino = quota.Ino,
                Size = quota.Content.LongLength,
                EmbeddedContent = quota.Content,
                Mode = quota.Mode,
                Uid = quota.Uid,
                Gid = quota.Gid,
                SemanticFlags = quota.Flags & FileSystemEditPlan.F2fsSemanticFlagMask,
                LinkCount = 1,
                SourceMetadata = metadata,
                Mtime = metadata?.ModificationTime?.Seconds ?? 0,
                MtimeNsec = metadata?.ModificationTime?.Nanoseconds ?? 0,
                Ctime = metadata?.ChangeTime?.Seconds ?? 0,
                CtimeNsec = metadata?.ChangeTime?.Nanoseconds ?? 0
            });
        }

        return nodes;
    }

    private static void PlanFileData(BuildNode node, F2fsOptions options,
        CompressionPayloadStaging compressionStaging, int planningFiles)
    {
        var preservedCompression = node.SourceMetadata?.F2fsCompression;
        var compress = node.SourceMetadata is null ? options.EnableCompression : preservedCompression is not null;
        if (preservedCompression is not null)
        {
            if (preservedCompression.LogClusterSize is < 2 or > 8 || (preservedCompression.Flags & 0xFE) != 0)
            {
                throw ErrorCodeTag.Tag(new NotSupportedException("Unsupported preserved F2FS compression contract."), FirmwareErrorCodes.FileSystemCorrupted);
            }
            node.ClusterPages = 1 << preservedCompression.LogClusterSize;
            node.CompressedAlgorithm = preservedCompression.Algorithm switch
            {
                0 => CompressionAlgorithm.Lzo,
                1 => CompressionAlgorithm.Lz4,
                2 => CompressionAlgorithm.Zstd,
                _ => throw ErrorCodeTag.Tag(new NotSupportedException("Unsupported preserved F2FS compression algorithm."), FirmwareErrorCodes.FileSystemUnsupported)
            };
            node.CompressionLevel = preservedCompression.Flags >> 8;
            node.CompressFlags = preservedCompression.Flags;
            node.IsCompressedFile = true;
        }
        else
        {
            node.CompressedAlgorithm = options.CompressionAlgorithm;
            node.CompressionLevel = options.CompressionLevel;
        }
        var content = node.IsSymlink ? Encoding.UTF8.GetBytes(node.SymlinkTarget ?? string.Empty) : null;
        var size = node.Size;
        var maxInlineData = (F2fsNode.DefAddrsPerInode - node.XattrWords - node.ExtraWords - F2fsNode.DefInlineReservedSize) * 4;
        if (size == 0)
        {
            return;
        }

        if (size <= maxInlineData && preservedCompression is null)
        {
            node.InlineData = true;
            node.InlineBytes = node.IsSymlink ? content! : ReadNodeContentBytes(node, size);
            return;
        }

        if (compress && !node.IsSymlink && (preservedCompression is not null || size > node.ClusterPages * options.BlockSize))
        {

            if (TryPlanCompressedFileData(node, options, compressionStaging, planningFiles))
            {
                PlanDnodes(node, node.DataBlockCount);
                return;
            }
        }

        var dataBlocks = (int)((size + options.BlockSize - 1) / options.BlockSize);
        node.DataBlockCount = dataBlocks;
        node.DataBlockAddrs = CreateBlockAddressTable(dataBlocks);

        var holes = options.EnableSparse ? DetectHoles(node, dataBlocks, options.BlockSize) : null;
        var allocated = 0;
        for (var i = 0; i < dataBlocks; i++)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            if (holes?[i] == true)
            {
                node.DataBlockAddrs[i] = 0;
            }
            else
            {
                node.DataBlockAddrs[i] = uint.MaxValue;
                allocated++;
            }
        }

        node.AllocatedDataBlockCount = allocated;

        PlanDnodes(node, dataBlocks);
    }

    /// <summary>
    /// Compressed layout planning (first pass): the source is still read cluster by cluster in file order on the
    /// calling thread, while the CPU-bound compression of one bounded batch of clusters runs on the workers chosen by
    /// <see cref="FirmwareParallelism"/>, with each call renting its own codec context. Accepted payloads are staged
    /// and the block map is filled in cluster order afterwards, so a parallel run produces the same bytes as a
    /// sequential one.
    /// <para>压缩布局规划（第一遍）：源文件仍由调用线程按文件顺序逐簇读取，而一个受界批次内各簇的 CPU 密集压缩交给
    /// <see cref="FirmwareParallelism"/> 选定的工作者执行，每次调用各自借出编解码上下文。被接受的负载随后按簇顺序暂存
    /// 并回填块映射，因此并行执行产出的字节与串行执行一致。</para>
    /// </summary>
    private static bool TryPlanCompressedFileData(BuildNode node, F2fsOptions options,
        CompressionPayloadStaging compressionStaging, int planningFiles)
    {
        var blockSize = options.BlockSize;
        var clusterPages = node.ClusterPages;
        var clusterBytes = clusterPages * blockSize;
        var dataBlocks = (int)((node.Size + blockSize - 1) / blockSize);
        var clusterCount = (dataBlocks + clusterPages - 1) / clusterPages;

        node.DataBlockCount = dataBlocks;
        node.DataBlockAddrs = CreateBlockAddressTable(dataBlocks);
        node.AllocatedDataBlockCount = 0;
        node.IsCompressedFile = false;
        node.CompressedClusterSizes = null;

        var compressedSizes = new int[clusterCount];
        compressedSizes.AsSpan().Fill(-1);
        var stagedOffsets = new long[clusterCount];
        var allocated = 0;
        var anyCompressed = false;

        var workers = FirmwareParallelism.BudgetedWorkers(
            bytesPerWorker: checked(clusterBytes * 3L),
            budgetBytes: Math.Max(1L, FirmwareParallelism.WorkerMemoryBudgetBytes / planningFiles),
            requestedWorkers: Math.Max(1, FirmwareParallelism.Workers / planningFiles));
        workers = Math.Max(1, Math.Min(workers, clusterCount));

        var clusterBuffers = new byte[workers][];
        for (var slot = 0; slot < workers; slot++)
        {
            clusterBuffers[slot] = new byte[clusterBytes];
        }

        var payloads = new byte[]?[workers];
        var readLengths = new int[workers];
        var clusterBlockCounts = new int[workers];
        var slots = new int[workers];
        for (var slot = 0; slot < workers; slot++)
        {
            slots[slot] = slot;
        }

        using var source = OpenNodeContent(node);
        for (var batchStart = 0; batchStart < clusterCount; batchStart += workers)
        {
            var batch = Math.Min(workers, clusterCount - batchStart);
            for (var slot = 0; slot < batch; slot++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                var c = batchStart + slot;
                var logical = c * clusterPages;
                var toRead = (int)Math.Min(clusterBytes, Math.Max(0, node.Size - (long)logical * blockSize));
                ReadExactly(source, clusterBuffers[slot], toRead);
                readLengths[slot] = toRead;
                clusterBlockCounts[slot] = Math.Min(clusterPages, dataBlocks - logical);
                payloads[slot] = null;
            }

            if (batch > 1)
            {
                var buffers = clusterBuffers;
                var results = payloads;
                var lengths = readLengths;
                FirmwareParallelism.ForEach(new ArraySegment<int>(slots, 0, batch), slot =>
                {
                    if (lengths[slot] == clusterBytes)
                    {
                        results[slot] = F2fsCompression.CompressCluster(
                            buffers[slot].AsSpan(0, clusterBytes),
                            node.CompressedAlgorithm,
                            node.CompressionLevel);
                    }
                }, workers);
            }
            else if (readLengths[0] == clusterBytes)
            {
                payloads[0] = F2fsCompression.CompressCluster(
                    clusterBuffers[0].AsSpan(0, clusterBytes),
                    node.CompressedAlgorithm,
                    node.CompressionLevel);
            }

            for (var slot = 0; slot < batch; slot++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                var c = batchStart + slot;
                var logical = c * clusterPages;
                var toRead = readLengths[slot];
                var clusterBlocks = clusterBlockCounts[slot];
                if (toRead == clusterBytes)
                {

                    var payload = payloads[slot];
                    var payloadBlocks = payload is null ? 0 : (payload.Length + blockSize - 1) / blockSize;
                    if (payload is not null && payloadBlocks < clusterPages)
                    {
                        compressedSizes[c] = payload.Length;
                        stagedOffsets[c] = compressionStaging.Append(payload);
                        anyCompressed = true;
                        node.DataBlockAddrs[logical] = uint.MaxValue - 1;
                        for (var i = 0; i < payloadBlocks; i++)
                        {
                            node.DataBlockAddrs[logical + 1 + i] = uint.MaxValue;
                        }

                        for (var i = payloadBlocks + 1; i < clusterPages; i++)
                        {
                            node.DataBlockAddrs[logical + i] = uint.MaxValue - 2;
                        }

                        allocated += payloadBlocks;
                        continue;
                    }

                    for (var i = 0; i < clusterPages; i++)
                    {
                        node.DataBlockAddrs[logical + i] = uint.MaxValue;
                    }

                    allocated += clusterPages;
                }
                else
                {

                    for (var i = 0; i < clusterBlocks; i++)
                    {
                        node.DataBlockAddrs[logical + i] = uint.MaxValue;
                    }

                    allocated += clusterBlocks;
                }
            }
        }

        if (!anyCompressed && node.SourceMetadata?.F2fsCompression is null)
        {

            node.DataBlockCount = 0;
            node.DataBlockAddrs = [];
            return false;
        }

        node.AllocatedDataBlockCount = allocated;
        node.CompressedClusterSizes = compressedSizes;
        node.CompressedClusterStagedOffsets = stagedOffsets;
        node.IsCompressedFile = true;
        return true;
    }

    /// <summary>
    /// Maps the compression algorithm to the inode extra-attribute identifier.
    /// <para>把压缩算法映射为 inode 扩展属性中的算法标识。</para>
    /// </summary>
    private static byte KernelCompressionAlgorithmId(CompressionAlgorithm algorithm) => algorithm switch
    {
        CompressionAlgorithm.Lz4 => 1,
        CompressionAlgorithm.Zstd => 2,
        CompressionAlgorithm.Lzo => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
    };

    private static List<uint> CreateBlockAddressTable(int count)
    {
        var addresses = new List<uint>(count);
        System.Runtime.InteropServices.CollectionsMarshal.SetCount(addresses, count);
        return addresses;
    }

    /// <summary>
    /// Log cluster size: cluster bytes = 1 &lt;&lt; (log_cluster_size + 12) = 65536.
    /// <para>压缩簇大小对数：簇大小 = 1 &lt;&lt; (log_cluster_size + 12) = 65536。</para>
    /// </summary>
    private static byte LogClusterSizeFromBytes(int clusterBytes)
    {
        if (clusterBytes <= 0 || (clusterBytes & (clusterBytes - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(clusterBytes), "Compression cluster size must be a positive power of two.");
        }

        var log = 0;
        while ((1 << log) < clusterBytes)
        {
            log++;
        }

        return (byte)(log - 12);
    }

    private static void ReadExactly(Stream stream, byte[] buffer, int length)
    {
        if (length == 0)
        {
            return;
        }

        var offset = 0;
        while (offset < length)
        {
            var read = stream.Read(buffer, offset, length - offset);
            if (read <= 0)
            {
                throw new EndOfStreamException(
                    "F2FS source file changed between the layout and write passes (short read).");
            }

            offset += read;
        }
    }

    /// <summary>
    /// Opens the logical content of a build node: an in-memory payload for hidden superblock inodes and
    /// the host file for extracted tree entries.
    /// <para>打开构建节点的逻辑内容：隐藏超级块 inode 使用内存负载，解包目录树条目使用宿主文件。</para>
    /// </summary>
    private static Stream OpenNodeContent(BuildNode node)
        => node.EmbeddedContent is { } embedded
            ? new MemoryStream(embedded, writable: false)
            : File.OpenRead(node.FullPath);

    /// <summary>
    /// Reads up to <paramref name="size"/> bytes from a build node's logical content.
    /// <para>从构建节点的逻辑内容读取至多 <paramref name="size"/> 字节。</para>
    /// </summary>
    private static byte[] ReadNodeContentBytes(BuildNode node, long size)
    {
        if (node.EmbeddedContent is not { } embedded)
        {
            return ReadFileBytes(node.FullPath, size);
        }

        return embedded.AsSpan(0, (int)Math.Min(size, embedded.LongLength)).ToArray();
    }

    private static bool[]? DetectHoles(BuildNode node, int dataBlocks, int blockSize)
    {
        if (node.IsSymlink)
        {
            return null;
        }

        var holes = new bool[dataBlocks];
        using var stream = OpenNodeContent(node);
        const int segmentBlocks = 16;
        var segment = new byte[segmentBlocks * blockSize];
        for (var baseBlock = 0; baseBlock < dataBlocks; baseBlock += segmentBlocks)
        {
            var segmentCount = Math.Min(segmentBlocks, dataBlocks - baseBlock);
            var total = 0;
            while (total < segmentCount * blockSize)
            {
                var n = stream.Read(segment, total, segment.Length - total);
                if (n <= 0)
                {
                    break;
                }

                total += n;
            }

            for (var i = 0; i < segmentCount; i++)
            {
                var offset = i * blockSize;
                var length = Math.Min(blockSize, Math.Max(0, total - offset));
                holes[baseBlock + i] = segment.AsSpan(offset, length).IndexOfAnyExcept((byte)0) < 0;
            }
        }

        return holes;
    }

    private static void PlanDnodes(BuildNode node, int dataBlocks)
    {
        var start = (long)node.InodeAddressCount;
        var directCapacity = node.DataAddressesPerNode;
        var indirectCapacity = (long)F2fsNode.AddrsPerBlock * directCapacity;
        for (var slot = 0; slot < 2; slot++, start += directCapacity)
        {
            if (dataBlocks > start) node.RootDnodes[slot] = AddNode(start, 0, (uint)slot + 1);
        }
        for (var slot = 2; slot < 4; slot++, start += indirectCapacity)
        {
            if (dataBlocks > start) node.RootDnodes[slot] = AddNode(start, 1, (uint)(3 + (slot - 2) * (F2fsNode.AddrsPerBlock + 1)));
        }
        if (dataBlocks > start)
        {
            if (dataBlocks - start > indirectCapacity * F2fsNode.AddrsPerBlock)
                throw new InvalidOperationException($"File '{node.FullPath}' exceeds the maximum f2fs data size.");
            node.RootDnodes[4] = AddNode(start, 2, (uint)(5 + 2 * F2fsNode.AddrsPerBlock));
        }

        DnodePlan AddNode(long logicalStart, int depth, uint nodeOffset)
        {
            var plan = new DnodePlan { LogicalStart = logicalStart, IsIndirect = depth == 1, IsDoubleIndirect = depth == 2, NodeOffset = nodeOffset };
            node.Dnodes.Add(plan);
            if (depth > 0)
            {
                var childCapacity = depth == 1 ? directCapacity : indirectCapacity;
                var childCount = (int)Math.Min(F2fsNode.AddrsPerBlock, (dataBlocks - logicalStart + childCapacity - 1) / childCapacity);
                for (var i = 0; i < childCount; i++)
                    plan.Children.Add(AddNode(logicalStart + i * childCapacity, depth - 1, checked(nodeOffset + 1 + (uint)i * (depth == 1 ? 1u : F2fsNode.AddrsPerBlock + 1u))));
            }
            return plan;
        }
    }

    private static void PlanDirectoryBlocks(BuildNode node)
    {
        FileSystemNameLimits.Validate(node.Name, "F2FS");

        var blocks = new List<List<F2fsDirectoryEntry>>
        {
            new()
            {
                new() { HashCode = 0, Ino = node.Ino, NameLen = 1, FileType = F2fsDirectoryEntry.TypeDirectory, Name = "." },
                new() { HashCode = 0, Ino = node.Parent?.Ino ?? node.Ino, NameLen = 2, FileType = F2fsDirectoryEntry.TypeDirectory, Name = ".." },
            },
        };
        List<int> blockSlots = [blocks[0].Sum(static e => e.SlotCount)];
        List<uint> levelStartBlocks = [0];

        uint currentDepth = 0;
        foreach (var child in node.Children.OrderBy(static c => c.Name, StringComparer.Ordinal))
        {
            if (child.Name.Length == 0 || !IsSafeName(child.Name))
            {
                throw new InvalidOperationException($"Invalid f2fs file name: '{child.Name}'.");
            }

            FileSystemNameLimits.Validate(child.Name, "F2FS");

            var type = child.IsDirectory ? F2fsDirectoryEntry.TypeDirectory
                : child.IsSymlink ? F2fsDirectoryEntry.TypeSymlink
                : (byte)((child.Mode & InodeTypeBits.FormatMask) switch { InodeTypeBits.CharDevice => 3, InodeTypeBits.BlockDevice => 4, InodeTypeBits.Fifo => 5, InodeTypeBits.Socket => 6, _ => 1 });
            var entry = new F2fsDirectoryEntry
            {
                HashCode = F2fsDentryHash.Compute(child.Name),
                Ino = child.Ino,
                NameLen = (ushort)Encoding.UTF8.GetByteCount(child.Name),
                FileType = type,
                Name = child.Name,
            };
            var slots = entry.SlotCount;

            var level = currentDepth;
            while (true)
            {
                var bucketBlocksCount = BucketBlocks(level);
                var baseIndex = DirBlockIndex(level, entry.HashCode % DirBuckets(level), levelStartBlocks);
                var placed = false;
                for (var b = 0; b < bucketBlocksCount; b++)
                {
                    var index = (int)(baseIndex + b);
                    while (blocks.Count <= index)
                    {
                        blocks.Add([]);
                        blockSlots.Add(0);
                    }

                    if (blockSlots[index] + slots <= F2fsDirectoryEntry.SlotsPerBlock)
                    {
                        blocks[index].Add(entry);
                        blockSlots[index] += slots;
                        placed = true;
                        break;
                    }
                }

                if (placed)
                {
                    break;
                }

                level++;
                currentDepth = level;
            }
        }

        if (blocks.Count > node.InodeAddressCount)
        {
            throw new InvalidOperationException(
                $"Directory '{node.Name}' exceeds the supported size ({blocks.Count} dentry blocks, max {F2fsNode.DefAddrsPerInode}).");
        }

        node.DirBlocks = [.. blocks.Select(static b => BuildDirBlock(b))];
        node.Size = (long)node.DirBlocks.Count * F2fsNode.NodeSize;

        node.DirDepth = currentDepth + 1;
    }

    /// <summary>
    /// Number of buckets at a directory hash level: 2^level below half the maximum hash depth, otherwise 2^(half - 1).
    /// <para>目录哈希层级的桶数：低于最大哈希深度一半时为 2^level，否则为 2^(一半 - 1)。</para>
    /// </summary>
    private static uint DirBuckets(uint level)
        => level < MaxDirHashDepth / 2 ? 1u << (int)level : 1u << (int)(MaxDirHashDepth / 2 - 1);

    /// <summary>
    /// Number of blocks per bucket at a directory hash level: two below half the maximum hash depth, four otherwise.
    /// <para>目录哈希层级中每个桶占用的块数：低于最大哈希深度一半时为 2，否则为 4。</para>
    /// </summary>
    private static uint BucketBlocks(uint level)
        => level < MaxDirHashDepth / 2 ? 2u : 4u;

    /// <summary>
    /// Computes the block index of one bucket at a directory hash level: the level's start block is read from a forward-only cache that accumulates each level's terms once instead of rescanning every lower level on each probe.
    /// <para>计算目录哈希层级中某个桶所在的块下标：层级起始块取自只向前推进的缓存，每层的块数只累加一次，不再每次探测都重扫更低层级。</para>
    /// </summary>
    private static uint DirBlockIndex(uint level, uint bucket, List<uint> levelStartBlocks)
    {
        while ((uint)levelStartBlocks.Count <= level)
        {
            var lastLevel = (uint)(levelStartBlocks.Count - 1);
            levelStartBlocks.Add(levelStartBlocks[^1] + DirBuckets(lastLevel) * BucketBlocks(lastLevel));
        }

        return levelStartBlocks[(int)level] + bucket * BucketBlocks(level);
    }

    private static byte[] BuildDirBlock(List<F2fsDirectoryEntry> entries)
    {

        var block = new byte[F2fsNode.NodeSize];
        F2fsDirectoryEntry.BuildBlock(block, entries, F2fsNode.NodeSize);
        return block;
    }

    private static long CountMainBlocks(List<BuildNode> ordered)
    {
        long count = 0;
        foreach (var node in ordered)
        {
            count += node.UsesExternalXattrNode ? 2 : 1;
            if (!node.IsDirectory && !node.InlineData)
            {
                count += node.Dnodes.Count;
                count += node.AllocatedDataBlockCount;
            }
            else if (node.IsDirectory)
            {
                count += node.DirBlocks.Count;
            }
        }

        return count;
    }

    /// <summary>
    /// Computes the image layout with separate node and data segment regions.
    /// <para>计算镜像布局，为节点和数据分配独立段区。</para>
    /// </summary>
    private static Layout ComputeLayout(List<BuildNode> ordered, F2fsOptions options)
    {
        uint maxNid = 0;
        var nextDnodeNid = checked(ordered.Max(static node => node.Ino) + 1);
        foreach (var node in ordered)
        {
            maxNid = Math.Max(maxNid, node.Ino);
            if (node.UsesExternalXattrNode)
            {
                node.XattrNid = nextDnodeNid++;
                maxNid = Math.Max(maxNid, node.XattrNid);
            }
            foreach (var dnode in node.Dnodes)
            {
                dnode.Nid = nextDnodeNid++;
                maxNid = Math.Max(maxNid, dnode.Nid);
            }

            foreach (var dnode in node.Dnodes)
                foreach (var child in dnode.Children) dnode.IndirectChildNids.Add(child.Nid);
        }

        long nodeBlocks = 0;
        long dataBlocks = 0;
        foreach (var node in ordered)
        {
            nodeBlocks += node.UsesExternalXattrNode ? 2 : 1;
            if (node.IsDirectory)
            {
                dataBlocks += node.DirBlocks.Count;
            }
            else if (!node.InlineData)
            {
                nodeBlocks += node.Dnodes.Count;
                dataBlocks += node.AllocatedDataBlockCount;
            }
        }

        var nodeSegments = (uint)((nodeBlocks + BlocksPerSeg - 1) / BlocksPerSeg);

        var dataSegments = 3u + (uint)((Math.Max(0, dataBlocks - CompactDataEntryCap) + BlocksPerSeg - 1) / BlocksPerSeg);
        var reservedCompressionBlocks = ordered.Where(static n => n.IsCompressedFile)
            .Sum(static n => (long)n.DataBlockCount - n.AllocatedDataBlockCount);
        var capacitySegments = CapacityAwareMainSegments(nodeBlocks + dataBlocks + reservedCompressionBlocks);
        var mainSegments = Math.Max(nodeSegments + dataSegments + OverprovSlackSegments, capacitySegments);
        if (mainSegments == 0)
        {
            mainSegments = 1;
        }

        var layout = new Layout
        {
            MaxNid = maxNid,
            NodeBlocks = nodeBlocks,
            DataBlocks = dataBlocks,
            ReservedCompressionBlocks = reservedCompressionBlocks
        };

        uint sitSegments;
        uint natSegments;
        uint ssaSegments;
        uint fixedSegments;
        uint totalSegments;
        while (true)
        {
            var blocksForSit = (mainSegments + F2fsNode.SitEntryPerBlock - 1) / F2fsNode.SitEntryPerBlock;
            sitSegments = Math.Max(2, 2 * ((blocksForSit + BlocksPerSeg - 1) / BlocksPerSeg));

            var blocksForNat = (maxNid + 1 + F2fsNode.NatEntryPerBlock - 1) / F2fsNode.NatEntryPerBlock;
            natSegments = Math.Max(2, 2 * ((blocksForNat + BlocksPerSeg - 1) / BlocksPerSeg));
            ssaSegments = Math.Max(1u, (mainSegments + BlocksPerSeg - 1) / BlocksPerSeg);
            fixedSegments = CkptSegments + sitSegments + natSegments + ssaSegments;
            totalSegments = fixedSegments + mainSegments;
            if (fixedSegments + RsvdSegments < totalSegments)
            {
                break;
            }

            mainSegments++;
        }

        if (options.SegmentCount > totalSegments)
        {
            var newMainSegments = (uint)(options.SegmentCount - fixedSegments);
            if ((long)newMainSegments * BlocksPerSeg < nodeBlocks + dataBlocks)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    $"The requested segment count ({options.SegmentCount}) is too small for the source data.");
            }

            mainSegments = newMainSegments;
            ssaSegments = Math.Max(1u, (mainSegments + BlocksPerSeg - 1) / BlocksPerSeg);
            fixedSegments = CkptSegments + sitSegments + natSegments + ssaSegments;
            totalSegments = fixedSegments + mainSegments;
            if (fixedSegments + RsvdSegments >= totalSegments)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(options),
                    $"The requested segment count ({options.SegmentCount}) leaves no room for the reserved segments.");
            }
        }

        layout.SitSegments = sitSegments;
        layout.NatSegments = natSegments;
        layout.SsaSegments = ssaSegments;
        layout.MainSegments = mainSegments;
        layout.TotalSegments = totalSegments;
        layout.NodeSegments = nodeSegments;
        layout.DataSegments = dataSegments;
        layout.SitBlkaddr = Segment0Blkaddr + CkptSegments * BlocksPerSeg;
        layout.NatBlkaddr = layout.SitBlkaddr + sitSegments * BlocksPerSeg;
        layout.SsaBlkaddr = layout.NatBlkaddr + natSegments * BlocksPerSeg;
        layout.MainBlkaddr = layout.SsaBlkaddr + ssaSegments * BlocksPerSeg;
        layout.NodeBlkaddr = layout.MainBlkaddr;
        layout.DataBlkaddr = layout.NodeBlkaddr + nodeSegments * BlocksPerSeg;
        layout.ImageBlocks = Segment0Blkaddr + (long)totalSegments * BlocksPerSeg;
        return layout;
    }

    /// <summary>
    /// Computes a main-area segment count whose declared user capacity covers every valid block after the
    /// checkpoint's overprovision reservation is subtracted.
    /// <para>计算主区段数，使扣除 checkpoint 预留的过量配置段后声明的用户容量仍覆盖全部有效块。</para>
    /// </summary>
    /// <param name="usedBlocks">Valid blocks the image will declare (node, data and reserved compression).
    /// <para>镜像将声明的有效块数（节点、数据与保留的压缩块）。</para></param>
    /// <returns>A main-area segment count that leaves the fixed reserved segments outside the user capacity.
    /// <para>主区段数，固定保留段不计入用户容量。</para></returns>
    private static uint CapacityAwareMainSegments(long usedBlocks)
    {
        if (usedBlocks <= 0)
        {
            return 0;
        }

        var usedSegments = (usedBlocks + BlocksPerSeg - 1) / BlocksPerSeg;
        var capacitySegments = (usedSegments * 100 + (100 - OverprovPercent) - 1) / (100 - OverprovPercent);
        while (capacitySegments - capacitySegments * OverprovPercent / 100 < usedSegments)
        {
            capacitySegments++;
        }

        return checked((uint)(RsvdSegments + capacitySegments));
    }

    /// <summary>
    /// Allocates main-area blocks and records current segments, valid blocks, and summaries.
    /// <para>分配主区块并记录当前段、有效块和摘要信息。</para>
    /// </summary>
    private static CursegPlan AllocateBlocks(List<BuildNode> ordered, Layout layout)
    {
        var plan = new CursegPlan();

        var mainBase = 0u;
        var freeSegmentCursor = mainBase + layout.NodeSegments + layout.DataSegments;
        var maxFreeSegment = mainBase + layout.MainSegments;

        uint FreeSegment()
        {
            if (freeSegmentCursor >= maxFreeSegment)
            {
                throw new InvalidOperationException("Not enough free segments for curseg bookkeeping.");
            }

            return freeSegmentCursor++;
        }

        for (var t = 0; t < 3; t++)
        {
            plan.NodeSegno[t] = t < layout.NodeSegments ? (uint)(mainBase + t) : FreeSegment();
            plan.DataSegno[t] = t < layout.DataSegments ? (uint)(mainBase + layout.NodeSegments + t) : FreeSegment();
        }

        var nodeCursor = layout.NodeBlkaddr;
        var dataCursor = layout.DataBlkaddr;

        uint AllocateDataBlock(ref long cursor, Layout l)
        {
            var assigned = cursor - l.DataBlkaddr;
            if (assigned / BlocksPerSeg < 3 && assigned >= CompactDataEntryCap)
            {
                cursor = l.DataBlkaddr + 3L * BlocksPerSeg;
            }

            return checked((uint)cursor++);
        }

        void AssignBlock(long address, uint nid, ushort ofsInNode)
        {
            var segno = mainBase + (uint)((address - layout.MainBlkaddr) / BlocksPerSeg);
            var ofsInSeg = (int)((address - layout.MainBlkaddr) % BlocksPerSeg);
            if (!plan.SegmentEntries.TryGetValue(segno, out var entries))
            {
                entries = new Dictionary<int, (uint Nid, ushort Ofs)>();
                plan.SegmentEntries[segno] = entries;
            }

            entries[ofsInSeg] = (nid, ofsInNode);
        }

        foreach (var node in ordered)
        {
            node.InodeBlockAddr = checked((uint)nodeCursor);
            AssignBlock(nodeCursor++, node.Ino, 0);
            if (node.XattrNid != 0)
            {
                node.XattrBlock = checked((uint)nodeCursor);
                AssignBlock(nodeCursor++, node.XattrNid, 0);
            }
            if (!node.IsDirectory && !node.InlineData)
            {
                foreach (var dnode in node.Dnodes)
                {
                    dnode.BlockAddr = checked((uint)nodeCursor);
                    AssignBlock(nodeCursor++, dnode.Nid, 0);
                }
            }
        }

        foreach (var node in ordered)
        {
            if (node.IsDirectory)
            {
                for (var i = 0; i < node.DirBlocks.Count; i++)
                {
                    var address = AllocateDataBlock(ref dataCursor, layout);
                    node.DirBlockAddrs.Add(address);
                    AssignBlock(address, node.Ino, (ushort)i);
                }
            }
            else if (!node.InlineData)
            {
                var ownerCursor = 0;
                var ownerLogical = -1;
                for (var i = 0; i < node.DataBlockAddrs.Count; i++)
                {
                    if (node.DataBlockAddrs[i] == uint.MaxValue - 2)
                    {
                        node.DataBlockAddrs[i] = uint.MaxValue;
                        continue;
                    }
                    if (node.DataBlockAddrs[i] != uint.MaxValue)
                    {
                        continue;
                    }

                    node.DataBlockAddrs[i] = AllocateDataBlock(ref dataCursor, layout);
                    AssignBlock(node.DataBlockAddrs[i], ResolveOwnerNid(node, i, ref ownerCursor, ref ownerLogical, out var ofsInNode), (ushort)ofsInNode);
                }

                if (node.Dnodes.Count == 0
                    && node.AllocatedDataBlockCount == node.DataBlockCount
                    && node.DataBlockCount > 0)
                {
                    node.Extent = new F2fsExtent { Fofs = 0, Blk = node.DataBlockAddrs[0], Len = (uint)node.DataBlockCount };
                }
            }
        }

        for (var t = 0; t < 3; t++)
        {
            if (plan.SegmentEntries.TryGetValue(plan.NodeSegno[t], out var nodeEntries) && nodeEntries.Count >= BlocksPerSeg)
            {
                plan.NodeSegno[t] = FreeSegment();
            }

            if (plan.SegmentEntries.TryGetValue(plan.DataSegno[t], out var dataEntries) && dataEntries.Count >= BlocksPerSeg)
            {
                plan.DataSegno[t] = FreeSegment();
            }
        }

        var cursegSegnos = new HashSet<uint>(plan.NodeSegno.Concat(plan.DataSegno));
        for (var s = 0; s < layout.MainSegments; s++)
        {
            var segno = mainBase + (uint)s;
            var count = 0;
            var map = new byte[F2fsNode.SitValidMapSize];
            if (plan.SegmentEntries.TryGetValue(segno, out var entries))
            {
                count = entries.Count;
                foreach (var ofs in entries.Keys)
                {

                    map[ofs >> 3] |= (byte)(1 << (7 - (ofs & 7)));
                }
            }

            plan.Segments[segno] = (count, map, SegmentTypeOf(segno, mainBase, layout, plan));
        }

        for (var t = 0; t < 3; t++)
        {
            plan.NodeBlkoff[t] = BlkoffOf(plan, plan.NodeSegno[t]);
            plan.DataBlkoff[t] = BlkoffOf(plan, plan.DataSegno[t]);
            if (plan.SegmentEntries.TryGetValue(plan.NodeSegno[t], out var nodeEntries))
            {
                for (var i = 0; i < plan.NodeBlkoff[t]; i++)
                {
                    plan.NodeEntries[t].Add(nodeEntries[i]);
                }
            }

            if (plan.SegmentEntries.TryGetValue(plan.DataSegno[t], out var dataEntries))
            {
                for (var i = 0; i < plan.DataBlkoff[t]; i++)
                {
                    plan.DataEntries[t].Add(dataEntries[i]);
                }
            }
        }

        var validSegments = plan.Segments.Count(kvp => kvp.Value.Count > 0 || cursegSegnos.Contains(kvp.Key));
        plan.FreeSegmentCount = (uint)(plan.Segments.Count - validSegments);
        return plan;
    }

    /// <summary>
    /// Next free block offset inside a curseg segment.
    /// <para>curseg 段内下一空闲块偏移。</para>
    /// </summary>
    private static ushort BlkoffOf(CursegPlan plan, uint segno)
        => (ushort)(plan.SegmentEntries.TryGetValue(segno, out var entries) ? entries.Count : 0);

    /// <summary>
    /// Resolves a data block's owner: the inode itself for the direct (i_addr) range, or the covering direct node beyond it; ofs_in_node is the logical index inside that node's address array.
    /// <para>数据块归属解析：直接区（i_addr）归 inode 自身，dnode 区归对应 direct 节点；ofs_in_node 为该节点地址数组内的逻辑下标。</para>
    /// </summary>
    /// <param name="node">File whose direct nodes are searched. <para>在其 direct 节点中查找的文件。</para></param>
    /// <param name="logical">Logical data block index to resolve. <para>待解析的逻辑数据块下标。</para></param>
    /// <param name="cursor">Index of the first direct node that may still cover <paramref name="logical"/>; advanced by each call.
    /// <para>仍可能覆盖 <paramref name="logical"/> 的首个 direct 节点下标；每次调用都会向前推进。</para></param>
    /// <param name="lastLogical">Largest logical index resolved so far; a smaller index restarts the cursor.
    /// <para>已解析过的最大逻辑下标；更小的下标会重置游标。</para></param>
    /// <param name="ofsInNode">Offset of the block inside the owner's address array.
    /// <para>块在归属节点地址数组内的偏移。</para></param>
    /// <returns>The owning nid. <para>归属 nid。</para></returns>
    private static uint ResolveOwnerNid(BuildNode node, int logical, ref int cursor, ref int lastLogical, out int ofsInNode)
    {
        if (logical < node.InodeAddressCount)
        {
            ofsInNode = logical;
            return node.Ino;
        }

        if (logical < lastLogical)
        {
            cursor = 0;
        }

        lastLogical = logical;
        var dnodes = node.Dnodes;
        var addressesPerNode = node.DataAddressesPerNode;
        while (cursor < dnodes.Count)
        {
            var dnode = dnodes[cursor];
            if (dnode.IsIndirect || dnode.IsDoubleIndirect
                || logical >= dnode.LogicalStart + addressesPerNode)
            {
                cursor++;
                continue;
            }

            if (dnode.LogicalStart <= logical)
            {
                ofsInNode = (int)(logical - dnode.LogicalStart);
                return dnode.Nid;
            }

            break;
        }

        ofsInNode = 0;
        return node.Ino;
    }

    /// <summary>
    /// Determines the SIT allocation type from the segment's region and current-segment assignment.
    /// <para>根据段所属区域与当前段分配确定 SIT 分配类型。</para>
    /// </summary>
    private static byte SegmentTypeOf(uint segno, uint mainBase, Layout layout, CursegPlan plan)
    {
        var rel = segno - mainBase;
        if (rel < layout.NodeSegments)
        {
            return rel switch
            {
                0 => SegTypeHotNode,
                1 => SegTypeWarmNode,
                2 => SegTypeColdNode,
                _ => SegTypeHotNode,
            };
        }

        if (rel < layout.NodeSegments + layout.DataSegments)
        {
            var dataRel = (int)(rel - layout.NodeSegments);
            return dataRel switch
            {
                0 => SegTypeHotData,
                1 => SegTypeWarmData,
                2 => SegTypeColdData,
                _ => SegTypeHotData,
            };
        }

        for (var t = 0; t < 3; t++)
        {
            if (segno == plan.NodeSegno[t])
            {
                return (byte)(SegTypeHotNode + t);
            }

            if (segno == plan.DataSegno[t])
            {
                return (byte)t;
            }
        }

        return SegTypeHotData;
    }

    private static void CollectNatEntries(List<BuildNode> ordered, Dictionary<uint, (uint Ino, uint Block)> nat)
    {

        nat[NodeIno] = (NodeIno, 1);
        nat[MetaIno] = (MetaIno, 1);

        foreach (var node in ordered)
        {
            nat[node.Ino] = (node.Ino, node.InodeBlockAddr);
            if (node.XattrNid != 0) nat[node.XattrNid] = (node.Ino, node.XattrBlock);
            if (!node.IsDirectory && !node.InlineData)
            {
                foreach (var dnode in node.Dnodes)
                {
                    nat[dnode.Nid] = (node.Ino, dnode.BlockAddr);
                }
            }
        }
    }

    private sealed class BuildNode
    {
        public string Name = string.Empty;
        public string FullPath = string.Empty;
        public bool IsDirectory;
        public bool IsSymlink;
        public string? SymlinkTarget;
        public BuildNode? Parent;
        public List<BuildNode> Children = [];
        public long Size;
        public uint Ino;
        public bool InlineData;
        public byte[] InlineBytes = [];
        public int DataBlockCount;
        public int AllocatedDataBlockCount;
        public List<uint> DataBlockAddrs = [];
        public bool IsCompressedFile;
        public int[]? CompressedClusterSizes;
        public long[]? CompressedClusterStagedOffsets;
        public CompressionAlgorithm CompressedAlgorithm;
        public int CompressionLevel;
        public List<DnodePlan> Dnodes = [];
        public DnodePlan?[] RootDnodes = new DnodePlan?[5];
        public ulong OriginalInode;
        public byte[]? EmbeddedContent;
        public uint LinkCount = 1;
        public uint SemanticFlags;
        public uint DeviceId;
        public bool IsSpecial => (Mode & InodeTypeBits.FormatMask) is InodeTypeBits.Fifo or InodeTypeBits.CharDevice or InodeTypeBits.BlockDevice or InodeTypeBits.Socket;
        public uint XattrNid;
        public uint XattrBlock;
        public byte[] XattrBytes = [];
        public FileSystemInodeMetadata? SourceMetadata;
        public int ClusterPages = F2fsCompression.ClusterPages;
        public ushort CompressFlags;
        public int ExtraWords => TotalExtraAttrWords;
        public int XattrWords => XattrBytes.Length == 0 ? 0 : Math.Min(checked((XattrBytes.Length + 3) / 4), MaxInlineXattrWords);
        public int InlineXattrBytes => XattrWords * 4;
        public bool UsesExternalXattrNode => XattrBytes.Length > InlineXattrBytes;
        public int InodeAddressCount => IsCompressedFile ? (F2fsNode.DefAddrsPerInode - ExtraWords - XattrWords) & ~(ClusterPages - 1) : F2fsNode.DefAddrsPerInode - ExtraWords - XattrWords;
        public int DataAddressesPerNode => IsCompressedFile ? F2fsNode.AddrsPerBlock & ~(ClusterPages - 1) : F2fsNode.AddrsPerBlock;
        public List<byte[]> DirBlocks = [];
        public List<uint> DirBlockAddrs = [];
        public uint DirDepth;
        public uint InodeBlockAddr;
        public F2fsExtent Extent = new F2fsExtent();
        public ushort Mode;
        public uint Uid;
        public uint Gid;
        public long Mtime;
        public long Ctime;
        public uint MtimeNsec;
        public uint CtimeNsec;
    }

    private sealed class DnodePlan
    {
        public uint Nid;
        public uint BlockAddr;
        public bool IsIndirect;
        public bool IsDoubleIndirect;
        public long LogicalStart;
        public uint NodeOffset;
        public List<DnodePlan> Children = [];
        public List<uint> IndirectChildNids = [];
    }

    private sealed class Layout
    {
        public long ReservedCompressionBlocks;
        public uint MaxNid;
        public long NodeBlocks;
        public long DataBlocks;
        public uint NodeSegments;
        public uint DataSegments;
        public uint SitSegments;
        public uint NatSegments;
        public uint SsaSegments;
        public uint MainSegments;
        public uint TotalSegments;
        public uint SitBlkaddr;
        public uint NatBlkaddr;
        public uint SsaBlkaddr;
        public uint MainBlkaddr;
        public long NodeBlkaddr;
        public long DataBlkaddr;
        public long ImageBlocks;
    }

    private sealed class CursegPlan
    {
        public uint[] NodeSegno = new uint[3];
        public ushort[] NodeBlkoff = new ushort[3];
        public uint[] DataSegno = new uint[3];
        public ushort[] DataBlkoff = new ushort[3];
        public List<(uint Nid, ushort Ofs)>[] NodeEntries = [new(), new(), new()];
        public List<(uint Nid, ushort Ofs)>[] DataEntries = [new(), new(), new()];

        public Dictionary<uint, Dictionary<int, (uint Nid, ushort Ofs)>> SegmentEntries = new();

        public Dictionary<uint, (int Count, byte[] Map, byte Type)> Segments = new();

        public uint FreeSegmentCount;
    }
}