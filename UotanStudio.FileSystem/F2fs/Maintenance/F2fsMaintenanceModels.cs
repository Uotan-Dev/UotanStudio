namespace UotanStudio.FileSystem.F2fs;

/// <summary>
/// Severity of one maintenance issue.
/// <para>单条维护问题的严重级别。</para>
/// </summary>
public enum F2fsMaintenanceSeverity
{
    /// <summary>
    /// Informational observation that does not indicate damage.
    /// <para>不表示损坏的提示信息。</para>
    /// </summary>
    Info,

    /// <summary>
    /// Recoverable inconsistency that does not block sound data access.
    /// <para>可恢复、不阻止正常数据访问的不一致。</para>
    /// </summary>
    Warning,

    /// <summary>
    /// Structural or content damage that requires repair.
    /// <para>需要修复的结构或内容损坏。</para>
    /// </summary>
    Error,
}

/// <summary>
/// On-disk area a maintenance issue belongs to.
/// <para>维护问题所属的磁盘区域。</para>
/// </summary>
public enum F2fsMaintenanceArea
{
    /// <summary>Superblock copies. <para>超级块副本。</para></summary>
    Superblock,

    /// <summary>Checkpoint pack headers, payload, summaries and flags. <para>检查点包头部、负载、摘要与标志。</para></summary>
    Checkpoint,

    /// <summary>Segment information table. <para>段信息表。</para></summary>
    Sit,

    /// <summary>Node address table. <para>节点地址表。</para></summary>
    Nat,

    /// <summary>Segment summary area. <para>段摘要区。</para></summary>
    Ssa,

    /// <summary>Checkpoint summary and journal blocks. <para>检查点摘要与日志块。</para></summary>
    Summary,

    /// <summary>Segment allocation state. <para>段分配状态。</para></summary>
    Segment,

    /// <summary>Inode node fields and node chain. <para>inode 节点字段与节点链。</para></summary>
    Inode,

    /// <summary>Directory entries. <para>目录项。</para></summary>
    Dentry,

    /// <summary>Inode extent fields. <para>inode extent 字段。</para></summary>
    Extent,

    /// <summary>Extended attributes. <para>扩展属性。</para></summary>
    Xattr,

    /// <summary>Quota inodes and quota files. <para>配额 inode 与配额文件。</para></summary>
    Quota,

    /// <summary>Orphan inode records. <para>孤儿 inode 记录。</para></summary>
    Orphan,

    /// <summary>Directory tree reachability and link structure. <para>目录树可达性与链接结构。</para></summary>
    Tree,
}

/// <summary>
/// One structured finding produced by an F2FS maintenance operation.
/// <para>F2FS 维护操作产生的一条结构化发现。</para>
/// </summary>
public sealed record F2fsMaintenanceIssue
{
    /// <summary>Gets the on-disk area the issue belongs to. <para>获取问题所属的磁盘区域。</para></summary>
    public required F2fsMaintenanceArea Area { get; init; }

    /// <summary>Gets the stable code identifying the finding. <para>获取标识该发现的稳定代码。</para></summary>
    public required string Code { get; init; }

    /// <summary>Gets the severity of the finding. <para>获取发现的严重级别。</para></summary>
    public required F2fsMaintenanceSeverity Severity { get; init; }

    /// <summary>Gets the diagnostic text describing the finding. <para>获取描述该发现的诊断文本。</para></summary>
    public required string Message { get; init; }

    /// <summary>Gets the image-relative path when the finding concerns one entry, otherwise <see langword="null"/>.
    /// <para>问题涉及单个条目时为镜像内相对路径，否则为 <see langword="null"/>。</para></summary>
    public string? Path { get; init; }

    /// <summary>Gets the inode number when the finding concerns one inode, otherwise <see langword="null"/>.
    /// <para>问题涉及单个 inode 时为该 inode 号，否则为 <see langword="null"/>。</para></summary>
    public uint? Inode { get; init; }

    /// <summary>Gets the block address when the finding concerns one block, otherwise <see langword="null"/>.
    /// <para>问题涉及单个块时为该块地址，否则为 <see langword="null"/>。</para></summary>
    public uint? Block { get; init; }

    /// <summary>Gets the segment number when the finding concerns one segment, otherwise <see langword="null"/>.
    /// <para>问题涉及单个段时为该段号，否则为 <see langword="null"/>。</para></summary>
    public uint? Segment { get; init; }

    /// <summary>Gets whether the repair operation fixed this finding. <para>获取修复操作是否已修复该发现。</para></summary>
    public bool Repaired { get; init; }

    /// <summary>Gets a short description of the applied repair, or <see langword="null"/> when none was applied.
    /// <para>获取已应用修复的简短描述；未应用修复时为 <see langword="null"/>。</para></summary>
    public string? RepairAction { get; init; }
}

/// <summary>
/// Geometry and identity read from the F2FS superblock.
/// <para>从 F2FS 超级块读取的几何与身份信息。</para>
/// </summary>
public sealed record F2fsGeometryInfo
{
    /// <summary>Gets the block size in bytes. <para>获取块大小（字节）。</para></summary>
    public required int BlockSize { get; init; }

    /// <summary>Gets the segment size in bytes. <para>获取段大小（字节）。</para></summary>
    public required long SegmentSize { get; init; }

    /// <summary>Gets the image size in bytes derived from the block count. <para>获取由块数推导的镜像字节大小。</para></summary>
    public required ulong ImageBytes { get; init; }

    /// <summary>Gets the total block count. <para>获取总块数。</para></summary>
    public required ulong BlockCount { get; init; }

    /// <summary>Gets the section count. <para>获取 section 数量。</para></summary>
    public required uint SectionCount { get; init; }

    /// <summary>Gets the total segment count. <para>获取总段数。</para></summary>
    public required uint SegmentCount { get; init; }

    /// <summary>Gets the checkpoint segment count. <para>获取检查点段数。</para></summary>
    public required uint SegmentCountCkpt { get; init; }

    /// <summary>Gets the SIT segment count. <para>获取 SIT 段数。</para></summary>
    public required uint SegmentCountSit { get; init; }

    /// <summary>Gets the NAT segment count. <para>获取 NAT 段数。</para></summary>
    public required uint SegmentCountNat { get; init; }

    /// <summary>Gets the SSA segment count. <para>获取 SSA 段数。</para></summary>
    public required uint SegmentCountSsa { get; init; }

    /// <summary>Gets the main area segment count. <para>获取主区域段数。</para></summary>
    public required uint SegmentCountMain { get; init; }

    /// <summary>Gets the first block of the segment area. <para>获取段区域起始块。</para></summary>
    public required uint Segment0BlockAddress { get; init; }

    /// <summary>Gets the checkpoint area start block. <para>获取检查点区域起始块。</para></summary>
    public required uint CheckpointBlockAddress { get; init; }

    /// <summary>Gets the SIT area start block. <para>获取 SIT 区域起始块。</para></summary>
    public required uint SitBlockAddress { get; init; }

    /// <summary>Gets the NAT area start block. <para>获取 NAT 区域起始块。</para></summary>
    public required uint NatBlockAddress { get; init; }

    /// <summary>Gets the SSA area start block. <para>获取 SSA 区域起始块。</para></summary>
    public required uint SsaBlockAddress { get; init; }

    /// <summary>Gets the main area start block. <para>获取主区域起始块。</para></summary>
    public required uint MainBlockAddress { get; init; }

    /// <summary>Gets the checkpoint payload block count. <para>获取检查点负载块数。</para></summary>
    public required uint CheckpointPayloadBlocks { get; init; }

    /// <summary>Gets the root directory inode number. <para>获取根目录 inode 号。</para></summary>
    public required uint RootInode { get; init; }

    /// <summary>Gets the node inode number. <para>获取节点 inode 号。</para></summary>
    public required uint NodeInode { get; init; }

    /// <summary>Gets the metadata inode number. <para>获取元数据 inode 号。</para></summary>
    public required uint MetaInode { get; init; }

    /// <summary>Gets the volume UUID. <para>获取卷 UUID。</para></summary>
    public required Guid Uuid { get; init; }

    /// <summary>Gets the volume label. <para>获取卷标。</para></summary>
    public required string VolumeName { get; init; }

    /// <summary>Gets the superblock major version. <para>获取超级块主版本号。</para></summary>
    public required ushort MajorVersion { get; init; }

    /// <summary>Gets the superblock minor version. <para>获取超级块次版本号。</para></summary>
    public required ushort MinorVersion { get; init; }

    /// <summary>Gets the raw feature word. <para>获取原始特性字。</para></summary>
    public required uint FeatureWord { get; init; }

    /// <summary>Gets the enabled feature names. <para>获取已启用的特性名称。</para></summary>
    public required IReadOnlyList<string> Features { get; init; }

    /// <summary>Gets the filename encoding identifier. <para>获取文件名编码标识。</para></summary>
    public required ushort Encoding { get; init; }

    /// <summary>Gets the filename encoding flags. <para>获取文件名编码标志。</para></summary>
    public required ushort EncodingFlags { get; init; }

    /// <summary>Gets the superblock version text. <para>获取超级块版本文本。</para></summary>
    public required string Version { get; init; }
}

/// <summary>
/// Checkpoint state selected for inspection or repair.
/// <para>为检查或修复选定的检查点状态。</para>
/// </summary>
public sealed record F2fsCheckpointInfo
{
    /// <summary>Gets the checkpoint version. <para>获取检查点版本。</para></summary>
    public required ulong CheckpointVersion { get; init; }

    /// <summary>Gets the raw checkpoint flag word. <para>获取原始检查点标志字。</para></summary>
    public required uint Flags { get; init; }

    /// <summary>Gets the enabled checkpoint flag names. <para>获取已启用的检查点标志名称。</para></summary>
    public required IReadOnlyList<string> FlagNames { get; init; }

    /// <summary>Gets the one-based index of the selected checkpoint pack. <para>获取所选检查点包的一基索引。</para></summary>
    public required int ActivePack { get; init; }

    /// <summary>Gets the user block count. <para>获取用户块数。</para></summary>
    public required ulong UserBlockCount { get; init; }

    /// <summary>Gets the valid block count. <para>获取有效块数。</para></summary>
    public required ulong ValidBlockCount { get; init; }

    /// <summary>Gets the valid node block count. <para>获取有效节点块数。</para></summary>
    public required uint ValidNodeCount { get; init; }

    /// <summary>Gets the valid inode count. <para>获取有效 inode 数。</para></summary>
    public required uint ValidInodeCount { get; init; }

    /// <summary>Gets the reserved segment count. <para>获取保留段数。</para></summary>
    public required uint ReservedSegmentCount { get; init; }

    /// <summary>Gets the overprovision segment count. <para>获取过量配置段数。</para></summary>
    public required uint OverprovisionSegmentCount { get; init; }

    /// <summary>Gets the free segment count. <para>获取空闲段数。</para></summary>
    public required uint FreeSegmentCount { get; init; }

    /// <summary>Gets the next free node id. <para>获取下一个空闲节点号。</para></summary>
    public required uint NextFreeNid { get; init; }

    /// <summary>Gets the elapsed mount time value. <para>获取累计挂载时间值。</para></summary>
    public required ulong ElapsedTime { get; init; }

    /// <summary>Gets the checkpoint pack total block count. <para>获取检查点包总块数。</para></summary>
    public required uint PackTotalBlockCount { get; init; }

    /// <summary>Gets the checkpoint pack summary start offset. <para>获取检查点包摘要起始偏移。</para></summary>
    public required uint PackStartSummary { get; init; }

    /// <summary>Gets the checkpoint checksum offset. <para>获取检查点校验和偏移。</para></summary>
    public required uint ChecksumOffset { get; init; }

    /// <summary>Gets the SIT version bitmap size in bytes. <para>获取 SIT 版本位图字节数。</para></summary>
    public required uint SitVersionBitmapBytes { get; init; }

    /// <summary>Gets the NAT version bitmap size in bytes. <para>获取 NAT 版本位图字节数。</para></summary>
    public required uint NatVersionBitmapBytes { get; init; }

    /// <summary>Gets the pending NAT journal entry count. <para>获取待处理 NAT 日志条目数。</para></summary>
    public required int NatJournalEntries { get; init; }

    /// <summary>Gets the pending SIT journal entry count. <para>获取待处理 SIT 日志条目数。</para></summary>
    public required int SitJournalEntries { get; init; }

    /// <summary>Gets the current data segment numbers in hot, warm, cold order. <para>按热、温、冷顺序获取当前数据段号。</para></summary>
    public required IReadOnlyList<uint> CurrentDataSegments { get; init; }

    /// <summary>Gets the current node segment numbers in hot, warm, cold order. <para>按热、温、冷顺序获取当前节点段号。</para></summary>
    public required IReadOnlyList<uint> CurrentNodeSegments { get; init; }

    /// <summary>Gets the current data segment block offsets in hot, warm, cold order. <para>按热、温、冷顺序获取当前数据段块偏移。</para></summary>
    public required IReadOnlyList<ushort> CurrentDataBlockOffsets { get; init; }

    /// <summary>Gets the current node segment block offsets in hot, warm, cold order. <para>按热、温、冷顺序获取当前节点段块偏移。</para></summary>
    public required IReadOnlyList<ushort> CurrentNodeBlockOffsets { get; init; }
}

/// <summary>
/// One main-area segment entry from the SIT.
/// <para>SIT 中一条主区域段条目。</para>
/// </summary>
public sealed record F2fsSegmentInfo
{
    /// <summary>Gets the segment number within the main area. <para>获取主区域内的段号。</para></summary>
    public required uint SegmentNumber { get; init; }

    /// <summary>Gets the first physical block of the segment. <para>获取该段首个物理块。</para></summary>
    public required uint StartBlock { get; init; }

    /// <summary>Gets the raw segment type value. <para>获取原始段类型值。</para></summary>
    public required byte Type { get; init; }

    /// <summary>Gets the segment type name. <para>获取段类型名称。</para></summary>
    public required string TypeName { get; init; }

    /// <summary>Gets the valid block count. <para>获取有效块数。</para></summary>
    public required ushort ValidBlocks { get; init; }

    /// <summary>Gets whether the segment is a current segment. <para>获取该段是否为当前段。</para></summary>
    public required bool IsCurrent { get; init; }

    /// <summary>Gets whether the segment has no valid blocks and is not current. <para>获取该段是否无有效块且非当前段。</para></summary>
    public required bool IsFree { get; init; }

    /// <summary>Gets the segment modification timestamp. <para>获取段修改时间戳。</para></summary>
    public required ulong ModificationTimestamp { get; init; }
}

/// <summary>
/// NAT usage summary.
/// <para>NAT 使用统计摘要。</para>
/// </summary>
public sealed record F2fsNatInfo
{
    /// <summary>Gets the total addressable NAT entry count. <para>获取可寻址的 NAT 条目总数。</para></summary>
    public required ulong TotalEntries { get; init; }

    /// <summary>Gets the count of entries with a nonzero block address. <para>获取块地址非零的条目数。</para></summary>
    public required ulong ValidEntries { get; init; }

    /// <summary>Gets the count of inode entries. <para>获取 inode 条目数。</para></summary>
    public required ulong InodeEntries { get; init; }

    /// <summary>Gets the count of non-inode node entries. <para>获取非 inode 节点条目数。</para></summary>
    public required ulong NodeEntries { get; init; }

    /// <summary>Gets the count of unused entries. <para>获取未使用条目数。</para></summary>
    public required ulong FreeEntries { get; init; }

    /// <summary>Gets the pending NAT journal entry count. <para>获取待处理 NAT 日志条目数。</para></summary>
    public required int JournalEntries { get; init; }
}

/// <summary>
/// Inode extent fields.
/// <para>inode extent 字段。</para>
/// </summary>
public sealed record F2fsExtentInfo
{
    /// <summary>Gets the first logical block covered by the extent. <para>获取 extent 覆盖的首个逻辑块。</para></summary>
    public required uint FirstOffset { get; init; }

    /// <summary>Gets the first physical block of the extent. <para>获取 extent 的首个物理块。</para></summary>
    public required uint BlockAddress { get; init; }

    /// <summary>Gets the extent block count. <para>获取 extent 块数。</para></summary>
    public required uint Length { get; init; }

    /// <summary>Gets whether the extent has a nonzero length. <para>获取 extent 长度是否非零。</para></summary>
    public bool IsValid => Length != 0;
}

/// <summary>
/// Compression attributes of a regular file inode.
/// <para>常规文件 inode 的压缩属性。</para>
/// </summary>
public sealed record F2fsCompressionInfo
{
    /// <summary>Gets whether the inode carries the compression flag. <para>获取 inode 是否带压缩标志。</para></summary>
    public required bool IsCompressed { get; init; }

    /// <summary>Gets the raw algorithm identifier. <para>获取原始算法标识。</para></summary>
    public required byte AlgorithmId { get; init; }

    /// <summary>Gets the algorithm name. <para>获取算法名称。</para></summary>
    public required string AlgorithmName { get; init; }

    /// <summary>Gets the cluster size exponent. <para>获取簇大小指数。</para></summary>
    public required byte LogClusterSize { get; init; }

    /// <summary>Gets the raw compression flag word. <para>获取原始压缩标志字。</para></summary>
    public required ushort Flags { get; init; }

    /// <summary>Gets the compressed block count. <para>获取压缩块数。</para></summary>
    public required ulong CompressedBlocks { get; init; }
}

/// <summary>
/// One directory-tree entry described by the dump operation.
/// <para>转储操作描述的单个目录树条目。</para>
/// </summary>
public sealed record F2fsTreeEntryInfo
{
    /// <summary>Gets the image-relative path. <para>获取镜像内相对路径。</para></summary>
    public required string Path { get; init; }

    /// <summary>Gets the inode number. <para>获取 inode 号。</para></summary>
    public required uint Inode { get; init; }

    /// <summary>Gets the parent inode number. <para>获取父目录 inode 号。</para></summary>
    public required uint ParentInode { get; init; }

    /// <summary>Gets the entry kind. <para>获取条目类型。</para></summary>
    public required F2fsParser.F2fsEntryKind Kind { get; init; }

    /// <summary>Gets the POSIX mode bits. <para>获取 POSIX 模式位。</para></summary>
    public required ushort Mode { get; init; }

    /// <summary>Gets the owner user id. <para>获取所有者用户 ID。</para></summary>
    public required uint Uid { get; init; }

    /// <summary>Gets the owner group id. <para>获取所有者组 ID。</para></summary>
    public required uint Gid { get; init; }

    /// <summary>Gets the link count. <para>获取链接数。</para></summary>
    public required uint Links { get; init; }

    /// <summary>Gets the logical size in bytes. <para>获取逻辑大小（字节）。</para></summary>
    public required ulong Size { get; init; }

    /// <summary>Gets the allocated block count recorded in the inode. <para>获取 inode 记录的分块数。</para></summary>
    public required ulong Blocks { get; init; }

    /// <summary>Gets the raw inode flags. <para>获取原始 inode 标志。</para></summary>
    public required uint Flags { get; init; }

    /// <summary>Gets the raw inline flags. <para>获取原始内联标志。</para></summary>
    public required byte Inline { get; init; }

    /// <summary>Gets the symlink target for symbolic links, otherwise <see langword="null"/>.
    /// <para>符号链接时为链接目标，否则为 <see langword="null"/>。</para></summary>
    public string? SymlinkTarget { get; init; }

    /// <summary>Gets the first extent fields. <para>获取首个 extent 字段。</para></summary>
    public required F2fsExtentInfo Extent { get; init; }

    /// <summary>Gets the compression attributes for regular files. <para>获取常规文件的压缩属性。</para></summary>
    public required F2fsCompressionInfo Compression { get; init; }

    /// <summary>Gets the decoded extended attributes keyed by prefixed name. <para>获取以带前缀名称为键的解码扩展属性。</para></summary>
    public required IReadOnlyDictionary<string, byte[]> Xattrs { get; init; }
}

/// <summary>
/// One quota usage record.
/// <para>一条配额使用记录。</para>
/// </summary>
public sealed record F2fsQuotaEntryInfo
{
    /// <summary>Gets the quota identifier. <para>获取配额标识。</para></summary>
    public required uint Id { get; init; }

    /// <summary>Gets the current inode count. <para>获取当前 inode 数。</para></summary>
    public required ulong CurrentInodes { get; init; }

    /// <summary>Gets the current space usage in bytes. <para>获取当前空间使用量（字节）。</para></summary>
    public required ulong CurrentSpace { get; init; }

    /// <summary>Gets the hard inode limit. <para>获取 inode 硬限制。</para></summary>
    public required ulong HardInodes { get; init; }

    /// <summary>Gets the soft inode limit. <para>获取 inode 软限制。</para></summary>
    public required ulong SoftInodes { get; init; }

    /// <summary>Gets the hard space limit. <para>获取空间硬限制。</para></summary>
    public required ulong HardSpace { get; init; }

    /// <summary>Gets the soft space limit. <para>获取空间软限制。</para></summary>
    public required ulong SoftSpace { get; init; }
}

/// <summary>
/// Quota file information for one quota type.
/// <para>单种配额类型的配额文件信息。</para>
/// </summary>
public sealed record F2fsQuotaInfo
{
    /// <summary>Gets the quota type name: user, group or project. <para>获取配额类型名称：user、group 或 project。</para></summary>
    public required string Type { get; init; }

    /// <summary>Gets the quota inode number, or zero when unconfigured. <para>获取配额 inode 号，未配置时为零。</para></summary>
    public required uint Inode { get; init; }

    /// <summary>Gets the quota file size in bytes, or zero when the inode is absent. <para>获取配额文件大小（字节），inode 缺失时为零。</para></summary>
    public required ulong Size { get; init; }

    /// <summary>Gets whether the quota file parsed without structural errors. <para>获取配额文件是否结构解析成功。</para></summary>
    public required bool IsValid { get; init; }

    /// <summary>Gets the parsed quota records in identifier order. <para>按标识符顺序获取解析出的配额记录。</para></summary>
    public required IReadOnlyList<F2fsQuotaEntryInfo> Entries { get; init; }
}

/// <summary>
/// Aggregate compression statistics for a dumped image.
/// <para>已转储镜像的压缩统计汇总。</para>
/// </summary>
public sealed record F2fsCompressionSummary
{
    /// <summary>Gets the count of regular file inodes. <para>获取常规文件 inode 数。</para></summary>
    public required int RegularFileCount { get; init; }

    /// <summary>Gets the count of compressed regular file inodes. <para>获取压缩常规文件 inode 数。</para></summary>
    public required int CompressedFileCount { get; init; }

    /// <summary>Gets the total compressed block count across all compressed inodes. <para>获取全部压缩 inode 的压缩块总数。</para></summary>
    public required ulong CompressedBlockCount { get; init; }

    /// <summary>Gets the compression algorithm counts keyed by algorithm name. <para>获取按算法名称索引的压缩算法计数。</para></summary>
    public required IReadOnlyDictionary<string, int> Algorithms { get; init; }

    /// <summary>Gets the distinct cluster size exponents in use. <para>获取在用的不同簇大小指数。</para></summary>
    public required IReadOnlyList<byte> LogClusterSizes { get; init; }
}

/// <summary>
/// Structured result of an F2FS image dump.
/// <para>F2FS 镜像转储的结构化结果。</para>
/// </summary>
public sealed record F2fsDumpReport
{
    /// <summary>Gets the superblock geometry and identity. <para>获取超级块几何与身份信息。</para></summary>
    public required F2fsGeometryInfo Geometry { get; init; }

    /// <summary>Gets the selected checkpoint state. <para>获取选定的检查点状态。</para></summary>
    public required F2fsCheckpointInfo Checkpoint { get; init; }

    /// <summary>Gets every main-area segment entry in segment order. <para>按段号顺序获取全部主区域段条目。</para></summary>
    public required IReadOnlyList<F2fsSegmentInfo> Segments { get; init; }

    /// <summary>Gets the NAT usage summary. <para>获取 NAT 使用统计摘要。</para></summary>
    public required F2fsNatInfo Nat { get; init; }

    /// <summary>Gets the directory-tree entries starting at the root. <para>获取从根开始的目录树条目。</para></summary>
    public required IReadOnlyList<F2fsTreeEntryInfo> Tree { get; init; }

    /// <summary>Gets the quota information for user, group and project quotas. <para>获取用户、组与项目配额信息。</para></summary>
    public required IReadOnlyList<F2fsQuotaInfo> Quotas { get; init; }

    /// <summary>Gets the aggregate compression statistics. <para>获取压缩统计汇总。</para></summary>
    public required F2fsCompressionSummary Compression { get; init; }

    /// <summary>Gets inode numbers listed as orphans or found unreachable. <para>获取列为孤儿或发现不可达的 inode 号。</para></summary>
    public required IReadOnlyList<uint> Orphans { get; init; }

    /// <summary>Gets non-fatal issues observed while dumping. <para>获取转储期间观察到的非致命问题。</para></summary>
    public required IReadOnlyList<F2fsMaintenanceIssue> Issues { get; init; }

    /// <summary>Gets whether no error-severity issues were observed. <para>获取是否未观察到错误级问题。</para></summary>
    public bool IsClean => Issues.All(static issue => issue.Severity != F2fsMaintenanceSeverity.Error);
}

/// <summary>
/// Structured result of an F2FS check.
/// <para>F2FS 检查的结构化结果。</para>
/// </summary>
public sealed record F2fsCheckReport
{
    /// <summary>Gets every finding in discovery order. <para>按发现顺序获取全部发现。</para></summary>
    public required IReadOnlyList<F2fsMaintenanceIssue> Issues { get; init; }

    /// <summary>Gets the geometry when the superblock could be read; otherwise <see langword="null"/>.
    /// <para>超级块可读时为几何信息，否则为 <see langword="null"/>。</para></summary>
    public F2fsGeometryInfo? Geometry { get; init; }

    /// <summary>Gets the checkpoint state when one could be selected; otherwise <see langword="null"/>.
    /// <para>可选定检查点时为检查点状态，否则为 <see langword="null"/>。</para></summary>
    public F2fsCheckpointInfo? Checkpoint { get; init; }

    /// <summary>Gets the error-severity issue count. <para>获取错误级问题数。</para></summary>
    public int ErrorCount => Issues.Count(static issue => issue.Severity == F2fsMaintenanceSeverity.Error);

    /// <summary>Gets the warning-severity issue count. <para>获取警告级问题数。</para></summary>
    public int WarningCount => Issues.Count(static issue => issue.Severity == F2fsMaintenanceSeverity.Warning);

    /// <summary>Gets whether no error-severity issues were found. <para>获取是否未发现错误级问题。</para></summary>
    public bool IsClean => ErrorCount == 0;
}

/// <summary>
/// Structured result of an F2FS repair.
/// <para>F2FS 修复的结构化结果。</para>
/// </summary>
public sealed record F2fsRepairReport
{
    /// <summary>Gets every finding, with repair marks for applied fixes. <para>获取全部发现，并标记已应用的修复。</para></summary>
    public required IReadOnlyList<F2fsMaintenanceIssue> Issues { get; init; }

    /// <summary>Gets the count of findings marked as repaired. <para>获取已标记为修复的发现数。</para></summary>
    public int RepairedCount => Issues.Count(static issue => issue.Repaired);

    /// <summary>Gets the count of unrepaired error-severity findings. <para>获取未修复的错误级发现数。</para></summary>
    public int RemainingErrorCount => Issues.Count(static issue => issue.Severity == F2fsMaintenanceSeverity.Error && !issue.Repaired);

    /// <summary>Gets whether no unrepaired error-severity findings remain. <para>获取是否没有未修复的错误级发现。</para></summary>
    public bool IsClean => RemainingErrorCount == 0;

    /// <summary>Gets whether the published image differs from the source image. <para>获取发布镜像是否与源镜像不同。</para></summary>
    public required bool Changed { get; init; }
}

/// <summary>
/// Structured result of an F2FS resize or minimize operation.
/// <para>F2FS 调整容量或最小化操作的结构化结果。</para>
/// </summary>
public sealed record F2fsResizeReport
{
    /// <summary>Gets the findings observed while preparing or validating the resize. <para>获取准备或校验调整容量期间观察到的发现。</para></summary>
    public required IReadOnlyList<F2fsMaintenanceIssue> Issues { get; init; }

    /// <summary>Gets the source image size in bytes. <para>获取源镜像字节大小。</para></summary>
    public required long OriginalSizeBytes { get; init; }

    /// <summary>Gets the published image size in bytes. <para>获取发布镜像字节大小。</para></summary>
    public required long ResultSizeBytes { get; init; }

    /// <summary>Gets the source main-area segment count. <para>获取源主区域段数。</para></summary>
    public required uint OriginalSegmentCount { get; init; }

    /// <summary>Gets the resulting main-area segment count. <para>获取结果主区域段数。</para></summary>
    public required uint ResultSegmentCount { get; init; }

    /// <summary>Gets the count of blocks copied into new locations. <para>获取复制到新位置的块数。</para></summary>
    public required int MovedBlocks { get; init; }

    /// <summary>Gets whether no error-severity findings remain. <para>获取是否无错误级发现遗留。</para></summary>
    public bool IsClean => Issues.All(static issue => issue.Severity != F2fsMaintenanceSeverity.Error);

    /// <summary>Gets whether the size or layout changed. <para>获取大小或布局是否发生变化。</para></summary>
    public bool Changed => OriginalSizeBytes != ResultSizeBytes || OriginalSegmentCount != ResultSegmentCount;
}

/// <summary>
/// Structured result of an F2FS defragmentation.
/// <para>F2FS 碎片整理的结构化结果。</para>
/// </summary>
public sealed record F2fsDefragmentReport
{
    /// <summary>Gets the findings observed while compacting blocks. <para>获取压缩块期间观察到的发现。</para></summary>
    public required IReadOnlyList<F2fsMaintenanceIssue> Issues { get; init; }

    /// <summary>Gets the image size in bytes, which is unchanged by defragmentation. <para>获取镜像字节大小，碎片整理不改变该值。</para></summary>
    public required long SizeBytes { get; init; }

    /// <summary>Gets the count of blocks relocated into compacted positions. <para>获取重定位到紧凑位置的块数。</para></summary>
    public required int MovedBlocks { get; init; }

    /// <summary>Gets the count of main-area segments that contain no valid blocks. <para>获取不含有效块的主区域段数。</para></summary>
    public required int ReclaimedSegments { get; init; }

    /// <summary>Gets whether no error-severity findings were observed. <para>获取是否未观察到错误级发现。</para></summary>
    public bool IsClean => Issues.All(static issue => issue.Severity != F2fsMaintenanceSeverity.Error);
}