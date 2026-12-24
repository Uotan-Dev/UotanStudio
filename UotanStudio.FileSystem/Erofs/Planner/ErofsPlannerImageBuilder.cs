using System.Numerics;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Assembles one planned EROFS image from a host directory in this fixed order: reserve block 0, write the
/// compression configuration records, reserve the device table, take the shared-xattr census and write the two
/// xattr byte areas, walk the tree, publish the primary-device block count and the device table, flush every
/// buffer, and write the superblock last so its checksum covers the final block-0 content.
/// <para>从宿主目录按以下固定顺序装配一张规划好的 EROFS 镜像：预留块 0，写出压缩配置记录，预留设备表，进行共享
/// xattr 普查并写出两段 xattr 字节区，遍历树，发布主设备块数与设备表，刷出所有缓冲，最后写超级块，使校验和覆盖
/// 块 0 的最终内容。</para>
/// </summary>
/// <remarks>
/// <para>Scope of this assembly: a host directory with no extra devices, no metadata box and no second algorithm.
/// Fragments and encoded-pcluster deduplication are planned: the staged packed data becomes the synthetic packed
/// inode after the walk. Extended attributes come from host attributes where the host exposes them plus the explicit per-path
/// mapping the caller supplies. Long name prefixes and the ishare prefix named by <see cref="ErofsOptions.IshareXattrPrefix"/> are
/// registered before the shared-attribute census, so the census sees the shortened names and the files carry the
/// <c>sha256:</c> fingerprint attribute. Every branch outside that scope is refused with a negative status instead
/// of being emitted approximately.</para>
/// <para>本轮装配的范围：从宿主目录构建、无额外设备、无元数据盒、无第二算法。fragments 与编码后 pcluster 去重已
/// 纳入规划：暂存的 packed 数据在遍历之后成为合成的 packed inode。扩展属性来自宿主提供的属性（宿主支持时）加调用方给出的
/// 按路径显式映射。长名字前缀与 <see cref="ErofsOptions.IshareXattrPrefix"/> 指定的 ishare 前缀在共享属性普查之前注册，因此普查
/// 看到的是截短后的名字，文件携带 <c>sha256:</c> 指纹属性。该范围之外的每个分支都以负状态拒绝，而不是近似写出。</para>
/// </remarks>
internal static class ErofsPlannerImageBuilder
{
    /// <summary>Builds one image from a host directory in the fixed assembly order.
    /// <para>按固定装配顺序从宿主目录构建一张镜像。</para></summary>
    /// <param name="sourcePath">Host directory that becomes the image root. <para>作为镜像根的宿主目录。</para></param>
    /// <param name="outputPath">Image file to create or overwrite. <para>要创建或覆盖的镜像文件。</para></param>
    /// <param name="options">Build options. <para>构建选项。</para></param>
    /// <param name="timestampPolicy">Timestamp policy to apply, or <see langword="null"/> for the default:
    /// <c>TIMESTAMP_FIXED</c> when a build time is pinned, <c>TIMESTAMP_NONE</c> otherwise. <c>-T</c> applies the
    /// build time to every inode unless <c>None</c> keeps per-file times or <c>Clamping</c> clamps future ones.
    /// <para>要应用的时间戳策略；为 <see langword="null"/> 时取默认值：固定构建时间时取 <c>TIMESTAMP_FIXED</c>，
    /// 否则取 <c>TIMESTAMP_NONE</c>。默认策略会把构建时间应用到每个 inode，除非策略保留逐文件时间或钳位未来时间。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    internal static int Build(string sourcePath, string outputPath, ErofsOptions options,
        ErofsTimestampPolicy? timestampPolicy = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourcePath);
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        ArgumentNullException.ThrowIfNull(options);

        if (!Directory.Exists(sourcePath))
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (options.SecondaryAlgorithm is { } secondaryAlgorithm)
        {
            if (secondaryAlgorithm == options.Algorithm || !options.Compress
                || options.Dedup || options.DedupeMode == ErofsDedupeMode.Pcluster)
            {
                return secondaryAlgorithm == options.Algorithm || options.Dedup
                    || options.DedupeMode == ErofsDedupeMode.Pcluster
                    ? ErofsPlannerStatus.NotSupported
                    : ErofsPlannerStatus.InvalidArgument;
            }

            var secondaryLevel = ErofsCompressionLevel.Validate(secondaryAlgorithm,
                options.SecondaryCompressionLevel ?? options.CompressionLevel,
                secondaryAlgorithm == ErofsCompressionAlgorithm.Lz4 && options.SecondaryLz4HighCompression);
            _ = secondaryLevel;
            var secondaryDictionary = options.SecondaryDictionarySize ?? 0;
            if (secondaryAlgorithm == ErofsCompressionAlgorithm.Deflate && secondaryDictionary != 0
                && secondaryDictionary != ErofsKiteDeflatePclusterCompressor.DefaultDictionarySize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            if (secondaryAlgorithm == ErofsCompressionAlgorithm.Lzma && secondaryDictionary != 0
                && (secondaryDictionary is < 4096 or > 8 << 20))
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            if (secondaryAlgorithm == ErofsCompressionAlgorithm.Zstd && secondaryDictionary != 0
                && (secondaryDictionary is < 1024 or > 1 << 20
                    || (secondaryDictionary & (secondaryDictionary - 1)) != 0))
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            var secondaryWindow = options.SecondaryWindowBits ?? 0;
            if (secondaryWindow != 0 && ((secondaryAlgorithm == ErofsCompressionAlgorithm.Deflate
                    && secondaryWindow is < 8 or > 15)
                || (secondaryAlgorithm == ErofsCompressionAlgorithm.Zstd && secondaryWindow is < 10 or > 20)))
            {
                return ErofsPlannerStatus.InvalidArgument;
            }
        }

        if (options.IshareXattrs && string.IsNullOrEmpty(options.IshareXattrPrefix))
        {
            return ErofsPlannerStatus.NotSupported;
        }


        if (!options.TailPacking && !options.Metabox)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        if (options.DirectoryDataInMetazone && !options.Metazone)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        if (options.MetaboxAlgorithm is { } metaboxAlgorithm && metaboxAlgorithm != options.Algorithm)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        var metaboxPclusterBlocks = 1;
        if (options.MetaboxPclusterSize != 0 || options.Metabox)
        {
            var metaboxPclusterSize = options.MetaboxPclusterSize == 0
                ? options.BlockSize
                : options.MetaboxPclusterSize;
            if (metaboxPclusterSize < options.BlockSize || metaboxPclusterSize % options.BlockSize != 0
                || metaboxPclusterSize > ErofsCompression.MaxPclusterSize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            metaboxPclusterBlocks = metaboxPclusterSize / options.BlockSize;
        }

        var exclusions = new ErofsExclusions(options.ExcludePaths ?? [], options.ExcludeRegexes ?? []);
        exclusions.Validate();
        var inclusions = new ErofsInclusions(options.IncludePaths, options.IncludeRegexes);
        inclusions.Validate();

        if (!Enum.IsDefined(options.FragmentDedupeMode) || options.FragmentDedupeMode == ErofsFragmentDedupeMode.Inode)
        {
            return options.FragmentDedupeMode == ErofsFragmentDedupeMode.Inode
                ? ErofsPlannerStatus.NotSupported
                : ErofsPlannerStatus.InvalidArgument;
        }

        if (options.DataUnit < 0 || options.FileSystemAlignBlocks > (1u << 30))
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var dataUnit = options.DataUnit;

        if (options.BlockSize <= 0)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var currentPclusterBlocks = (options.MaxPclusterSize == 0 ? options.BlockSize : options.MaxPclusterSize)
            / options.BlockSize;
        var hintStatus = ErofsCompressHintTable.Load(options.CompressHints, options, currentPclusterBlocks,
            options.Compress ? 1 : 0, out var hints);
        if (ErofsPlannerStatus.Failed(hintStatus))
        {
            return hintStatus;
        }

        var defaultPclusterBlocks = currentPclusterBlocks;
        if (options.Compress && hints.MaximumPclusterBlocks > currentPclusterBlocks)
        {
            var raised = (long)hints.MaximumPclusterBlocks * options.BlockSize;
            if (raised > ErofsOptions.MaximumPclusterSize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            options.MaxPclusterSize = (int)raised;
        }

        var hintSourceRoot = hints.IsEmpty ? string.Empty : Path.GetFullPath(sourcePath);

        if (options.Compress && options.Metabox)
        {
            var dataPclusterSize = options.MaxPclusterSize == 0 ? options.BlockSize : options.MaxPclusterSize;
            if (metaboxPclusterBlocks > dataPclusterSize / options.BlockSize)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }
        }

        var blockBits = BitOperations.Log2((uint)options.BlockSize);
        if ((1 << blockBits) != options.BlockSize)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var chunkBits = 0;
        var chunkDeclared = options.ChunkSize != 0;
        if (chunkDeclared)
        {
            if (options.ChunkSize < options.BlockSize || (options.ChunkSize & (options.ChunkSize - 1)) != 0)
            {
                return ErofsPlannerStatus.NotSupported;
            }

            chunkBits = BitOperations.Log2((uint)options.ChunkSize);
        }

        if (chunkBits == 0 && !options.Compress
            && (options.Dedup || options.DedupeMode == ErofsDedupeMode.Pcluster))
        {
            chunkBits = blockBits;
            options.AddBuildWarning(
                "EROFS -E dedupe was requested without compression; chunk-based data deduplication is used instead.");
        }

        var resolvedBlobDeviceIds = new List<uint>();
        var resolvedBlobDevicePaths = new List<string>();
        if (options.BlobDeviceIds is { Count: > 0 } blobDeviceIds)
        {
            if (options.ChunkSize == 0)
            {
                return ErofsPlannerStatus.NotSupported;
            }

            foreach (var id in blobDeviceIds)
            {
                if (id <= 0 || id > options.ExtraDeviceCount || resolvedBlobDeviceIds.Contains((uint)id))
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                resolvedBlobDeviceIds.Add((uint)id);
            }

            if (options.ChunkIndexKind == ErofsChunkIndexKind.BlockMap)
            {
                return ErofsPlannerStatus.NotSupported;
            }

            if (resolvedBlobDeviceIds.Count == 1)
            {
                var singlePath = options.BlobDevicePath;
                if (string.IsNullOrEmpty(singlePath) && options.BlobDevicePaths is { Count: > 0 } singlePaths)
                {
                    if (singlePaths.Count != 1)
                    {
                        return ErofsPlannerStatus.InvalidArgument;
                    }

                    singlePath = singlePaths[0];
                }

                if (string.IsNullOrEmpty(singlePath))
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                resolvedBlobDevicePaths.Add(singlePath);
            }
            else
            {
                if (options.BlobDevicePaths is null || options.BlobDevicePaths.Count != resolvedBlobDeviceIds.Count)
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                var distinct = new HashSet<string>(OperatingSystem.IsWindows()
                    ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                foreach (var path in options.BlobDevicePaths)
                {
                    if (string.IsNullOrEmpty(path) || !distinct.Add(Path.GetFullPath(path)))
                    {
                        return ErofsPlannerStatus.InvalidArgument;
                    }

                    resolvedBlobDevicePaths.Add(path);
                }
            }
        }
        else if (options.ExtraDeviceCount > 0 && options.ChunkSize > 0)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        if (chunkDeclared && dataUnit > 1 && options.ChunkSize / options.BlockSize < dataUnit)
        {
            options.AddBuildWarning(
                "EROFS data unit alignment is ignored because the chunk size is smaller than the data unit.");
            dataUnit = 0;
        }

        var deviceSlots = BuildDeviceSlots(options);
        if (deviceSlots is null)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        var buildTime = options.BuildTime ?? (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        using var stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var sink = new ErofsPlannerImageSink(stream);
        var context = new ErofsPlanContext(blockBits, sink)
        {
            Epoch = buildTime,
            BuildTime = 0,
        };

        var use48Bit = options.Use48BitLayout || SourceNeeds48BitUpgrade(sourcePath, options);
        if (use48Bit)
        {
            context.PromoteTo48Bit();
        }

        context.Manager = ErofsBufferManager.Create(context, 0);
        context.Manager.DataUnit = dataUnit;

        using var metadata = new ErofsMetaboxPlanner(context, new ErofsMetadataPlanOptions
        {
            Metabox = options.Metabox,
            MetaboxRequired = options.MetaboxRequired,
            MetaboxPclusterBlocks = metaboxPclusterBlocks,
            MetaboxAlgorithm = options.MetaboxAlgorithm,
            Metazone = options.Metazone,
            DirectoryDataInMetazone = options.DirectoryDataInMetazone,
        });
        var status = metadata.Initialize();
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        ErofsCompressPlanner? compressPlanner = null;
        if (options.Compress)
        {
            compressPlanner = CreateCompressPlanner(context, options, defaultPclusterBlocks, hints, hintSourceRoot,
                out var compressionStatus);
            if (compressPlanner is null)
            {
                return compressionStatus;
            }
        }

        ErofsPackedInodePlanner? packedPlanner = null;
        if (!options.Compress && options.Fragments)
        {
            packedPlanner = new ErofsPackedInodePlanner(fragmentTable: false);
        }

        var settings = new ErofsSuperBlockPlanSettings
        {
            FeatureCompat = ErofsSuperblock.CompatMtime
                | (options.SuperblockChecksum ? ErofsSuperblock.CompatSbChecksum : 0U),
            Uuid = options.Uuid is { Length: > 0 } uuid ? new ReadOnlyMemory<byte>(uuid) : ReadOnlyMemory<byte>.Empty,
            VolumeName = string.IsNullOrEmpty(options.VolumeName)
                ? ReadOnlyMemory<byte>.Empty
                : new ReadOnlyMemory<byte>(System.Text.Encoding.UTF8.GetBytes(options.VolumeName)),
            FixedNanoseconds = options.BuildTimeNanoseconds,
            AvailableComprAlgorithms = compressPlanner?.AvailableComprAlgorithms ?? 0,
            Lz4MaxDistance = compressPlanner?.Lz4MaxDistance ?? 0,
            FeatureIncompat = (compressPlanner?.FeatureIncompat ?? 0)
                | (packedPlanner?.FeatureIncompat ?? 0)
                | (options.Metabox ? ErofsSuperblock.IncompatMetabox : 0)
                | (chunkDeclared ? ErofsSuperblock.IncompatChunkedFile : 0),
            Devices = deviceSlots,
            FileSystemAlignBlocks = ResolveFileSystemAlignBlocks(options.FileSystemAlignBlocks),
        };
        var superBlock = new ErofsSuperBlockPlanner(context, stream, settings);
        status = superBlock.ReserveSuperBlock(context);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (compressPlanner is not null)
        {
            var head = superBlock.SuperBlockHead
                ?? throw new InvalidOperationException("The compression records need the reserved superblock.");
            status = compressPlanner.BuildCompressionConfigs(head);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        ErofsChunkPlanner? chunkPlanner = null;
        if (chunkBits != 0)
        {
            chunkPlanner = ErofsChunkPlanner.Create(context, new ErofsChunkPlanOptions
            {
                ChunkBits = chunkBits,
                ForceChunkIndexes = options.ChunkIndexKind == ErofsChunkIndexKind.Indexes,
                BlobDeviceIds = resolvedBlobDeviceIds,
                HasExtraDevices = options.ExtraDeviceCount > 0,
            }, resolvedBlobDevicePaths, out var chunkStatus);
            if (chunkPlanner is null)
            {
                return chunkStatus;
            }
        }

        using var chunkScope = chunkPlanner;

        status = superBlock.ReserveDeviceTable(context);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var collector = new ErofsNodeCollector(new ErofsNodeCollectOptions
        {
            AllRoot = options.AllRoot,
            FixedUid = options.ForceUid,
            FixedGid = options.ForceGid,
            UidOffset = unchecked((uint)options.UidOffset),
            GidOffset = unchecked((uint)options.GidOffset),
            HardDereference = options.HardDereference,
            Epoch = buildTime,
            BuildTime = 0,
            FixedNanoseconds = options.BuildTimeNanoseconds,
            TimestampPolicy = timestampPolicy
                ?? options.TimestampPolicy
                ?? (options.BuildTime is not null ? ErofsTimestampPolicy.Fixed : ErofsTimestampPolicy.None),
            ReadHostXattrs = !options.DisableExtendedAttributes && options.InlineXattrTolerance >= 0,
            FileXattrs = options.DisableExtendedAttributes || options.InlineXattrTolerance < 0
                ? null
                : options.FileXattrs,
            Exclusions = exclusions,
            SourceEntries = options.SourceEntries,
            SourceHostPaths = options.SourceHostPaths,
        });

        status = collector.CaptureRoot(sourcePath, out var root);
        if (ErofsPlannerStatus.Failed(status) || root is null)
        {
            return ErofsPlannerStatus.Failed(status) ? status : ErofsPlannerStatus.InvalidArgument;
        }

        status = collector.CollectAll(root);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        ErofsPlannerTreeFilters.ApplyInclusions(root, inclusions);
        ErofsPlannerTreeFilters.ApplyOverlayMetadata(root, options.StripOverlayMetadata);

        ErofsPlannerMetadataOverrides.Apply(root, options);
        ApplyModeOverrides(root);
        collector.RestoreManifestIdentity();

        var paths = new List<ErofsInode>();
        CollectPaths(root, paths);

        var xattrPlanner = new ErofsXattrPlanner(paths, options.XattrNameFilter, options.InlineXattrTolerance,
            plainPrefixes: false, fragments: options.Fragments, metadata: metadata);

        xattrPlanner.AttachPackedInode(compressPlanner?.PackedInode ?? packedPlanner?.Inode);

        if (options.XattrNamePrefixes is { Count: > 0 } namePrefixes)
        {
            foreach (var prefix in namePrefixes)
            {
                var registered = xattrPlanner.RegisterNamePrefix(prefix);
                if (ErofsPlannerStatus.Failed(registered))
                {
                    return registered;
                }
            }
        }

        if (!string.IsNullOrEmpty(options.IshareXattrPrefix))
        {
            var ishare = xattrPlanner.SetIshareXattrPrefix(options.IshareXattrPrefix);
            if (ErofsPlannerStatus.Failed(ishare))
            {
                return ishare;
            }
        }
        var treeOptions = new ErofsPlannerTreeOptions
        {
            PrepareXattrAreas = true,
            DotOmitted = false,
            NoDataInline = !options.InlineData,
            Asynchronous = true,
            CompressFiles = compressPlanner is not null,
            CompressDirectories = options.CompressDirectories,
            GroupedDirectoryData = options.CompressDirectories,
        };
        var inodePlanner = new ErofsInodePlanner(new ErofsInodePlannerOptions
        {
            InodeFormat = options.InodeFormat,
            NoDataInline = !options.InlineData,
            IgnoreMtime = options.InodeFormat == ErofsInodeFormat.Compact,
            XattrPlanner = xattrPlanner,
            CompressMetaSource = compressPlanner,
            Metadata = metadata,
            ChunkPlanner = chunkPlanner,
        });
        var directoryPlanner = new ErofsDirectoryPlanner(context, metadata);
        var driver = new ErofsPlannerTreeDriver(context, inodePlanner, directoryPlanner, xattrPlanner, collector,
            treeOptions, compressPlanner, chunkPlanner);

        status = driver.Run(root);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (xattrPlanner.RaisedFragments)
        {
            if (compressPlanner is not null)
            {
                compressPlanner.MarkFragments();
            }
            else
            {
                packedPlanner?.MarkFragments();
            }
        }

        if (chunkPlanner is not null)
        {
            status = chunkPlanner.DumpBlobs(context, out var blobDevices);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            foreach (var (deviceId, blocks) in blobDevices)
            {
                if (deviceId == 0)
                {
                    continue;
                }

                var slotIndex = (int)deviceId - 1;
                if (slotIndex < 0 || slotIndex >= deviceSlots.Count)
                {
                    return ErofsPlannerStatus.InvalidArgument;
                }

                var slot = deviceSlots[slotIndex];
                deviceSlots[slotIndex] = new ErofsDeviceTableSlot(slot.Tag, blocks);
            }
        }

        status = metadata.FlushMetabox(inodePlanner, compressPlanner, settings.FixedNanoseconds);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        settings.MetaboxNid = metadata.MetaboxNid;

        if (compressPlanner is not null)
        {
            status = compressPlanner.FlushPackedInode(context, inodePlanner);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            settings.PackedNid = compressPlanner.PackedNid;
            if (compressPlanner.SavedByDeduplication > 0)
            {
                options.SavedByDeduplication = (long)compressPlanner.SavedByDeduplication;
            }
        }
        else if (packedPlanner is not null)
        {
            status = packedPlanner.FlushPackedInode(context, inodePlanner);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            settings.PackedNid = packedPlanner.PackedNid;
        }

        if (chunkPlanner is { SavedByDeduplication: > 0 } chunkSaver)
        {
            options.SavedByDeduplication = checked((options.SavedByDeduplication ?? 0)
                + (long)chunkSaver.SavedByDeduplication);
        }

        status = metadata.FlushMetazone();
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        settings.FeatureCompat = settings.FeatureCompat
            | (xattrPlanner.RaisedXattrFilter ? ErofsSuperblock.CompatXattrFilter : 0U)
            | (xattrPlanner.MarkedPlainXattrPrefix ? ErofsSuperblock.CompatPlainXattrPfx : 0U)
            | (xattrPlanner.IshareXattrPrefixId is not null ? ErofsSuperblock.CompatIshareXattrs : 0U);
        settings.FeatureIncompat = settings.FeatureIncompat
            | (compressPlanner?.FeatureIncompat ?? 0U)
            | (packedPlanner?.FeatureIncompat ?? 0U)
            | (xattrPlanner.MarkedXattrPrefixes ? ErofsSuperblock.IncompatXattrPrefixes : 0U)
            | (context.Has48Bit ? ErofsSuperblock.Incompat48Bit : 0U);

        var derivedIncompat = settings.FeatureIncompat
            | (deviceSlots.Count > 0 ? ErofsSuperblock.IncompatDeviceTable : 0U);

        if (!options.Features.IsAuto
            && (options.Features.CompatBits != settings.FeatureCompat
                || options.Features.IncompatBits != derivedIncompat))
        {
            return ErofsPlannerStatus.NotSupported;
        }

        settings.XattrBlockAddress = xattrPlanner.SharedXattrBlockAddress;
        settings.XattrPrefixStart = xattrPlanner.PrefixStartDword;
        settings.XattrPrefixCount = xattrPlanner.PrefixCount;
        settings.IshareXattrPrefixId = (byte)(xattrPlanner.IshareXattrPrefixId ?? 0);

        status = superBlock.WriteDeviceTable(context);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var manager = context.Manager!;
        status = manager.Flush(null);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = superBlock.WriteSuperBlock(context);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        stream.SetLength((long)(superBlock.PrimaryDeviceBlocks * (ulong)options.BlockSize));
        stream.Flush();
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Resolves the compressor of one build and raises its feature bits.
    /// <para>解析本次构建的压缩器并置起其特性位。</para></summary>
    /// <param name="context">Planning state owning the buffer manager. <para>持有缓冲管理器的规划状态。</para></param>
    /// <param name="options">Build options the compressor is selected from. <para>据以选择压缩器的构建选项。</para></param>
    /// <param name="defaultPclusterBlocks">Pcluster size in blocks every file starts with
    ///, which a compress hint raises only per file.
    /// <para>每个文件起始使用的 pcluster 块数，压缩提示只按文件替换它。</para></param>
    /// <param name="hints">Compiled compress-hint rules.
    /// <para>已编译的压缩提示规则。</para></param>
    /// <param name="sourceRoot">Host directory the rules are matched against.
    /// <para>规则所比较的宿主源目录。</para></param>
    /// <param name="status">Receives the failure reason. <para>接收失败原因。</para></param>
    /// <returns>The planner, or <see langword="null"/> when the selection is outside the algorithms this planner
    /// supports. <para>规划器；选择超出本规划器支持的算法时为 <see langword="null"/>。</para></returns>
    private static ErofsCompressPlanner? CreateCompressPlanner(ErofsPlanContext context, ErofsOptions options,
        int defaultPclusterBlocks, ErofsCompressHintTable hints, string sourceRoot, out int status)
    {
        status = ErofsPlannerStatus.Success;
        var pclusterSize = options.MaxPclusterSize == 0 ? options.BlockSize : options.MaxPclusterSize;
        if (pclusterSize < options.BlockSize || pclusterSize % options.BlockSize != 0
            || pclusterSize > ErofsCompression.MaxPclusterSize)
        {
            status = ErofsPlannerStatus.InvalidArgument;
            return null;
        }

        var compressor = CreateCompressor(options, ErofsCodec.FromOptions(options), out status);
        if (compressor is null)
        {
            return null;
        }

        ErofsPclusterCompressor? secondaryCompressor = null;
        if (options.SecondaryAlgorithm is not null)
        {
            var secondaryCodec = ErofsCodec.SecondaryFromOptions(options);
            secondaryCodec = secondaryCodec with
            {
                Level = ErofsCompressionLevel.Validate(secondaryCodec.Algorithm, secondaryCodec.Level,
                    secondaryCodec.Lz4HighCompression),
            };
            secondaryCompressor = CreateCompressor(options, secondaryCodec, out status);
            if (secondaryCompressor is null)
            {
                return null;
            }
        }

        var pclusterBlocks = pclusterSize / options.BlockSize;
        var compressionOptions = new ErofsCompressOptions
        {
            PclusterBlocksMax = pclusterBlocks,
            PclusterBlocksDefault = defaultPclusterBlocks,
            Hints = hints,
            SourceRoot = sourceRoot,
            MaxCompressedExtentSize = unchecked((int)options.MaxCompressedExtentSize),
            Ztailpacking = options.CompressedTailPacking,
            CompressFiles = true,
            CompressDirectories = options.CompressDirectories,
            Fragments = options.Fragments,
            PclusterBlocksPacked = options.PackedPclusterSize == 0
                ? 0
                : options.PackedPclusterSize / options.BlockSize,
            AllFragments = options.AllFilesAsFragments,
            DedupePclusters = options.Dedup || options.DedupeMode == ErofsDedupeMode.Pcluster,
            FragmentDedupe = options.FragmentDedupeMode == ErofsFragmentDedupeMode.Full,
            NoZCompact = options.UseLegacyCompressionIndexes,
        };
        var planner = new ErofsCompressPlanner(context, compressionOptions, compressor, secondaryCompressor);
        status = planner.InitializeFeatures();
        return ErofsPlannerStatus.Failed(status) ? null : planner;
    }

    /// <summary>Creates the encoder for one resolved codec selection. <para>为一个已解析的编解码器选择创建编码器。</para></summary>
    /// <param name="options">Validated build options carrying the pcluster budget. <para>携带 pcluster 预算的构建选项。</para></param>
    /// <param name="codec">Resolved codec selection. <para>已解析的编解码器选择。</para></param>
    /// <param name="status">Receives the failure reason. <para>接收失败原因。</para></param>
    /// <returns>The compressor, or <see langword="null"/> when the selection is invalid or unsupported.
    /// <para>压缩器；选择非法或不受支持时为 <see langword="null"/>。</para></returns>
    private static ErofsPclusterCompressor? CreateCompressor(ErofsOptions options, ErofsCodec codec, out int status)
    {
        status = ErofsPlannerStatus.Success;
        switch (codec.Algorithm)
        {
            case ErofsCompressionAlgorithm.Lz4:
                return new ErofsLz4PclusterCompressor(codec.Lz4HighCompression, codec.Level);
            case ErofsCompressionAlgorithm.Deflate:
                if (codec.DictionarySize != 0
                    && codec.DictionarySize != ErofsKiteDeflatePclusterCompressor.DefaultDictionarySize)
                {
                    status = ErofsPlannerStatus.InvalidArgument;
                    return null;
                }

                return new ErofsKiteDeflatePclusterCompressor(
                    ErofsCompressionLevel.ResolveDeflateLevel(codec.Level), codec.DictionarySize);
            case ErofsCompressionAlgorithm.Lzma:
                return new ErofsMicroLzmaPclusterCompressor(codec.Level,
                    ErofsCompression.ResolveDictionarySize(options, codec));
            case ErofsCompressionAlgorithm.Zstd:
                return new ErofsZstdPclusterCompressor(codec.Level,
                    ErofsCompression.ResolveDictionarySize(options, codec));
            default:
                status = ErofsPlannerStatus.NotSupported;
                return null;
        }
    }

    /// <summary>Rounds the requested primary-device alignment up to a power of two, treating zero as one block.
    /// <para>把请求的主设备对齐倍数向上取整到 2 的幂，零视为一个块。</para></summary>
    /// <param name="requested">Requested alignment in blocks. <para>请求的对齐块数。</para></param>
    /// <returns>The alignment the superblock planner rounds the published block count to.
    /// <para>超级块规划器用于对已发布块数取整的对齐倍数。</para></returns>
    private static uint ResolveFileSystemAlignBlocks(uint requested)
    {
        if (requested <= 1)
        {
            return 1;
        }

        var aligned = 1u;
        while (aligned < requested && aligned < (1u << 30))
        {
            aligned <<= 1;
        }

        return aligned;
    }

    /// <summary>Reports whether the source payload alone can address more blocks than the 32-bit block field holds,
    /// which promotes the build to the 48-bit layout before any allocation. The check sums regular-file lengths of
    /// the host tree without following symbolic links or directory reparse points.
    /// <para>判断仅源负载就可能寻址超过 32 位块字段上限的块数，从而在任何分配之前把构建提升为 48 位布局。该检查汇总宿主
    /// 目录树中常规文件的长度，不跟随符号链接或目录重解析点。</para></summary>
    /// <param name="sourcePath">Host source root. <para>宿主源根。</para></param>
    /// <param name="options">Build options supplying the block size. <para>提供块大小的构建选项。</para></param>
    /// <returns><see langword="true"/> when the source bytes alone exceed the 32-bit block address space.
    /// <para>仅源字节就超出 32 位块地址空间时为 <see langword="true"/>。</para></returns>
    private static bool SourceNeeds48BitUpgrade(string sourcePath, ErofsOptions options)
    {
        if (options.Use48BitLayout)
        {
            return false;
        }

        ulong total = 0;
        var pending = new Stack<string>();
        pending.Push(sourcePath);
        try
        {
            while (pending.Count > 0)
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(pending.Pop()))
                {
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(child);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push(child);
                    }
                    else
                    {
                        total = checked(total + (ulong)new FileInfo(child).Length);
                    }
                }
            }
        }
        catch (OverflowException)
        {
            return true;
        }

        return ShouldPromoteTo48Bit(total, options.BlockSize);
    }

    /// <summary>Reports whether a source byte total alone exhausts the 32-bit block address space at one block size.
    /// <para>判断源字节总量在某个块大小下是否已耗尽 32 位块地址空间。</para></summary>
    /// <param name="totalBytes">Total source payload bytes. <para>源负载总字节数。</para></param>
    /// <param name="blockSize">Filesystem block size in bytes. <para>文件系统块大小（字节）。</para></param>
    /// <returns><see langword="true"/> when the payload can allocate more blocks than a 32-bit field addresses.
    /// <para>负载可分配的块数超过 32 位字段寻址范围时为 <see langword="true"/>。</para></returns>
    internal static bool ShouldPromoteTo48Bit(ulong totalBytes, int blockSize)
        => blockSize > 0 && totalBytes >= (ulong)uint.MaxValue * (ulong)blockSize;

    /// <summary>Builds the device-table slots of the declared extra devices, one per <see cref="ErofsOptions.ExtraDeviceCount"/>.
    /// The block count comes from each descriptor's <see cref="ErofsDeviceSpec.SizeBytes"/>; a slot that receives chunk
    /// data has it replaced by the real blob length after the blobs are dumped, at the step that publishes
    ///.
    /// <para>为已声明的额外设备构建设备表槽位，每个 <see cref="ErofsOptions.ExtraDeviceCount"/> 一项。块数取自每个描述符的
    /// <see cref="ErofsDeviceSpec.SizeBytes"/>；承载 chunk 数据的槽位在 blob 转储之后、发布
    /// 的步骤被替换为真实 blob 长度。</para></summary>
    /// <param name="options">Build options carrying the descriptors. <para>携带描述符的构建选项。</para></param>
    /// <returns>The slots in device order, or <see langword="null"/> when a descriptor is missing or outside what the
    /// on-disk slot can hold. <para>按设备顺序排列的槽位；描述符缺失或超出盘上槽位可容纳范围时为 <see langword="null"/>。</para></returns>
    private static List<ErofsDeviceTableSlot>? BuildDeviceSlots(ErofsOptions options)
    {
        var slots = new List<ErofsDeviceTableSlot>();
        if (options.ExtraDeviceCount == 0)
        {
            return slots;
        }

        var descriptors = options.ExtraDeviceImages;
        if (descriptors is null || descriptors.Count != options.ExtraDeviceCount)
        {
            return null;
        }

        for (var index = 0; index < descriptors.Count; index++)
        {
            var descriptor = descriptors[index];
            if (descriptor.SizeBytes <= 0 || descriptor.SizeBytes % options.BlockSize != 0)
            {
                return null;
            }

            var tag = descriptor.TagBytes ?? System.Text.Encoding.UTF8.GetBytes(descriptor.Tag);
            if (tag.Length > ErofsDeviceSlot.TagSize)
            {
                return null;
            }

            slots.Add(new ErofsDeviceTableSlot(tag, (ulong)(descriptor.SizeBytes / options.BlockSize)));
        }

        return slots;
    }

    /// <summary>Applies the recorded fs_config permission bits to the inode model by folding
    /// <see cref="ErofsInode.ModeOverride"/> into <see cref="ErofsInode.Mode"/>, the field written on disk.
    /// Symlinks, directories and regular files are the kinds honoured; special files keep the device mode
    /// recorded from the host.
    /// <para>把已记录的 fs_config 权限位应用到 inode 模型：将 <see cref="ErofsInode.ModeOverride"/> 折进写到盘上的
    /// <see cref="ErofsInode.Mode"/>。符号链接、目录与常规文件是受支持的种类；特殊文件沿用宿主记录的设备模式。</para></summary>
    /// <param name="node">Node whose mode is updated, together with its descendants.
    /// <para>待更新模式的节点及其后代。</para></param>
    private static void ApplyModeOverrides(ErofsInode node)
    {
        if (node.HasModeOverride && !node.IsDevice)
        {
            node.Mode = (ushort)((node.Mode & ~0xFFFu) | (node.ModeOverride & 0xFFFu));
        }

        foreach (var child in node.Children)
        {
            ApplyModeOverrides(child);
        }
    }

    private static void CollectPaths(ErofsInode node, List<ErofsInode> paths)
    {
        paths.Add(node);
        foreach (var child in node.Children)
        {
            CollectPaths(child, paths);
        }
    }
}