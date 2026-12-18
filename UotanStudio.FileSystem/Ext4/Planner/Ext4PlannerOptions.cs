namespace UotanStudio.FileSystem.Ext4.Planner;

/// <summary>Resolved planner inputs for one EXT4 layout build.
/// <para>一次 EXT4 布局构建所用的规划器输入。</para></summary>
internal sealed class Ext4PlannerOptions
{
    public const long DefaultBlocksCount = 4096;
    public const int DefaultBlockSize = 4096;
    public const int DefaultInodeSize = 256;
    public const long DefaultFakeTime = 1700000000;
    public const int DefaultFlexBgSize = 16;

    public static readonly byte[] DefaultUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];

    public static readonly byte[] DefaultHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];

    /// <summary>Filesystem block size in bytes: 1024, 2048 or 4096.
    /// <para>文件系统块大小（字节）：1024、2048 或 4096。</para></summary>
    public int BlockSize { get; init; } = DefaultBlockSize;

    /// <summary>Inode size in bytes: a power of two from 128 through 1024 that fits a block.
    /// <para>inode 大小（字节）：128 到 1024 之间且不超过一个块的 2 的幂。</para></summary>
    public int InodeSize { get; init; } = DefaultInodeSize;

    /// <summary>Baseline feature profile.
    /// <para>基线特性配置。</para></summary>
    public Ext4Profile Profile { get; init; } = Ext4Profile.System;

    /// <summary>Feature edit string applied over the profile.
    /// <para>应用在配置之上的特性编辑串。</para></summary>
    public string? Features { get; init; }

    /// <summary>Target filesystem size in bytes; takes precedence over <see cref="BlocksCount"/>.
    /// <para>目标文件系统容量（字节）；优先于 <see cref="BlocksCount"/>。</para></summary>
    public long? TargetSizeBytes { get; init; }

    /// <summary>Filesystem block count used when <see cref="TargetSizeBytes"/> is null.
    /// <para>未设置 <see cref="TargetSizeBytes"/> 时使用的文件系统块数。</para></summary>
    public long BlocksCount { get; init; } = DefaultBlocksCount;

    /// <summary>Filesystem UUID bytes, exactly 16 bytes.
    /// <para>文件系统 UUID 字节，必须为 16 字节。</para></summary>
    public byte[] Uuid { get; init; } = (byte[])DefaultUuid.Clone();

    /// <summary>Directory hash seed bytes, exactly 16 bytes.
    /// <para>目录哈希种子字节，必须为 16 字节。</para></summary>
    public byte[] HashSeed { get; init; } = (byte[])DefaultHashSeed.Clone();

    /// <summary>Fixed timestamp in seconds used for filesystem metadata and inode times.
    /// <para>用于文件系统元数据与 inode 时间的固定时间戳（秒）。</para></summary>
    public long FakeTime { get; init; } = DefaultFakeTime;

    /// <summary>Replacement root directory mode applied after populate.
    /// <para>填充后应用的根目录替换模式。</para></summary>
    public ushort RootMode { get; init; } = 0x1ED;

    /// <summary>Replacement root directory owner user id.
    /// <para>根目录所属用户 ID。</para></summary>
    public uint RootUid { get; init; }

    /// <summary>Replacement root directory owner group id.
    /// <para>根目录所属用户组 ID。</para></summary>
    public uint RootGid { get; init; }

    /// <summary>Reserved block percentage.
    /// <para>保留块百分比。</para></summary>
    public double ReservedBlocksPercent { get; init; } = 1.0;

    /// <summary>Filesystem volume label written into the superblock.
    /// <para>写入超级块的文件系统卷标。</para></summary>
    public string VolumeLabel { get; init; } = "system";

    /// <summary>Explicit journal block count; zero selects the size-derived default.
    /// <para>显式日志块数；0 表示按容量推导默认值。</para></summary>
    public int JournalBlocks { get; init; }

    /// <summary>RAID stride in blocks.
    /// <para>RAID 步长（块）。</para></summary>
    public int RaidStride { get; init; }

    /// <summary>RAID stripe width in blocks.
    /// <para>RAID 条带宽度（块）。</para></summary>
    public uint RaidStripeWidth { get; init; }

    /// <summary>Default user id allowed to use reserved blocks.
    /// <para>允许使用保留块的用户 ID。</para></summary>
    public ushort ReservedUid { get; init; }

    /// <summary>Default group id allowed to use reserved blocks.
    /// <para>允许使用保留块的组 ID。</para></summary>
    public ushort ReservedGid { get; init; }

    /// <summary>Requested flex_bg group count, or null for the default.
    /// <para>请求的 flex_bg 块组数量；null 表示默认值。</para></summary>
    public int? FlexBgSize { get; init; }

    /// <summary>Whether readable host extended attributes are copied into inodes.
    /// <para>是否把宿主可读扩展属性复制到 inode。</para></summary>
    public bool CopyHostExtendedAttributes { get; init; } = true;

    /// <summary>Optional canned <c>fs_config</c> path.
    /// <para>可选的 canned <c>fs_config</c> 路径。</para></summary>
    public string? FsConfigPath { get; init; }

    /// <summary>Optional comma-separated <c>file_contexts</c> paths.
    /// <para>可选的逗号分隔 <c>file_contexts</c> 路径。</para></summary>
    public string? FileContextsPath { get; init; }

    /// <summary>Mount point used for fs_config matching and SELinux lookup.
    /// <para>用于 fs_config 匹配与 SELinux 查找的挂载点。</para></summary>
    public string MountPoint { get; init; } = "/system";

    /// <summary>Explicit inode count; zero derives it from the inode ratio.
    /// <para>显式 inode 数量；0 表示按 inode 比例推导。</para></summary>
    public uint InodesCount { get; init; }

    /// <summary>Explicit inode ratio in bytes; zero selects the size-derived ratio.
    /// <para>显式 inode 比例（字节）；0 表示按容量推导。</para></summary>
    public int InodeRatio { get; init; }

    /// <summary>Source-root-relative paths skipped by populate; a directory entry skips its whole subtree.
    /// <para>填充时跳过的相对源根路径；目录条目会跳过整棵子树。</para></summary>
    internal IReadOnlySet<string>? ExcludePaths { get; init; }

    /// <summary>Per-image-path extended attributes injected after populate and configure.
    /// <para>填充与配置后按镜像路径注入的扩展属性。</para></summary>
    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? FileXattrs { get; init; }

    /// <summary>Per-image-path inode metadata injected after populate and configure.
    /// <para>填充与配置后按镜像路径注入的 inode 元数据。</para></summary>
    internal IReadOnlyDictionary<string, UotanStudio.FileSystem.Metadata.FileSystemInodeMetadata>? FileMetadata { get; init; }

    /// <summary>Host-relative path to image-relative path mapping for entries whose extracted host name was renamed.
    /// <para>解包时宿主名被改写的条目所用的宿主机相对路径到镜像相对路径映射。</para></summary>
    internal IReadOnlyDictionary<string, string>? RenamedHostPaths { get; init; }

    internal const int MaxBlocks = 1 << 26;

    /// <summary>Resolves and validates the profile and feature edits.
    /// <para>解析并校验配置与特性编辑。</para></summary>
    internal Ext4PlannerFeatureWords ResolveFeatures() => Ext4PlannerFeatures.Resolve(Profile, Features, InodeSize);

    /// <summary>Resolves the flex_bg group count and reports whether flex_bg is enabled.
    /// <para>解析 flex_bg 的块组数量并报告是否启用 flex_bg。</para></summary>
    internal int ResolveFlexBgSize(Ext4PlannerFeatureWords features, out bool enabled)
    {
        enabled = features.HasFlexBg;
        if (!enabled)
        {
            if (FlexBgSize is not null)
            {
                throw new FileSystemUnsupportedFeatureException("A flex_bg size requires the flex_bg feature.");
            }

            return 0;
        }

        var size = FlexBgSize ?? DefaultFlexBgSize;
        if (size < 1 || size > 32768 || (size & (size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(FlexBgSize), "The flex_bg size must be a power of two from 1 through 32768.");
        }

        return size;
    }

    internal void Validate()
    {
        if (BlockSize is not (1024 or 2048 or 4096))
        {
            throw new NotSupportedException($"The EXT4 planner supports 1024, 2048 and 4096-byte blocks; {BlockSize} is not supported.");
        }

        if (InodeSize < 128 || InodeSize > 1024 || (InodeSize & (InodeSize - 1)) != 0)
        {
            throw new NotSupportedException($"The EXT4 planner requires an inode size that is a power of two from 128 through 1024 bytes; {InodeSize} is not supported.");
        }

        if (InodeSize > BlockSize)
        {
            throw new ArgumentOutOfRangeException(nameof(InodeSize), "The inode size must not exceed the block size.");
        }

        var features = ResolveFeatures();
        if (BlockSize == 1024 && features.HasSparseSuper2)
        {
            throw new NotSupportedException("The EXT4 sparse_super2 feature requires a 0 first data block, which 1024-byte blocks cannot provide.");
        }

        _ = ResolveFlexBgSize(features, out _);
        if (Uuid is not { Length: 16 })
        {
            throw new ArgumentException("UUID must be exactly 16 bytes.", nameof(Uuid));
        }

        if (HashSeed is not { Length: 16 })
        {
            throw new ArgumentException("Hash seed must be exactly 16 bytes.", nameof(HashSeed));
        }

        if (HashSeed.All(static value => value == 0))
        {
            throw new NotSupportedException("A zero hash seed requires random generation, which the planner does not support.");
        }

        if (FakeTime < 0 || FakeTime > uint.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(FakeTime));
        }

        if (double.IsNaN(ReservedBlocksPercent) || ReservedBlocksPercent < 0 || ReservedBlocksPercent > 50)
        {
            throw new ArgumentOutOfRangeException(nameof(ReservedBlocksPercent));
        }

        if (JournalBlocks < 0 || (JournalBlocks != 0 && (JournalBlocks < 1024 || JournalBlocks > 10240000)))
        {
            throw new ArgumentOutOfRangeException(nameof(JournalBlocks));
        }

        if (!features.HasJournal && JournalBlocks != 0)
        {
            throw new FileSystemUnsupportedFeatureException("An explicit journal size requires the has_journal feature.");
        }

        if (RaidStride < 0 || RaidStride > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(RaidStride));
        }

        if (InodeRatio < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(InodeRatio));
        }

        if (FsConfigPath is not null && !File.Exists(FsConfigPath))
        {
            throw new FileNotFoundException("The fs_config file was not found.", FsConfigPath);
        }

        Ext4PlannerSelinux.ValidatePathList(FileContextsPath);
        if (string.IsNullOrEmpty(MountPoint) || MountPoint[0] != '/')
        {
            throw new ArgumentException("Mount point must start with '/'.", nameof(MountPoint));
        }

        var blocks = ResolveBlocksCount();
        if (blocks <= 0 || blocks > MaxBlocks)
        {
            throw new ArgumentOutOfRangeException(nameof(BlocksCount), "Block count is outside the supported planner limit.");
        }
    }

    internal long ResolveBlocksCount()
    {
        if (TargetSizeBytes is { } bytes)
        {
            if (bytes <= 0 || (bytes % BlockSize) != 0)
            {
                throw new ArgumentException("Target size must be a positive multiple of the block size.", nameof(TargetSizeBytes));
            }

            return bytes / BlockSize;
        }

        return BlocksCount;
    }
}