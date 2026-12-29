using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Metadata;
using UnifiedErofsInode = UotanStudio.FileSystem.Erofs.Models.Inodes.ErofsInode;
namespace UotanStudio.FileSystem.Erofs;

/// <summary>
/// Builder options controlling the layout, compression, metadata and device tables of a generated EROFS image.
/// <para>控制生成的 EROFS 镜像之布局、压缩、元数据与设备表的打包选项。</para>
/// </summary>
public sealed class ErofsOptions
{
    /// <summary>Logical block size of the image in bytes. <para>镜像的逻辑块大小（字节）。</para></summary>
    /// <value>Defaults to 4096. Option validation accepts powers of two from 512 to 65536; the image planner supports 512 to 4096.
    /// <para>默认 4096。选项校验接受 512 到 65536 之间的 2 的幂，镜像规划器支持 512 到 4096。</para></value>
    public int BlockSize { get; set; } = 4096;

    /// <summary>Whether file data is stored compressed. <para>文件数据是否压缩存储。</para></summary>
    /// <value>Default <see langword="true"/>; <see langword="false"/> keeps files in plain layouts and
    /// skips the compression configuration. <para>默认 <see langword="true"/>；为 <see langword="false"/>
    /// 时文件按明文布局存放并跳过压缩配置。</para></value>
    public bool Compress { get; set; } = true;

    /// <summary>Compression codec declared for the build. <para>本次打包声明的压缩编解码器。</para></summary>
    /// <value>Default <see cref="ErofsCompressionAlgorithm.Lz4"/>; validation rejects values outside the
    /// enum. On a compressed build a codec other than LZ4 makes the build publish the shared incompat bit
    /// that licenses the compression configuration records.
    /// <para>默认 <see cref="ErofsCompressionAlgorithm.Lz4"/>；校验拒绝枚举之外的值。压缩构建中非 LZ4 的
    /// 编解码器会让本次构建发布许可压缩配置记录的共用 incompat 位。</para></value>
    public ErofsCompressionAlgorithm Algorithm { get; set; } = ErofsCompressionAlgorithm.Lz4;

    /// <summary>Requested compression effort. <para>请求的压缩强度。</para></summary>
    /// <value>Interpreted per codec: plain LZ4 ignores it (the fast searcher always runs at acceleration 1), LZ4HC
    /// uses 0..12 and maps a negative value to its default 9, MicroLZMA uses 0..9 plus 100..109 for extreme presets
    /// and maps a negative value to preset 6, DEFLATE uses 0..9 and maps a negative value to level 1, and Zstandard
    /// accepts up to 22 while any negative value selects the engine's fast strategy. A value above the codec's
    /// ceiling fails validation.
    /// <para>按编解码器解释：纯 LZ4 忽略它（快速搜索器恒以加速度 1 运行）；LZ4HC 取 0..12，负值映射为默认 9；
    /// MicroLZMA 取 0..9，100..109 为 extreme 预设，负值映射为预设 6；DEFLATE 取 0..9，负值映射为等级 1；
    /// Zstandard 接受至 22，任意负值选择引擎快速策略。超过编解码器上限的取值校验失败。</para></value>
    public int CompressionLevel { get; set; } = 1;

    /// <summary>The maximum physical compressed cluster (pcluster) size in bytes; zero selects the default.
    /// <para>最大物理压缩簇（pcluster）字节数；0 表示使用默认值。</para>
    /// </summary>
    /// <value>0 selects the builder default, which is <see cref="BlockSize"/> (one logical block per
    /// pcluster); validation requires a block-aligned value
    /// between <see cref="BlockSize"/> and <c>ErofsCompression.MaxPclusterSize</c>. A value above
    /// <see cref="BlockSize"/> makes the build publish the shared incompat bit that licenses multi-block
    /// pclusters.
    /// <para>0 表示使用打包器默认值，即 <see cref="BlockSize"/>（每个 pcluster 一个逻辑块）；校验要求其为
    /// <see cref="BlockSize"/> 到
    /// <c>ErofsCompression.MaxPclusterSize</c> 之间且按块对齐的数值。压缩构建中大于 <see cref="BlockSize"/> 的
    /// 取值会让本次构建发布许可跨多块 pcluster 的共用 incompat 位。</para></value>
    public int MaxPclusterSize { get; set; }

    /// <summary>Largest pcluster the EROFS compressed format can name, and the ceiling
    /// <see cref="MaxPclusterSize"/> accepts. A caller that wants the densest modern layout asks for this.
    /// <para>EROFS 压缩格式能够表明的最大 pcluster，也是 <see cref="MaxPclusterSize"/> 接受的上限。
    /// 需要最紧密的现代布局的调用方就索取该值。</para>
    /// </summary>
    public const int MaximumPclusterSize = ErofsCompression.MaxPclusterSize;

    /// <summary>Compression-configuration dictionary size in bytes for the codecs that carry one, or zero to
    /// take the codec default.
    /// <para>携带字典字段的编解码器的压缩配置字典大小（字节）；0 表示采用编解码器默认值。</para></summary>
    /// <value>Zero (the default) makes MicroLZMA take <c>min(8 MiB, pclusterblks_max &lt;&lt; 2)</c> with a 32 KiB
    /// floor, Zstandard take <c>min(1 MiB, pclusterblks_max &lt;&lt; 3)</c> rounded down to a power of two, and
    /// DEFLATE take its fixed 32 KiB window (its configuration record has no dictionary field). A positive
    /// MicroLZMA value must be 4096..8 MiB, a positive Zstandard value a power of two of 1024..1 MiB, and the
    /// DEFLATE value either 0 or its fixed 32768-byte window (the built-in DEFLATE engine always encodes that window,
    /// so a smaller record would understate the distances frames may use). LZ4 ignores it.
    /// <para>0（默认）使 MicroLZMA 取 <c>min(8 MiB, pclusterblks_max &lt;&lt; 2)</c> 且下限 32 KiB，Zstandard 取
    /// <c>min(1 MiB, pclusterblks_max &lt;&lt; 3)</c> 并向下取 2 的幂，DEFLATE 取固定 32 KiB 窗口（其配置记录无字典字段）。
    /// 正的 MicroLZMA 值须为 4096..8 MiB，正的 Zstandard 值须为 1024..1 MiB 的 2 的幂，DEFLATE 值须为 0 或其固定的
    /// 32768 字节窗口（内置 DEFLATE 引擎总是编码该窗口，记录更小的值会低估帧可能引用的距离）。LZ4 忽略该值。</para></value>
    public int DictionarySize { get; set; }

    /// <summary>Gets or sets the DEFLATE window bits or Zstandard window log for validation.
    /// <para>获取或设置用于范围校验的 DEFLATE 窗口位数或 Zstandard 窗口对数。</para></summary>
    /// <value>Zero or a value in the range 8–15 for DEFLATE or 10–20 for Zstandard. The planner does not store this option in the image.
    /// <para>可设为零；非零时 DEFLATE 取 8–15，Zstandard 取 10–20。规划器不将此选项写入镜像。</para></value>
    public int WindowBits { get; set; }

    /// <summary>LZ4 maximum match distance; zero denotes the 65535-byte default.
    /// <para>LZ4 最大匹配距离；0 表示默认的 65535 字节。</para></summary>
    /// <value>When set, the LZ4 planner caps each pcluster's match distance and input span to this
    /// distance. <para>设置后，LZ4 规划器把每个 pcluster 的匹配距离与输入跨度限制到该距离。</para></value>
    public ushort Lz4MaxDistance { get; set; }

    /// <summary>
    /// Selects the LZ4HC encoder without changing the on-disk LZ4 algorithm. Levels 10 through 12 use optimal parsing.
    /// <para>选择 LZ4HC 编码器，磁盘算法仍为 LZ4。等级 10 至 12 使用最优解析。</para>
    /// </summary>
    /// <value>Off by default; when on, LZ4 payloads go through the LZ4HC encoder and
    /// <see cref="CompressionLevel"/> selects its search depth.
    /// <para>默认关闭；开启后 LZ4 数据经 LZ4HC 编码器处理，由 <see cref="CompressionLevel"/>
    /// 决定其搜索深度。</para></value>
    public bool Lz4HighCompression { get; set; }

    /// <summary>Selects the raw DEFLATE encoder without changing the on-disk algorithm identifier.
    /// <para>选择原始 DEFLATE 流的编码器，不改变磁盘算法标识。</para></summary>
    /// <value>Defaults to <see cref="ErofsDeflateEncoder.Kite"/>. The other two values share the stream encoder.
    /// <para>默认使用 <see cref="ErofsDeflateEncoder.Kite"/>。其余两个值使用同一个流式编码器。</para></value>
    public ErofsDeflateEncoder DeflateEncoder { get; set; } = ErofsDeflateEncoder.Kite;

    /// <summary>Optional second on-disk compression algorithm, which turns the image into the two-algorithm form.
    /// <para>可选的第二种磁盘压缩算法，它把镜像变成双算法形态。</para></summary>
    /// <value><see langword="null"/> (the default) keeps a single-algorithm image. When set, it must differ from
    /// <see cref="Algorithm"/> and requires <see cref="Compress"/>: every compressed extent is encoded with both
    /// codecs and the better encoding wins, rows of the secondary codec are written as <c>HEAD2</c>, and the
    /// superblock declares both algorithm bits plus the <c>compr_head2</c> bit and both configuration records.
    /// Inline tails, the packed inode and the metadata-box container always use the primary codec. Encoded-frame
    /// deduplication and <see cref="Dedup"/> / <see cref="ErofsDedupeMode.Pcluster"/> are refused with this option.
    /// <para><see langword="null"/>（默认）保持单算法镜像。设置时须与 <see cref="Algorithm"/> 不同且要求
    /// <see cref="Compress"/>：每个压缩 extent 用两种编解码器各编码一次并取更优结果，次编解码器的行写成
    /// <c>HEAD2</c>，超级块同时声明两个算法位、<c>compr_head2</c> 位与两套配置记录。内联尾部、packed inode 与
    /// 元数据盒容器始终使用主编解码器。该选项与编码帧去重以及 <see cref="Dedup"/> /
    /// <see cref="ErofsDedupeMode.Pcluster"/> 互斥。</para></value>
    public ErofsCompressionAlgorithm? SecondaryAlgorithm { get; set; }

    /// <summary>Level applied to <see cref="SecondaryAlgorithm"/>, or <see langword="null"/> to reuse
    /// <see cref="CompressionLevel"/>.
    /// <para>应用于 <see cref="SecondaryAlgorithm"/> 的等级；为 <see langword="null"/> 时复用
    /// <see cref="CompressionLevel"/>。</para></summary>
    /// <value>Validated against the secondary codec's own range, exactly as the primary level is.
    /// <para>按次编解码器自身的范围校验，规则与主等级相同。</para></value>
    public int? SecondaryCompressionLevel { get; set; }

    /// <summary>Whether the secondary LZ4 selection uses the HC searcher.
    /// <para>次 LZ4 选择是否使用 HC 搜索器。</para></summary>
    /// <value>Ignored unless <see cref="SecondaryAlgorithm"/> is LZ4.
    /// <para>仅当 <see cref="SecondaryAlgorithm"/> 为 LZ4 时生效。</para></value>
    public bool SecondaryLz4HighCompression { get; set; }

    /// <summary>Dictionary size for <see cref="SecondaryAlgorithm"/>, or <see langword="null"/> for the codec
    /// default resolved the same way <see cref="DictionarySize"/> is.
    /// <para><see cref="SecondaryAlgorithm"/> 的字典大小；为 <see langword="null"/> 时按与
    /// <see cref="DictionarySize"/> 相同的方式取编解码器默认值。</para></summary>
    /// <value>Validated against the secondary codec's own range.
    /// <para>按次编解码器自身的范围校验。</para></value>
    public int? SecondaryDictionarySize { get; set; }

    /// <summary>Explicit DEFLATE window bits or Zstandard window log for <see cref="SecondaryAlgorithm"/>, or
    /// <see langword="null"/> to derive it like <see cref="WindowBits"/>.
    /// <para><see cref="SecondaryAlgorithm"/> 的显式 DEFLATE 窗口位数或 Zstandard 窗口对数；为
    /// <see langword="null"/> 时按与 <see cref="WindowBits"/> 相同的方式推导。</para></summary>
    /// <value>Validated against the secondary codec's own range.
    /// <para>按次编解码器自身的范围校验。</para></value>
    public int? SecondaryWindowBits { get; set; }

    internal bool HasSecondaryAlgorithm => SecondaryAlgorithm is not null;

    /// <summary>Optional source epoch and nanoseconds used by compact inodes.
    /// <para>紧凑 inode 使用的可选源纪元时间戳与纳秒。</para></summary>
    /// <value><see langword="null"/> writes the current UTC wall-clock seconds at build time;
    /// otherwise the supplied Unix epoch seconds. <para>为 <see langword="null"/> 时写入构建时刻的
    /// UTC Unix 秒；否则写入给定的纪元秒。</para></value>
    public ulong? BuildTime { get; set; }

    /// <summary>Nanoseconds associated with the filesystem epoch.
    /// <para>与文件系统纪元时间戳关联的纳秒。</para></summary>
    /// <value>Validation requires below 1 000 000 000. <para>校验要求小于 1 000 000 000。</para></value>
    public uint BuildTimeNanoseconds { get; set; }

    /// <summary>Build time offset from the epoch in the current EROFS superblock layout.
    /// <para>按当前 EROFS 超级块布局记录的相对纪元构建时间偏移。</para></summary>
    /// <value>Written to the superblock build-time field; during rebuilds it is seeded from the
    /// source superblock. <para>写入超级块的构建时间字段；重建时以源超级块的值作种子。</para></value>
    public uint BuildTimeOffset { get; set; }

    /// <summary>Whether to write the superblock checksum feature.
    /// <para>是否写入超级块校验和特性。</para></summary>
    /// <value>On by default; the parser re-computes CRC32c over the superblock window and rejects a
    /// mismatch. <para>默认开启；解析器会对超级块窗口重新计算 CRC32c，不匹配即拒绝。</para></value>
    public bool SuperblockChecksum { get; set; } = true;

    internal Dictionary<ulong, UnifiedErofsInode>? SourceInodes { get; set; }
    internal Dictionary<string, UnifiedErofsInode>? SourceInodesByPath { get; set; }
    internal Dictionary<ErofsCompressionAlgorithm, ErofsOptions>? SourceCompressionOptions { get; set; }
    internal bool SourceMtimeFeature { get; set; }
    internal bool SourceXattrFilterFeature { get; set; }
    internal bool SourceSharedEaInMetabox { get; set; }
    internal bool SourceMetaboxCompressed { get; set; }
    internal ErofsCompressionAlgorithm? SourceMetaboxAlgorithm { get; set; }
    internal bool MetaboxContainerCompressed
        => SourceInodes is { Count: > 0 }
            && Metabox
            && Compress
            && SourceMetaboxAlgorithm is { } algorithm
            && (SourceCompressionOptions is { } records
                ? records.ContainsKey(algorithm)
                : algorithm == Algorithm);
    internal uint SourceMetaBlkAddr { get; set; }
    internal byte? SourceSbExtSlots { get; set; }
    internal byte? SourceDirBlkBits { get; set; }
    internal IReadOnlyList<(byte BaseIndex, string Infix)>? SourceXattrPrefixes { get; set; }

    /// <summary>
    /// Packs repeated extended-attribute sets into one shared area that inodes reference by id, the layout
    /// the <c>ishare_xattrs</c> compat bit advertises. Only repeated sets are worth sharing, so nodes whose
    /// xattrs are identical collapse onto one slot and each of their ibodies then carries just the
    /// 12-byte header plus that slot id.
    /// <para>把重复的扩展属性集合打包进一个由各 inode 按 id 引用的共享区，即 <c>ishare_xattrs</c> compat 位
    /// 所声明的布局。只有重复集合才值得共享，因此 xattr 相同的节点合并到同一槽位，它们的 ibody 随后只携带
    /// 12 字节头与该槽位 id。</para>
    /// </summary>
    /// <value><see langword="true"/> when identical xattr sets are shared; the default is
    /// <see langword="false"/>, which leaves every inode's xattrs inline.
    /// <para>共享相同 xattr 集合时为 <see langword="true"/>；默认 <see langword="false"/>，此时每个 inode 的
    /// xattr 保持内联。</para></value>
    public bool IshareXattrs { get; set; }

    /// <summary>
    /// Long-prefix name under which each file inode records a SHA-256 fingerprint of its content. Setting it registers the name as a long prefix, publishes ishare_xattrs with the prefix id naming that record, and gives every regular file an attribute whose value is "sha256:" followed by the 32-byte digest.
    /// <para>各文件 inode 记录其内容 SHA-256 指纹所用的长前缀名。设置它会把该名称注册为长前缀、发布 ishare_xattrs 并以该前缀的 id 指向该记录，同时为每个常规文件写入名为该文本、值为 "sha256:" 加 32 字节摘要的属性。</para>
    /// </summary>
    /// <value>The attribute name, or <see langword="null"/> to record no fingerprints.
    /// <para>属性名；为 <see langword="null"/> 时不记录指纹。</para></value>
    public string? IshareXattrPrefix { get; set; }

    /// <summary>
    /// Long extended-attribute name prefixes compressed out of repeated xattr names. Each entry registers a long prefix, so a name carrying it stores only its remainder; unlike <see cref="IshareXattrPrefix"/> this records no fingerprints and publishes no ishare bit.
    /// <para>用于压缩重复 xattr 名称的长属性名前缀。每项注册一个长前缀，带该前缀的名称只存储其后缀部分；与 <see cref="IshareXattrPrefix"/> 不同，此处不记录 inode 指纹，也不发布 ishare 位。</para>
    /// </summary>
    /// <value><see langword="null"/> or an empty list compresses nothing. Each entry must be non-whitespace
    /// and at most 255 bytes, and the list holds at most 128 entries, each limit mirroring the on-disk
    /// prefix table. <para>为 <see langword="null"/> 或空列表时不压缩任何名称。每项须非空白且不超过 255
    /// 字节，列表至多 128 项；这些上限与磁盘上的前缀表一致。</para></value>
    public IReadOnlyList<string>? XattrNamePrefixes { get; set; }

    /// <summary>
    /// Image-relative paths to omit from the built image. An entry excludes that exact path and, when it names a directory, every entry beneath it; matching uses the /-separated image path. Excluded entries are dropped during collection, before ownership and xattr tables are applied.
    /// <para>从构建镜像中排除的镜像相对路径。某项排除该路径本身，若其指向目录则包含其下所有条目；匹配基于以 / 分隔的镜像路径。被排除条目在收集阶段即被丢弃，早于所有权与 xattr 表的施加。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty excludes nothing. An empty or whitespace entry fails validation
    /// rather than silently matching everything. <para>为 <see langword="null"/> 或空时不排除任何内容。空或仅空白的
    /// 条目会校验失败，而不会静默匹配一切。</para></value>
    public IReadOnlyList<string>? ExcludePaths { get; set; }

    /// <summary>
    /// Regular expressions matched against image-relative paths to omit from the built image; a match at any position excludes the entry. An invalid pattern fails validation of the whole options set instead of being ignored, so a typo cannot silently widen the image.
    /// <para>用于从构建镜像中排除条目的正则表达式，匹配镜像相对路径，任意位置命中即排除该条目。无效模式会导致整套选项校验失败而非被忽略，拼写错误不会静默放大镜像。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty excludes nothing.
    /// <para>为 <see langword="null"/> 或空时不排除任何内容。</para></value>
    public IReadOnlyList<string>? ExcludeRegexes { get; set; }

    /// <summary>
    /// Image-relative paths that keep an entry and its descendants in the built image. When any include rule is
    /// present, an entry survives only when it matches an include rule, lies beneath one, or is an ancestor needed to
    /// reach a kept entry; exclude rules still remove entries after this filter.
    /// <para>让条目及其后代保留在构建镜像中的镜像内相对路径。存在任一包含规则时，条目只有在命中包含规则、位于其下，
    /// 或是到达保留条目所必需的祖先时才保留；排除规则仍在该过滤之后移除条目。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty includes every entry that exclusions leave; an empty or whitespace
    /// entry fails validation. <para>为 <see langword="null"/> 或空时包含排除后留下的所有条目；空或仅空白条目校验失败。</para></value>
    public IReadOnlyList<string>? IncludePaths { get; set; }

    /// <summary>
    /// Regular expressions matched against image-relative paths to keep entries in the built image. With at least one
    /// include rule present, exclusions are applied first and the include rules then prune the remaining tree while
    /// preserving ancestor directories; an invalid pattern fails validation.
    /// <para>用于在构建镜像中保留条目的正则表达式，匹配镜像内相对路径。存在任一包含规则时先应用排除规则，再由包含规则
    /// 裁剪剩余目录树并保留祖先目录；无效模式校验失败。</para>
    /// </summary>
    /// <value><see langword="null"/> or empty adds no include rule.
    /// <para>为 <see langword="null"/> 或空时不添加包含规则。</para></value>
    public IReadOnlyList<string>? IncludeRegexes { get; set; }

    /// <summary>
    /// Forces this uid on every inode after the scanned and fs_config-derived ownership.
    /// <para>在扫描与 fs_config 推导出的属主之后，把该 uid 强制应用到每个 inode。</para>
    /// </summary>
    /// <value><see langword="null"/> keeps each inode's own uid.
    /// <para>为 <see langword="null"/> 时保留各 inode 自身的 uid。</para></value>
    public uint? ForceUid { get; set; }

    /// <summary>
    /// Forces this gid on every inode after the scanned and fs_config-derived ownership.
    /// <para>在扫描与 fs_config 推导出的属主之后，把该 gid 强制应用到每个 inode。</para>
    /// </summary>
    /// <value><see langword="null"/> keeps each inode's own gid.
    /// <para>为 <see langword="null"/> 时保留各 inode 自身的 gid。</para></value>
    public uint? ForceGid { get; set; }

    /// <summary>
    /// Rewrites every inode to uid 0 and gid 0, which is what makes a tree extracted by a non-root user
    /// reproducible.
    /// <para>把每个 inode 重写为 uid 0 与 gid 0，这正是让非 root 用户解出的目录树可复现的手段。</para>
    /// </summary>
    /// <value>Off by default. A set <see cref="ForceUid"/> or <see cref="ForceGid"/> is applied after this
    /// switch, so an explicit single-id override still wins.
    /// <para>默认关闭。已设置的 <see cref="ForceUid"/> 或 <see cref="ForceGid"/> 在本开关之后应用，因此显式的
    /// 单一 id 覆盖仍然优先。</para></value>
    public bool AllRoot { get; set; }

    /// <summary>
    /// Adds this offset to every inode's uid after the other ownership steps.
    /// <para>在其他属主步骤之后给每个 inode 的 uid 加上该偏移。</para>
    /// </summary>
    /// <value>Zero leaves every uid as computed. A negative offset is applied with wraparound onto
    /// <see cref="uint"/> bounds so the stored 32-bit field is always in range.
    /// <para>为零时不改动任何 uid。负偏移按 <see cref="uint"/> 边界回绕应用，使落盘的 32 位字段始终在范围内。</para></value>
    public long UidOffset { get; set; }

    /// <summary>
    /// Adds this offset to every inode's gid after the other ownership steps.
    /// <para>在其他属主步骤之后给每个 inode 的 gid 加上该偏移。</para>
    /// </summary>
    /// <value>Zero leaves every gid as computed. A negative offset is applied with wraparound onto
    /// <see cref="uint"/> bounds so the stored 32-bit field is always in range.
    /// <para>为零时不改动任何 gid。负偏移按 <see cref="uint"/> 边界回绕应用，使落盘的 32 位字段始终在范围内。</para></value>
    public long GidOffset { get; set; }

    /// <summary>
    /// Writes the per-inode xattr name filter into <c>h_name_filter</c>. Each inode's header carries a
    /// 32-bit word in which a raised bit means the hashed attribute name is definitely absent, so lookups
    /// can be skipped; the compat <c>xattr_filter</c> bit is published only when at least one inode's word
    /// is non-zero.
    /// <para>把逐 inode 的 xattr 名称过滤器写入 <c>h_name_filter</c>。每个 inode 头部携带一个 32 位字，
    /// 其中置起的位表示被哈希的属性名一定不存在，据此可跳过查找；仅当至少一个 inode 的字非零时才发布
    /// compat <c>xattr_filter</c> 位。</para>
    /// </summary>
    /// <value><see langword="true"/> to compute and write the filter; the default is
    /// <see langword="false"/>, which leaves every header word zero.
    /// <para>计算并写出过滤器时为 <see langword="true"/>；默认 <see langword="false"/>，此时所有头部字保持
    /// 为零。</para></value>
    public bool XattrNameFilter { get; set; } = true;

    /// <summary>Reference count above which an extended attribute is stored once in the shared area instead of inline.
    /// <para>属性被存进共享区而不是内联所需的引用计数阈值。</para></summary>
    /// <value><c>2</c> is the default and means an attribute repeated more than twice is shared; a negative
    /// value disables extended attributes for the whole build.
    /// <para><c>2</c> 是默认值，表示出现超过两次的属性会被共享；负值为整次构建关闭扩展属性。
    /// </para></value>
    public int InlineXattrTolerance { get; set; } = 2;

    /// <summary>Whether extended attributes are skipped for the whole build.
    /// <para>是否在整次构建中跳过扩展属性。</para></summary>
    /// <value>When set, neither the host attributes nor <see cref="FileXattrs"/> reach the image.
    /// <para>置位后宿主属性与 <see cref="FileXattrs"/> 都不会进入镜像。</para></value>
    public bool DisableExtendedAttributes { get; set; }

    /// <summary>Whether hard-linked paths in the source become separate inodes instead of sharing one inode.
    /// <para>源中的硬链接路径是否成为独立 inode，而不是共享一个 inode。</para></summary>
    /// <value>Off by default; when on, every path carries its own inode and link count. A source manifest
    /// hard-link group is likewise not merged. <para>默认关闭；开启后每个路径拥有自己的 inode 与链接计数。源清单中的
    /// 硬链接分组同样不再合并。</para></value>
    public bool HardDereference { get; set; }

    /// <summary>Whether whiteout entries are removed from the image and overlay metadata attributes are stripped from
    /// every inode.
    /// <para>是否从镜像中移除 whiteout 条目，并从每个 inode 去掉 overlay 元数据属性。</para></summary>
    /// <value>Off by default; when on, whiteout entries are dropped instead of published, the directory that carried
    /// them gets no origin attribute, and the <c>trusted.overlay.opaque</c>, <c>trusted.overlay.origin</c> and
    /// <c>trusted.overlay.impure</c> attributes are removed. <para>默认关闭；开启后 whiteout 条目被丢弃而不是发布，
    /// 承载它们的目录不写 origin 属性，并移除 <c>trusted.overlay.opaque</c>、<c>trusted.overlay.origin</c> 与
    /// <c>trusted.overlay.impure</c> 属性。</para></value>
    public bool StripOverlayMetadata { get; set; }

    /// <summary>Whether names beginning with <c>.wh.</c> are interpreted as whiteout entries when a tar archive or an
    /// incremental overlay directory is read. <para>读取 tar 归档或增量覆盖目录时，是否把以 <c>.wh.</c> 开头的名称
    /// 解释为 whiteout 条目。</para></summary>
    /// <value>Off by default; when on, a <c>.wh.</c> prefixed entry becomes a whiteout for the name that follows the prefix
    /// and <c>.wh..wh..opq</c> marks the parent directory opaque. Ignored by a plain directory build.
    /// <para>默认关闭；开启后 <c>.wh.&lt;name&gt;</c> 成为针对该名称的 whiteout，<c>.wh..wh..opq</c> 把父目录标记为不透明。
    /// 普通目录构建忽略该选项。</para></value>
    public bool AufsWhiteouts { get; set; }

    /// <summary>Whether compressed inodes use the full 8-byte index rows instead of the compact 4-byte ones.
    /// <para>压缩 inode 是否使用 8 字节完整索引行而不是 4 字节紧凑行。</para></summary>
    /// <value>Off by default: the writer picks the compact form unless deduplication, a wide logical cluster or this
    /// switch asks otherwise.
    /// <para>默认关闭：除非启用去重、逻辑簇过宽或本开关要求，索引一律取紧凑形态。
    /// </para></value>
    public bool UseLegacyCompressionIndexes { get; set; }

    /// <summary>Whether the image declares the 48-bit layout. <para>镜像是否声明 48 位布局。</para></summary>
    /// <value>Off by default. Setting it splits the pinned build time into an epoch plus a remainder and lets the
    /// planner choose the wide root nid and extent index forms. The builder also promotes the build automatically
    /// when the source payload alone exhausts the 32-bit block address space or a metadata-box root requires it.
    /// <para>默认关闭。置位后会把固定的构建时间拆成纪元加余数，并让规划器选用宽根 nid 与 extent 索引形态。
    /// 当源负载单独耗尽 32 位块地址空间，或元数据盒根需要时，打包器也会自动提升为 48 位布局。</para></value>
    public bool Use48BitLayout { get; set; }

    /// <summary>Whether directory contents are compressed too.
    /// <para>目录内容是否也压缩。</para></summary>
    /// <value>Off by default. Requires <see cref="Compress"/>; each directory's payload is packed into the packed
    /// inode. <para>默认关闭。需要同时开启 <see cref="Compress"/>；每个目录的负载会打进 packed inode。</para></value>
    public bool CompressDirectories { get; set; }

    internal IReadOnlyList<ErofsSourceDevice>? SourceDeviceTable { get; set; }

    /// <summary>
    /// Token observed throughout image construction, including node collection, compression planning and data writes.
    /// <para>贯穿镜像构建全程（节点收集、压缩规划与数据写出）监视的取消令牌。</para>
    /// </summary>
    /// <value>The default (none) token makes a build non-cancellable; cancellation surfaces as
    /// <see cref="OperationCanceledException"/> and the destination file is not replaced.
    /// <para>默认（无）令牌使构建不可取消；取消时抛出 <see cref="OperationCanceledException"/>，目标文件不会被替换。</para></value>
    public CancellationToken CancellationToken { get; set; }

    internal bool OptimizeCompression { get; set; }

    /// <summary>Chunk size in bytes for chunk-based output.
    /// <para>chunk-based 输出的 chunk 大小（字节）。</para></summary>
    /// <value>Zero (the default) keeps the layout derived from the source inode's recorded chunk bits; a
    /// positive value must be a power of two no smaller than <see cref="BlockSize"/>.
    /// <para>零（默认）保持由源 inode 记录的 chunk 位数推导的布局；正值必须是不小于
    /// <see cref="BlockSize"/> 的 2 的幂。</para></value>
    public int ChunkSize { get; set; }

    /// <summary>Zero-based indices of the filesystem's extra devices that receive chunk data.
    /// <para>接收 chunk 数据的额外设备的下标（从 0 起）。</para></summary>
    /// <value><see langword="null"/> or an empty list keeps every chunk on the primary image. Each entry must
    /// index a declared <see cref="ExtraDeviceCount"/> slot.
    /// <para>为 <see langword="null"/> 或空列表时所有 chunk 都放在主镜像上；每项必须指向已声明的
    /// <see cref="ExtraDeviceCount"/> 槽位。</para></value>
    public IReadOnlyList<int>? BlobDeviceIds { get; set; }

    /// <summary>Path the blob device file is written to when the image stores chunk data outside the primary
    /// device. <para>当镜像把 chunk 数据存到主设备之外时，blob 设备文件的输出路径。</para></summary>
    /// <value>Required when <see cref="ChunkSize"/> is positive and chunk data must leave the image; without it the
    /// planner refuses the build instead of silently keeping the data inline.
    /// <para><see cref="ChunkSize"/> 为正且 chunk 数据必须离开镜像时必需；缺失时规划器拒绝构建，而不是静默把数据留在
    /// 镜像里。</para></value>
    public string? BlobDevicePath { get; set; }

    /// <summary>Output paths of the blob device files, one per <see cref="BlobDeviceIds"/> entry in the same order.
    /// <para>blob 设备文件的输出路径，按 <see cref="BlobDeviceIds"/> 的顺序每项一个。</para></summary>
    /// <value>Required when <see cref="BlobDeviceIds"/> names more than one device; when it names exactly one device this
    /// list may supply the path instead of <see cref="BlobDevicePath"/>. The paths must be distinct. Chunks are
    /// assigned to the named devices in rotation as they are written.
    /// <para><see cref="BlobDeviceIds"/> 指名多于一个设备时必需；只指名一个设备时可用本列表代替
    /// <see cref="BlobDevicePath"/> 提供路径。各路径必须互不相同。chunk 按写入顺序轮流分配到这些设备。</para></value>
    public IReadOnlyList<string>? BlobDevicePaths { get; set; }

    /// <summary>Block multiple every data block address is aligned to. <para>每个数据块地址对齐到的块倍数。</para></summary>
    /// <value>Zero or one disables alignment; a positive value rounds each allocated data block address up to a
    /// multiple of that many filesystem blocks. When <see cref="ChunkSize"/> is set to a chunk smaller than this
    /// multiple, alignment is ignored and a build warning is recorded.
    /// <para>零或一关闭对齐；正值把每个已分配数据块地址向上取整到该数量的文件系统块倍数。当 <see cref="ChunkSize"/>
    /// 所指 chunk 小于该块倍数时忽略对齐并记录一条构建警告。</para></value>
    public int DataUnit { get; set; }

    /// <summary>Block multiple the primary device size is rounded up to. <para>主设备大小向上取整到的块倍数。</para></summary>
    /// <value>Zero or one leaves the size at the last allocated block; a positive value is rounded up to a power of
    /// two and the published block count becomes a multiple of it. <para>零或一使大小止于最后一个已分配块；正值向上取整到
    /// 2 的幂，发布的块数成为其倍数。</para></value>
    public uint FileSystemAlignBlocks { get; set; }

    /// <summary>Inode record width to force.
    /// <para>强制使用的 inode 记录宽度。</para></summary>
    /// <value><see cref="ErofsInodeFormat.Auto"/> keeps the builder's existing size-driven choice.
    /// <para><see cref="ErofsInodeFormat.Auto"/> 保持打包器当前的按尺寸选择行为。</para></value>
    public ErofsInodeFormat InodeFormat { get; set; }

    /// <summary>Chunk index layout to force.
    /// <para>强制使用的 chunk 索引布局。</para></summary>
    /// <value><see cref="ErofsChunkIndexKind.Auto"/> keeps the existing address-range-driven choice.
    /// <para><see cref="ErofsChunkIndexKind.Auto"/> 保持当前的按地址范围选择行为。</para></value>
    public ErofsChunkIndexKind ChunkIndexKind { get; set; }

    /// <summary>Per-path compression hints.
    /// <para>按路径的压缩提示。</para></summary>
    /// <value><see langword="null"/> or an empty list applies the global algorithm everywhere. Each entry is
    /// one rule line; matching uses the hints-file glob semantics, not a regular
    /// expression. <para>为 <see langword="null"/> 或空列表时所有路径都用全局算法；每项为一行规则，按提示文件的
    /// glob 语义匹配，不使用正则。</para></value>
    public IReadOnlyList<string>? CompressHints { get; set; }

    /// <summary>Selects what the dedupe pass compares.
    /// <para>选择去重阶段比较的对象。</para></summary>
    /// <value>Defaults to <see cref="ErofsDedupeMode.WholeFile"/>, which runs encoded-pcluster deduplication when
    /// <see cref="Dedup"/> is set; <c>Pcluster</c> runs the same encoded-pcluster pass on its own without
    /// requiring <see cref="Dedup"/>. Both modes compare encoded pclusters.
    /// <para>默认 <see cref="ErofsDedupeMode.WholeFile"/>，在 <see cref="Dedup"/> 置位时执行编码后 pcluster 去重；
    /// <c>Pcluster</c> 独立执行同一编码后 pcluster 去重阶段，不要求 <see cref="Dedup"/>。两种模式都比较编码后的
    /// pcluster。</para></value>
    public ErofsDedupeMode DedupeMode { get; set; }

    /// <summary>
    /// Declares the <c>s_feature_compat</c> and <c>s_feature_incompat</c> words. Explicit words are preserved verbatim; automatic values follow the layout.
    /// <para>声明 <c>s_feature_compat</c> 和 <c>s_feature_incompat</c> 特性字。显式值按原样保留，自动值根据布局推导。</para>
    /// </summary>
    /// <value>Defaults to <see cref="ErofsFeatureSet.Auto"/>. After validation an authoritative
    /// declaration carries the declared words unchanged, while a purely derived one stays
    /// <see cref="ErofsFeatureSet.Auto"/>.
    /// <para>默认 <see cref="ErofsFeatureSet.Auto"/>。校验后具备权威的声明原样携带其特性字，
    /// 纯推导式声明则保持 <see cref="ErofsFeatureSet.Auto"/>。</para></value>
    /// <remarks>Feature completeness is judged by the planner while it assembles the image: a declared bit the planned
    /// layout does not need, or a needed bit the declaration hides, is refused there with a negative status; there is
    /// no separate option-level gate.
    /// <para>特性完整性由规划器在装配镜像期间判定：布局不需要的声明位、或声明隐藏了布局需要的位，都会在那里以负状态
    /// 拒绝；没有独立的选项级门禁。</para></remarks>
    public ErofsFeatureSet Features { get; set; } = ErofsFeatureSet.Auto;

    /// <summary>
    /// Selects the dot-omitted dimension, the
    /// <see cref="UnifiedErofsInode.AdviseBitNlinkOneOrDotOmitted"/> inode advise bit. It has no superblock
    /// feature bit of its own, so it is declared beside <see cref="Features"/> rather than inside it.
    /// <para>选择省略点项维度，即
    /// <see cref="UnifiedErofsInode.AdviseBitNlinkOneOrDotOmitted"/> inode advise 位。该维度没有自有的超级块
    /// 特性位，因此与 <see cref="Features"/> 并列声明而非包含其中。</para>
    /// </summary>
    /// <value>Defaults to <see cref="ErofsTriStateFeature.Auto"/>, which validation resolves to
    /// <see cref="ErofsTriStateFeature.Enabled"/>. The bit is an inode advise rather than a superblock feature, so
    /// the planner writes it on the records its planned layout gives it to.
    /// <para>默认 <see cref="ErofsTriStateFeature.Auto"/>，校验将其解析为
    /// <see cref="ErofsTriStateFeature.Enabled"/>。该位是 inode advise 而非超级块特性，因此规划器按自己规划的布局
    /// 写到对应记录上。</para></value>
    public ErofsTriStateFeature DotOmitted { get; set; } = ErofsTriStateFeature.Auto;

    internal bool FeaturesAuthoritative { get; set; }

    internal uint DroppedCompatBits { get; set; }

    internal uint AddedIncompatBits { get; set; }

    internal uint DroppedIncompatBits { get; set; }

    /// <summary>Optional filesystem UUID; extracted images retain their original identity.
    /// <para>可选的文件系统 UUID；解包镜像可保留其原始标识。</para></summary>
    /// <value>Only a 16-byte array is written; <see langword="null"/> or another length makes the
    /// builder generate a fresh GUID. <para>仅 16 字节数组会被写入；为 <see langword="null"/>
    /// 或其他长度时由打包器生成新的 GUID。</para></value>
    public byte[]? Uuid { get; set; }

    /// <summary>Volume label written to the superblock. <para>写入超级块的卷标签。</para></summary>
    /// <value>Default <c>"erofs"</c>; an empty value is refilled with <c>"erofs"</c> during validation
    /// unless a filesystem rebuild plan is active. <para>默认 <c>"erofs"</c>；校验时空值会被重填为
    /// <c>"erofs"</c>，除非当前存在文件系统重建计划。</para></value>
    public string VolumeName { get; set; } = string.Empty;

    /// <summary>Extended attributes injected per in-image path during the build.
    /// <para>打包时按镜像内路径注入的扩展属性。</para></summary>
    /// <value>Keys are '/'-separated image paths. The planner feeds the lists into the shared-xattr census, so a
    /// frequently repeated attribute becomes a shared entry and only the rest stays inline. An explicit entry
    /// overrides the same-named host attribute on a host that exposes extended attributes. <see langword="null"/> or
    /// an empty dictionary adds nothing.
    /// <para>键为 '/' 分隔的镜像路径。规划器把这些列表送入共享 xattr 普查，因此重复出现的属性会成为共享条目、
    /// 其余才内联存放。在能读到扩展属性的宿主上，显式条目会覆盖同名宿主属性。为 <see langword="null"/> 或空字典时
    /// 不添加任何内容。</para></value>
    public IReadOnlyDictionary<string, IReadOnlyList<ErofsXattrEntry>>? FileXattrs { get; set; }

    internal IReadOnlyDictionary<string, FileSystemSourceEntry>? SourceEntries { get; set; }

    internal IReadOnlyDictionary<string, string>? SourceHostPaths { get; set; }

    /// <summary>Whether sub-block file tails may be stored inline next to their indexes.
    /// <para>是否允许把不足一块的文件尾部内联存放在其索引旁。</para></summary>
    /// <value>On by default; validation forces it off when <see cref="Fragments"/> or
    /// <see cref="Metabox"/> is set, and rebuilds with source inodes ignore it.
    /// <para>默认开启；<see cref="Fragments"/> 或 <see cref="Metabox"/> 置位时校验强制关闭，
    /// 携带源 inode 的重建会忽略它。</para></value>
    public bool TailPacking { get; set; } = true;

    /// <summary>Whether uncompressed regular-file tails may be stored inline beside their inode record.
    /// <para>未压缩常规文件的尾部是否允许内联存放在 inode 记录旁。</para></summary>
    /// <value>On by default; when off, a regular file keeps the flat layout and its sub-block tail occupies its own
    /// data block, while directories keep their inline tail. <para>默认开启；关闭后常规文件保持平坦布局、不足一块的尾部
    /// 占用独立数据块，目录仍保留内联尾部。</para></value>
    public bool InlineData { get; set; } = true;

    /// <summary>Stores the final compressed cluster beside its indexes when it fits in a metadata block.
    /// <para>当最后一个压缩簇能放入元数据块时，将其存放在索引旁。</para></summary>
    /// <value>Off by default; enabling it publishes the <c>ztailpacking</c> incompat bit.
    /// <para>默认关闭；开启它会发布 <c>ztailpacking</c> incompat 位。</para></value>
    public bool CompressedTailPacking { get; set; }

    /// <summary>Upper bound on one decompressed extent in bytes; <c>0</c> keeps the
    /// default. <para>单个解压 extent 的字节上限；<c>0</c> 表示沿用默认值。</para></summary>
    /// <value>A positive value caps the extent; a negative value forces non-aligned extents where the codec supports
    /// them. <para>正值限制 extent 长度；负值在编解码器支持时强制非对齐 extent。</para></value>
    public long MaxCompressedExtentSize { get; set; }

    /// <summary>Timestamp policy of the build, or <see langword="null"/> for the default: <c>TIMESTAMP_FIXED</c>
    /// when a build time is pinned, <c>TIMESTAMP_NONE</c> otherwise.
    /// <para>构建的时间戳策略；为 <see langword="null"/> 时取默认：固定构建时间时 <c>TIMESTAMP_FIXED</c>，
    /// 否则 <c>TIMESTAMP_NONE</c>。</para></summary>
    /// <value>A pinned build time applies to every inode unless <see cref="Planner.ErofsTimestampPolicy.None"/> keeps
    /// per-file times or <see cref="Planner.ErofsTimestampPolicy.Clamping"/> clamps future ones to the build time.
    /// <para>固定构建时间会应用到每个 inode，除非 <see cref="Planner.ErofsTimestampPolicy.None"/> 要求保留逐文件时间，或
    /// <see cref="Planner.ErofsTimestampPolicy.Clamping"/> 要求把未来的时间钳到构建时间。</para></value>
    public Planner.ErofsTimestampPolicy? TimestampPolicy { get; set; }

    /// <summary>Physical cluster size of the packed inode in bytes; <c>0</c>
    /// keeps the build-wide pcluster size. <para>packed inode 的物理簇大小，单位字节；
    /// 为 <c>0</c> 时沿用整次构建的 pcluster 大小。</para></summary>
    /// <value>Only meaningful with <see cref="Fragments"/>; the value is folded into blocks and stored as
    /// <c>pclustersize_packed</c>. <para>仅在 <see cref="Fragments"/> 为真时有意义；该值折算成块数并以
    /// <c>pclustersize_packed</c> 存放。</para></value>
    public int PackedPclusterSize { get; set; }


    /// <summary>Stores file data that does not fill a whole logical cluster in the packed fragment inode
    /// instead of a dedicated block: tails of larger files first, and whole sub-block files when
    /// <see cref="AllFilesAsFragments"/> is set too. This is the on-disk layout that
    /// <c>EROFS_FEATURE_INCOMPAT_FRAGMENTS</c> licenses.
    /// <para>把填不满一个逻辑簇的数据存放在 packed fragment inode 里而不是专用块：先是较大文件的尾部，
    /// 若在 <see cref="AllFilesAsFragments"/> 也置位时还包括整文件不足一块的小文件。这正是
    /// <c>EROFS_FEATURE_INCOMPAT_FRAGMENTS</c> 所许可的磁盘布局。</para></summary>
    /// <value>Off by default; enabling it publishes the <c>fragments</c> incompat bit and forces
    /// <see cref="TailPacking"/> off. <para>默认关闭；开启会发布 <c>fragments</c> incompat 位，并迫使
    /// <see cref="TailPacking"/> 关闭。</para></value>
    public bool Fragments { get; set; }

    /// <summary>Allows a file shorter than one filesystem block to be stored whole in the packed fragment
    /// inode. Requires <see cref="Fragments"/>.
    /// <para>允许不足一个文件系统块的文件整份存放在 packed fragment inode 里。需要 <see cref="Fragments"/>
    /// 同时开启。</para></summary>
    /// <value>Off by default; validation ignores it while <see cref="Fragments"/> is off.
    /// <para>默认关闭；<see cref="Fragments"/> 关闭时校验忽略它。</para></value>
    public bool AllFilesAsFragments { get; set; }

    /// <summary>Which fragment payloads the fragment deduplication pass may reuse.
    /// <para>fragment 去重阶段可复用的 fragment 负载范围。</para></summary>
    /// <value>Defaults to <see cref="ErofsFragmentDedupeMode.Full"/>. <see cref="ErofsFragmentDedupeMode.Off"/> turns
    /// fragment payload reuse off, and <see cref="ErofsFragmentDedupeMode.Inode"/> is rejected by the builder as
    /// unsupported. <para>默认 <see cref="ErofsFragmentDedupeMode.Full"/>；<see cref="ErofsFragmentDedupeMode.Off"/> 关闭
    /// fragment 负载复用，<see cref="ErofsFragmentDedupeMode.Inode"/> 由打包器以不支持拒绝。</para></value>
    public ErofsFragmentDedupeMode FragmentDedupeMode { get; set; }

    /// <summary>Shares physical storage between files with identical content.
    /// <para>让内容相同的文件共享同一份物理数据。</para></summary>
    /// <value>Disabled by default. The planner deduplicates encoded pclusters for compressed data and uses block-sized chunks for uncompressed data without an explicit chunk size.
    /// <para>默认关闭。规划器对压缩数据按编码后的 pcluster 去重；未指定 chunk 大小时，对未压缩数据按文件系统块大小划分 chunk 去重。</para></value>
    public bool Dedup { get; set; }

    internal long? SavedByDeduplication { get; set; }

    private readonly System.Collections.Concurrent.ConcurrentQueue<string> buildWarnings = new();

    internal IReadOnlyCollection<string> BuildWarnings => buildWarnings;

    /// <summary>Records one build-time warning for the caller to report.
    /// <para>记录一条构建期警告供调用方上报。</para>
    /// </summary>
    /// <param name="warning">Warning text. <para>警告文本。</para></param>
    internal void AddBuildWarning(string warning) => buildWarnings.Enqueue(warning);

    /// <summary>Places the compression configuration and part of the metadata in a metabox.
    /// <para>将压缩配置与部分元数据放入 metabox。</para></summary>
    /// <value>Off by default; enabling it publishes the <c>metabox</c> incompat bit and forces
    /// <see cref="TailPacking"/> off.
    /// <para>默认关闭；开启会发布 <c>metabox</c> incompat 位，并迫使
    /// <see cref="TailPacking"/> 关闭。</para></value>
    public bool Metabox { get; set; }

    /// <summary>Requires the metabox container to exist even when the planned layout selects no resident
    /// inode, so an image whose declaration carries <c>EROFS_FEATURE_INCOMPAT_METABOX</c> always has the
    /// superblock slot and <c>s_metabox_nid</c> behind the bit. The packing key <c>ErofsMetabox=forced</c>
    /// sets it; a value of <c>auto</c> leaves it clear.
    /// <para>要求即使规划的布局没选出任何常驻 inode 也建立 metabox 容器，使声明携带
    /// <c>EROFS_FEATURE_INCOMPAT_METABOX</c> 的镜像总是在该位背后有超级块槽与
    /// <c>s_metabox_nid</c>。打包键 <c>ErofsMetabox=forced</c> 置位，取值 <c>auto</c> 时保持关闭。</para>
    /// </summary>
    /// <value><see langword="false"/> unless the caller asked for a guaranteed container; it has no
    /// effect while <see cref="Metabox"/> is off.
    /// <para>调用方未要求必建容器时为 <see langword="false"/>；<see cref="Metabox"/> 关闭时它不起作用。</para></value>
    public bool MetaboxRequired { get; set; }

    /// <summary>Physical cluster size of the metadata box in bytes, or <c>0</c> to follow
    /// <see cref="BlockSize"/>. <para>元数据盒的物理簇大小，单位字节；为 <c>0</c> 时取
    /// <see cref="BlockSize"/>。</para></summary>
    /// <value>Only meaningful together with <see cref="Metabox"/>; this value is folded into blocks and passed as
    /// <c>pclustersize_metabox</c>. <para>仅在 <see cref="Metabox"/> 为真时有意义；该值折算成块数并以
    /// <c>pclustersize_metabox</c> 传入。</para></value>
    public int MetaboxPclusterSize { get; set; }

    /// <summary>Compression algorithm of the metadata box, or <see langword="null"/> to reuse the first
    /// algorithm selected by the image itself. <para>元数据盒的压缩算法；为 <see langword="null"/>
    /// 时沿用镜像自身选中的第一个算法。</para></summary>
    /// <value>Has no effect without <see cref="Metabox"/> or without <see cref="Compress"/>; an uncompressed build
    /// stores the metadata box verbatim. <para>没有 <see cref="Metabox"/> 或没有 <see cref="Compress"/> 时无效果；
    /// 未压缩构建会把元数据盒原样存放。</para></value>
    public ErofsCompressionAlgorithm? MetaboxAlgorithm { get; set; }

    /// <summary>Whether inode records are placed into the metadata zone.
    /// <para>是否把 inode 记录放进元数据区。</para></summary>
    /// <value>Requires a build that reserves a metadata zone; the zone's start block becomes
    /// <c>s_meta_blkaddr</c> once every record has moved there.
    /// <para>需要本次构建预留元数据区；所有记录搬进去后，
    /// 该区起始块成为 <c>s_meta_blkaddr</c>。</para></value>
    public bool Metazone { get; set; }

    /// <summary>Whether directory data blocks are also placed into the metadata zone.
    /// <para>目录数据块是否也放进元数据区。</para></summary>
    /// <value>Requires <see cref="Metazone"/>; without it the build is rejected with
    /// “inode metadata must be in the metadata zone if directory data is stored there”.
    /// <para>需要同时置起 <see cref="Metazone"/>；否则会以
    /// “inode metadata must be in the metadata zone if directory data is stored there”报错。</para></value>
    public bool DirectoryDataInMetazone { get; set; }

    /// <summary>Number of extra devices declared in the on-disk device table.
    /// <para>磁盘设备表中声明的额外设备数量。</para></summary>
    /// <value>Default <c>0</c>; must be non-negative, and a positive count requires the same number
    /// of <see cref="ExtraDeviceImages"/> descriptors.
    /// <para>默认 <c>0</c>；必须非负，且正数时要求数量一致的 <see cref="ExtraDeviceImages"/>
    /// 描述符。</para></value>
    public int ExtraDeviceCount { get; set; }

    /// <summary>
    /// Optional descriptors for the extra devices referenced by the device table, one per <see cref="ExtraDeviceCount"/> device. A declared device carries data only when <see cref="BlobDeviceIds"/> selects it.
    /// <para>设备表引用的额外设备描述符，每个 <see cref="ExtraDeviceCount"/> 设备一项。已声明的设备只有被 <see cref="BlobDeviceIds"/> 选中时才承载数据。</para>
    /// </summary>
    /// <value>One descriptor per declared device (ids 1..<see cref="ExtraDeviceCount"/>); validation
    /// requires a non-empty UTF-8 tag shorter than the slot field and a positive block-aligned
    /// <c>SizeBytes</c>. <para>每个声明的设备（id 1..<see cref="ExtraDeviceCount"/>）一个描述符；
    /// 校验要求 tag 非空、UTF-8 字节数短于槽字段，且 <c>SizeBytes</c> 为正并按块对齐。</para></value>
    public IReadOnlyList<ErofsDeviceSpec>? ExtraDeviceImages { get; set; }

    /// <summary>
    /// Optional path to an Android-style <c>fs_config</c> file (<c>path uid gid mode capabilities</c>)
    /// applied over the source tree; matching entries override the scanned uid/gid/mode.
    /// <para>可选的 Android 风格 <c>fs_config</c> 文件路径（<c>path uid gid mode capabilities</c>），
    /// 覆盖源树扫描结果：命中的条目以文件中的 uid/gid/mode 为准。</para>
    /// </summary>
    /// <value><see langword="null"/> reads nothing from disk; a preloaded override table is still
    /// applied and takes precedence over this path.
    /// <para>为 <see langword="null"/> 时不从磁盘读取；预加载的覆盖表仍会生效并优先于本路径。</para></value>
    public string? FsConfigPath { get; set; }

    /// <summary>
    /// Optional path to a <c>file_contexts</c> file evaluated by the shared SELinux label engine. A lookup that
    /// finds a context stores <c>security.selinux</c> with the context bytes and no terminating NUL; an existing
    /// source <c>security.selinux</c> attribute is dropped first, and a miss or <c>&lt;&lt;none&gt;&gt;</c> exclusion
    /// writes no label.
    /// <para>可选的 <c>file_contexts</c> 文件路径，由共享 SELinux 标签引擎求值。查找到上下文时以该上下文字节写入
    /// <c>security.selinux</c> 且不带终止 NUL；已有源 <c>security.selinux</c> 属性会先被丢弃，未命中或被
    /// <c>&lt;&lt;none&gt;&gt;</c> 排除时不写标签。</para>
    /// </summary>
    /// <value><see langword="null"/> reads nothing from disk and leaves source labels untouched. When set, the
    /// engine drives every inode and a preloaded <see cref="FileContexts"/> table is ignored; a missing or malformed
    /// file, or a lookup error other than <c>ENOENT</c>, fails the build.
    /// <para>为 <see langword="null"/> 时不从磁盘读取并保持源标签不变。设置后由引擎决定每个 inode 的标签，预加载的
    /// <see cref="FileContexts"/> 表被忽略；文件缺失或格式错误，或查找遇到 <c>ENOENT</c> 以外的错误时构建失败。</para></value>
    public string? FileContextsPath { get; set; }

    /// <summary>
    /// Optional target-path prefix for lookup paths. One trailing slash is dropped before use; a
    /// <see langword="null"/> value looks up paths directly under the root.
    /// <para>可选的目标路径查找前缀。使用前去掉一个尾随斜杠；为 <see langword="null"/> 时直接在根下查找路径。</para>
    /// </summary>
    /// <value>The prefix decorates both the SELinux file-contexts lookup path and the <c>fs_config</c> lookup key:
    /// the root drops the prefix and every other path is looked up under it. The file-contexts part applies only
    /// when <see cref="FileContextsPath"/> is set; the <c>fs_config</c> part applies whenever <see cref="FsConfig"/> or
    /// <see cref="FsConfigPath"/> supplies a table.
    /// <para>该前缀同时装饰 SELinux file-contexts 查找路径与 <c>fs_config</c> 查找键：根节点丢弃前缀，其余路径在其下
    /// 查找。file-contexts 部分仅在设置 <see cref="FileContextsPath"/> 时生效；<c>fs_config</c> 部分在
    /// <see cref="FsConfig"/> 或 <see cref="FsConfigPath"/> 提供表时生效。</para></value>
    public string? MountPoint { get; set; }

    internal IReadOnlyDictionary<string, Metadata.FsConfigEntry>? FsConfig { get; set; }
    internal IReadOnlyDictionary<string, string>? FileContexts { get; set; }

    /// <summary>
    /// Validates and normalizes the options, resolving the declared feature words and the dot-omitted
    /// dimension once every layout rule that feeds them has run.
    /// <para>校验并规整选项，在所有为二者提供输入的布局规则执行完毕后，解析声明的特性字与 dot-omitted 维度。</para>
    /// </summary>
    internal void Validate()
    {
        if (BlockSize is < 512 or > 65536 || (BlockSize & (BlockSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(BlockSize),
                "BlockSize must be a power of two between 512 and 65536 bytes.");
        }

        CompressionLevel = ErofsCompressionLevel.Validate(Algorithm, CompressionLevel, Lz4HighCompression);

        if (MaxPclusterSize == 0) MaxPclusterSize = BlockSize;

        if (MaxPclusterSize < BlockSize || MaxPclusterSize > ErofsCompression.MaxPclusterSize || MaxPclusterSize % BlockSize != 0)
            throw new ArgumentOutOfRangeException(nameof(MaxPclusterSize));
        ValidateDictionarySize(Algorithm, DictionarySize, nameof(DictionarySize));
        if (BuildTimeNanoseconds >= 1_000_000_000) throw new ArgumentOutOfRangeException(nameof(BuildTimeNanoseconds));
        ValidateWindowBits(Algorithm, WindowBits, nameof(WindowBits));
        if (!Enum.IsDefined(DeflateEncoder))
        {
            throw new ArgumentOutOfRangeException(nameof(DeflateEncoder), DeflateEncoder,
                "Unknown EROFS DEFLATE encoder.");
        }

        ValidateSecondaryCodec();

        if (ExtraDeviceCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ExtraDeviceCount), ExtraDeviceCount,
                "ExtraDeviceCount must be non-negative.");
        }

        if (ExtraDeviceCount > 0)
        {
            if (ExtraDeviceImages is null || ExtraDeviceImages.Count != ExtraDeviceCount)
                throw new NotSupportedException(
                    "EROFS multi-device output requires one ExtraDeviceImages descriptor per declared device.");
            for (var i = 0; i < ExtraDeviceImages.Count; i++)
            {
                var spec = ExtraDeviceImages[i];
                if (!HasWritableDeviceTag(spec))
                    throw new ArgumentOutOfRangeException(nameof(ExtraDeviceImages),
                        $"Extra device {i} needs a non-empty tag the {ErofsDeviceSlot.TagSize}-byte slot can hold: "
                        + "raw bytes of at most that width, or UTF-8 text shorter than it.");
                if (spec.SizeBytes <= 0 || spec.SizeBytes % BlockSize != 0)
                    throw new ArgumentOutOfRangeException(nameof(ExtraDeviceImages),
                        $"Extra device {i} size must be a positive, block-aligned byte count.");
            }
        }

        if (XattrNamePrefixes is { Count: > 0 } namePrefixes)
        {
            if (namePrefixes.Count > 128)
                throw new ArgumentOutOfRangeException(nameof(XattrNamePrefixes),
                    $"Xattr name prefixes exceed 128 entries, the most a prefix table id can name.");

            for (var i = 0; i < namePrefixes.Count; i++)
            {
                var prefix = namePrefixes[i];
                if (string.IsNullOrWhiteSpace(prefix))
                    throw new ArgumentOutOfRangeException(nameof(XattrNamePrefixes),
                        $"Xattr name prefix {i} must not be empty or whitespace.");
                if (System.Text.Encoding.UTF8.GetByteCount(prefix) > 255)
                    throw new ArgumentOutOfRangeException(nameof(XattrNamePrefixes),
                        $"Xattr name prefix {i} exceeds 255 bytes, the longest a prefix table record holds.");
            }
        }

        if (Metabox)
        {
            TailPacking = false;
        }

        ResolveFeatureDeclaration();
    }

    /// <summary>
    /// Validates the secondary codec declaration: it must differ from the primary algorithm, and its optional
    /// level, dictionary and window must satisfy that codec's own range.
    /// <para>校验次编解码器声明：必须与主算法不同，其可选等级、字典与窗口须满足该编解码器自身的范围。</para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The secondary algorithm equals the primary one, or one of
    /// its values is outside the secondary codec's range.
    /// <para>次算法与主算法相同，或其某个取值超出次编解码器范围。</para></exception>
    private void ValidateSecondaryCodec()
    {
        if (SecondaryAlgorithm is not { } secondary)
        {
            if (SecondaryCompressionLevel is not null || SecondaryDictionarySize is not null
                || SecondaryWindowBits is not null || SecondaryLz4HighCompression)
            {
                throw new ArgumentOutOfRangeException(nameof(SecondaryAlgorithm), null,
                    "Secondary codec parameters require SecondaryAlgorithm to be set.");
            }

            return;
        }

        if (secondary == Algorithm)
        {
            throw new ArgumentOutOfRangeException(nameof(SecondaryAlgorithm), secondary,
                "The secondary EROFS compression algorithm must differ from the primary one.");
        }

        if (SecondaryCompressionLevel is { } secondaryLevel)
        {
            _ = ErofsCompressionLevel.Validate(secondary, secondaryLevel, SecondaryLz4HighCompression);
        }

        ValidateDictionarySize(secondary, SecondaryDictionarySize ?? 0, nameof(SecondaryDictionarySize));
        ValidateWindowBits(secondary, SecondaryWindowBits ?? 0, nameof(SecondaryWindowBits));
    }

    /// <summary>
    /// Validates a dictionary size against the codec's own range: MicroLZMA accepts
    /// 4096..8 MiB, DEFLATE accepts a power of two 256..32768 (its window is the log of it), and Zstandard
    /// accepts a power of two 1024..1 MiB. Zero always means "the codec default" and LZ4 carries no dictionary,
    /// so a nonzero LZ4 value is ignored rather than rejected.
    /// <para>按编解码器自身的范围校验字典大小：MicroLZMA 接受 4096..8 MiB，DEFLATE 接受
    /// 256..32768 的 2 的幂（其窗口即该值的对数），Zstandard 接受 1024..1 MiB 的 2 的幂。0 始终表示“编解码器默认”，
    /// LZ4 无字典字段，因此非零 LZ4 取值被忽略而不是拒绝。</para>
    /// </summary>
    /// <param name="algorithm">Codec whose range applies.<para>适用范围的编解码器。</para></param>
    /// <param name="dictionarySize">Requested dictionary size; <c>0</c> means the codec default.
    /// <para>请求的字典大小；<c>0</c> 表示编解码器默认。</para></param>
    /// <param name="parameterName">Parameter name used in the exception.
    /// <para>异常中使用的参数名。</para></param>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside the codec's range or not a power of
    /// two where the format requires one.
    /// <para>取值超出编解码器范围，或在格式要求 2 的幂处不是 2 的幂。</para></exception>
    private static void ValidateDictionarySize(ErofsCompressionAlgorithm algorithm, int dictionarySize, string parameterName)
    {
        if (dictionarySize == 0 || algorithm == ErofsCompressionAlgorithm.Lz4)
        {
            return;
        }

        switch (algorithm)
        {
            case ErofsCompressionAlgorithm.Lzma when dictionarySize is < 4096 or > 8 << 20:
                throw new ArgumentOutOfRangeException(parameterName, dictionarySize,
                    "EROFS MicroLZMA dictionaries must be between 4096 and 8388608 bytes.");
            case ErofsCompressionAlgorithm.Deflate when dictionarySize != 1 << 15:
                throw new ArgumentOutOfRangeException(parameterName, dictionarySize,
                    "EROFS DEFLATE records its fixed 32768-byte window; leave DictionarySize at 0 or 32768.");
            case ErofsCompressionAlgorithm.Zstd when dictionarySize is < 1024 or > 1 << 20
                || (dictionarySize & (dictionarySize - 1)) != 0:
                throw new ArgumentOutOfRangeException(parameterName, dictionarySize,
                    "EROFS Zstandard dictionaries must be a power of two between 1024 and 1048576 bytes.");
            default:
                break;
        }
    }

    /// <summary>
    /// Validates an explicit DEFLATE window bits or Zstandard window log; zero means the value is derived during
    /// the build, and the other algorithms leave it unchecked because their records carry no window field.
    /// <para>校验显式的 DEFLATE 窗口位数或 Zstandard 窗口对数；0 表示构建时推导，其余算法的记录不含窗口字段，
    /// 因此不检查。</para>
    /// </summary>
    /// <param name="algorithm">Codec whose range applies.<para>适用范围的编解码器。</para></param>
    /// <param name="windowBits">Requested window value; <c>0</c> derives it.
    /// <para>请求的窗口值；<c>0</c> 表示推导。</para></param>
    /// <param name="parameterName">Parameter name used in the exception.
    /// <para>异常中使用的参数名。</para></param>
    /// <exception cref="ArgumentOutOfRangeException">The value is outside the codec's window range.
    /// <para>取值超出编解码器的窗口范围。</para></exception>
    private static void ValidateWindowBits(ErofsCompressionAlgorithm algorithm, int windowBits, string parameterName)
    {
        if (windowBits == 0)
        {
            return;
        }

        switch (algorithm)
        {
            case ErofsCompressionAlgorithm.Deflate when windowBits is < 8 or > 15:
                throw new ArgumentOutOfRangeException(parameterName, windowBits,
                    "EROFS DEFLATE window bits must be between 8 and 15.");
            case ErofsCompressionAlgorithm.Zstd when windowBits is < 10 or > 20:
                throw new ArgumentOutOfRangeException(parameterName, windowBits,
                    "EROFS Zstandard window log must be between 10 and 20.");
            default:
                break;
        }
    }

    /// <summary>
    /// Checks that a device descriptor carries a tag the 64-byte slot can hold. Raw bytes decide it when the
    /// descriptor has them, because those are what the writer emits and the field may hold a digest that has no
    /// text form at all; the UTF-8 text decides it otherwise, and has to stay below the field width so the slot
    /// keeps its NUL terminator.
    /// <para>检查设备描述符是否携带 64 字节槽位能容纳的 tag。描述符携带原始字节时以原始字节判定，因为写入方
    /// 输出的就是它们，且该字段可能存放根本没有文本形式的摘要；否则以 UTF-8 文本判定，其长度必须小于字段宽度，
    /// 使槽位保留 NUL 终止符。</para>
    /// </summary>
    /// <param name="spec">Descriptor whose tag is checked.
    /// <para>待检查 tag 的描述符。</para></param>
    /// <returns><see langword="true"/> when the writer can fill the tag slot from the descriptor.
    /// <para>写入方能从该描述符填满 tag 槽位时为 <see langword="true"/>。</para></returns>
    private static bool HasWritableDeviceTag(ErofsDeviceSpec spec)
    {
        if (spec.TagBytes is { Length: > 0 } rawBytes)
        {
            return rawBytes.Length <= ErofsDeviceSlot.TagSize;
        }

        return !string.IsNullOrEmpty(spec.Tag)
            && System.Text.Encoding.UTF8.GetByteCount(spec.Tag) < ErofsDeviceSlot.TagSize;
    }

    /// <summary>
    /// Resolves <see cref="Features"/> and <see cref="DotOmitted"/> for every codec. Preserves explicit or inherited words and leaves layout-dependent bits for the builder to reconcile.
    /// <para>为各编解码器解析 <see cref="Features"/> 和 <see cref="DotOmitted"/>。显式或继承的特性字按原值保留，依赖布局的特性位由构建器核对。</para>
    /// </summary>
    private void ResolveFeatureDeclaration()
    {
        var declared = !Features.IsAuto;
        var profileInherited = SourceInodes is { Count: > 0 } || SourceCompressionOptions is { Count: > 0 };
        var compatBits = declared ? Features.CompatBits : DerivedCompatBits();
        var incompatBits = declared ? Features.IncompatBits : DerivedIncompatBaseline();

        ResolveDotOmitted();
        FeaturesAuthoritative = declared || profileInherited;
        if (FeaturesAuthoritative)
        {
            Features = ErofsFeatureSet.FromWords(compatBits, incompatBits);
        }

        if (SourceCompressionOptions is { } codecs)
        {
            foreach (var codec in codecs.Values)
            {
                codec.Features = Features;
                codec.FeaturesAuthoritative = FeaturesAuthoritative;
                codec.DotOmitted = DotOmitted;
            }
        }
    }

    /// <summary>
    /// Derives the compat word for a fresh build. Only the superblock checksum is derived: the timestamp and
    /// xattr-filter compat bits describe source structures a fresh build does not inherit, and adding them
    /// unasked would raise the minimum mounting version.
    /// <para>为全新构建推导 compat 字。只推导超级块校验和：时间戳与 xattr 过滤 compat 位描述的是全新构建
    /// 并未继承的源结构，未经请求就添加会抬高最低挂载要求。</para>
    /// </summary>
    /// <returns>The derived <c>s_feature_compat</c> mask.
    /// <para>推导出的 <c>s_feature_compat</c> 掩码。</para></returns>
    internal uint DerivedCompatBits()
        => SuperblockChecksum ? ErofsSuperblock.CompatSbChecksum : 0u;

    /// <summary>
    /// Derives the minimal incompat baseline for a fresh build: nothing when uncompressed, the zero-padding
    /// bit for LZ4, and the shared configuration/big-pcluster bit only when the selected codec needs the
    /// compression configuration records or the pcluster limit spans more than one block.
    /// <para>为全新构建推导最小 incompat 基线：未压缩时为零；LZ4 取零填充位；仅当选定的编解码器需要压缩配置
    /// 记录，或 pcluster 上限跨越多块时，才取配置记录与 big-pcluster 共用的那一位。</para>
    /// </summary>
    /// <returns>The derived <c>s_feature_incompat</c> baseline.
    /// <para>推导出的 <c>s_feature_incompat</c> 基线。</para></returns>
    internal uint DerivedIncompatBaseline()
    {
        if (!Compress)
        {
            return 0u;
        }

        var bits = Algorithm == ErofsCompressionAlgorithm.Lz4 ? ErofsSuperblock.IncompatLz4_0Padding : 0u;
        if (Algorithm != ErofsCompressionAlgorithm.Lz4
            || (MaxPclusterSize > 0 && MaxPclusterSize > BlockSize))
        {
            bits |= ErofsSuperblock.IncompatCompressCfgs;
        }

        return bits;
    }

    internal bool InterlacedPlainPclusters
        => Compress
           && Fragments
           && !(Dedup && DedupeMode == ErofsDedupeMode.WholeFile)
           && !CompressedDataLaysOutUnaligned;

    internal bool CompressedDataLaysOutUnaligned
        => Features.Contains(ErofsFeature.FortyEightBit)
           || (MaxPclusterSize > 0 && MaxPclusterSize % BlockSize != 0);

    /// <summary>
    /// Resolves the dot-omitted inode advise dimension, which has no superblock bit and therefore is kept
    /// outside <see cref="Features"/>.
    /// <para>解析 dot-omitted 的 inode advise 维度；它没有超级块位，因此保持在 <see cref="Features"/> 之外。</para>
    /// </summary>
    private void ResolveDotOmitted()
    {
        if (DotOmitted == ErofsTriStateFeature.Auto)
        {
            DotOmitted = ErofsTriStateFeature.Enabled;
        }
    }
}

internal enum ErofsFragmentShape
{
    /// <summary>The payload is stored in its own blocks or pclusters, with nothing in the packed inode.
    /// <para>负载存放在自己的块或 pcluster 里，packed inode 中没有任何内容。</para></summary>
    None = 0,

    /// <summary>The whole file lives in the packed inode, the shape used for
    /// sub-block files and what <c>h_clusterbits</c> bit 7 marks.
    /// <para>整个文件存放在 packed inode 里，即不足一块文件所采用的形态，
    /// 由 <c>h_clusterbits</c> 的第 7 位标记。</para></summary>
    WholeFile = 1,

    /// <summary>Whole clusters sit in the file's own blocks while the final partial cluster lives in the
    /// packed inode, the tail fragment shape.
    /// <para>完整簇存放在文件自身的块里，最后不足一簇的部分存放在 packed inode 里，即尾部 fragment 形态。</para></summary>
    Tail = 2,
}

/// <summary>
/// Declares one extra device for the EROFS device table: a tag, given either as text or as the raw slot bytes,
/// and the device size in bytes (block-aligned). The device table records the tag and the block count derived
/// from <paramref name="SizeBytes"/>.
/// <para>声明设备表中的一个额外设备：以文本或原始槽位字节给出的 tag，以及以字节表示、块对齐的设备大小。
/// 设备表记录该 tag 以及由 <paramref name="SizeBytes"/> 推导出的块数。</para>
/// </summary>
/// <param name="Tag">
/// Device tag text; validation requires it non-empty with a UTF-8 length below the on-disk tag field, unless
/// <see cref="TagBytes"/> carries the raw bytes the writer emits instead.
/// <para>设备 tag 文本；除非由 <see cref="TagBytes"/> 携带写入方实际输出的原始字节，否则校验要求非空且 UTF-8
/// 字节数小于磁盘 tag 字段宽度。</para>
/// </param>
/// <param name="SizeBytes">
/// Device size in bytes; validation requires a positive, block-aligned count.
/// <para>设备大小（字节）；校验要求为正数且按块对齐。</para>
/// </param>
public sealed record ErofsDeviceSpec(string Tag, long SizeBytes)
{
    internal byte[]? TagBytes { get; init; }
}

internal sealed record ErofsSourceDevice(byte[] Tag, ulong Blocks, ulong UniAddr);