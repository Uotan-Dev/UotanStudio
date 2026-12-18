using System.Text;
using UotanStudio.Core;
using UotanStudio.Core.IO;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Rebuilding;

/// <summary>
/// Retains source semantics and resolves edited host files into filesystem builders with original or inherited Linux attributes.
/// <para>保留源镜像语义，并把编辑后的宿主文件树解析为使用原始或继承 Linux 属性的文件系统构建器。</para>
/// </summary>
public static partial class FileSystemPreservation
{
    /// <summary>
    /// Reports whether the caller overrode EROFS compression, edited the inherited feature declaration, or changed
    /// the packed layout. The rebuild optimizer replays the source algorithm's recorded size estimates, so it can
    /// only be reused while the compression settings, the declaration the estimates were sampled under, and the
    /// fragment and metabox layout the estimates were sampled under have all stayed.
    /// <para>判断调用方是否覆盖了 EROFS 压缩参数、编辑了继承来的特性声明，或改变了打包布局。重建优化器复用
    /// 源算法记录的体积估算，因此只有压缩设置、采样估算所依据的声明，以及其所依据的 fragment 与 metabox
    /// 布局都保持不变时才能继续使用。</para>
    /// </summary>
    private static bool HasCompressionOverride(IReadOnlyDictionary<string, string> options)
        => options.ContainsKey("ErofsAlgorithm") || options.ContainsKey("ErofsCompressionLevel")
            || options.ContainsKey("ErofsFeatures") || options.ContainsKey("ErofsDotOmitted")
            || options.ContainsKey("ErofsFragments") || options.ContainsKey("ErofsMetabox");

    /// <summary>
    /// Builds one edited container and returns the EROFS rebuild report when the bounded candidate search ran or
    /// the build edited the inherited feature declaration, so the caller can merge the search and declaration keys
    /// into the equivalence report. Returns <see langword="null"/> for every outcome that changed neither.
    /// An EROFS compression override reaches every codec record as well as the top-level options because a
    /// preserved rebuild encodes compressed inodes through those records, where a top-level-only policy is dropped.
    /// <para>构建一个编辑后的容器，并在有界候选搜索执行、或构建编辑了继承来的特性声明时返回 EROFS 重建报告，
    /// 便于调用方把搜索键与声明键并入等价报告。两者都未改变的任何结果返回 <see langword="null"/>。EROFS 压缩
    /// 覆盖会同时写入每个编解码器记录与顶层选项，因为保留式重建是经由这些记录编码压缩 inode 的，只改顶层的
    /// 策略在其中会被丢弃。</para>
    /// </summary>
    /// <param name="inputDirectory">Extracted tree to rebuild. <para>待重建的解包目录。</para></param>
    /// <param name="output">Stream receiving the image. <para>接收镜像的流。</para></param>
    /// <param name="format">Filesystem format name. <para>文件系统格式名。</para></param>
    /// <param name="fsConfig">Owner, group and mode overrides keyed by image path.
    /// <para>按镜像内路径索引的属主、属组与权限覆盖。</para></param>
    /// <param name="fileContexts">SELinux label overrides keyed by image path.
    /// <para>按镜像内路径索引的 SELinux 标签覆盖。</para></param>
    /// <param name="rebuild">Recorded rebuild parameters; <see langword="null"/> when the snapshot stored none.
    /// <para>记录的重建参数；快照未存储时为 <see langword="null"/>。</para></param>
    /// <param name="options">Packing options merged from the snapshot and any overrides.
    /// <para>由快照与覆盖合并得到的打包选项。</para></param>
    /// <param name="publicationOutput">File stream receiving the published image, used by the sparse converters.
    /// <para>接收已发布镜像的文件流，供稀疏转换器使用。</para></param>
    /// <param name="temporaryDirectory">Directory for scratch files. <para>暂存文件目录。</para></param>
    /// <param name="token">Cancels the build. <para>取消构建。</para></param>
    /// <param name="progress">Optional staged reporter; the build is reported as
    /// <see cref="FileSystemWorkStage.BuildingImage"/>, where EROFS reports its own payload measurements and the
    /// EXT4 and F2FS stream builds report written image bytes against the estimated source size. May be
    /// <see langword="null"/>. <para>可选的分阶段回调；构建上报为
    /// <see cref="FileSystemWorkStage.BuildingImage"/>，其中 EROFS 上报自身的负载计量，EXT4 与 F2FS 流式构建按估算
    /// 源大小上报已写镜像字节。可为 <see langword="null"/>。</para></param>
    private static Dictionary<string, string>? BuildEdited(string inputDirectory, Stream output, string format,
        IReadOnlyDictionary<string, FsConfigEntry> fsConfig, IReadOnlyDictionary<string, string> fileContexts,
        RebuildParameters? rebuild, IReadOnlyDictionary<string, string> options, FileStream publicationOutput,
        string temporaryDirectory, CancellationToken token, IProgress<FileSystemByteProgress>? progress = null)
    {
        token.ThrowIfCancellationRequested();
        if (format != "Android Sparse Image (simg)"
            && options.TryGetValue("OutputSparseContainer", out var outerSparse)
            && IsTrue(outerSparse))
        {
            var nestedOptions = new Dictionary<string, string>(options, StringComparer.Ordinal)
            {
                ["OutputSparseContainer"] = "0"
            };
            var temporary = TempFileHelper.CreateScratchPathIn(temporaryDirectory, ".uotan-f2fs-raw");
            using var raw = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            var nestedReport = BuildEdited(inputDirectory, raw, format, fsConfig, fileContexts, rebuild, nestedOptions,
                publicationOutput, temporaryDirectory, token, progress);
            raw.Flush(flushToDisk: true);
            raw.Position = 0;
            SparseContainerAccess.Resolve().ConvertRawToSparseValidated(raw, output, 4096, raw.Length, token, publicationOutput);
            return nestedReport;
        }
        if (format == "Android Sparse Image (simg)")
        {
            if (rebuild is null || rebuild.InnerFormat is not string inner || rebuild.SparseBlockSize is not int sparseBlock)
                throw new FileSystemCorruptedException("Sparse image rebuild parameters are missing. Re-extract the source image before rebuilding it.");
            var temporary = TempFileHelper.CreateScratchPathIn(temporaryDirectory, ".uotan-edited-raw");
            using var raw = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
            var innerReport = BuildEdited(inputDirectory, raw, inner, fsConfig, fileContexts, rebuild, options,
                publicationOutput, temporaryDirectory, token, progress);
            raw.Flush(flushToDisk: true);
            raw.Position = 0;
            SparseContainerAccess.Resolve().ConvertRawToSparseValidated(raw, output, (uint)sparseBlock, raw.Length, token,
                publicationOutput);
            return innerReport;
        }
        var buildingImage = FileSystemByteProgress.ForStage(progress, FileSystemWorkStage.BuildingImage);
        switch (format)
        {
            case "EXT4":
                {
                    RejectUnsupportedLegacyExt4Options(options);
                    var rebuildBlock = rebuild?.BlockSize ?? 4096;
                    if ((rebuildBlock & (rebuildBlock - 1)) != 0 || rebuildBlock is < 1024 or > 65536)
                        throw new FileSystemCorruptedException("Invalid EXT4 rebuild block size.");
                    var mountPoint = options.GetValueOrDefault("MountPoint", "/system");
                    var plan = FileSystemEditPlan.Current;
                    if (plan is null && fsConfig.Count > 0)
                    {
                        throw new FileSystemUnsupportedFeatureException("EXT4 attribute edits require a preserved edit plan.");
                    }

                    var ext4FsConfig = plan is null ? null : CreateExt4FsConfig(plan, mountPoint, temporaryDirectory);
                    var excludePaths = plan is null ? null : CollectExt4Exclusions(plan, inputDirectory);
                    var fileXattrs = plan is null ? null : CollectExt4FileXattrs(plan);
                    var fileMetadata = plan is null ? null : CollectExt4FileMetadata(plan);
                    var renamedHostPaths = plan is null ? null : CollectExt4RenamedHostPaths(plan, inputDirectory);
                    try
                    {
                        var ext4Options = new Ext4Options
                        {
                            BlockSize = rebuildBlock,
                            InodeSize = rebuild?.InodeSize ?? 256,
                            Profile = ParseExt4Profile(options),
                            Features = OptionalPackingString(options, "Features"),
                            Uuid = rebuild?.Uuid,
                            VolumeName = options.GetValueOrDefault("VolumeName", rebuild?.VolumeName ?? "system"),
                            TargetSizeBytes = ParseTargetSize(options),
                            InodesCount = OptionalPackingUInt(options, "InodesCount"),
                            InodeRatio = OptionalPackingInt(options, "InodeRatio"),
                            ReservedBlocksPercent = OptionalPackingDouble(options, "ReservedBlocksPercent"),
                            JournalBlocks = OptionalPackingInt(options, "JournalBlocks"),
                            RaidStride = OptionalPackingInt(options, "RaidStride"),
                            RaidStripeWidth = OptionalPackingLong(options, "RaidStripeWidth"),
                            ReservedUid = OptionalPackingInt(options, "ReservedUid"),
                            ReservedGid = OptionalPackingInt(options, "ReservedGid"),
                            FlexBgSize = OptionalPackingInt(options, "FlexBgSize"),
                            CopyHostExtendedAttributes = OptionalPackingBool(options, "CopyHostExtendedAttributes") ?? true,
                            BuildTime = OptionalPackingLong(options, "BuildTime"),
                            FsConfigPath = ext4FsConfig,
                            FileContextsPath = FileSystemPackingOptions.NullIfEmpty(options, "FileContextsPath"),
                            MountPoint = mountPoint,
                            ExcludePaths = excludePaths,
                            FileXattrs = fileXattrs,
                            FileMetadata = fileMetadata,
                            RenamedHostPaths = renamedHostPaths,
                            CancellationToken = token,
                        };
                        var ext4Sink = MeterWrites(inputDirectory, output, buildingImage, token, out var ext4Meter);
                        Ext4Builder.Build(inputDirectory, ext4Sink, ext4Options);
                        ext4Meter?.Complete();
                    }
                    finally
                    {
                        TempFileHelper.SafeDelete(ext4FsConfig);
                    }

                    break;
                }
            case "EROFS":
                {
                    var profile = rebuild?.Erofs;
                    var erofsOptions = profile is not null
                        ? ErofsRebuildMetadata.RestoreForPlanner(profile)
                        : new ErofsOptions();
                    if (rebuild?.BlockSize is { } blockSize)
                    {
                        erofsOptions.BlockSize = blockSize;
                    }

                    erofsOptions.Uuid = rebuild?.Uuid;
                    erofsOptions.VolumeName = options.GetValueOrDefault("VolumeName", rebuild?.VolumeName ?? "erofs");
                    erofsOptions.FsConfig = fsConfig;
                    erofsOptions.FileContexts = fileContexts;
                    var hasAlgorithm = options.ContainsKey("ErofsAlgorithm");
                    var hasCompressionLevel = options.ContainsKey("ErofsCompressionLevel");
                    if (hasAlgorithm || hasCompressionLevel)
                    {
                        var selection = ErofsAlgorithmSelectors.ParseSelection(
                            options.GetValueOrDefault("ErofsAlgorithm"));
                        var algorithm = selection.Algorithm;
                        var lz4HighCompression = selection.Lz4HighCompression;
                        var compressionLevel = IntegerOption(options, "ErofsCompressionLevel", 9);
                        if (hasAlgorithm)
                        {
                            erofsOptions.Algorithm = algorithm;
                            erofsOptions.Lz4HighCompression = lz4HighCompression;
                            erofsOptions.DeflateEncoder = selection.DeflateEncoder;
                        }

                        if (hasCompressionLevel)
                        {
                            erofsOptions.CompressionLevel = compressionLevel;
                        }

                        if (erofsOptions.SourceCompressionOptions is { } codecs)
                        {
                            foreach (var codec in codecs.Values)
                            {
                                if (hasAlgorithm)
                                {
                                    codec.Lz4HighCompression = lz4HighCompression;
                                    codec.DeflateEncoder = selection.DeflateEncoder;
                                }

                                if (hasCompressionLevel)
                                {
                                    codec.CompressionLevel = compressionLevel;
                                }
                            }
                        }
                    }

                    FileSystemPackingOptions.ApplyErofsFeatureKeys(options, erofsOptions, inheritedWords: null);
                    // The edit plan is the manifest authority: it already merged the recorded ownership, permissions
                    // and attributes with every requested edit, so the planner is fed those instead of reading them
                    // from a host that may not carry them at all.
                    // 编辑计划即清单权威：它已把记录的属主、权限与属性同每个请求的编辑合并，因此把这些喂给规划器，
                    // 而不是让规划器从可能根本承载不了它们的宿主读取。
                    ApplyManifestMetadata(erofsOptions, inputDirectory);

                    // The rebuild uses the planner as its only layout engine: it consumes the manifest the edit plan
                    // exposes, so the host supplies only regular-file contents and the visited hierarchy, and a host
                    // without symbolic-link, device-node or FIFO support still reproduces the image byte for byte. A
                    // host-side rename recorded by the plan is resolved through SourceHostPaths, so it is honoured as
                    // well.
                    // 重建由唯一的布局引擎规划器承担：它消费编辑计划暴露的清单，宿主只提供常规文件内容与访问到的层级，
                    // 因此即便宿主不支持符号链接、设备节点或 FIFO 也能逐字节复现镜像。编辑计划记录的宿主侧重命名经
                    // SourceHostPaths 解析，因此同样生效。
                    var plan = FileSystemEditPlan.Current;
                    var fixedTimes = plan is not null && ManifestTimesAreFixed(erofsOptions, plan);
                    erofsOptions.TimestampPolicy = fixedTimes
                        ? ErofsTimestampPolicy.Fixed
                        : ErofsTimestampPolicy.None;
                    if (plan is not null)
                    {
                        ApplyPreservedExclusions(erofsOptions, plan, inputDirectory);
                    }

                    if (ErofsBuildDefaults.RebuildOptimization
                        && profile is not null
                        && profile.CompressionEstimates.Count > 0
                        && profile.SourceFilesystemBytes > 0
                        && !HasCompressionOverride(options))
                    {
                        var searchReport = ErofsRebuildOptimizer.Build(inputDirectory, output, erofsOptions, profile,
                            token, buildingImage);
                        AddFeatureDeclarationReport(searchReport, erofsOptions);
                        return searchReport;
                    }

                    var declarationReport = new Dictionary<string, string>(StringComparer.Ordinal);
                    // The planner publishes to a path, so the stream target is fed from a staged image in the
                    // caller's temporary directory; the copy keeps every bounded-output check in force because it
                    // writes through the same stream the build uses.
                    // 规划器只按路径发布，因此流目标由调用方临时目录中的暂存镜像喂入；拷贝仍写进构建使用的同一条流，
                    // 使所有有界输出校验继续生效。
                    var staged = TempFileHelper.CreateScratchPathIn(temporaryDirectory, ".uotan-erofs-planned");
                    try
                    {
                        new ErofsBuilder().Build(inputDirectory, staged, erofsOptions, buildingImage);
                        declarationReport["ErofsLayoutEngine"] = "Planner";
                        using var image = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read,
                            1 << 16, FileOptions.SequentialScan);
                        image.CopyTo(output);
                        output.Flush();
                    }
                    finally
                    {
                        try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }

                    AddFeatureDeclarationReport(declarationReport, erofsOptions);
                    return declarationReport;
                }
            case "F2FS":
                {
                    var readOnlyProfile = rebuild?.F2fsFeature is { } sourceFeatureWord
                        && (sourceFeatureWord & 0x4000) != 0;
                    var f2fsOptions = new F2fsOptions
                    {
                        BlockSize = rebuild?.BlockSize ?? OptionalPackingInt(options, "BlockSize") ?? 4096,
                        SegmentSize = rebuild?.SegmentSize ?? OptionalPackingLong(options, "SegmentSize") ?? 2L * 1024 * 1024,
                        Profile = ParseF2fsProfile(options),
                        Features = ParseF2fsFeatures(options),
                        Uuid = ParsePackingGuid(options, "Uuid")
                            ?? (rebuild?.Uuid is { Length: 16 } uuid ? new Guid(uuid) : null),
                        VolumeName = options.GetValueOrDefault("VolumeName", rebuild?.VolumeName ?? string.Empty),
                        BuildTime = OptionalPackingLong(options, "BuildTime"),
                        KernelVersion = OptionalPackingString(options, "KernelVersion"),
                        EnableCompression = options.TryGetValue("EnableCompression", out var compression)
                            ? IsTrue(compression)
                            : rebuild?.F2fsCompressionEnabled ?? false,
                        CompressionAlgorithm = ParseF2fsCompressionAlgorithm(options),
                        CompressionLogClusterSize = OptionalPackingInt(options, "CompressionLogClusterSize") ?? 2,
                        CompressionMinBlocks = OptionalPackingInt(options, "CompressionMinBlocks") ?? 1,
                        CompressionReadOnly = OptionalPackingBool(options, "CompressionReadOnly") ?? false,
                        CompressionIncludeExtensions = SplitPackingTokens(options, "CompressionIncludeExtensions"),
                        CompressionExcludeExtensions = SplitPackingTokens(options, "CompressionExcludeExtensions"),
                        ReadOnly = readOnlyProfile
                            || (OptionalPackingBool(options, "ReadOnly") ?? false)
                            || (OptionalPackingBool(options, "AndroidNativeProfile") ?? false),
                        MountPoint = options.GetValueOrDefault("MountPoint", readOnlyProfile ? "/system" : "/"),
                        RootUid = OptionalPackingUInt(options, "RootUid") ?? 0,
                        RootGid = OptionalPackingUInt(options, "RootGid") ?? 0,
                        FakeSeed = OptionalPackingBool(options, "FakeSeed") ?? true,
                        Trimmed = OptionalPackingBool(options, "Trimmed") ?? true,
                        OverprovisionPercent = OptionalPackingDouble(options, "OverprovisionPercent") ?? 0,
                        LargeNatBitmap = OptionalPackingBool(options, "LargeNatBitmap") ?? false,
                        Encoding = OptionalPackingString(options, "F2fsEncoding"),
                        CasefoldDirectories = SplitPackingPaths(options, "CasefoldDirectories"),
                        ColdExtensions = SplitPackingTokens(options, "ColdExtensions"),
                        HotExtensions = SplitPackingTokens(options, "HotExtensions"),
                        FsConfigPath = OptionalPackingString(options, "FsConfigPath"),
                        FileContextsPath = OptionalPackingString(options, "FileContextsPath"),
                        CancellationToken = token,
                    };
                    f2fsOptions.FsConfig = fsConfig;
                    f2fsOptions.FileContexts = fileContexts;

                    var f2fsSink = MeterWrites(inputDirectory, output, buildingImage, token, out var f2fsMeter);
                    F2fsBuilder.Build(inputDirectory, f2fsSink, f2fsOptions);
                    f2fsMeter?.Complete();
                    if (rebuild?.F2fsFeature is { } sourceFeature)
                    {
                        return new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["F2fsFeature"] = $"0x{sourceFeature:X8}"
                        };
                    }

                    break;
                }
            default: throw new FileSystemUnsupportedFeatureException("Editing this filesystem container is not supported.");
        }

        return null;
    }

    /// <summary>
    /// Wraps a build destination so the caller's reporter follows the image bytes the EXT4 and F2FS stream builds
    /// write, matching the denominator those builders use on their path overloads. The EROFS builder reports its own
    /// payload measurements instead, so it is never wrapped.
    /// <para>包装构建目标，使调用方的回调跟随 EXT4 与 F2FS 流式构建写出的镜像字节，与这些构建器在路径重载上使用的
    /// 分母一致。EROFS 构建器自行上报负载计量，因此不做包装。</para>
    /// </summary>
    /// <param name="directory">Tree whose estimated source bytes form the denominator.
    /// <para>其估算源字节构成分母的目录树。</para></param>
    /// <param name="output">Build destination the wrapper forwards to.
    /// <para>包装器转发到的构建目标。</para></param>
    /// <param name="progress">Stage-tagged reporter receiving <c>(bytes written, estimated source bytes)</c>.
    /// <para>接收 <c>(已写字节, 估算源字节)</c> 的带阶段回调。</para></param>
    /// <param name="token">Token checked by every counted write. <para>每次被计量的写入都会检查的令牌。</para></param>
    /// <param name="meter">Receives the counter so the caller can report its final sample; <see langword="null"/>
    /// when <paramref name="progress"/> is <see langword="null"/>. <para>接收计数器，便于调用方上报最后一个样本；
    /// <paramref name="progress"/> 为 <see langword="null"/> 时为 <see langword="null"/>。</para></param>
    /// <returns><paramref name="output"/> itself when no reporter is attached, otherwise a counting wrapper.
    /// <para>未附加回调时返回 <paramref name="output"/> 本身，否则返回计数包装流。</para></returns>
    private static Stream MeterWrites(string directory, Stream output,
        IProgress<(long Processed, long Total)>? progress, CancellationToken token,
        out ExtractionByteCounter? meter)
    {
        if (progress is null)
        {
            meter = null;
            return output;
        }

        meter = new ExtractionByteCounter(EstimateDirectoryBytes(directory), progress, token);
        return meter.Wrap(output);
    }

    /// <summary>
    /// Summed regular-file size of a directory tree, used as the denominator for builders whose own progress
    /// contract is <c>(bytes written, estimated source bytes)</c>. Returns one for an empty tree so the reported
    /// fraction stays finite.
    /// <para>目录树的常规文件大小之和，用作进度契约为 <c>(已写字节, 估算源字节)</c> 的构建器的分母。空树返回 1，
    /// 使上报比例保持有限。</para>
    /// </summary>
    /// <param name="directory">Directory to measure. <para>待度量的目录。</para></param>
    /// <returns>The summed byte count, or one when the tree holds no measurable file.
    /// <para>字节总数；目录树没有可度量文件时为 1。</para></returns>
    private static long EstimateDirectoryBytes(string directory)
    {
        long total = 0;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try { total += new FileInfo(file).Length; }
            catch (IOException) { }
        }

        return total == 0 ? 1 : total;
    }

    /// <summary>
    /// Records the feature bits the builder could not honor and the bits it had to add, as raw hex words because
    /// the preservation report carries no locale-dependent prose. A build that reconciled the declaration exactly
    /// adds no key, so consumers only see these keys when the published words differ from the declaration.
    /// <para>把写入方无法兑现的位与必须新增的位记为原始十六进制字，因为保留报告不携带任何依赖语言环境的文案。
    /// 与声明完全一致的构建不会添加任何键，因此消费方只在已发布特性字与声明不同时才会看到这些键。</para>
    /// </summary>
    /// <param name="report">Report dictionary receiving the keys. <para>接收这些键的报告字典。</para></param>
    /// <param name="options">Completed builder options. <para>已完成的构建选项。</para></param>
    private static void AddFeatureDeclarationReport(IDictionary<string, string> report, ErofsOptions options)
    {
        if (options.DroppedCompatBits != 0)
        {
            report["ErofsCompatBitsDropped"] = $"0x{options.DroppedCompatBits:X8}";
        }

        if (options.AddedIncompatBits != 0)
        {
            report["ErofsIncompatBitsAdded"] = $"0x{options.AddedIncompatBits:X8}";
        }
    }

    /// <summary>
    /// Feeds the manifest authority into the EROFS options: every planned path contributes its owner, group and
    /// permissions through <see cref="ErofsOptions.FsConfig"/>, its recorded extended attributes through
    /// <see cref="ErofsOptions.FileXattrs"/> and, when the extraction had to rename it on the host, its host-relative
    /// path through <see cref="ErofsOptions.SourceHostPaths"/>, so a build publishes what the source recorded instead
    /// of what the host happens to carry. A path the plan does not name keeps the caller's entry.
    /// <para>把清单权威喂进 EROFS 选项：每个已计划路径经 <see cref="ErofsOptions.FsConfig"/> 贡献其属主、属组与权限，
    /// 经 <see cref="ErofsOptions.FileXattrs"/> 贡献其记录的扩展属性，并在解包不得不在宿主上重命名它时经
    /// <see cref="ErofsOptions.SourceHostPaths"/> 贡献其宿主相对路径，使构建发布源记录的内容而不是宿主恰好携带的内容。
    /// 计划未指名的路径保留调用方给出的条目。</para>
    /// </summary>
    /// <param name="options">EROFS options receiving the tables. <para>接收这些表的 EROFS 选项。</para></param>
    /// <param name="inputDirectory">Extracted tree root the host-relative paths are resolved against.
    /// <para>宿主相对路径所相对的已解包目录树根。</para></param>
    private static void ApplyManifestMetadata(ErofsOptions options, string inputDirectory)
    {
        if (FileSystemEditPlan.Current is not { } plan)
        {
            return;
        }

        var root = Path.GetFullPath(inputDirectory);
        var fsConfig = new Dictionary<string, FsConfigEntry>(
            options.FsConfig ?? new Dictionary<string, FsConfigEntry>(StringComparer.Ordinal), StringComparer.Ordinal);
        var fileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal);
        var sourceEntries = new Dictionary<string, FileSystemSourceEntry>(StringComparer.Ordinal);
        var sourceHostPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in plan.SourceEntries)
        {
            fsConfig[entry.Path] = new FsConfigEntry(entry.Uid, entry.Gid, entry.Permissions);
            sourceEntries[entry.Path] = entry;
            if (entry.Path.Length > 0)
            {
                var hostRelativePath = Path.GetRelativePath(root, plan.HostPathOf(entry.Path)).Replace('\\', '/');
                if (!string.Equals(hostRelativePath, entry.Path, StringComparison.Ordinal))
                {
                    sourceHostPaths[entry.Path] = hostRelativePath;
                }
            }

            if (entry.Xattrs is { Count: > 0 } attributes)
            {
                fileXattrs[entry.Path] = [.. attributes.Select(attribute => new ErofsXattrEntry
                {
                    Name = attribute.Key,
                    Value = attribute.Value,
                })];
            }
        }

        options.FsConfig = fsConfig;
        options.SourceEntries = sourceEntries;
        if (sourceHostPaths.Count > 0)
        {
            options.SourceHostPaths = sourceHostPaths;
        }

        if (fileXattrs.Count > 0)
        {
            options.FileXattrs = fileXattrs;
        }
    }

    /// <summary>
    /// Names the host entries the manifest deliberately leaves out as image-path exclusions, so the planner does not
    /// publish the extraction's own metadata exports as payload. The planner walks the host directory itself and only
    /// skips generated metadata files, while the edit plan is built from a projection that already dropped every
    /// metadata file of the metadata directory; this reconciles the two views without touching the tree.
    /// <para>把清单刻意排除的宿主条目命名为镜像路径排除项，使规划器不会把解包自身的元数据导出物当作负载发布。规划器
    /// 自行遍历宿主目录且只跳过生成的元数据文件，而编辑计划来自已丢弃元数据目录全部元数据文件的投影；本方法在不改动
    /// 目录树的前提下调和这两种视角。</para>
    /// </summary>
    /// <param name="options">Options receiving the exclusion list. <para>接收排除列表的选项。</para></param>
    /// <param name="plan">Plan that decides which entries are payload. <para>决定哪些条目属于负载的计划。</para></param>
    /// <param name="root">Host directory the planner imports. <para>规划器导入的宿主目录。</para></param>
    private static void ApplyPreservedExclusions(ErofsOptions options, FileSystemEditPlan plan, string root)
    {
        var excluded = new List<string>();
        var pending = new Stack<(string FullPath, string ImagePath)>();
        pending.Push((root, string.Empty));
        while (pending.TryPop(out var directory))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory.FullPath))
            {
                var name = Path.GetFileName(path);
                var imagePath = directory.ImagePath.Length == 0 ? name : directory.ImagePath + "/" + name;
                if (!plan.Includes(path))
                {
                    // A host file whose name equals the image path of a renamed entry is not that entry: excluding it
                    // by image path would also drop the real payload, so the collector skips it through the host map.
                    // 名字等于某个重命名条目镜像路径的宿主文件并不是该条目：按镜像路径排除会连同真实负载一起丢弃，
                    // 因此由收集器经宿主路径表跳过它。
                    if (!plan.Entries.ContainsKey(imagePath))
                    {
                        excluded.Add(imagePath);
                    }

                    continue;
                }

                if ((File.GetAttributes(path) & FileAttributes.Directory) != 0
                    && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                {
                    pending.Push((path, imagePath));
                }
            }
        }

        if (excluded.Count > 0)
        {
            options.ExcludePaths = excluded;
        }
    }
    /// <summary>
    /// Reports whether every timestamp the manifest records equals the build time, which is the shape a build made
    /// with a pinned timestamp has: one epoch for the whole image. The planner then reproduces every timestamp by
    /// stamping the build time on each inode, so neither the host times nor a manifest input beyond the epoch are
    /// needed.
    /// <para>判断清单记录的每个时间戳是否都等于构建时间，即带固定时间戳的构建所具有的形状：整张镜像一个纪元。此时
    /// 规划器通过给每个 inode 印上构建时间即可复现所有时间戳，既不需要宿主时间，也不需要纪元之外的清单输入。</para>
    /// </summary>
    /// <param name="options">EROFS options carrying the restored build time.
    /// <para>携带已还原构建时间的 EROFS 选项。</para></param>
    /// <param name="plan">Edit plan whose recorded timestamps are compared.
    /// <para>其记录时间戳参与比较的编辑计划。</para></param>
    /// <returns><see langword="true"/> when a pinned build time exists and every entry records exactly it.
    /// <para>存在固定构建时间且每个条目都恰好记录该时间时为 <see langword="true"/>。</para></returns>
    private static bool ManifestTimesAreFixed(ErofsOptions options, FileSystemEditPlan plan)
    {
        if (options.BuildTime is not { } buildTime || buildTime > long.MaxValue)
        {
            return false;
        }

        var seconds = (long)buildTime;
        foreach (var entry in plan.Entries.Values)
        {
            if (entry.Metadata?.ModificationTime is not { } time)
            {
                continue;
            }

            if (time.Seconds != seconds || time.Nanoseconds != options.BuildTimeNanoseconds)
            {
                return false;
            }
        }

        return true;
    }

    private static long? ParseTargetSize(IReadOnlyDictionary<string, string> options)
    {
        var value = options.GetValueOrDefault("TargetSizeBytes");
        return string.IsNullOrEmpty(value)
            ? null
            : long.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Ext4Profile ParseExt4Profile(IReadOnlyDictionary<string, string> options)
    {
        var value = options.GetValueOrDefault("Profile");
        return value?.ToLowerInvariant() switch
        {
            null or "" or "system" => Ext4Profile.System,
            "modern" => Ext4Profile.Modern,
            _ => throw new FileSystemUnsupportedFeatureException($"EXT4 profile '{value}' is none of 'System' or 'Modern'."),
        };
    }

    private static F2fsProfile ParseF2fsProfile(IReadOnlyDictionary<string, string> options)
    {
        var value = OptionalPackingString(options, "F2fsProfile");
        if (value is null)
        {
            return F2fsProfile.Android;
        }

        return Enum.TryParse<F2fsProfile>(value, ignoreCase: true, out var profile) && Enum.IsDefined(profile)
            ? profile
            : throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS profile '{value}'.");
    }

    private static F2fsFeature ParseF2fsFeatures(IReadOnlyDictionary<string, string> options)
        => OptionalPackingString(options, "F2fsFeatures") is { } value ? F2fsFeatures.Parse(value) : F2fsFeature.None;

    private static CompressionAlgorithm ParseF2fsCompressionAlgorithm(IReadOnlyDictionary<string, string> options)
    {
        var value = OptionalPackingString(options, "CompressionAlgorithm");
        if (value is null)
        {
            return CompressionAlgorithm.Lz4;
        }

        if (!Enum.TryParse<CompressionAlgorithm>(value, ignoreCase: true, out var algorithm)
            || !Enum.IsDefined(algorithm)
            || algorithm == CompressionAlgorithm.Lzorle)
        {
            throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS compression algorithm '{value}'.");
        }

        return algorithm;
    }

    private static Guid? ParsePackingGuid(IReadOnlyDictionary<string, string> options, string key)
    {
        var value = OptionalPackingString(options, key);
        if (value is null)
        {
            return null;
        }

        return Guid.TryParse(value, out var guid)
            ? guid
            : throw new FileSystemUnsupportedFeatureException($"Unsupported {key} value '{value}'.");
    }

    private static IReadOnlyList<string>? SplitPackingTokens(IReadOnlyDictionary<string, string> options, string key)
    {
        if (OptionalPackingString(options, key) is not { } text)
        {
            return null;
        }

        var tokens = text.Split([',', ';', ' ', '\t', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return tokens.Length == 0 ? null : tokens;
    }

    private static IReadOnlyList<string>? SplitPackingPaths(IReadOnlyDictionary<string, string> options, string key)
    {
        if (OptionalPackingString(options, key) is not { } text)
        {
            return null;
        }

        var entries = text.Split([',', ';', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return entries.Length == 0 ? null : entries;
    }

    private static string? OptionalPackingString(IReadOnlyDictionary<string, string> options, string key)
        => options.TryGetValue(key, out var value) && value.Length > 0 ? value : null;

    private static int? OptionalPackingInt(IReadOnlyDictionary<string, string> options, string key)
        => OptionalPackingString(options, key) is { } value
            && int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : OptionalPackingString(options, key) is null
                    ? null
                    : throw new FileSystemUnsupportedFeatureException($"Option {key} has an invalid integer value '{options[key]}'.");

    private static long? OptionalPackingLong(IReadOnlyDictionary<string, string> options, string key)
        => OptionalPackingString(options, key) is { } value
            && long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : OptionalPackingString(options, key) is null
                    ? null
                    : throw new FileSystemUnsupportedFeatureException($"Option {key} has an invalid integer value '{options[key]}'.");

    private static uint? OptionalPackingUInt(IReadOnlyDictionary<string, string> options, string key)
        => OptionalPackingString(options, key) is { } value
            && uint.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : OptionalPackingString(options, key) is null
                    ? null
                    : throw new FileSystemUnsupportedFeatureException($"Option {key} has an invalid integer value '{options[key]}'.");

    private static double? OptionalPackingDouble(IReadOnlyDictionary<string, string> options, string key)
        => OptionalPackingString(options, key) is { } value
            && double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : OptionalPackingString(options, key) is null
                    ? null
                    : throw new FileSystemUnsupportedFeatureException($"Option {key} has an invalid numeric value '{options[key]}'.");

    private static bool? OptionalPackingBool(IReadOnlyDictionary<string, string> options, string key)
    {
        if (OptionalPackingString(options, key) is not { } value)
        {
            return null;
        }

        return bool.TryParse(value, out var parsed)
            ? parsed
            : value is "1" ? true : value is "0" ? false
            : throw new FileSystemUnsupportedFeatureException($"Option {key} has an invalid boolean value '{value}'.");
    }

    private static void RejectUnsupportedLegacyExt4Options(IReadOnlyDictionary<string, string> options)
    {
        if (string.Equals(options.GetValueOrDefault("CapacityPolicy"), "Minimize", StringComparison.OrdinalIgnoreCase))
        {
            throw new FileSystemUnsupportedFeatureException("EXT4 capacity minimization is not supported.");
        }

        if (IsTrue(options.GetValueOrDefault("EnableSparse")))
        {
            throw new FileSystemUnsupportedFeatureException("EXT4 sparse hole detection is not supported.");
        }

        if (IsTrue(options.GetValueOrDefault("ReadOnly")))
        {
            throw new FileSystemUnsupportedFeatureException("EXT4 read-only images are not supported.");
        }

        var sharing = options.GetValueOrDefault("BlockSharingMode");
        if (!string.IsNullOrEmpty(sharing) && !string.Equals(sharing, "Independent", StringComparison.OrdinalIgnoreCase))
        {
            throw new FileSystemUnsupportedFeatureException($"EXT4 block sharing mode '{sharing}' is not supported.");
        }

    }

    private static string CreateExt4FsConfig(FileSystemEditPlan plan, string mountPoint, string temporaryDirectory)
    {
        var fsConfigPath = TempFileHelper.CreateScratchPathIn(temporaryDirectory, "ext4-fs-config", ".cfg");
        var configBuilder = new StringBuilder();
        var prefix = mountPoint == "/" ? string.Empty : mountPoint.TrimEnd('/');
        foreach (var pair in plan.Entries.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            var imagePath = pair.Key;
            var entry = pair.Value;
            var configPath = imagePath.Length == 0 ? "/" : prefix + "/" + imagePath;
            var mode = Convert.ToString(entry.Mode & 0x0FFF, 8).PadLeft(4, '0');
            configBuilder.Append(configPath).Append(' ').Append(entry.Uid).Append(' ').Append(entry.Gid).Append(' ')
                .AppendLine(mode);
        }

        configBuilder.AppendLine("/lost+found 0 0 0700");
        File.WriteAllText(fsConfigPath, configBuilder.ToString(), new UTF8Encoding(false));
        return fsConfigPath;
    }

    internal static IReadOnlySet<string>? CollectExt4Exclusions(FileSystemEditPlan plan, string root)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<(string FullPath, string RelativePath)>();
        pending.Push((root, string.Empty));
        while (pending.TryPop(out var directory))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory.FullPath))
            {
                var name = Path.GetFileName(path);
                var relativePath = directory.RelativePath.Length == 0 ? name : directory.RelativePath + "/" + name;
                if (directory.RelativePath.Length == 0 && string.Equals(name, "lost+found", StringComparison.Ordinal))
                {
                    excluded.Add(relativePath);
                    continue;
                }

                if (!plan.Includes(path))
                {
                    if (!plan.Entries.ContainsKey(relativePath))
                    {
                        excluded.Add(relativePath);
                    }

                    continue;
                }

                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.Directory) != 0 && (attributes & FileAttributes.ReparsePoint) == 0)
                {
                    pending.Push((path, relativePath));
                }
            }
        }

        return excluded.Count > 0 ? excluded : null;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? CollectExt4FileXattrs(FileSystemEditPlan plan)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var pair in plan.Entries)
        {
            if (pair.Value.Xattrs is not { Count: > 0 } xattrs)
            {
                continue;
            }

            var filtered = xattrs
                .ToDictionary(static attribute => attribute.Key,
                    static attribute => attribute.Value.ToArray(), StringComparer.Ordinal);
            if (filtered.Count > 0)
            {
                result[pair.Key] = filtered;
            }
        }

        return result.Count > 0 ? result : null;
    }

    internal static IReadOnlyDictionary<string, FileSystemInodeMetadata>? CollectExt4FileMetadata(FileSystemEditPlan plan)
    {
        var result = new Dictionary<string, FileSystemInodeMetadata>(StringComparer.Ordinal);
        foreach (var pair in plan.Entries)
        {
            if (pair.Value.Metadata is { } metadata)
            {
                result[pair.Key] = metadata;
            }
        }

        return result.Count > 0 ? result : null;
    }

    internal static IReadOnlyDictionary<string, string>? CollectExt4RenamedHostPaths(FileSystemEditPlan plan, string root)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var fullRoot = Path.GetFullPath(root);
        foreach (var imagePath in plan.Entries.Keys)
        {
            var hostRelative = Path.GetRelativePath(fullRoot, plan.HostPathOf(imagePath)).Replace('\\', '/');
            if (hostRelative == ".")
            {
                hostRelative = string.Empty;
            }

            if (!string.Equals(hostRelative, imagePath, StringComparison.Ordinal))
            {
                result[hostRelative] = imagePath;
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static CompressionAlgorithm ParseF2fsCompressionAlgorithm(
        IReadOnlyDictionary<string, string> options,
        RebuildParameters? rebuild)
    {
        var value = options.TryGetValue("CompressionAlgorithm", out var selected)
            ? selected
            : rebuild?.F2fsCompressionAlgorithm;
        if (value is null)
        {
            if (rebuild?.F2fsCompressionEnabled == true
                && FileSystemEditPlan.Current?.Entries.Values.Any(entry => entry.Metadata?.F2fsCompression is not null) != true)
            {
                throw new NotSupportedException(
                    "The source F2FS image uses multiple compression algorithms; edited rebuild requires an explicit algorithm override.");
            }

            return CompressionAlgorithm.Lz4;
        }

        return Enum.TryParse<CompressionAlgorithm>(value, ignoreCase: true, out var algorithm)
            && Enum.IsDefined(algorithm)
            ? algorithm
            : throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS compression algorithm '{value}'.");
    }

    private static int IntegerOption(IReadOnlyDictionary<string, string> options, string key, int fallback)
        => options.TryGetValue(key, out var value)
            ? int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)
            : fallback;

    private static bool IsTrue(string? value)
        => value is "1" || bool.TryParse(value, out var enabled) && enabled;
}