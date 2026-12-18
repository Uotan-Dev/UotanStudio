namespace UotanStudio.FileSystem.F2fs.Planner;
/// <summary>
/// Inputs for formatting an empty F2FS image: every option that affects the on-disk bytes.
/// <para>格式化空 F2FS 镜像的输入：所有影响落盘字节的选项。</para>
/// </summary>
/// <remarks>
/// Blocks are fixed at 4096 bytes, sectors at 512 bytes, one segment per section and one section per zone. Options outside this surface
/// (multiple devices, zoned block devices, device aliasing, sparse mode output and custom block sizes) are rejected explicitly.
/// <para>块大小固定 4096 字节、扇区 512 字节、每 section 一个 segment、每 zone 一个 section。此范围之外的选项
/// （多设备、zoned 块设备、设备别名、sparse 输出与自定义块大小）会被明确拒绝。</para>
/// </remarks>
internal sealed record F2fsPlannerConfiguration
{
    /// <summary>
    /// Size of the backing image or device in bytes, which fixes the total sector count (<c>total_sectors = size / 512</c>).
    /// <para>底层镜像或设备的字节大小，决定总扇区数（<c>total_sectors = size / 512</c>）。</para>
    /// </summary>
    public required ulong DeviceSizeBytes { get; init; }
    /// <summary>
    /// Optional explicit sector count; it only shrinks the device when smaller.
    /// <para>可选的显式扇区数；仅在小于设备扇区数时缩小容量。</para>
    /// </summary>
    public ulong? WantedTotalSectors { get; init; }
    /// <summary>
    /// Volume label encoded as UTF-8 and stored as UTF-16 code units in the superblock; the default is empty.
    /// <para>卷标，按 UTF-8 解码并以 UTF-16 码元写入超级块；默认为空。</para>
    /// </summary>
    public string VolumeLabel { get; init; } = string.Empty;
    /// <summary>
    /// Volume UUID; <see langword="null"/> generates a random UUID in canonical byte order.
    /// <para>卷 UUID；<see langword="null"/> 时生成规范字节序的随机 UUID。</para>
    /// </summary>
    public Guid? Uuid { get; init; }
    /// <summary>
    /// Unix timestamp in seconds used for every formatted inode and segment timestamp; <see langword="null"/> uses the current UTC time.
    /// <para>用于格式化写入的所有 inode 与段时间的 Unix 秒时间戳；<see langword="null"/> 使用当前 UTC 时间。</para>
    /// </summary>
    public long? FixedTime { get; init; }
    /// <summary>
    /// When <see langword="true"/>, uses the fixed seeded checkpoint version instead of a random odd value.
    /// <para>为 <see langword="true"/> 时使用固定种子 checkpoint 版本而不是随机奇数值。</para>
    /// </summary>
    public bool FakeSeed { get; init; }
    /// <summary>
    /// Owner user id written to the root, quota and lost+found inodes; the default is 0.
    /// <para>写入 root、quota 与 lost+found inode 的属主用户 id；默认 0。</para>
    /// </summary>
    public uint RootUid { get; init; }
    /// <summary>
    /// Owner group id written to the root, quota and lost+found inodes; the default is 0.
    /// <para>写入 root、quota 与 lost+found inode 的属组 id；默认 0。</para>
    /// </summary>
    public uint RootGid { get; init; }
    /// <summary>
    /// Superblock feature bits; use <see cref="F2fsPlannerFeatures.Parse"/> to parse a comma-separated feature string.
    /// <para>超级块特性位；可用 <see cref="F2fsPlannerFeatures.Parse"/> 解析逗号分隔的特性字符串。</para>
    /// </summary>
    public F2fsPlannerFeature Features { get; init; }
    /// <summary>
    /// Filename encoding written to <c>s_encoding</c> when <see cref="F2fsPlannerFeature.Casefold"/> is set; 0 for none.
    /// <para>启用 <see cref="F2fsPlannerFeature.Casefold"/> 时写入 <c>s_encoding</c> 的文件名编码；0 表示无。</para>
    /// </summary>
    public ushort Encoding { get; init; }
    /// <summary>
    /// Filename encoding flags written to <c>s_encoding_flags</c> when <see cref="F2fsPlannerFeature.Casefold"/> is set.
    /// <para>启用 <see cref="F2fsPlannerFeature.Casefold"/> 时写入 <c>s_encoding_flags</c> 的编码标志。</para>
    /// </summary>
    public ushort EncodingFlags { get; init; }
    /// <summary>
    /// Overprovision percentage; 0 selects the automatic calculation.
    /// <para>过量配置百分比；0 表示自动计算。</para>
    /// </summary>
    public double OverprovisionPercent { get; init; }
    /// <summary>
    /// When <see langword="true"/>, enables the extended node bitmap layout.
    /// <para>为 <see langword="true"/> 时启用扩展节点位图布局。</para>
    /// </summary>
    public bool LargeNatBitmap { get; init; }
    /// <summary>
    /// Whether the checkpoint advertises <c>CP_TRIMMED_FLAG</c>; the default matches the regular-file behavior where trimming succeeds.
    /// <para>checkpoint 是否声明 <c>CP_TRIMMED_FLAG</c>；默认对应普通文件裁剪成功的场景。</para>
    /// </summary>
    public bool Trimmed { get; init; } = true;
    /// <summary>
    /// Bytes written verbatim to both <c>version</c> and <c>init_version</c>, zero-padded to 256 bytes; the default is empty (all zeros).
    /// <para>原样写入 <c>version</c> 与 <c>init_version</c> 的字节，零填充到 256 字节；默认为空（全零）。</para>
    /// </summary>
    /// <remarks>
    /// The planner writes the supplied bytes verbatim and never reads the host environment, so the same inputs stay deterministic.
    /// <para>规划器原样写入传入的字节且不读取宿主环境，因此相同输入保持确定性。</para>
    /// </remarks>
    public string Version { get; init; } = string.Empty;
    /// <summary>
    /// When <see langword="true"/>, applies the Android profile defaults before feature validation: root owner 0:0, NAT bits disabled, and unless the read-only feature is requested, the encrypt, quota, project quota, extra attr and verity features enabled.
    /// <para>为 <see langword="true"/> 时在特性校验前应用 Android 配置档默认值：属主 0:0、禁用 NAT 位；未请求只读特性时启用 encrypt、quota、project quota、extra attr 与 verity。</para>
    /// </summary>
    /// <remarks>
    /// The read-only feature returns early from default derivation, so with <see cref="AndroidDefaults"/> and <see cref="F2fsPlannerFeature.ReadOnly"/> the default feature additions, the casefold/project-id build defaults and the quota-bit derivation are all skipped.
    /// <para>只读特性会使默认推导提前返回，因此同时启用 <see cref="AndroidDefaults"/> 与 <see cref="F2fsPlannerFeature.ReadOnly"/> 时会跳过默认特性追加、casefold/project-id 构建默认值以及 quota 位推导。</para>
    /// </remarks>
    public bool AndroidDefaults { get; init; }
    /// <summary>
    /// When <see langword="true"/>, applies the Android image behavior: only the <c>db</c> hot extension is advertised (<c>hot_ext_count=1</c>), and the unreferenced-dnode cleanup pass is skipped.
    /// <para>为 <see langword="true"/> 时应用 Android 镜像行为：热扩展仅声明 <c>db</c>（<c>hot_ext_count=1</c>），并跳过未引用 dnode 清理。</para>
    /// </summary>
    public bool WithAndroid { get; init; }
    /// <summary>
    /// When <see langword="true"/>, applies the casefold build default: forces <c>s_encoding</c> to UTF-8 and enables the casefold feature unless the Android profile with the read-only feature returns early.
    /// <para>为 <see langword="true"/> 时应用 casefold 构建默认值：强制 <c>s_encoding</c> 为 UTF-8 并启用 casefold 特性；Android 配置档与只读特性组合提前返回时除外。</para>
    /// </summary>
    public bool CasefoldDefaults { get; init; }
    /// <summary>
    /// When <see langword="true"/>, applies the project-id build default: enables quota_ino, project_quota and extra_attr unless the Android profile with the read-only feature returns early.
    /// <para>为 <see langword="true"/> 时应用 project-id 构建默认值：启用 quota_ino、project_quota 与 extra_attr；Android 配置档与只读特性组合提前返回时除外。</para>
    /// </summary>
    public bool ProjectIdDefaults { get; init; }
    /// <summary>
    /// Additional cold file extensions appended after the default cold extension list in the superblock; names
    /// shorter than 8 UTF-8 bytes that do not duplicate an existing entry are stored.
    /// <para>追加到超级块默认冷扩展名列表之后的额外冷文件扩展名；长度小于 8 个 UTF-8 字节且不重复的条目会被写入。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds none. The combined cold and hot list holds at most 64 entries.</value>
    public IReadOnlyList<string>? ColdExtensions { get; init; }
    /// <summary>
    /// Additional hot file extensions appended after the profile's default hot extension list in the superblock; names
    /// shorter than 8 UTF-8 bytes that do not duplicate an existing entry are stored.
    /// <para>追加到超级块中配置档默认热扩展名列表之后的额外热文件扩展名；长度小于 8 个 UTF-8 字节且不重复的条目会被写入。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds none. The combined cold and hot list holds at most 64 entries.</value>
    public IReadOnlyList<string>? HotExtensions { get; init; }
}