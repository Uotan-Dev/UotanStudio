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

        // Options with no counterpart in this planner are refused instead of being silently approximated: a
        // secondary algorithm and a bare inode-share request all change bytes nobody here can produce. A geometry
        // option the caller contradicted also fails before the image is created.
        // 本规划器没有对应实现的选项一律拒绝而不是静默近似：第二算法与不带前缀的 inode 共享请求都会改变这里无法产出的
        // 字节。调用方自相矛盾的几何选项也在创建镜像之前失败。
        // A bare IshareXattrs request is refused: the compat bit is published together with a non-zero ishare
        // prefix id, and a zero id is invalid on disk. Fingerprints are planned, so the pair request is accepted
        // while the lone switch is not.
        // 单独的 IshareXattrs 请求被拒绝：该 compat 位与非零 ishare 前缀 id 一起发布，零 id 在盘上无效。指纹已纳入
        // 规划，因此成对请求被接受，而单独该开关不被接受。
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

        // The index form is derived per inode from the layout planned here; explicit extent-index, forced two-byte
        // compact and nlink-one advise declarations are not accepted, so no request can contradict that derivation.
        // 索引形态由本规划器按自己规划的布局逐 inode 推导；显式 extent 索引、强制两字节紧凑与 nlink-one advise 声明
        // 不被接受，因此没有请求会与规划器自身的推导相矛盾。

        // A metabox build forces TailPacking off during validation; in that layout an uncompressed tail is still
        // inlined beside the record, so the switch has no on-disk meaning there.
        // metabox 构建在校验时被迫关闭 TailPacking；在该布局下未压缩尾部仍内联在记录旁，因此该开关没有盘上含义。
        if (!options.TailPacking && !options.Metabox)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        // Directory data in the metadata zone is invalid without inode metadata in the zone: directory data there requires inode metadata in
        // the metadata zone.
        // 缺少 inode 元数据区时目录数据区无效：区内存放目录数据要求元数据区内也有 inode 元数据。
        if (options.DirectoryDataInMetazone && !options.Metazone)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        // The container may only be encoded with the algorithm this build configured: this planner owns one encoder
        // for that algorithm.
        // 容器只能用本次构建配置的算法编码：本规划器只拥有该算法的一个编码器。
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

        // Invalid exclusion rules must fail before the output file is created.
        // 非法的排除规则必须在创建输出文件之前失败。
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

        // Compress-hint rules are loaded after the exclusion rules and before the compression module initializes.
        // A rule that names a larger pcluster raises the build maximum, which the configuration records, the
        // big-pcluster feature bit and the codec dictionary sizes below must already observe. This planner configures
        // one compression configuration, so a rule may only name index 0; any other index fails the load.
        // 压缩提示规则在排除规则之后、压缩模块初始化之前载入。指名更大 pcluster 的规则会提升构建最大值，
        // 下方的配置记录、big-pcluster 特性位与编解码器字典大小必须已经看到它。本规划器只配置一组压缩配置，因此规则
        // 只能指名下标 0；其它下标一律让载入失败。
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

        // The default pcluster size keeps the caller's value while only the maximum moves, so a file no rule
        // overrides keeps the caller's default.
        // 默认 pcluster 大小保留调用方取值，只有最大值移动，因此规则未覆盖的文件仍使用调用方给出的默认值。
        var defaultPclusterBlocks = currentPclusterBlocks;
        if (options.Compress && hints.MaximumPclusterBlocks > currentPclusterBlocks)
        {
            var raised = (long)hints.MaximumPclusterBlocks * options.BlockSize;
            if (raised > ErofsOptions.MaximumPclusterSize)
            {
                // The maximum pcluster may not exceed the format's pcluster size limit.
                // 最大 pcluster 不得超过格式的 pcluster 大小上限。
                return ErofsPlannerStatus.InvalidArgument;
            }

            options.MaxPclusterSize = (int)raised;
        }

        var hintSourceRoot = hints.IsEmpty ? string.Empty : Path.GetFullPath(sourcePath);

        // A container pcluster cannot exceed the build's maximum pcluster, so a multi-block container pcluster
        // needs a wider maximum pcluster as well; a hint that raised the maximum therefore licenses a wider container as well.
        // 容器 pcluster 不得超过本次构建的最大 pcluster，因此多块容器 pcluster 必须同时给出更宽的最大值；提升过最大值的提示
        // 同样许可更宽的容器。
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

        // Chunk and blob device validation: a chunk is a power of two no smaller than one block, a blob device
        // needs a chunk size and can only be expressed by the 8-byte chunk index, and chunk data goes on device 1
        // whenever the image declares extra devices.
        // chunk 与 blob 设备的校验规则：chunk 是不小于一个块的二次幂，blob 设备需要 chunk 大小且只能由 8 字节
        // chunk 索引表达，而只要镜像声明了额外设备，chunk 数据就放在设备 1。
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

        // Dedupe asks for encoded-pcluster comparison, which a build without a codec cannot perform, so the
        // request turns into chunk-based data deduplication with a chunk of exactly one block. INCOMPAT_CHUNKED_FILE
        // is deliberately not raised: only an explicit chunk size sets it while options are validated, so the image is
        // chunk-addressed while its superblock declares nothing.
        // 去重要求编码后 pcluster 比较，没有编解码器的构建做不到，因此该请求转成每个 chunk 恰为一块的 chunk 式
        // 数据去重。INCOMPAT_CHUNKED_FILE 刻意不置起：只有显式 chunk 大小在选项校验时置起它，因此镜像是 chunk 寻址的
        // 而超级块什么都不声明。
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
            // A fresh build cannot declare an extra device without a blob device, because the chunk data would have
            // no destination at all.
            // 全新构建不能声明额外设备却不给 blob 设备，因为 chunk 数据将完全没有去处。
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

        // One timestamp is kept for the whole image: the compact-inode epoch and the superblock build time are the
        // same value while the 48-bit layout is off.
        // 整张镜像共用一个时间戳：48 位布局关闭时，紧凑 inode 的纪元与超级块构建时间是同一个值。
        var buildTime = options.BuildTime ?? (ulong)DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        using var stream = new FileStream(outputPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var sink = new ErofsPlannerImageSink(stream);
        // The compact-inode epoch is the build time itself while the 48-bit layout is off, and the superblock's
        // relative build time is the number of seconds added to it, which stays zero for a fixed build time.
        // 48 位布局关闭时紧凑 inode 纪元即构建时间本身，而超级块的相对构建时间是加到它之上的秒数，固定构建时间下为 0。
        var context = new ErofsPlanContext(blockBits, sink)
        {
            Epoch = buildTime,
            BuildTime = 0,
        };

        var use48Bit = options.Use48BitLayout || SourceNeeds48BitUpgrade(sourcePath, options);
        if (use48Bit)
        {
            // The 48-bit layout splits the pinned build time into an epoch plus a remainder before anything is allocated.
            // 48 位布局在分配任何内容之前把固定的构建时间拆成纪元加余数。
            context.PromoteTo48Bit();
        }

        context.Manager = ErofsBufferManager.Create(context, 0);
        context.Manager.DataUnit = dataUnit;

        // The metabox and zone managers are created before the first inode is planned; creating them here reserves
        // nothing, so the allocation order is untouched.
        // 元数据盒与区管理器在规划首个 inode 之前创建；此处创建它们不预留任何块，分配顺序不变。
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

        // The algorithm set and its feature bits are known before block 0 is reserved.
        // 算法集合与特性位在预留块 0 之前就已确定。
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

        // With fragments set, a staged packed file is created with or without a codec: a fragments request without
        // compression still carries the long-prefix table in that file, raises the fragments bit and publishes
        // packed_nid. Only the encoding needs a codec, so the staged bytes are stored verbatim.
        // 开启 fragments 时，无论是否配置编解码器都会创建暂存的 packed 文件：请求 fragments 但没有压缩的构建仍把长前缀表
        // 承载在该文件里，置起 fragments 位并发布 packed_nid。需要编解码器的只是编码，因此暂存的字节按明文存放。
        ErofsPackedInodePlanner? packedPlanner = null;
        if (!options.Compress && options.Fragments)
        {
            packedPlanner = new ErofsPackedInodePlanner(fragmentTable: false);
        }

        var settings = new ErofsSuperBlockPlanSettings
        {
            // Disabling the checksum clears the superblock checksum compat bit, so no CRC is written and the field stays zero;
            // the timestamp compat bit is always published.
            // 关闭校验和会清除超级块校验和 compat 位，因此不写 CRC 且该字段保持为零；时间戳 compat 位始终发布。
            FeatureCompat = ErofsSuperblock.CompatMtime
                | (options.SuperblockChecksum ? ErofsSuperblock.CompatSbChecksum : 0U),
            Uuid = options.Uuid is { Length: > 0 } uuid ? new ReadOnlyMemory<byte>(uuid) : ReadOnlyMemory<byte>.Empty,
            VolumeName = string.IsNullOrEmpty(options.VolumeName)
                ? ReadOnlyMemory<byte>.Empty
                : new ReadOnlyMemory<byte>(System.Text.Encoding.UTF8.GetBytes(options.VolumeName)),
            FixedNanoseconds = options.BuildTimeNanoseconds,
            AvailableComprAlgorithms = compressPlanner?.AvailableComprAlgorithms ?? 0,
            Lz4MaxDistance = compressPlanner?.Lz4MaxDistance ?? 0,
            // The metabox bit has to be visible before the superblock is reserved, because it is what grows the slot
            // to 144 bytes and for the first extended slot. 元数据盒位必须在预留超级块之前可见，因为它决定把槽位
            // 扩到 144 字节并为首个扩展槽留位。
            // A chunk size raises INCOMPAT_CHUNKED_FILE while the options are validated, before anything is allocated,
            // so the declaration is visible to the whole build.
            // chunk 大小在选项校验时、分配任何内容之前置起 INCOMPAT_CHUNKED_FILE，因此整个构建都能看到该声明。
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
            // Compression configuration records are attached behind the reserved superblock.
            // 压缩配置记录附着在已预留的超级块之后。
            var head = superBlock.SuperBlockHead
                ?? throw new InvalidOperationException("The compression records need the reserved superblock.");
            status = compressPlanner.BuildCompressionConfigs(head);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        // The blob stream is opened before the device table and the shared xattr areas, and receives the chunks in
        // walk order.
        // blob 流在设备表与共享 xattr 区之前打开，按遍历顺序接收 chunk。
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

        // The device table is reserved between the blob stream and the shared-xattr census, so its slot block lands
        // behind the superblock and the compression records instead of behind every data block.
        // 设备表在 blob 流与共享 xattr 普查之间预留，因此其槽位块落在超级块与压缩记录之后，而不是所有数据块之后。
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
            // Unless extended attributes are disabled, the host attributes of every inode are scanned, and the census that
            // decides the shared area reads the same values before the walk.
            // 除非关闭扩展属性，否则对每个 inode 扫描宿主属性，且决定共享区的普查在遍历之前读取同一组值。
            ReadHostXattrs = !options.DisableExtendedAttributes && options.InlineXattrTolerance >= 0,
            // The explicit mapping is the cross-platform source: a host without user.* attributes (Windows)
            // still produces the same image when the caller names the attributes per path.
            // 显式映射是跨平台来源：没有 user.* 属性的宿主（Windows）只要调用方按路径给出属性，仍能产出相同镜像。
            FileXattrs = options.DisableExtendedAttributes || options.InlineXattrTolerance < 0
                ? null
                : options.FileXattrs,
            // Exclusion rules prune the tree during import, so the packed inode, the directory
            // table and every offset are computed from the same filtered tree.
            // 排除规则在导入时裁剪目录树，因此 packed inode、目录表与每个偏移都由相同的
            // 已过滤树算出。
            Exclusions = exclusions,
            // The source manifest replaces the host representation wherever it names a path: the planner then publishes
            // the recorded kind, identity, permissions, timestamp, link target, device number, hard-link grouping and
            // attributes, so an extraction on a host that refuses symbolic links, device nodes or FIFOs still rebuilds
            // the exact same image.
            // 只要清单指名了路径，它便取代宿主表示：规划器随后发布记录的类型、身份、权限、时间戳、链接目标、设备号、
            // 硬链接归组与属性，因此在不支持符号链接、设备节点或 FIFO 的宿主上解包，仍能重建出完全相同的镜像。
            SourceEntries = options.SourceEntries,
            // Host paths that differ from their image names resolve the visited entry through the image path and
            // image name the manifest records, so a host-side rename still publishes the recorded entry.
            // 与镜像名不同的宿主路径把访问到的条目解析到清单记录的镜像路径与镜像名，使宿主侧重命名仍发布记录的条目。
            SourceHostPaths = options.SourceHostPaths,
        });

        status = collector.CaptureRoot(sourcePath, out var root);
        if (ErofsPlannerStatus.Failed(status) || root is null)
        {
            return ErofsPlannerStatus.Failed(status) ? status : ErofsPlannerStatus.InvalidArgument;
        }

        // The shared-xattr census enumerates every path lazily, so the tree must be complete before the walk starts.
        // 共享 xattr 普查会惰性枚举全部路径，因此整棵树必须在遍历开始前就收集完毕。
        status = collector.CollectAll(root);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        ErofsPlannerTreeFilters.ApplyInclusions(root, inclusions);
        ErofsPlannerTreeFilters.ApplyOverlayMetadata(root, options.StripOverlayMetadata);

        // FsConfig / FileContexts / FsConfigPath / FileContextsPath rewrite uid, gid, permissions and the SELinux
        // label per image path; the walk must see the rewritten values because they decide the record width and
        // the payload bytes, and the shared-xattr census runs after this point.
        // FsConfig / FileContexts / FsConfigPath / FileContextsPath 按镜像路径改写 uid、gid、权限与 SELinux 标签；
        // 遍历必须看到改写后的值，因为它们决定记录宽度与负载字节，而共享 xattr 普查在此之后运行。
        ErofsPlannerMetadataOverrides.Apply(root, options);
        ApplyModeOverrides(root);
        // The manifest is the authority for ownership and permissions, so the values it recorded are restored over an
        // fs_config or file_contexts override that named the same path. The importer parameters applied while the
        // inode was collected (root-owner override, fixed ids, id offsets) are already folded into those values.
        // 清单是属主与权限的权威，因此在此恢复其记录的值，覆盖同一路径上的 fs_config 或 file_contexts 覆盖。收集
        // inode 时应用的导入参数（属主全部设为 root、固定 id、id 偏移）已折进这些值。
        collector.RestoreManifestIdentity();

        var paths = new List<ErofsInode>();
        CollectPaths(root, paths);

        // Dot omission is off by default; the advise bit that shares its name never omits the dot entries on its
        // own.
        // 点项省略默认关闭；与之同名的 advise 位本身从不省略点项。
        var xattrPlanner = new ErofsXattrPlanner(paths, options.XattrNameFilter, options.InlineXattrTolerance,
            plainPrefixes: false, fragments: options.Fragments, metadata: metadata);

        // A staged packed file exists for a fragment build before anything is flushed, and the long name prefix
        // table is appended to that file.
        // fragment 构建在刷出任何内容之前已有暂存的 packed 文件，长名字前缀表追加到该文件中。
        xattrPlanner.AttachPackedInode(compressPlanner?.PackedInode ?? packedPlanner?.Inode);

        // Long name prefixes and the ishare prefix are registered before the census, so the census sees the
        // shortened names and the shared area matches the prefix table.
        // 长名字前缀与 ishare 前缀在普查之前注册，因此普查看到的是截短后的名字，共享区与前缀表保持一致。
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

        // The ishare prefix registers the name and publishes ishare_xattrs with its table position; every
        // regular file then carries the sha256: fingerprint during the walk.
        // ishare 前缀登记该名称并以它的表内位置发布 ishare_xattrs；随后遍历中的每个常规文件都携带
        // sha256: 指纹。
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
            // Compressing directories sets grouped_dirdata as well, so every directory payload is packed only after the whole tree
            // was walked; the packed staging order and the metadata block map depend on it.
            // 压缩目录同时置起 grouped_dirdata，因此每个目录负载都在整棵树遍历完之后才打包；暂存区的顺序与元数据块布局
            // 都取决于此。
            GroupedDirectoryData = options.CompressDirectories,
        };
        var inodePlanner = new ErofsInodePlanner(new ErofsInodePlannerOptions
        {
            InodeFormat = options.InodeFormat,
            NoDataInline = !options.InlineData,
            // The compact inode format implies ignoring mtime: the timestamp is clamped to the epoch instead of
            // widening a record the caller asked to keep compact. Every other format keeps the strict per-file
            // mtime, which is what an inexpressible attribute then reports as an error.
            // 紧凑 inode 形态隐含忽略 mtime：时间戳被钳到纪元，而不是拓宽调用方要求保持紧凑的记录。
            // 其余形态保持严格的逐文件 mtime，无法表达时正是它报告错误。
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

        // When the prefix table goes into the packed inode, the fragments bit is raised during the prefix flush, so
        // it has to be set before the packed inode is built. A build whose fragments already committed that bit is
        // unaffected.
        // 前缀表落进 packed inode 时，fragments 位在刷出前缀的过程中置起，因此它必须在构建 packed inode 之前置起。
        // 已由提交的 fragment 置起该位的构建不受影响。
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

        // After the whole tree was walked and before the packed inode is built, the staged chunks are appended to
        // the primary image and the base every chunk address is rebased through is published; with a blob device,
        // only that device's block count is published.
        // 整棵树遍历之后、构建 packed inode 之前，暂存的 chunk 被追加到主镜像并发布每个 chunk 地址重定基所用的基准；
        // 存在 blob 设备时只发布该设备的块数。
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

        // The metadata box is flushed first: the container inode and its payload are allocated before the packed
        // inode and before the zone reservation.
        // 先刷出元数据盒：容器 inode 与其负载都在 packed inode 与元数据区预留之前分配。
        status = metadata.FlushMetabox(inodePlanner, compressPlanner, settings.FixedNanoseconds);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        settings.MetaboxNid = metadata.MetaboxNid;

        if (compressPlanner is not null)
        {
            // The packed inode is built from the staged fragments before the device table and the primary block
            // count are published.
            // packed inode 在发布设备表与主设备块数之前由暂存的 fragment 构建。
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
            // The build has no codec, so only the staged prefix table is published.
            // 本次构建没有编解码器，因此只有暂存的前缀表需要发布。
            status = packedPlanner.FlushPackedInode(context, inodePlanner);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            settings.PackedNid = packedPlanner.PackedNid;
        }

        if (chunkPlanner is { SavedByDeduplication: > 0 } chunkSaver)
        {
            // The dedupe statistic accumulates every reuse, whichever subsystem found it.
            // 去重统计累加每一次复用，无论由哪个子系统发现。
            options.SavedByDeduplication = checked((options.SavedByDeduplication ?? 0)
                + (long)chunkSaver.SavedByDeduplication);
        }

        // The whole zone is moved to the end of the image, and meta_blkaddr is published.
        // 整个元数据区被搬到镜像末尾，并发布 meta_blkaddr。
        status = metadata.FlushMetazone();
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // Feature bits and superblock fields the walk decided, injected before the superblock is built.
        // 遍历决定的特性位与超级块字段，在超级块组装之前注入。
        settings.FeatureCompat = settings.FeatureCompat
            | (xattrPlanner.RaisedXattrFilter ? ErofsSuperblock.CompatXattrFilter : 0U)
            | (xattrPlanner.MarkedPlainXattrPrefix ? ErofsSuperblock.CompatPlainXattrPfx : 0U)
            | (xattrPlanner.IshareXattrPrefixId is not null ? ErofsSuperblock.CompatIshareXattrs : 0U);
        settings.FeatureIncompat = settings.FeatureIncompat
            | (compressPlanner?.FeatureIncompat ?? 0U)
            | (packedPlanner?.FeatureIncompat ?? 0U)
            | (xattrPlanner.MarkedXattrPrefixes ? ErofsSuperblock.IncompatXattrPrefixes : 0U)
            | (context.Has48Bit ? ErofsSuperblock.Incompat48Bit : 0U);

        // The device-table bit is raised only when the superblock is built, so the word compared against an explicit
        // request must already carry it for a build that reserved a table.
        // 设备表位只在组装超级块时置起，因此对预留了设备表的构建，用于与显式请求比较的字必须已经带上该位。
        var derivedIncompat = settings.FeatureIncompat
            | (deviceSlots.Count > 0 ? ErofsSuperblock.IncompatDeviceTable : 0U);

        // An explicit declaration is accepted only when it equals the words this plan derived: publishing a requested
        // bit the layout does not need, or hiding one it does need, would describe structures the image does not carry,
        // so neither a missing nor an extra bit may be silently dropped or fabricated.
        // 显式声明只有在与本次规划推导的字完全相等时才被接受：发布布局不需要的请求位，或隐藏布局需要的位，都会描述镜像
        // 并不携带的结构，因此缺少与多余的位都不得被静默丢弃或伪造。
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

        // The primary-device block count is published from mapbh(NULL) after the last allocation, then the device
        // table is written and every buffer is flushed.
        // 在最后一次分配之后用 mapbh(NULL) 发布主设备块数，然后写设备表并刷出全部缓冲。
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

        // The primary device is finally truncated to the block count it published, which removes the bytes a
        // revoked reservation left behind.
        // 最后把主设备截断到它发布的块数，从而去掉被撤销预留留下的字节。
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
            // Maximum decompressed extent: positive caps one decompressed extent, negative forces non-aligned extents on
            // codecs that support them; zero keeps the default.
            // 最大解压 extent：正值限制单个解压 extent，负值在支持的编解码器上强制非对齐 extent；0 为默认值。
            MaxCompressedExtentSize = unchecked((int)options.MaxCompressedExtentSize),
            Ztailpacking = options.CompressedTailPacking,
            CompressFiles = true,
            // Compressed directories: the directory module must also hand over its payload through IErofsDirectoryPayloadSource,
            // otherwise the compressed-directory write refuses the build.
            // 压缩目录：目录模块还必须经 IErofsDirectoryPayloadSource 交出负载，否则压缩目录写出会拒绝构建。
            CompressDirectories = options.CompressDirectories,
            Fragments = options.Fragments,
            // Packed inode pcluster size: the packed inode may use a wider cluster than the rest of the build,
            // and the value must stay within what the build allows.
            // packed inode 的 pcluster 大小：packed inode 可以使用比整次构建更宽的簇，但必须落在构建允许的范围内。
            PclusterBlocksPacked = options.PackedPclusterSize == 0
                ? 0
                : options.PackedPclusterSize / options.BlockSize,
            AllFragments = options.AllFilesAsFragments,
            // Dedupe compares encoded pclusters; this planner reaches that pass through the pcluster dedupe
            // dimension and the whole-file Dedup switch.
            // 去重比较编码 pcluster；本规划器经 pcluster 去重维度与整文件 Dedup 开关到达该流程。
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