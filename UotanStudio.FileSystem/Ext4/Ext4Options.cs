namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Selects the baseline feature profile for an EXT4 build before <see cref="Ext4Options.Features"/> edits are applied.
/// <para>选择 EXT4 构建的基线特性配置，随后再应用 <see cref="Ext4Options.Features"/> 编辑。</para>
/// </summary>
public enum Ext4Profile
{
    /// <summary>
    /// The system-partition profile: journal, extents, huge_file, dir_nlink, extra_isize, uninit_bg, sparse_super, large_file, filetype, dir_index and ext_attr, with 32-byte group descriptors and no metadata checksums.
    /// <para>系统分区配置：日志、extent、huge_file、dir_nlink、extra_isize、uninit_bg、sparse_super、large_file、filetype、dir_index 与 ext_attr，使用 32 字节块组描述符且不写元数据校验和。</para>
    /// </summary>
    System = 0,

    /// <summary>
    /// The <c>Modern</c> profile: 64-bit block numbers, flex_bg, metadata_csum, metadata_csum_seed, orphan_file, resize_inode, 64-byte group descriptors and CRC32C metadata checksums.
    /// <para><c>Modern</c> 配置：64 位块号、flex_bg、metadata_csum、metadata_csum_seed、orphan_file、resize_inode、64 字节块组描述符，并写入 CRC32C 元数据校验和。</para>
    /// </summary>
    Modern = 1,
}

/// <summary>
/// Input options for building a raw EXT4 image from a source directory.
/// <para>从源目录构建原始 EXT4 镜像时的输入选项。</para>
/// </summary>
/// <remarks>
/// Defaults reproduce the system-partition layout byte for byte; every added option leaves that layout untouched unless it is set explicitly.
/// <para>默认值逐字节复现系统分区布局；除非显式设置，新增选项不会改变该布局。</para>
/// </remarks>
public sealed class Ext4Options
{
    /// <summary>Filesystem block size in bytes.
    /// <para>文件系统块大小（字节）。</para></summary>
    /// <value>Defaults to <c>4096</c>; supported values are <c>1024</c>, <c>2048</c> and <c>4096</c>. Any other value fails validation with <see cref="FileSystemUnsupportedFeatureException"/>.
    /// <para>默认 <c>4096</c>；支持 <c>1024</c>、<c>2048</c> 与 <c>4096</c>。其他取值在校验阶段抛出 <see cref="FileSystemUnsupportedFeatureException"/>。</para></value>
    public int BlockSize { get; init; } = 4096;

    /// <summary>Inode size in bytes.
    /// <para>inode 大小（字节）。</para></summary>
    /// <value>Defaults to <c>256</c>; must be a power of two between <c>128</c> and <c>1024</c> that does not exceed <see cref="BlockSize"/>. The default profiles enable <c>extra_isize</c>, which requires at least 160 bytes; an inode size below 160 bytes requires clearing <c>extra_isize</c> through <see cref="Features"/>.
    /// <para>默认 <c>256</c>；必须为 <c>128</c> 到 <c>1024</c> 之间的 2 的幂且不超过 <see cref="BlockSize"/>。默认配置启用 <c>extra_isize</c>，要求 inode 至少 160 字节；小于 160 字节的 inode 须通过 <see cref="Features"/> 清除 <c>extra_isize</c>。</para></value>
    public int InodeSize { get; init; } = 256;

    /// <summary>Baseline feature profile before <see cref="Features"/> edits.
    /// <para>应用 <see cref="Features"/> 编辑之前的基线特性配置。</para></summary>
    /// <value>Defaults to <see cref="Ext4Profile.System"/>.
    /// <para>默认 <see cref="Ext4Profile.System"/>。</para></value>
    public Ext4Profile Profile { get; init; } = Ext4Profile.System;

    /// <summary>Comma- or whitespace-separated feature edits applied on top of <see cref="Profile"/>.
    /// <para>在 <see cref="Profile"/> 之上应用的逗号或空白分隔特性编辑。</para></summary>
    /// <value><see langword="null"/> keeps the profile feature set unchanged. Each token names one EXT4 feature (for example <c>64bit</c>, <c>flex_bg</c>, <c>metadata_csum</c>, <c>metadata_csum_seed</c>, <c>orphan_file</c>, <c>resize_inode</c>, <c>uninit_bg</c>, <c>has_journal</c>); a leading <c>^</c> clears the feature and <c>none</c> clears all features before later tokens are applied. Names are case-insensitive; an unknown name, a feature that cannot be represented, or an inconsistent combination fails validation. Feature names follow the EXT4 feature vocabulary: <c>dir_prealloc</c>, <c>imagic_inodes</c>, <c>has_journal</c>, <c>ext_attr</c>, <c>resize_inode</c>, <c>dir_index</c>, <c>sparse_super2</c>, <c>stable_inodes</c>, <c>orphan_file</c>, <c>sparse_super</c>, <c>large_file</c>, <c>huge_file</c>, <c>uninit_bg</c>/<c>uninit_groups</c>, <c>dir_nlink</c>, <c>extra_isize</c>, <c>metadata_csum</c>, <c>read-only</c>, <c>project</c>, <c>orphan_present</c>, <c>compression</c>, <c>filetype</c>, <c>needs_recovery</c>, <c>journal_dev</c>, <c>extent</c>/<c>extents</c>, <c>meta_bg</c>, <c>64bit</c>, <c>mmp</c>, <c>flex_bg</c>, <c>ea_inode</c>, <c>dirdata</c>, <c>metadata_csum_seed</c>, <c>large_dir</c>, <c>inline_data</c>, <c>encrypt</c>, <c>casefold</c>/<c>fname_encoding</c>, <c>quota</c>, <c>bigalloc</c>, <c>replica</c>, <c>shared_blocks</c> and <c>verity</c>. Unsupported features (<c>bigalloc</c>, <c>meta_bg</c>, <c>mmp</c>, <c>quota</c>, <c>inline_data</c>, <c>encrypt</c>, <c>casefold</c>, <c>dirdata</c>, <c>compression</c>, <c>journal_dev</c>, <c>needs_recovery</c>, <c>fast_commit</c>, <c>lazy_bg</c>, <c>snapshot_bitmap</c>, <c>replica</c>, <c>shared_blocks</c> and <c>verity</c>) are rejected when enabled; clearing <c>extents</c> is rejected. Enabling <c>ea_inode</c> stores attribute values larger than one external attribute block in dedicated value inodes (up to 64 KiB). When <c>metadata_csum</c> is enabled, <c>uninit_bg</c> is cleared and CRC32C group checksums are used; <c>metadata_csum_seed</c> requires <c>metadata_csum</c>; <c>orphan_file</c> requires <c>has_journal</c>; <c>resize_inode</c> requires <c>sparse_super</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 保持配置的特性集合不变。每个记号命名一个 EXT4 特性（例如 <c>64bit</c>、<c>flex_bg</c>、<c>metadata_csum</c>、<c>metadata_csum_seed</c>、<c>orphan_file</c>、<c>resize_inode</c>、<c>uninit_bg</c>、<c>has_journal</c>）；前缀 <c>^</c> 清除该特性，<c>none</c> 先清除全部特性再应用后续记号。名称不区分大小写；未知名称、无法表达的特性或不一致的组合会使校验失败。特性名遵循 EXT4 特性词表：<c>dir_prealloc</c>、<c>imagic_inodes</c>、<c>has_journal</c>、<c>ext_attr</c>、<c>resize_inode</c>、<c>dir_index</c>、<c>sparse_super2</c>、<c>stable_inodes</c>、<c>orphan_file</c>、<c>sparse_super</c>、<c>large_file</c>、<c>huge_file</c>、<c>uninit_bg</c>/<c>uninit_groups</c>、<c>dir_nlink</c>、<c>extra_isize</c>、<c>metadata_csum</c>、<c>read-only</c>、<c>project</c>、<c>orphan_present</c>、<c>compression</c>、<c>filetype</c>、<c>needs_recovery</c>、<c>journal_dev</c>、<c>extent</c>/<c>extents</c>、<c>meta_bg</c>、<c>64bit</c>、<c>mmp</c>、<c>flex_bg</c>、<c>ea_inode</c>、<c>dirdata</c>、<c>metadata_csum_seed</c>、<c>large_dir</c>、<c>inline_data</c>、<c>encrypt</c>、<c>casefold</c>/<c>fname_encoding</c>、<c>quota</c>、<c>bigalloc</c>、<c>replica</c>、<c>shared_blocks</c> 与 <c>verity</c>。启用不受支持的特性（<c>bigalloc</c>、<c>meta_bg</c>、<c>mmp</c>、<c>quota</c>、<c>inline_data</c>、<c>encrypt</c>、<c>casefold</c>、<c>dirdata</c>、<c>compression</c>、<c>journal_dev</c>、<c>needs_recovery</c>、<c>fast_commit</c>、<c>lazy_bg</c>、<c>snapshot_bitmap</c>、<c>replica</c>、<c>shared_blocks</c> 与 <c>verity</c>）会被拒绝；清除 <c>extents</c> 会被拒绝。启用 <c>ea_inode</c> 时，超过一个外部属性块容量的属性值会存放在专用值 inode 中（上限 64 KiB）。启用 <c>metadata_csum</c> 时会清除 <c>uninit_bg</c> 并使用 CRC32C 块组校验和；<c>metadata_csum_seed</c> 要求启用 <c>metadata_csum</c>；<c>orphan_file</c> 要求启用 <c>has_journal</c>；<c>resize_inode</c> 要求启用 <c>sparse_super</c>。默认 <see langword="null"/>。</para></value>
    public string? Features { get; init; }

    /// <summary>Filesystem volume label written into the 16-byte superblock slot.
    /// <para>写入超级块 16 字节槽位的文件系统卷标。</para></summary>
    /// <value>Defaults to <c>"system"</c> to match the system-partition profile; a label whose UTF-8 encoding exceeds 16 bytes fails validation.
    /// <para>默认 <c>"system"</c>，与系统分区配置一致；UTF-8 编码超过 16 字节的卷标在校验阶段失败。</para></value>
    public string VolumeName { get; init; } = "system";

    /// <summary>Filesystem UUID override.
    /// <para>文件系统 UUID 覆盖值。</para></summary>
    /// <value><see langword="null"/> uses the planner default <c>11111111-2222-3333-4444-555555555555</c>; otherwise the value must be exactly 16 bytes. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用规划器默认值 <c>11111111-2222-3333-4444-555555555555</c>；否则取值必须恰为 16 字节。默认 <see langword="null"/>。</para></value>
    public byte[]? Uuid { get; init; }

    /// <summary>Exact target filesystem size in bytes.
    /// <para>目标文件系统容量（字节）。</para></summary>
    /// <value><see langword="null"/> uses the planner default of 4096 blocks (16 MiB at 4096-byte blocks); an explicit value must be positive and a multiple of <see cref="BlockSize"/>, and must be large enough for the filesystem metadata and content, otherwise planning fails.
    /// <para><see langword="null"/> 使用规划器默认的 4096 块（4096 字节块时为 16 MiB）；显式取值必须为正、为 <see cref="BlockSize"/> 的整数倍，且足以容纳文件系统元数据与内容，否则规划失败。</para></value>
    public long? TargetSizeBytes { get; init; }

    /// <summary>Explicit inode count.
    /// <para>显式 inode 数量。</para></summary>
    /// <value><see langword="null"/> derives the count from <see cref="InodeRatio"/> and the filesystem size; defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 表示按 <see cref="InodeRatio"/> 与文件系统容量推导；默认 <see langword="null"/>。</para></value>
    public uint? InodesCount { get; init; }

    /// <summary>Explicit inode ratio in bytes.
    /// <para>显式 inode 比例（字节）。</para></summary>
    /// <value><see langword="null"/> selects the size-derived ratio; a positive value must be at least <see cref="BlockSize"/>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 按容量推导比例；正值必须不小于 <see cref="BlockSize"/>。默认 <see langword="null"/>。</para></value>
    public int? InodeRatio { get; init; }

    /// <summary>Reserved block percentage.
    /// <para>保留块百分比。</para></summary>
    /// <value><see langword="null"/> uses <c>1.0</c>; validation requires <c>0</c> through <c>50</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用 <c>1.0</c>；校验要求取值为 <c>0</c> 到 <c>50</c>。默认 <see langword="null"/>。</para></value>
    public double? ReservedBlocksPercent { get; init; }

    /// <summary>Explicit journal block count.
    /// <para>显式日志块数。</para></summary>
    /// <value><see langword="null"/> selects the size-derived default; a positive value must lie between 1024 and 10240000 and leave at least half of the free blocks for data. Supplying a value while <c>has_journal</c> is disabled is rejected. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 按容量推导默认值；正值必须在 1024 到 10240000 之间，且不超过可用空闲块的一半。关闭 <c>has_journal</c> 时提供该值会被拒绝。默认 <see langword="null"/>。</para></value>
    public int? JournalBlocks { get; init; }

    /// <summary>RAID stride in filesystem blocks, written to the superblock and used to offset non-flex block-group table placement.
    /// <para>以文件系统块为单位的 RAID 步长，写入超级块并用于偏移非 flex 块组的表布局。</para></summary>
    /// <value><see langword="null"/> or <c>0</c> disables stride placement; valid values are <c>1</c> through <c>65535</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 或 <c>0</c> 关闭步长布局；有效取值为 <c>1</c> 到 <c>65535</c>。默认 <see langword="null"/>。</para></value>
    public int? RaidStride { get; init; }

    /// <summary>RAID stripe width in filesystem blocks, written to the superblock.
    /// <para>以文件系统块为单位的 RAID 条带宽度，写入超级块。</para></summary>
    /// <value><see langword="null"/> or <c>0</c> keeps the field unset; valid values are <c>1</c> through <c>4294967295</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 或 <c>0</c> 保持字段未设置；有效取值为 <c>1</c> 到 <c>4294967295</c>。默认 <see langword="null"/>。</para></value>
    public long? RaidStripeWidth { get; init; }

    /// <summary>Default user id allowed to use reserved blocks.
    /// <para>允许使用保留块的用户 ID。</para></summary>
    /// <value><see langword="null"/> uses <c>0</c>; valid values are <c>0</c> through <c>65535</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用 <c>0</c>；有效取值为 <c>0</c> 到 <c>65535</c>。默认 <see langword="null"/>。</para></value>
    public int? ReservedUid { get; init; }

    /// <summary>Default group id allowed to use reserved blocks.
    /// <para>允许使用保留块的用户组 ID。</para></summary>
    /// <value><see langword="null"/> uses <c>0</c>; valid values are <c>0</c> through <c>65535</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用 <c>0</c>；有效取值为 <c>0</c> 到 <c>65535</c>。默认 <see langword="null"/>。</para></value>
    public int? ReservedGid { get; init; }

    /// <summary>Number of block groups grouped into one flex_bg.
    /// <para>归入同一 flex_bg 的块组数量。</para></summary>
    /// <value><see langword="null"/> uses <c>16</c> when <c>flex_bg</c> is active and needs no value otherwise; an explicit value must be a power of two from <c>1</c> through <c>32768</c> and requires <c>flex_bg</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 在启用 <c>flex_bg</c> 时使用 <c>16</c>，否则无需取值；显式取值必须为 <c>1</c> 到 <c>32768</c> 的 2 的幂且要求启用 <c>flex_bg</c>。默认 <see langword="null"/>。</para></value>
    public int? FlexBgSize { get; init; }

    /// <summary>Copies readable host extended attributes, including POSIX ACLs and file capabilities, into built inodes.
    /// <para>把宿主可读的扩展属性（包括 POSIX ACL 与文件能力）复制到构建出的 inode。</para></summary>
    /// <value>Defaults to <see langword="true"/>. On hosts without extended-attribute access the option has no effect. When <see cref="FileContextsPath"/> or <see cref="FsConfigPath"/> writes the same attribute, the explicit configuration value replaces the copied one; copying any attribute while <c>ext_attr</c> is disabled fails the build.
    /// <para>默认 <see langword="true"/>。宿主不支持扩展属性访问时该选项无效果。当 <see cref="FileContextsPath"/> 或 <see cref="FsConfigPath"/> 写入同一属性时，显式配置值会替换复制值；在关闭 <c>ext_attr</c> 时复制任何属性都会使构建失败。</para></value>
    public bool CopyHostExtendedAttributes { get; init; } = true;

    /// <summary>Optional path to a canned <c>fs_config</c> file applied during the configure stage.
    /// <para>可选的 canned <c>fs_config</c> 文件路径，在配置阶段应用。</para></summary>
    /// <value><see langword="null"/> keeps source metadata unless <see cref="FileContextsPath"/> turns on the configure stage, in which case the built-in default <c>fs_config</c> table applies; each line carries <c>path uid gid mode [capabilities=...]</c>. Paths are matched exactly against the mount point (<c>/</c> for the root, <c>/lost+found</c> for lost+found, <c>{MountPoint}/relative</c> for every other entry); a missing entry fails the build instead of falling back to defaults, and a <c>capabilities=</c> token writes a <c>security.capability</c> xattr. Malformed lines are rejected. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 保留源元数据；但若 <see cref="FileContextsPath"/> 启用了配置阶段，则使用内置默认 <c>fs_config</c> 表。每行格式为 <c>path uid gid mode [capabilities=...]</c>。路径按挂载点精确匹配（根为 <c>/</c>，lost+found 为 <c>/lost+found</c>，其余条目为 <c>{MountPoint}/相对路径</c>）；缺失条目直接使构建失败而不回退默认值，<c>capabilities=</c> 记号写入 <c>security.capability</c> 扩展属性。畸形行会被拒绝。默认 <see langword="null"/>。</para></value>
    public string? FsConfigPath { get; init; }

    /// <summary>Optional comma-separated <c>file_contexts</c> paths applied during the configure stage.
    /// <para>可选的逗号分隔 <c>file_contexts</c> 路径，在配置阶段应用。</para></summary>
    /// <value><see langword="null"/> writes no SELinux label. Up to eight non-empty paths are loaded in order; a later path wins over an earlier one for both exact and regular rules, and each path may be textual or a compiled binary file whose <c>.homedirs</c> and <c>.local</c> companions beside the first path are loaded when present. Lookup runs in configure order — timestamps, then <c>security.selinux</c>, then <c>fs_config</c> permissions and capabilities — with paths built from the mount point (<c>{MountPoint}</c> for the root, <c>{MountPoint}/relative</c> for descendants) and the inode mode from before permission rewriting; the <c>security.selinux</c> value is the label plus its terminating NUL. A lookup miss, a <c>&lt;&lt;none&gt;&gt;</c> exclusion or an invalid key fails the build instead of leaving the inode unlabeled. Supplying a value turns on the configure stage: when <see cref="FsConfigPath"/> is absent the built-in default <c>fs_config</c> table applies, and <c>lost+found</c> receives only the SELinux label. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 不写入任何 SELinux 标签。最多八个非空路径按顺序加载；后加载的路径对精确规则与正则规则都优先，每个路径可为文本或已编译的二进制文件，首个路径旁的 <c>.homedirs</c> 与 <c>.local</c> 伴随文件存在时一并加载。查找按配置阶段顺序执行——时间戳、<c>security.selinux</c>、<c>fs_config</c> 权限与能力——路径由挂载点构造（根为 <c>{MountPoint}</c>，其余为 <c>{MountPoint}/相对路径</c>），模式取权限改写前的 inode 模式；<c>security.selinux</c> 的值为标签加上结尾 NUL。查找未命中、<c>&lt;&lt;none&gt;&gt;</c> 排除或非法键会使构建失败，而不是让 inode 保持无标签。提供该值会启用配置阶段：<see cref="FsConfigPath"/> 为空时使用内置默认 <c>fs_config</c> 表，<c>lost+found</c> 只写入 SELinux 标签。默认 <see langword="null"/>。</para></value>
    public string? FileContextsPath { get; init; }

    /// <summary>Directory hash seed override.
    /// <para>目录哈希种子覆盖值。</para></summary>
    /// <value><see langword="null"/> uses the planner default seed <c>aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee</c>; otherwise the value must be exactly 16 bytes and must not be all zero. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用规划器默认种子 <c>aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee</c>；否则取值必须恰为 16 字节且不能全为零。默认 <see langword="null"/>。</para></value>
    public byte[]? HashSeed { get; init; }

    /// <summary>Fixed timestamp in seconds applied to filesystem metadata and inode times.
    /// <para>应用于文件系统元数据与 inode 时间的固定时间戳（秒）。</para></summary>
    /// <value><see langword="null"/> uses the planner default <c>1700000000</c>; valid values are <c>0</c> through <c>4294967295</c>. Defaults to <see langword="null"/>.
    /// <para><see langword="null"/> 使用规划器默认值 <c>1700000000</c>；有效取值为 <c>0</c> 到 <c>4294967295</c>。默认 <see langword="null"/>。</para></value>
    public long? BuildTime { get; init; }

    /// <summary>Mount point matched against <c>fs_config</c> entries, used as the path prefix for SELinux label lookups and written as the superblock last-mounted path.
    /// <para>匹配 <c>fs_config</c> 条目、用作 SELinux 标签查找路径前缀并写入超级块最后挂载路径的挂载点。</para></summary>
    /// <value>Defaults to <c>"/system"</c> and must start with <c>'/'</c>.
    /// <para>默认 <c>"/system"</c>，且必须以 <c>'/'</c> 开头。</para></value>
    public string MountPoint { get; init; } = "/system";

    internal CancellationToken CancellationToken { get; init; }

    internal IReadOnlySet<string>? ExcludePaths { get; init; }

    internal IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? FileXattrs { get; init; }

    internal IReadOnlyDictionary<string, Metadata.FileSystemInodeMetadata>? FileMetadata { get; init; }

    internal IReadOnlyDictionary<string, string>? RenamedHostPaths { get; init; }
}