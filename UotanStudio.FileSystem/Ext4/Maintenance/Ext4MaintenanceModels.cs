namespace UotanStudio.FileSystem.Ext4.Maintenance;

/// <summary>Severity of a filesystem maintenance finding.
/// <para>文件系统维护发现的严重级别。</para></summary>
public enum Ext4MaintenanceSeverity
{
    /// <summary>Informational observation without structural impact.
    /// <para>无结构影响的信息性观察。</para></summary>
    Info,

    /// <summary>Anomaly that does not prevent normal use.
    /// <para>不影响正常使用的异常。</para></summary>
    Warning,

    /// <summary>Structural or consistency error that should be repaired.
    /// <para>应被修复的结构或一致性错误。</para></summary>
    Error,
}

/// <summary>Stable category of a filesystem maintenance finding.
/// <para>文件系统维护发现的稳定分类。</para></summary>
public enum Ext4MaintenanceIssueKind
{
    /// <summary>The primary superblock cannot be parsed as an ext4 record.
    /// <para>主超级块无法按 ext4 记录解析。</para></summary>
    SuperblockInvalid,

    /// <summary>The metadata checksum stored in the superblock does not match its content.
    /// <para>超级块中存储的元数据校验和与内容不匹配。</para></summary>
    SuperblockChecksumMismatch,

    /// <summary>The image enables a feature this implementation cannot inspect or modify.
    /// <para>镜像启用了本实现无法检查或修改的特性。</para></summary>
    SuperblockFeatureUnsupported,

    /// <summary>The superblock state does not mark the filesystem clean.
    /// <para>超级块状态未标记文件系统为干净。</para></summary>
    SuperblockStateNotClean,

    /// <summary>The superblock requires journal recovery that a read-only check does not perform.
    /// <para>超级块要求日志恢复，而只读检查不会执行该恢复。</para></summary>
    SuperblockNeedsRecovery,

    /// <summary>The image file is shorter than the block count declared by the superblock.
    /// <para>镜像文件短于超级块声明的块数。</para></summary>
    SuperblockImageTruncated,

    /// <summary>The image file is longer than the block count declared by the superblock.
    /// <para>镜像文件长于超级块声明的块数。</para></summary>
    SuperblockImageSizeMismatch,

    /// <summary>The superblock free-block count does not equal the sum of the group counts.
    /// <para>超级块空闲块数不等于各块组计数之和。</para></summary>
    SuperblockFreeBlocksMismatch,

    /// <summary>The superblock free-inode count does not equal the sum of the group counts.
    /// <para>超级块空闲 inode 数不等于各块组计数之和。</para></summary>
    SuperblockFreeInodesMismatch,

    /// <summary>The superblock inode count does not equal the number of inode slots in the groups.
    /// <para>超级块 inode 数不等于各组 inode 槽位总数。</para></summary>
    SuperblockInodeCountMismatch,

    /// <summary>The reserved block count exceeds the usable block count.
    /// <para>保留块数超过可用块数。</para></summary>
    SuperblockReservedBlocksInvalid,

    /// <summary>The superblock carries an orphan inode list.
    /// <para>超级块携带孤儿 inode 链表。</para></summary>
    SuperblockOrphanList,

    /// <summary>A geometry field such as block size, descriptor size or inode size is invalid.
    /// <para>块大小、描述符大小或 inode 大小等几何字段非法。</para></summary>
    SuperblockGeometryInvalid,

    /// <summary>A group descriptor checksum does not match its descriptor bytes.
    /// <para>块组描述符校验和与描述符字节不匹配。</para></summary>
    GroupDescriptorChecksumMismatch,

    /// <summary>A group descriptor points its bitmap or inode table outside the filesystem.
    /// <para>块组描述符将其位图或 inode 表指向文件系统之外。</para></summary>
    GroupDescriptorOutOfRange,

    /// <summary>A group descriptor free-block count differs from its block bitmap.
    /// <para>块组描述符空闲块计数与块位图不一致。</para></summary>
    GroupFreeBlocksMismatch,

    /// <summary>A group descriptor free-inode count differs from its inode bitmap.
    /// <para>块组描述符空闲 inode 计数与 inode 位图不一致。</para></summary>
    GroupFreeInodesMismatch,

    /// <summary>A group descriptor used-directory count differs from its inode table.
    /// <para>块组描述符已用目录计数与 inode 表不一致。</para></summary>
    GroupUsedDirsMismatch,

    /// <summary>A group descriptor unused-inode tail count differs from its inode bitmap.
    /// <para>块组描述符未用 inode 尾部计数与 inode 位图不一致。</para></summary>
    GroupInodeTableUnusedMismatch,

    /// <summary>A group descriptor initialization flag contradicts the group content.
    /// <para>块组描述符初始化标志与块组内容矛盾。</para></summary>
    GroupFlagMismatch,

    /// <summary>A block bitmap checksum does not match the bitmap bytes.
    /// <para>块位图校验和与位图字节不匹配。</para></summary>
    BlockBitmapChecksumMismatch,

    /// <summary>A block bitmap bit disagrees with the blocks derived from metadata and inodes.
    /// <para>块位图中某位与由元数据和 inode 推导的块占用不一致。</para></summary>
    BlockBitmapMismatch,

    /// <summary>A block is marked allocated in the block bitmap but no metadata or inode references it.
    /// <para>块在位图中标记为已分配，但没有任何元数据或 inode 引用它。</para></summary>
    BlockAllocatedButUnused,

    /// <summary>A metadata block or inode-referenced block is marked free in the block bitmap.
    /// <para>元数据块或被 inode 引用的块在位图中标记为空闲。</para></summary>
    BlockReferencedButFree,

    /// <summary>Block bitmap bits beyond the last filesystem block are not marked allocated.
    /// <para>块位图中超出最后一个文件系统块的位未标记为已分配。</para></summary>
    BlockBitmapPaddingMismatch,

    /// <summary>A physical block is claimed by more than one owner or overlaps filesystem metadata.
    /// <para>同一物理块被多个所有者声明或与文件系统元数据重叠。</para></summary>
    BlockDuplicateClaim,

    /// <summary>An inode bitmap checksum does not match the bitmap bytes.
    /// <para>inode 位图校验和与位图字节不匹配。</para></summary>
    InodeBitmapChecksumMismatch,

    /// <summary>An inode bitmap bit disagrees with the inode allocation state.
    /// <para>inode 位图中某位与 inode 分配状态不一致。</para></summary>
    InodeBitmapMismatch,

    /// <summary>An inode is marked allocated in the bitmap but its record is empty.
    /// <para>inode 在位图中标记为已分配，但其记录为空。</para></summary>
    InodeMarkedUnused,

    /// <summary>A directory entry references an inode that is marked free in the inode bitmap.
    /// <para>目录项引用的 inode 在 inode 位图中标记为空闲。</para></summary>
    InodeReferencedButFree,

    /// <summary>An inode checksum does not match its record bytes.
    /// <para>inode 校验和与记录字节不匹配。</para></summary>
    InodeChecksumMismatch,

    /// <summary>An allocated inode carries an invalid file type in its mode field.
    /// <para>已分配 inode 的模式字段包含非法文件类型。</para></summary>
    InodeModeInvalid,

    /// <summary>An inode link count differs from the number of directory references.
    /// <para>inode 链接计数与目录引用数不一致。</para></summary>
    InodeLinksMismatch,

    /// <summary>An inode block count differs from the blocks derived from its mapping and xattr block.
    /// <para>inode 块计数与由其映射及扩展属性块推导的块数不一致。</para></summary>
    InodeBlocksCountMismatch,

    /// <summary>An allocated, unreferenced inode still has directory references expected.
    /// <para>已分配但未被引用的 inode 本应有目录引用。</para></summary>
    InodeUnreferenced,

    /// <summary>An inode appears on the orphan list or carries orphan deletion metadata.
    /// <para>inode 出现在孤儿链表上或携带孤儿删除元数据。</para></summary>
    InodeOrphan,

    /// <summary>The orphan inode chain is malformed or leaves the valid inode range.
    /// <para>孤儿 inode 链表格式错误或超出有效 inode 范围。</para></summary>
    InodeOrphanListInvalid,

    /// <summary>An extent tree header magic, entry count or capacity field is invalid.
    /// <para>extent 树头部魔数、条目数或容量字段非法。</para></summary>
    ExtentHeaderInvalid,

    /// <summary>An extent entry has an invalid length or logical range.
    /// <para>extent 条目长度或逻辑范围非法。</para></summary>
    ExtentEntryInvalid,

    /// <summary>An extent maps physical blocks outside the filesystem.
    /// <para>extent 映射的物理块位于文件系统之外。</para></summary>
    ExtentOutOfRange,

    /// <summary>Two extent entries claim overlapping logical blocks.
    /// <para>两个 extent 条目声明的逻辑块范围重叠。</para></summary>
    ExtentOverlap,

    /// <summary>An extent tree depth exceeds the supported maximum or contradicts a child node.
    /// <para>extent 树深度超过上限或与子节点矛盾。</para></summary>
    ExtentDepthInvalid,

    /// <summary>An extent index points to a block outside the filesystem.
    /// <para>extent 索引指向文件系统之外的块。</para></summary>
    ExtentTreeBlockOutOfRange,

    /// <summary>An extent tree block checksum does not match its bytes.
    /// <para>extent 树块校验和与块字节不匹配。</para></summary>
    ExtentTreeBlockChecksumMismatch,

    /// <summary>An extent tree block is referenced more than once or forms a cycle.
    /// <para>extent 树块被多次引用或形成环路。</para></summary>
    ExtentTreeBlockShared,

    /// <summary>An extent index entry disagrees with the first logical block of its child.
    /// <para>extent 索引项与其子节点的首个逻辑块不一致。</para></summary>
    ExtentIndexInvalid,

    /// <summary>An indirect block pointer is invalid or points outside the filesystem.
    /// <para>间接块指针非法或指向文件系统之外。</para></summary>
    IndirectBlockInvalid,

    /// <summary>A directory entry has an invalid record length, name length or name bytes.
    /// <para>目录项的记录长度、名称长度或名称字节非法。</para></summary>
    DirectoryEntryInvalid,

    /// <summary>A directory entry references an inode number outside the valid range.
    /// <para>目录项引用的 inode 号超出有效范围。</para></summary>
    DirectoryEntryOutOfRange,

    /// <summary>A directory entry file type disagrees with the referenced inode mode.
    /// <para>目录项文件类型与被引用 inode 的模式不一致。</para></summary>
    DirectoryEntryTypeMismatch,

    /// <summary>A directory is missing its self entry or its self entry points elsewhere.
    /// <para>目录缺少自身条目或其自身条目指向别处。</para></summary>
    DirectoryDotMismatch,

    /// <summary>A directory parent entry is missing or points to the wrong directory.
    /// <para>目录父条目缺失或指向错误的目录。</para></summary>
    DirectoryDotDotMismatch,

    /// <summary>A directory block checksum or checksum tail is invalid.
    /// <para>目录块校验和或校验和尾部非法。</para></summary>
    DirectoryChecksumMismatch,

    /// <summary>A directory is missing an expected entry such as a dot entry or lost+found.
    /// <para>目录缺少预期条目，例如点条目或 lost+found。</para></summary>
    DirectoryMissingEntry,

    /// <summary>A directory contains more than one entry with the same name.
    /// <para>目录包含多个同名条目。</para></summary>
    DirectoryDuplicateName,

    /// <summary>The directory graph contains a cycle.
    /// <para>目录图包含环路。</para></summary>
    DirectoryCycle,

    /// <summary>A directory is referenced from more than one parent.
    /// <para>目录被多个父目录引用。</para></summary>
    DirectoryMultipleParents,

    /// <summary>A directory data block cannot be read through its inode mapping.
    /// <para>目录数据块无法通过其 inode 映射读取。</para></summary>
    DirectoryBlockOutOfRange,

    /// <summary>Directory traversal exceeded its configured depth or entry budget.
    /// <para>目录遍历超出配置的深度或条目预算。</para></summary>
    DirectoryBudgetExceeded,

    /// <summary>An extended attribute header is malformed.
    /// <para>扩展属性头部格式错误。</para></summary>
    XattrHeaderInvalid,

    /// <summary>An extended attribute entry is malformed or overlaps its container.
    /// <para>扩展属性条目格式错误或与其容器重叠。</para></summary>
    XattrEntryInvalid,

    /// <summary>An extended attribute value lies outside its container or exceeds the size limit.
    /// <para>扩展属性值超出其容器或超过大小上限。</para></summary>
    XattrValueOutOfRange,

    /// <summary>An extended attribute block checksum does not match its bytes.
    /// <para>扩展属性块校验和与块字节不匹配。</para></summary>
    XattrChecksumMismatch,

    /// <summary>An external extended attribute block reference count differs from the inode references.
    /// <para>外部扩展属性块的引用计数与 inode 引用数不一致。</para></summary>
    XattrRefCountMismatch,

    /// <summary>An inode points its extended attribute block outside the filesystem.
    /// <para>inode 将其扩展属性块指向文件系统之外。</para></summary>
    XattrBlockOutOfRange,

    /// <summary>An extended attribute name appears twice for one inode.
    /// <para>同一 inode 的扩展属性名称出现两次。</para></summary>
    XattrDuplicate,

    /// <summary>The journal superblock block is malformed or unreachable.
    /// <para>日志超级块格式错误或不可达。</para></summary>
    JournalSuperblockInvalid,

    /// <summary>The journal inode is missing, unallocated or has an invalid mapping.
    /// <para>日志 inode 缺失、未分配或其映射非法。</para></summary>
    JournalInodeInvalid,

    /// <summary>The issue budget was exhausted and further findings were not recorded.
    /// <para>问题数量预算已耗尽，后续发现未记录。</para></summary>
    IssueLimitReached,
}

/// <summary>File type classification of a dumped inode.
/// <para>转储 inode 的文件类型分类。</para></summary>
public enum Ext4MaintenanceEntryKind
{
    /// <summary>The inode has no valid type bits.
    /// <para>inode 没有有效类型位。</para></summary>
    Unknown,

    /// <summary>Regular file.
    /// <para>常规文件。</para></summary>
    RegularFile,

    /// <summary>Directory.
    /// <para>目录。</para></summary>
    Directory,

    /// <summary>Symbolic link.
    /// <para>符号链接。</para></summary>
    SymbolicLink,

    /// <summary>Character device node.
    /// <para>字符设备节点。</para></summary>
    CharacterDevice,

    /// <summary>Block device node.
    /// <para>块设备节点。</para></summary>
    BlockDevice,

    /// <summary>Named pipe.
    /// <para>命名管道。</para></summary>
    Fifo,

    /// <summary>Unix domain socket node.
    /// <para>Unix 域套接字节点。</para></summary>
    Socket,
}

/// <summary>Progress sample reported by maintenance operations.
/// <para>维护操作报告的进度样本。</para></summary>
public sealed class Ext4MaintenanceProgress
{
    /// <summary>Name of the current maintenance stage.
    /// <para>当前维护阶段名称。</para></summary>
    public required string Stage { get; init; }

    /// <summary>Number of processed items in the stage.
    /// <para>阶段内已处理项数。</para></summary>
    public int Processed { get; init; }

    /// <summary>Total number of items in the stage, or zero when unknown.
    /// <para>阶段内总项数，未知时为零。</para></summary>
    public int Total { get; init; }
}

/// <summary>One structured finding produced by check, repair or verification.
/// <para>检查、修复或验证产生的一条结构化发现。</para></summary>
public sealed class Ext4MaintenanceIssue
{
    /// <summary>Severity of the finding.
    /// <para>发现的严重级别。</para></summary>
    public Ext4MaintenanceSeverity Severity { get; init; }

    /// <summary>Stable category of the finding.
    /// <para>发现的稳定分类。</para></summary>
    public Ext4MaintenanceIssueKind Kind { get; init; }

    /// <summary>Human-readable English description of the finding.
    /// <para>发现的英文可读描述。</para></summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Relative filesystem path associated with the finding, when known.
    /// <para>与发现关联的相对文件系统路径（已知时）。</para></summary>
    public string? Path { get; init; }

    /// <summary>Inode number associated with the finding, when known.
    /// <para>与发现关联的 inode 号（已知时）。</para></summary>
    public uint? Inode { get; init; }

    /// <summary>Block number associated with the finding, when known.
    /// <para>与发现关联的块号（已知时）。</para></summary>
    public long? Block { get; init; }

    /// <summary>Block group index associated with the finding, when known.
    /// <para>与发现关联的块组编号（已知时）。</para></summary>
    public int? Group { get; init; }

    /// <summary>Whether a repair was applied for this finding.
    /// <para>是否已针对该发现应用修复。</para></summary>
    public bool Repaired { get; init; }

    /// <summary>Short description of the applied repair, when one was applied.
    /// <para>已应用修复的简短描述（应用了修复时）。</para></summary>
    public string? RepairAction { get; init; }
}

/// <summary>Bounds and reporting options shared by maintenance operations.
/// <para>维护操作共享的边界与报告选项。</para></summary>
public sealed class Ext4MaintenanceOptions
{
    /// <summary>Maximum number of findings recorded before scanning stops; must be positive.
    /// <para>扫描停止前记录的最大发现数；必须为正数。</para></summary>
    public int MaximumIssues { get; init; } = 100_000;

    /// <summary>Maximum directory nesting depth followed by traversal; must be positive.
    /// <para>遍历跟随的最大目录嵌套深度；必须为正数。</para></summary>
    public int MaximumDirectoryDepth { get; init; } = 256;

    /// <summary>Maximum total directory entries visited during traversal; must be positive.
    /// <para>遍历期间访问的最大目录条目总数；必须为正数。</para></summary>
    public long MaximumDirectoryEntries { get; init; } = 10_000_000;

    /// <summary>Optional progress sink invoked during long-running stages.
    /// <para>可选进度接收器，在长耗时阶段调用。</para></summary>
    public IProgress<Ext4MaintenanceProgress>? Progress { get; init; }

    /// <summary>Whether dumped extended attributes include their raw value bytes.
    /// <para>转储扩展属性时是否包含原始值字节。</para></summary>
    public bool IncludeXattrValues { get; init; } = true;

    internal void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumIssues);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumDirectoryDepth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumDirectoryEntries);
    }
}

/// <summary>Result of a read-only filesystem check.
/// <para>只读文件系统检查的结果。</para></summary>
public sealed class Ext4MaintenanceCheckResult
{
    /// <summary>Whether no error-severity finding remains.
    /// <para>是否不存在错误级别的发现。</para></summary>
    public bool IsClean { get; init; }

    /// <summary>All findings recorded during the check.
    /// <para>检查期间记录的全部发现。</para></summary>
    public IReadOnlyList<Ext4MaintenanceIssue> Issues { get; init; } = [];

    /// <summary>Number of error-severity findings.
    /// <para>错误级别发现数。</para></summary>
    public int ErrorCount { get; init; }

    /// <summary>Number of warning-severity findings.
    /// <para>警告级别发现数。</para></summary>
    public int WarningCount { get; init; }

    /// <summary>Number of findings marked as repaired.
    /// <para>标记为已修复的发现数。</para></summary>
    public int RepairedCount { get; init; }

    /// <summary>Human-readable English summary of the result.
    /// <para>结果的英文可读摘要。</para></summary>
    public string Summary { get; init; } = string.Empty;
}

/// <summary>Result of a repair operation on a private copy.
/// <para>在私有副本上执行修复操作的结果。</para></summary>
public sealed class Ext4MaintenanceRepairResult
{
    /// <summary>Whether the verification check after repair found no error-severity finding.
    /// <para>修复后的验证检查是否未发现错误级别问题。</para></summary>
    public bool IsClean { get; init; }

    /// <summary>All findings recorded during the repair pass, including repair markers.
    /// <para>修复阶段记录的全部发现，含修复标记。</para></summary>
    public IReadOnlyList<Ext4MaintenanceIssue> Issues { get; init; } = [];

    /// <summary>Findings that remain after the repair was applied and verified.
    /// <para>应用修复并验证后仍然存在的发现。</para></summary>
    public IReadOnlyList<Ext4MaintenanceIssue> RemainingIssues { get; init; } = [];

    /// <summary>Number of findings marked as repaired.
    /// <para>标记为已修复的发现数。</para></summary>
    public int RepairedCount { get; init; }

    /// <summary>Human-readable English summary of the result.
    /// <para>结果的英文可读摘要。</para></summary>
    public string Summary { get; init; } = string.Empty;
}

/// <summary>Result of a capacity resize or minimization operation.
/// <para>容量调整或最小化操作的结果。</para></summary>
public sealed class Ext4MaintenanceResizeResult
{
    /// <summary>Block count of the source filesystem before resizing.
    /// <para>容量调整前源文件系统的块数。</para></summary>
    public long OriginalBlockCount { get; init; }

    /// <summary>Block count of the published filesystem after resizing.
    /// <para>容量调整后已发布文件系统的块数。</para></summary>
    public long ResultBlockCount { get; init; }

    /// <summary>Byte length of the source filesystem before resizing.
    /// <para>容量调整前源文件系统的字节长度。</para></summary>
    public long OriginalSizeBytes { get; init; }

    /// <summary>Byte length of the published filesystem after resizing.
    /// <para>容量调整后已发布文件系统的字节长度。</para></summary>
    public long ResultSizeBytes { get; init; }

    /// <summary>Findings from the verification check run on the result.
    /// <para>对结果运行验证检查得到的发现。</para></summary>
    public IReadOnlyList<Ext4MaintenanceIssue> Issues { get; init; } = [];

    /// <summary>Whether the verification check found no error-severity finding.
    /// <para>验证检查是否未发现错误级别问题。</para></summary>
    public bool IsClean { get; init; }

    /// <summary>Human-readable English summary of the result.
    /// <para>结果的英文可读摘要。</para></summary>
    public string Summary { get; init; } = string.Empty;
}

/// <summary>Geometry and identity fields read from the superblock.
/// <para>从超级块读取的几何与身份字段。</para></summary>
public sealed class Ext4MaintenanceGeometry
{
    /// <summary>Filesystem block size in bytes.
    /// <para>文件系统块大小（字节）。</para></summary>
    public int BlockSize { get; init; }

    /// <summary>Total block count declared by the superblock.
    /// <para>超级块声明的总块数。</para></summary>
    public long BlockCount { get; init; }

    /// <summary>Total inode count declared by the superblock.
    /// <para>超级块声明的 inode 总数。</para></summary>
    public uint InodeCount { get; init; }

    /// <summary>Free block count declared by the superblock.
    /// <para>超级块声明的空闲块数。</para></summary>
    public long FreeBlockCount { get; init; }

    /// <summary>Free inode count declared by the superblock.
    /// <para>超级块声明的空闲 inode 数。</para></summary>
    public uint FreeInodeCount { get; init; }

    /// <summary>Reserved block count declared by the superblock.
    /// <para>超级块声明的保留块数。</para></summary>
    public long ReservedBlockCount { get; init; }

    /// <summary>First data block index.
    /// <para>首个数据块索引。</para></summary>
    public long FirstDataBlock { get; init; }

    /// <summary>Blocks per block group.
    /// <para>每个块组的块数。</para></summary>
    public long BlocksPerGroup { get; init; }

    /// <summary>Inodes per block group.
    /// <para>每个块组的 inode 数。</para></summary>
    public long InodesPerGroup { get; init; }

    /// <summary>Inode record size in bytes.
    /// <para>inode 记录大小（字节）。</para></summary>
    public int InodeSize { get; init; }

    /// <summary>Group descriptor size in bytes.
    /// <para>块组描述符大小（字节）。</para></summary>
    public int DescriptorSize { get; init; }

    /// <summary>Number of block groups.
    /// <para>块组数量。</para></summary>
    public int GroupCount { get; init; }

    /// <summary>Compatible feature flags.
    /// <para>兼容特性标志。</para></summary>
    public uint FeatureCompat { get; init; }

    /// <summary>Incompatible feature flags.
    /// <para>不兼容特性标志。</para></summary>
    public uint FeatureIncompat { get; init; }

    /// <summary>Read-only compatible feature flags.
    /// <para>只读兼容特性标志。</para></summary>
    public uint FeatureRoCompat { get; init; }

    /// <summary>Whether the filesystem carries a journal inode.
    /// <para>文件系统是否携带日志 inode。</para></summary>
    public bool HasJournal { get; init; }

    /// <summary>Whether metadata checksums are enabled.
    /// <para>是否启用元数据校验和。</para></summary>
    public bool HasMetadataChecksum { get; init; }

    /// <summary>Whether 64-bit block numbers and descriptors are enabled.
    /// <para>是否启用 64 位块号与描述符。</para></summary>
    public bool Is64Bit { get; init; }

    /// <summary>Volume name stored in the superblock.
    /// <para>超级块中存储的卷标。</para></summary>
    public string VolumeName { get; init; } = string.Empty;

    /// <summary>Last mounted path stored in the superblock.
    /// <para>超级块中存储的最后挂载路径。</para></summary>
    public string LastMountedPath { get; init; } = string.Empty;

    /// <summary>Filesystem UUID bytes.
    /// <para>文件系统 UUID 字节。</para></summary>
    public byte[] Uuid { get; init; } = [];

    /// <summary>Journal inode number, or zero when no journal exists.
    /// <para>日志 inode 号；无日志时为零。</para></summary>
    public uint JournalInode { get; init; }
}

/// <summary>Per-block-group descriptor and usage summary.
/// <para>单个块组的描述符与使用情况摘要。</para></summary>
public sealed class Ext4MaintenanceGroupInfo
{
    /// <summary>Zero-based block group index.
    /// <para>从零开始的块组编号。</para></summary>
    public int Index { get; init; }

    /// <summary>First block belonging to the group.
    /// <para>属于该组的首个块。</para></summary>
    public long FirstBlock { get; init; }

    /// <summary>Number of blocks in the group.
    /// <para>该组的块数。</para></summary>
    public long BlockCount { get; init; }

    /// <summary>Free blocks reported by the descriptor.
    /// <para>描述符报告的空闲块数。</para></summary>
    public long FreeBlocks { get; init; }

    /// <summary>Free inodes reported by the descriptor.
    /// <para>描述符报告的空闲 inode 数。</para></summary>
    public long FreeInodes { get; init; }

    /// <summary>Used directory inodes reported by the descriptor.
    /// <para>描述符报告的已用目录 inode 数。</para></summary>
    public long UsedDirectories { get; init; }

    /// <summary>Block number of the group block bitmap.
    /// <para>块组块位图的块号。</para></summary>
    public long BlockBitmapBlock { get; init; }

    /// <summary>Block number of the group inode bitmap.
    /// <para>块组 inode 位图的块号。</para></summary>
    public long InodeBitmapBlock { get; init; }

    /// <summary>First block of the group inode table.
    /// <para>块组 inode 表的首块。</para></summary>
    public long InodeTableBlock { get; init; }

    /// <summary>Raw group descriptor flags.
    /// <para>块组描述符原始标志。</para></summary>
    public ushort Flags { get; init; }

    /// <summary>Number of allocated blocks according to the block bitmap or uninitialized state.
    /// <para>按块位图或未初始化状态统计的已分配块数。</para></summary>
    public long UsedBlocks { get; init; }

    /// <summary>Number of allocated inodes according to the inode bitmap or uninitialized state.
    /// <para>按 inode 位图或未初始化状态统计的已分配 inode 数。</para></summary>
    public long UsedInodes { get; init; }

    /// <summary>Whether the block bitmap is flagged uninitialized.
    /// <para>块位图是否标记为未初始化。</para></summary>
    public bool IsBlockUninitialized { get; init; }

    /// <summary>Whether the inode bitmap is flagged uninitialized.
    /// <para>inode 位图是否标记为未初始化。</para></summary>
    public bool IsInodeUninitialized { get; init; }
}

/// <summary>Aggregate usage statistics of a filesystem image.
/// <para>文件系统镜像的汇总使用统计。</para></summary>
public sealed class Ext4MaintenanceStatistics
{
    /// <summary>Total inode slots in the filesystem.
    /// <para>文件系统中的 inode 槽位总数。</para></summary>
    public long TotalInodes { get; init; }

    /// <summary>Number of inodes marked allocated in the inode bitmaps.
    /// <para>inode 位图中标记为已分配的 inode 数。</para></summary>
    public long AllocatedInodes { get; init; }

    /// <summary>Number of inodes marked free in the inode bitmaps.
    /// <para>inode 位图中标记为空闲的 inode 数。</para></summary>
    public long FreeInodes { get; init; }

    /// <summary>Number of allocated directory inodes.
    /// <para>已分配目录 inode 数。</para></summary>
    public long DirectoryCount { get; init; }

    /// <summary>Number of allocated regular file inodes.
    /// <para>已分配常规文件 inode 数。</para></summary>
    public long RegularFileCount { get; init; }

    /// <summary>Number of allocated symbolic link inodes.
    /// <para>已分配符号链接 inode 数。</para></summary>
    public long SymbolicLinkCount { get; init; }

    /// <summary>Number of allocated special file inodes.
    /// <para>已分配特殊文件 inode 数。</para></summary>
    public long SpecialFileCount { get; init; }

    /// <summary>Number of blocks marked used in block bitmaps plus metadata.
    /// <para>块位图中标记已用的块数加入元数据块数。</para></summary>
    public long UsedBlocks { get; init; }

    /// <summary>Number of free blocks according to block bitmaps.
    /// <para>按块位图统计的空闲块数。</para></summary>
    public long FreeBlocks { get; init; }

    /// <summary>Number of data blocks referenced by allocated inodes.
    /// <para>已分配 inode 引用的数据块数。</para></summary>
    public long TotalDataBlocks { get; init; }

    /// <summary>Sum of logical file sizes across allocated inodes.
    /// <para>已分配 inode 的逻辑文件大小总和。</para></summary>
    public long TotalLogicalBytes { get; init; }

    /// <summary>Total number of extent runs across allocated inodes.
    /// <para>已分配 inode 的 extent 区段总数。</para></summary>
    public long ExtentCount { get; init; }

    /// <summary>Total number of extended attributes across allocated inodes.
    /// <para>已分配 inode 的扩展属性总数。</para></summary>
    public long ExtendedAttributeCount { get; init; }

    /// <summary>Number of allocated inodes reachable from the root directory.
    /// <para>从根目录可达的已分配 inode 数。</para></summary>
    public long ReachableInodes { get; init; }

    /// <summary>Number of allocated inodes not reachable from the root directory.
    /// <para>从根目录不可达的已分配 inode 数。</para></summary>
    public long UnreachableInodes { get; init; }
}

/// <summary>One contiguous extent mapping of an inode.
/// <para>某个 inode 的一段连续 extent 映射。</para></summary>
public sealed class Ext4MaintenanceExtentInfo
{
    /// <summary>First logical block of the extent.
    /// <para>该 extent 的首个逻辑块。</para></summary>
    public long LogicalBlock { get; init; }

    /// <summary>First physical block of the extent.
    /// <para>该 extent 的首个物理块。</para></summary>
    public long PhysicalBlock { get; init; }

    /// <summary>Number of blocks covered by the extent.
    /// <para>该 extent 覆盖的块数。</para></summary>
    public int Length { get; init; }

    /// <summary>Whether the extent is marked unwritten.
    /// <para>该 extent 是否标记为未写入。</para></summary>
    public bool Unwritten { get; init; }
}

/// <summary>One extended attribute of an inode.
/// <para>某个 inode 的一个扩展属性。</para></summary>
public sealed class Ext4MaintenanceXattrInfo
{
    /// <summary>Full extended attribute name including its namespace prefix.
    /// <para>包含命名空间前缀的完整扩展属性名。</para></summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Value length in bytes.
    /// <para>值长度（字节）。</para></summary>
    public int ValueLength { get; init; }

    /// <summary>Raw value bytes, or <see langword="null"/> when value output is disabled.
    /// <para>原始值字节；禁用值输出时为 <see langword="null"/>。</para></summary>
    public byte[]? Value { get; init; }
}

/// <summary>One parsed directory entry of a directory inode.
/// <para>目录 inode 中解析出的一个目录项。</para></summary>
public sealed class Ext4MaintenanceDirectoryEntryInfo
{
    /// <summary>Entry name.
    /// <para>条目名称。</para></summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Referenced inode number.
    /// <para>引用的 inode 号。</para></summary>
    public uint Inode { get; init; }

    /// <summary>Raw directory entry file type byte.
    /// <para>目录项原始文件类型字节。</para></summary>
    public byte FileType { get; init; }
}

/// <summary>Dumped attributes, mapping and references of one inode.
/// <para>单个 inode 的转储属性、映射与引用。</para></summary>
public sealed class Ext4MaintenanceInodeInfo
{
    /// <summary>Inode number.
    /// <para>inode 号。</para></summary>
    public uint InodeNumber { get; init; }

    /// <summary>File type classification decoded from the mode.
    /// <para>由模式解码得到的文件类型分类。</para></summary>
    public Ext4MaintenanceEntryKind Kind { get; init; }

    /// <summary>Raw mode including permission and file type bits.
    /// <para>包含权限与文件类型位的原始模式。</para></summary>
    public ushort Mode { get; init; }

    /// <summary>Owner user identifier.
    /// <para>所有者用户 ID。</para></summary>
    public uint Uid { get; init; }

    /// <summary>Owner group identifier.
    /// <para>所有者组 ID。</para></summary>
    public uint Gid { get; init; }

    /// <summary>Logical file size in bytes.
    /// <para>逻辑文件大小（字节）。</para></summary>
    public long Size { get; init; }

    /// <summary>Link count stored in the inode.
    /// <para>inode 中存储的链接计数。</para></summary>
    public ushort LinksCount { get; init; }

    /// <summary>Block count in 512-byte sectors stored in the inode.
    /// <para>inode 中存储的以 512 字节扇区计的块数。</para></summary>
    public long Blocks512 { get; init; }

    /// <summary>Raw inode flags.
    /// <para>inode 原始标志。</para></summary>
    public uint Flags { get; init; }

    /// <summary>Inode generation number.
    /// <para>inode 生成号。</para></summary>
    public uint Generation { get; init; }

    /// <summary>Project identifier when the inode supports it.
    /// <para>inode 支持时的项目标识符。</para></summary>
    public uint ProjectId { get; init; }

    /// <summary>Whether the inode is marked allocated in its inode bitmap.
    /// <para>inode 是否在其 inode 位图中标记为已分配。</para></summary>
    public bool Allocated { get; init; }

    /// <summary>Access timestamp in seconds.
    /// <para>访问时间戳（秒）。</para></summary>
    public uint AccessTime { get; init; }

    /// <summary>Change timestamp in seconds.
    /// <para>状态变更时间戳（秒）。</para></summary>
    public uint ChangeTime { get; init; }

    /// <summary>Modification timestamp in seconds.
    /// <para>修改时间戳（秒）。</para></summary>
    public uint ModificationTime { get; init; }

    /// <summary>Deletion timestamp in seconds, zero for live inodes.
    /// <para>删除时间戳（秒），存活 inode 为零。</para></summary>
    public uint DeletionTime { get; init; }

    /// <summary>Reachable filesystem paths referencing this inode.
    /// <para>引用该 inode 的可达文件系统路径。</para></summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>Decoded symbolic link target, when the inode is a symbolic link.
    /// <para>inode 为符号链接时解码得到的链接目标。</para></summary>
    public string? SymlinkTarget { get; init; }

    /// <summary>Data extents and indirect-mapped runs of the inode.
    /// <para>inode 的数据 extent 与间接映射区段。</para></summary>
    public IReadOnlyList<Ext4MaintenanceExtentInfo> Extents { get; init; } = [];

    /// <summary>Block numbers of extent tree or indirect pointer blocks owned by the inode.
    /// <para>inode 拥有的 extent 树或间接指针块的块号。</para></summary>
    public IReadOnlyList<long> ExtentTreeBlocks { get; init; } = [];

    /// <summary>Inline data payload length in bytes, zero when the inode is not inline.
    /// <para>内联数据载荷长度（字节），非内联 inode 为零。</para></summary>
    public int InlineDataLength { get; init; }

    /// <summary>Extended attributes of the inode.
    /// <para>inode 的扩展属性。</para></summary>
    public IReadOnlyList<Ext4MaintenanceXattrInfo> Xattrs { get; init; } = [];

    /// <summary>Parsed directory entries when the inode is a directory.
    /// <para>inode 为目录时解析得到的目录项。</para></summary>
    public IReadOnlyList<Ext4MaintenanceDirectoryEntryInfo> DirectoryEntries { get; init; } = [];
}

/// <summary>Result of dumping filesystem geometry, groups, statistics and inodes.
/// <para>转储文件系统几何、块组、统计与 inode 的结果。</para></summary>
public sealed class Ext4MaintenanceDumpResult
{
    /// <summary>Superblock geometry and identity facts.
    /// <para>超级块几何与身份信息。</para></summary>
    public required Ext4MaintenanceGeometry Geometry { get; init; }

    /// <summary>Per-group descriptor and usage summaries.
    /// <para>各块组描述符与使用情况摘要。</para></summary>
    public IReadOnlyList<Ext4MaintenanceGroupInfo> Groups { get; init; } = [];

    /// <summary>Aggregate usage statistics.
    /// <para>汇总使用统计。</para></summary>
    public required Ext4MaintenanceStatistics Statistics { get; init; }

    /// <summary>Dumped inode records, ordered by inode number.
    /// <para>按 inode 号排序的转储 inode 记录。</para></summary>
    public IReadOnlyList<Ext4MaintenanceInodeInfo> Inodes { get; init; } = [];
}