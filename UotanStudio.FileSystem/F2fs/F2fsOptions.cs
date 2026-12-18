using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.F2fs;

/// <summary>
/// Build profile selecting which default metadata and permission rules apply to an F2FS image.
/// <para>构建配置档，选择 F2FS 镜像应用哪组默认元数据与权限规则。</para>
/// </summary>
public enum F2fsProfile
{
    /// <summary>
    /// Android image profile: applies the Android default feature set, forces root ownership to 0:0, uses the Android
    /// default <c>fs_config</c> table during tree loading and advertises only the <c>db</c> hot extension.
    /// <para>Android 镜像配置：应用 Android 默认特性集合、把根属主固定为 0:0、装载目录树时使用 Android 默认
    /// <c>fs_config</c> 表，并只声明 <c>db</c> 热扩展名。</para>
    /// </summary>
    Android = 0,

    /// <summary>
    /// Android image profile without the Android default feature and ownership derivation; the Android default
    /// <c>fs_config</c> table and hot extension list still apply.
    /// <para>不带 Android 默认特性与属主推导的 Android 镜像配置；Android 默认 <c>fs_config</c> 表与热扩展名列表仍然生效。</para>
    /// </summary>
    AndroidNoDefaults = 1,

    /// <summary>
    /// Standard F2FS profile: no Android default features, no <c>fs_config</c> derivation and the complete default
    /// extension lists; entry ownership, permissions, timestamps and extended attributes come from the source tree,
    /// preserved metadata or explicit overrides.
    /// <para>标准 F2FS 配置：无 Android 默认特性、不推导 <c>fs_config</c> 并使用完整默认扩展名列表；条目属主、权限、
    /// 时间戳与扩展属性来自源目录树、保留元数据或显式覆盖。</para>
    /// </summary>
    Standard = 2,
}

/// <summary>
/// Settable F2FS superblock feature bits, named like the feature list tokens accepted by <see cref="F2fsFeatures.Parse"/>.
/// <para>可设置的 F2FS 超级块特性位，名称与 <see cref="F2fsFeatures.Parse"/> 接受的特性列表记号相同。</para>
/// </summary>
/// <remarks>
/// Feature bits without a representation in this build are not members of this enumeration and are rejected when
/// parsed from text; a cast value carrying any other bit fails option validation.
/// <para>本构建没有表示的其它特性位不属于此枚举，文本解析时会拒绝；携带其它位的强制转换值在选项校验时失败。</para>
/// </remarks>
[Flags]
public enum F2fsFeature : uint
{
    /// <summary>No optional feature bit. <para>无可选特性位。</para></summary>
    None = 0,

    /// <summary>Filesystem-level encryption feature bit. <para>文件系统级加密特性位。</para></summary>
    Encrypt = 0x0001,

    /// <summary>Extra inode attribute space; required by project quota, checksum, crtime and compression. <para>附加 inode 属性空间；项目配额、校验和、创建时间与压缩需要它。</para></summary>
    ExtraAttr = 0x0008,

    /// <summary>Project ID tracking; implies the quota inode and quota bits. <para>项目 ID 跟踪；隐含配额 inode 与配额位。</para></summary>
    ProjectQuota = 0x0010,

    /// <summary>Per-inode checksum. <para>逐 inode 校验和。</para></summary>
    InodeChecksum = 0x0020,

    /// <summary>Flexible inline extended-attribute size. <para>可伸缩内联扩展属性大小。</para></summary>
    FlexibleInlineXattr = 0x0040,

    /// <summary>Quota inode support. <para>配额 inode 支持。</para></summary>
    QuotaInode = 0x0080,

    /// <summary>Inode creation time. <para>inode 创建时间。</para></summary>
    InodeCrtime = 0x0100,

    /// <summary>Lost and found directory. <para>lost+found 目录。</para></summary>
    LostFound = 0x0200,

    /// <summary>Verity protected file feature bit. <para>校验保护文件特性位。</para></summary>
    Verity = 0x0400,

    /// <summary>Superblock checksum. <para>超级块校验和。</para></summary>
    SuperblockChecksum = 0x0800,

    /// <summary>Casefolding support. <para>大小写折叠支持。</para></summary>
    Casefold = 0x1000,

    /// <summary>Cluster compression support. <para>簇压缩支持。</para></summary>
    Compression = 0x2000,

    /// <summary>Read-only layout feature. <para>只读布局特性。</para></summary>
    ReadOnly = 0x4000,
}

/// <summary>
/// Parses feature list text into <see cref="F2fsFeature"/> values using the comma- or space-separated token names of
/// <see cref="F2fsFeature"/>.
/// <para>使用 <see cref="F2fsFeature"/> 的逗号或空格分隔记号名把特性列表文本解析为 <see cref="F2fsFeature"/> 值。</para>
/// </summary>
public static class F2fsFeatures
{
    /// <summary>
    /// Parses a feature list; tokens are matched case-sensitively and unknown or non-settable names fail instead of
    /// being ignored.
    /// <para>解析特性列表；记号按区分大小写匹配，未知或不可设置的名称直接失败而不是被忽略。</para>
    /// </summary>
    /// <param name="text">Feature list such as <c>extra_attr,compression</c>; empty text yields <see cref="F2fsFeature.None"/>.
    /// <para>特性列表，例如 <c>extra_attr,compression</c>；空文本得到 <see cref="F2fsFeature.None"/>。</para></param>
    /// <returns>The union of the requested feature bits. <para>请求的特性位并集。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.
    /// <para><paramref name="text"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="FileSystemUnsupportedFeatureException">A token is unknown, non-settable or not implemented by
    /// this builder. <para>某个记号为未知、不可设置或本构建未实现。</para></exception>
    public static F2fsFeature Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return (F2fsFeature)(uint)F2fsPlannerFeatures.Parse(text);
    }
}

/// <summary>
/// Options controlling how a directory tree is built into an F2FS image: the selected profile, superblock identity
/// and feature bits, layout tuning, cluster compression, and the permission, SELinux and extended-attribute inputs.
/// <para>控制如何把目录树构建为 F2FS 镜像的选项：配置档、超级块身份与特性位、布局调节、簇压缩，以及权限、
/// SELinux 与扩展属性输入。</para>
/// </summary>
public sealed class F2fsOptions
{
    /// <summary>
    /// F2FS block size in bytes.
    /// <para>F2FS 块大小（字节）。</para>
    /// </summary>
    /// <value>Defaults to <c>4096</c>; validation rejects any other value.</value>
    public int BlockSize { get; init; } = 4096;

    /// <summary>
    /// F2FS segment size in bytes.
    /// <para>F2FS 段大小（字节）。</para>
    /// </summary>
    /// <value>Defaults to 2 MiB; must yield exactly 512 blocks for the configured block size.</value>
    public long SegmentSize { get; init; } = 2L * 1024 * 1024;

    /// <summary>
    /// Profile selecting the default feature, ownership and permission rules.
    /// <para>选择默认特性、属主与权限规则的配置档。</para>
    /// </summary>
    /// <value>Defaults to <see cref="F2fsProfile.Android"/>.</value>
    public F2fsProfile Profile { get; init; } = F2fsProfile.Android;

    /// <summary>
    /// Superblock feature bits requested in addition to the profile defaults; <see cref="F2fsFeatures.Parse"/> accepts
    /// the comma-separated feature names.
    /// <para>在配置档默认值之外请求的超级块特性位；<see cref="F2fsFeatures.Parse"/> 接受逗号分隔的特性名。</para>
    /// </summary>
    /// <value>Defaults to <see cref="F2fsFeature.None"/>. Features without a representation in this builder are rejected
    /// by <see cref="F2fsFeatures.Parse"/> and by validation.</value>
    public F2fsFeature Features { get; init; } = F2fsFeature.None;

    /// <summary>
    /// Volume label written to the superblock; the Android profile writes an empty label by default.
    /// <para>写入超级块的卷标；Android 配置档默认写空卷标。</para>
    /// </summary>
    /// <value>Defaults to the empty string.</value>
    public string VolumeName { get; init; } = string.Empty;

    /// <summary>
    /// Filesystem UUID written to the superblock.
    /// <para>写入超级块的文件系统 UUID。</para>
    /// </summary>
    /// <value><see langword="null"/> generates a random UUID; non-null values are written in canonical UUID byte order.</value>
    public Guid? Uuid { get; init; }

    /// <summary>
    /// Exact raw image capacity in bytes; the segment table is derived from this device size.
    /// <para>精确的原始镜像容量（字节）；段表由该设备大小推导。</para>
    /// </summary>
    /// <value><see langword="null"/> sizes the image automatically from the source content. A non-positive,
    /// non-4 KiB-aligned or over-16-TiB value fails validation.</value>
    public long? ImageSizeBytes { get; init; }

    /// <summary>
    /// Fixed Unix timestamp in seconds applied to filesystem metadata and every loaded entry; timestamps that do not
    /// specify a fixed build time keep their source seconds and nanoseconds.
    /// <para>应用到文件系统元数据与每个加载条目的固定 Unix 秒时间戳；未指定固定构建时间的时间戳保留源秒与纳秒。</para>
    /// </summary>
    /// <value><see langword="null"/> lets the filesystem metadata use the current time and each entry keep its source
    /// modification time; a fixed value also zeroes sub-second components.</value>
    public long? BuildTime { get; init; }

    /// <summary>
    /// String written verbatim to the superblock <c>version</c> and <c>init_version</c> fields, zero-padded to 256 bytes.
    /// <para>原样写入超级块 <c>version</c> 与 <c>init_version</c> 字段的字符串，零填充到 256 字节。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty writes zeros. Set it explicitly for deterministic byte output.</value>
    public string? KernelVersion { get; init; }

    /// <summary>
    /// Whether cluster compression is requested for regular file data.
    /// <para>是否对常规文件数据请求簇压缩。</para>
    /// </summary>
    /// <value><see langword="false"/> by default; supported algorithms and cluster options are described by
    /// <see cref="CompressionAlgorithm"/>, <see cref="CompressionLogClusterSize"/>, <see cref="CompressionMinBlocks"/>,
    /// <see cref="CompressionReadOnly"/> and the extension filters. Files stored inline are never compressed, and each
    /// cluster that cannot be compressed is stored uncompressed.</value>
    public bool EnableCompression { get; init; }

    /// <summary>
    /// Compression codec written to compressed inodes; defaults to LZ4.
    /// <para>写入压缩 inode 的压缩编解码器；默认 LZ4。</para>
    /// </summary>
    /// <value>Accepts <see cref="CompressionAlgorithm.Lz4"/>, <see cref="CompressionAlgorithm.Lzo"/> and
    /// <see cref="CompressionAlgorithm.Zstd"/>; <see cref="CompressionAlgorithm.Lzorle"/> is decompression-only and is
    /// rejected for builds, as is any undefined value. Requires <see cref="EnableCompression"/> when set to a
    /// non-default value.</value>
    public CompressionAlgorithm CompressionAlgorithm { get; init; } = CompressionAlgorithm.Lz4;

    /// <summary>
    /// Base-2 logarithm of the block count of one compression cluster.
    /// <para>单个压缩簇块数的以 2 为底对数。</para>
    /// </summary>
    /// <value>Defaults to <c>2</c> (4 blocks, 16 KiB); valid values are <c>2</c> through <c>8</c> and the option
    /// requires <see cref="EnableCompression"/>.</value>
    public int CompressionLogClusterSize { get; init; } = 2;

    /// <summary>
    /// Minimum number of blocks a compressed cluster must save before it is stored compressed.
    /// <para>压缩簇被以压缩形式存储前必须至少节省的块数。</para>
    /// </summary>
    /// <value>Defaults to <c>1</c>; must be at least <c>1</c> and at most one less than the cluster block count.
    /// Clusters that do not save this many blocks fall back to uncompressed blocks.</value>
    public int CompressionMinBlocks { get; init; } = 1;

    /// <summary>
    /// Whether compressed files are marked as released, omitting padding blocks and compressed-block accounting.
    /// <para>是否把压缩文件标为已释放，省略填充块与压缩块计数。</para>
    /// </summary>
    /// <value><see langword="false"/> by default; requires <see cref="EnableCompression"/> when set.</value>
    public bool CompressionReadOnly { get; init; }

    /// <summary>
    /// File extensions that are compressed; when non-empty only files ending in one of these extensions are
    /// compressed. Mutually exclusive with <see cref="CompressionExcludeExtensions"/>.
    /// <para>会被压缩的文件扩展名；非空时仅扩展名在列表内的文件参与压缩。与
    /// <see cref="CompressionExcludeExtensions"/> 互斥。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty compresses every regular file (subject to the other options);
    /// matching is case-sensitive on the text after the last dot of the source path.</value>
    public IReadOnlyList<string>? CompressionIncludeExtensions { get; init; }

    /// <summary>
    /// File extensions excluded from compression; when non-empty files ending in one of these extensions stay
    /// uncompressed. Mutually exclusive with <see cref="CompressionIncludeExtensions"/>.
    /// <para>不参与压缩的文件扩展名；非空时扩展名在列表内的文件保持未压缩。与
    /// <see cref="CompressionIncludeExtensions"/> 互斥。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty excludes nothing; matching is case-sensitive on the text after the last
    /// dot of the source path.</value>
    public IReadOnlyList<string>? CompressionExcludeExtensions { get; init; }

    /// <summary>
    /// Whether the Android read-only system-image profile is requested: adds the <c>ro</c> feature together with
    /// <c>extra_attr</c> and <c>project_quota</c>.
    /// <para>是否请求 Android 只读系统镜像配置：追加 <c>ro</c> 特性以及 <c>extra_attr</c> 与 <c>project_quota</c>。</para>
    /// </summary>
    /// <value><see langword="false"/> by default.</value>
    public bool ReadOnly { get; init; }

    /// <summary>
    /// Mount point prefix used during tree loading for <c>fs_config</c> and SELinux lookups.
    /// <para>装载目录树时用于 <c>fs_config</c> 与 SELinux 查找的挂载点前缀。</para>
    /// </summary>
    /// <value>Defaults to <c>/</c>; use <c>/system</c> for a system image.</value>
    public string MountPoint { get; init; } = "/";

    /// <summary>
    /// Root owner user id written to filesystem metadata; the Android profile forces <c>0</c>.
    /// <para>写入文件系统元数据的根属主用户 id；Android 配置档固定为 <c>0</c>。</para>
    /// </summary>
    /// <value>Defaults to <c>0</c>; the full 32-bit value is stored.</value>
    public uint RootUid { get; init; }

    /// <summary>
    /// Root owner group id written to filesystem metadata; the Android profile forces <c>0</c>.
    /// <para>写入文件系统元数据的根属组 id；Android 配置档固定为 <c>0</c>。</para>
    /// </summary>
    /// <value>Defaults to <c>0</c>; the full 32-bit value is stored.</value>
    public uint RootGid { get; init; }

    /// <summary>
    /// Whether the checkpoint advertises the trimmed flag; defaults to <see langword="true"/>.
    /// <para>checkpoint 是否声明已裁剪标志；默认 <see langword="true"/>。</para>
    /// </summary>
    /// <value><see langword="false"/> writes a checkpoint without the trimmed flag.</value>
    public bool Trimmed { get; init; } = true;

    /// <summary>
    /// Whether the checkpoint version uses the fixed seeded value instead of a random odd value.
    /// <para>checkpoint 版本是否使用固定种子值而不是随机奇数值。</para>
    /// </summary>
    /// <value>Defaults to <see langword="true"/> for reproducible images; <see langword="false"/> picks a random odd
    /// version and makes byte output non-deterministic.</value>
    public bool FakeSeed { get; init; } = true;

    /// <summary>
    /// Overprovision percentage of the volume; <c>0</c> selects the automatic calculation.
    /// <para>卷的过量配置百分比；<c>0</c> 选择自动计算。</para>
    /// </summary>
    /// <value>Defaults to <c>0</c>; validation rejects non-finite and negative values.</value>
    public double OverprovisionPercent { get; init; }

    /// <summary>
    /// Whether the extended node bitmap layout is used.
    /// <para>是否使用扩展节点位图布局。</para>
    /// </summary>
    /// <value><see langword="false"/> by default.</value>
    public bool LargeNatBitmap { get; init; }

    /// <summary>
    /// Filename encoding argument for casefold directories, such as <c>utf8</c> or <c>utf8:strict</c>.
    /// <para>大小写折叠目录的文件名编码参数，例如 <c>utf8</c> 或 <c>utf8:strict</c>。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty selects <c>utf8</c> when <see cref="F2fsFeature.Casefold"/> is enabled
    /// and writes no encoding otherwise; unknown encoding names or flags fail validation.</value>
    public string? Encoding { get; init; }

    /// <summary>
    /// Image-relative directory paths that carry the casefold flag; their entries use casefolded name hashes.
    /// <para>携带大小写折叠标志的镜像内相对目录路径；这些目录下的条目使用大小写折叠后的名称哈希。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty marks no directory. Requires <see cref="F2fsFeature.Casefold"/> and a
    /// UTF-8 encoding; each entry is a relative directory path and the root directory is not addressable here.</value>
    public IReadOnlyList<string>? CasefoldDirectories { get; init; }

    /// <summary>
    /// Additional cold file extensions appended to the default cold extension list for data temperature selection.
    /// <para>追加到默认冷扩展名列表以选择数据温度的额外冷文件扩展名。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds none; each name must be 1 through 7 UTF-8 bytes and duplicates are
    /// ignored. The combined list must not exceed 64 extensions.</value>
    public IReadOnlyList<string>? ColdExtensions { get; init; }

    /// <summary>
    /// Additional hot file extensions appended to the profile's default hot extension list for data temperature
    /// selection.
    /// <para>追加到配置档默认热扩展名列表以选择数据温度的额外热文件扩展名。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds none; each name must be 1 through 7 UTF-8 bytes and duplicates are
    /// ignored. The combined list must not exceed 64 extensions.</value>
    public IReadOnlyList<string>? HotExtensions { get; init; }

    /// <summary>
    /// Optional path to an Android-style <c>fs_config</c> file (<c>path uid gid mode [capabilities]</c>); matching
    /// entries override the scanned uid/gid/mode and a missing entry fails the build.
    /// <para>可选的 Android 风格 <c>fs_config</c> 文件路径（<c>path uid gid mode [capabilities]</c>）；命中的条目
    /// 覆盖扫描得到的 uid/gid/mode，缺失条目会使构建失败。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty applies no canned table. Capabilities are parsed but no
    /// <c>security.capability</c> attribute is written.</value>
    public string? FsConfigPath { get; init; }

    /// <summary>
    /// Comma-separated <c>file_contexts</c> paths resolved with the shared SELinux lookup engine (later files win);
    /// <see langword="null"/> or empty opens no engine, so no SELinux labels are derived from rules.
    /// <para>逗号分隔的 <c>file_contexts</c> 路径列表，经共享 SELinux 查找引擎解析（后加载文件优先）；
    /// 为 <see langword="null"/> 或空时不打开引擎，因此不根据规则推导 SELinux 标签。</para>
    /// </summary>
    /// <value>At most 8 paths; each path may be absolute or relative to the current directory.</value>
    public string? FileContextsPath { get; init; }

    /// <summary>
    /// Explicit extended attributes keyed by image-relative path (the root is the empty string), with attribute
    /// names and raw value bytes; explicit attributes override the attributes read from the host.
    /// <para>以镜像内相对路径（根为空字符串）为键的显式扩展属性，值为属性名与原始字节；显式属性覆盖从宿主读取的属性。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds nothing. Names use the prefixed forms such as
    /// <c>security.selinux</c>, <c>user.*</c>, <c>trusted.*</c>, <c>system.posix_acl_access</c> and
    /// <c>system.posix_acl_default</c>; names outside the supported namespaces fail the build.</value>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? FileXattrs { get; init; }

    /// <summary>
    /// Token observed throughout image construction.
    /// <para>贯穿整个镜像构建过程监视的取消令牌。</para>
    /// </summary>
    public CancellationToken CancellationToken { get; init; }

    /// <summary>Preloaded fs_config table; when set it takes precedence over <see cref="FsConfigPath"/>.
    /// <para>预加载的 fs_config 表；设置后优先于 <see cref="FsConfigPath"/>。</para></summary>
    internal IReadOnlyDictionary<string, FsConfigEntry>? FsConfig { get; set; }

    /// <summary>Exact image-relative path to SELinux label table; when set it takes precedence over <see cref="FileContextsPath"/>.
    /// <para>按镜像内相对路径的精确 SELinux 标签表；设置后优先于 <see cref="FileContextsPath"/>。</para></summary>
    internal IReadOnlyDictionary<string, string>? FileContexts { get; set; }

    /// <summary>Raw direct <c>security.selinux</c> bytes for the root inode; when set it overrides the root label derived from the preserved edit plan and skips the engine root lookup.
    /// <para>根 inode 的直接 <c>security.selinux</c> 原始字节；设置后覆盖由保留编辑计划推导的根标签并跳过引擎根查找。</para></summary>
    internal byte[]? RootSelinuxLabel { get; set; }

    /// <summary>Validates the options. <para>校验选项。</para></summary>
    internal void Validate()
    {
        if (BlockSize != 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(BlockSize), "F2FS block size must be 4096 bytes.");
        }

        if (SegmentSize <= 0 || SegmentSize / BlockSize != 512)
        {
            throw new ArgumentOutOfRangeException(nameof(SegmentSize),
                "F2FS segment size must yield exactly 512 blocks (2 MiB for 4096-byte blocks).");
        }

        if (!Enum.IsDefined(Profile))
        {
            throw new ArgumentOutOfRangeException(nameof(Profile), "Unsupported F2FS build profile.");
        }

        if (((uint)Features & ~(uint)(F2fsFeature.Encrypt | F2fsFeature.ExtraAttr | F2fsFeature.ProjectQuota
                | F2fsFeature.InodeChecksum | F2fsFeature.FlexibleInlineXattr | F2fsFeature.QuotaInode
                | F2fsFeature.InodeCrtime | F2fsFeature.LostFound | F2fsFeature.Verity | F2fsFeature.SuperblockChecksum
                | F2fsFeature.Casefold | F2fsFeature.Compression | F2fsFeature.ReadOnly)) != 0)
        {
            throw new FileSystemUnsupportedFeatureException("The F2FS feature mask contains unsupported bits.");
        }

        if (ImageSizeBytes is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ImageSizeBytes), "Image size must be positive when specified.");
        }

        if (ImageSizeBytes is { } imageSize)
        {
            if (imageSize % BlockSize != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ImageSizeBytes), "Image size must be a multiple of 4096 bytes.");
            }

            if (imageSize > F2fsPlannerConstants.MaximumDeviceBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(ImageSizeBytes), "Image size must not exceed 16 TiB.");
            }
        }

        if (BuildTime is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(BuildTime), "Build time must not be negative.");
        }

        if (KernelVersion is { Length: > 0 } kernelVersion
            && System.Text.Encoding.UTF8.GetByteCount(kernelVersion) > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(KernelVersion), "Kernel version must be at most 256 UTF-8 bytes.");
        }

        if (string.IsNullOrEmpty(MountPoint) || !MountPoint.StartsWith('/') || MountPoint.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Mount point must be an absolute path without '..'.", nameof(MountPoint));
        }

        if (double.IsNaN(OverprovisionPercent) || double.IsInfinity(OverprovisionPercent) || OverprovisionPercent < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(OverprovisionPercent),
                "F2FS overprovision percentage must be a finite non-negative number.");
        }

        if (!string.IsNullOrEmpty(Encoding))
        {
            F2fsPlannerEncoding.Parse(Encoding);
        }

        if (CasefoldDirectories is { Count: > 0 } casefoldDirectories)
        {
            if ((Features & F2fsFeature.Casefold) == 0)
            {
                throw new ArgumentException("Casefold directories require the casefold feature.", nameof(CasefoldDirectories));
            }

            foreach (var directory in casefoldDirectories)
            {
                var normalized = NormalizeRelativePath(directory);
                if (normalized.Length == 0 || normalized.Contains("..", StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        "Casefold directories must be non-root relative paths without '..'.", nameof(CasefoldDirectories));
                }
            }
        }

        ValidateExtensions(ColdExtensions, nameof(ColdExtensions));
        ValidateExtensions(HotExtensions, nameof(HotExtensions));

        var hasCompressionSubOptions = CompressionAlgorithm != CompressionAlgorithm.Lz4
            || CompressionLogClusterSize != 2 || CompressionMinBlocks != 1 || CompressionReadOnly
            || CompressionIncludeExtensions is { Count: > 0 } || CompressionExcludeExtensions is { Count: > 0 };
        if (!EnableCompression && hasCompressionSubOptions)
        {
            throw new ArgumentException("F2FS compression sub-options require EnableCompression to be true.",
                nameof(EnableCompression));
        }

        if (EnableCompression)
        {
            if (!Enum.IsDefined(CompressionAlgorithm))
            {
                throw new ArgumentOutOfRangeException(nameof(CompressionAlgorithm),
                    "Unsupported F2FS compression algorithm.");
            }

            if (CompressionAlgorithm == CompressionAlgorithm.Lzorle)
            {
                throw new FileSystemUnsupportedFeatureException(
                    "F2FS LZO-RLE cluster compression has no encoder and is not supported for building.");
            }

            if (CompressionLogClusterSize is < 2 or > 8)
            {
                throw new ArgumentOutOfRangeException(nameof(CompressionLogClusterSize),
                    "F2FS log blocks per compression cluster must be in the range 2..8.");
            }

            var clusterBlocks = 1 << CompressionLogClusterSize;
            if (CompressionMinBlocks <= 0 || CompressionMinBlocks >= clusterBlocks)
            {
                throw new ArgumentOutOfRangeException(nameof(CompressionMinBlocks),
                    "F2FS minimum compressed blocks per cluster must be positive and at most one less than the cluster size.");
            }

            if (CompressionIncludeExtensions is { Count: > 0 } && CompressionExcludeExtensions is { Count: > 0 })
            {
                throw new ArgumentException("F2FS compression include and exclude extension options cannot be combined.");
            }
        }

        if (FileXattrs is not null)
        {
            foreach (var pair in FileXattrs)
            {
                ArgumentNullException.ThrowIfNull(pair.Value);
                foreach (var attribute in pair.Value.Keys)
                {
                    F2fsXattrNames.Parse(attribute);
                }
            }
        }
    }

    private static void ValidateExtensions(IReadOnlyList<string>? extensions, string parameterName)
    {
        if (extensions is null)
        {
            return;
        }

        foreach (var extension in extensions)
        {
            if (string.IsNullOrEmpty(extension) || extension.IndexOf('\0') >= 0)
            {
                throw new ArgumentException("F2FS extension names must be non-empty and contain no NUL.", parameterName);
            }

            if (System.Text.Encoding.UTF8.GetByteCount(extension) >= 8)
            {
                throw new ArgumentException("F2FS extension names must be shorter than 8 UTF-8 bytes.", parameterName);
            }
        }
    }

    private static string NormalizeRelativePath(string path)
        => path.Replace('\\', '/').Trim('/');
}