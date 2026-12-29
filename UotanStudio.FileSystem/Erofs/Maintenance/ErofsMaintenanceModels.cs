using UotanStudio.FileSystem.Erofs.Models;

namespace UotanStudio.FileSystem.Erofs.Maintenance;

/// <summary>Severity of one consistency finding. <para>单条一致性发现的严重级别。</para></summary>
public enum ErofsCheckSeverity
{
    /// <summary>Informational observation that does not affect image health. <para>不影响镜像健康的信息性观察。</para></summary>
    Info = 0,

    /// <summary>Metadata inconsistency that still leaves the image readable. <para>不影响读取但违反元数据一致性的问题。</para></summary>
    Warning = 1,

    /// <summary>Structural corruption that invalidates the affected object or the image. <para>使受影响对象或镜像无效的结构损坏。</para></summary>
    Error = 2,

    /// <summary>Damage that prevents any further inspection of the image. <para>阻止继续检查镜像的损坏。</para></summary>
    Critical = 3,
}

/// <summary>Area of the image a consistency finding belongs to. <para>一致性发现所属的镜像区域。</para></summary>
public enum ErofsCheckCategory
{
    /// <summary>Image-wide geometry and bounds. <para>镜像级几何与边界。</para></summary>
    Image = 0,

    /// <summary>Superblock fields and records that follow the superblock. <para>超级块字段及其后的记录。</para></summary>
    Superblock = 1,

    /// <summary>Extra-device table and device streams. <para>额外设备表与设备流。</para></summary>
    DeviceTable = 2,

    /// <summary>Inode records and their metadata. <para>inode 记录及其元数据。</para></summary>
    Inode = 3,

    /// <summary>Directory payloads, entries and links. <para>目录负载、条目与链接。</para></summary>
    Directory = 4,

    /// <summary>Extent records. <para>extent 记录。</para></summary>
    Extent = 5,

    /// <summary>Compression headers, indexes and pcluster references. <para>压缩头、索引与 pcluster 引用。</para></summary>
    Compression = 6,

    /// <summary>Chunk-based mapping tables and chunk data. <para>chunk 映射表与 chunk 数据。</para></summary>
    Chunk = 7,

    /// <summary>Inline and shared extended attributes. <para>内联与共享扩展属性。</para></summary>
    Xattr = 8,

    /// <summary>Payload decoding and verification. <para>负载解码与验证。</para></summary>
    Data = 9,

    /// <summary>Configured inspection budgets. <para>配置的检查预算。</para></summary>
    Budget = 10,
}

/// <summary>Stable identifier of one consistency finding. <para>单条一致性发现的稳定标识。</para></summary>
public enum ErofsIssueCode
{
    /// <summary>The image is shorter than a superblock window. <para>镜像短于超级块窗口。</para></summary>
    ImageTooSmall,
    /// <summary>The superblock magic is absent or wrong. <para>缺少超级块魔数或魔数错误。</para></summary>
    SuperblockMagic,
    /// <summary>The block-size shift is outside the defined range. <para>块大小位移超出定义范围。</para></summary>
    SuperblockBlockSize,
    /// <summary>The directory block shift differs from the filesystem block shift. <para>目录块位移与文件系统块位移不同。</para></summary>
    SuperblockDirectoryBlockSize,
    /// <summary>The declared superblock extension slots extend past the image. <para>声明的超级块扩展槽位超出镜像范围。</para></summary>
    SuperblockExtension,
    /// <summary>The stored superblock checksum differs from the computed checksum. <para>存储的超级块校验和与计算结果不同。</para></summary>
    SuperblockChecksum,
    /// <summary>The incompatible feature word carries undefined bits. <para>不兼容特性字携带未定义位。</para></summary>
    SuperblockUnknownFeature,
    /// <summary>The compression algorithm bitmap names undefined algorithms. <para>压缩算法位图指名未定义算法。</para></summary>
    SuperblockCompressionBitmap,
    /// <summary>A compression configuration record is malformed or out of bounds. <para>压缩配置记录非法或越界。</para></summary>
    SuperblockCompressionConfig,
    /// <summary>The fixed sub-second field is not below one second. <para>固定亚秒字段不小于一秒。</para></summary>
    SuperblockBuildTimeNanoseconds,
    /// <summary>The metadata-box feature, its nid or its superblock extension is inconsistent. <para>元数据盒特性、nid 或超级块扩展不一致。</para></summary>
    SuperblockMetaboxFeature,
    /// <summary>The packed inode reference is inconsistent. <para>packed inode 引用不一致。</para></summary>
    SuperblockPackedNid,
    /// <summary>The inode-shared extended-attribute prefix index is out of range. <para>inode 共享扩展属性前缀索引越界。</para></summary>
    SuperblockIsharePrefix,
    /// <summary>A reserved or unused superblock field carries an unexpected value. <para>保留或未用超级块字段携带意外值。</para></summary>
    SuperblockReservedField,
    /// <summary>The superblock inode count disagrees with the reachable inode set. <para>超级块 inode 计数与可达 inode 集不一致。</para></summary>
    SuperblockInodeCount,
    /// <summary>The declared block count does not match the primary stream. <para>声明的块数与主流不一致。</para></summary>
    ImageBlockCount,
    /// <summary>The metadata base block is outside the primary device. <para>元数据基址块超出主设备。</para></summary>
    MetaBlockAddress,
    /// <summary>Extra devices are declared without the device-table feature. <para>声明了额外设备却未声明设备表特性。</para></summary>
    DeviceTableFeature,
    /// <summary>The device-table offset or extent is outside the primary device. <para>设备表偏移或范围超出主设备。</para></summary>
    DeviceTableOffset,
    /// <summary>A device slot is malformed or overlaps reserved data. <para>设备槽位非法或与保留数据重叠。</para></summary>
    DeviceTableSlot,
    /// <summary>A device slot unified start block is not contiguous. <para>设备槽位统一起始块不连续。</para></summary>
    DeviceTableUnifiedAddress,
    /// <summary>A device stream is missing or disagrees with its slot. <para>设备流缺失或与其槽位不一致。</para></summary>
    DeviceTableStream,
    /// <summary>An inode record cannot be decoded. <para>inode 记录无法解码。</para></summary>
    InodeFormat,
    /// <summary>An inode mode names no defined file type. <para>inode 模式未指名已定义文件类型。</para></summary>
    InodeType,
    /// <summary>Inode metadata extends beyond its metadata source. <para>inode 元数据超出其元数据来源。</para></summary>
    InodeBounds,
    /// <summary>Inline inode data is out of bounds. <para>内联 inode 数据越界。</para></summary>
    InodeInlineData,
    /// <summary>Flat inode data is out of bounds. <para>平坦 inode 数据越界。</para></summary>
    InodeFlatData,
    /// <summary>An inode link count disagrees with the directory references. <para>inode 链接数与目录引用不一致。</para></summary>
    InodeLinkCount,
    /// <summary>An inode record has inconsistent metadata geometry. <para>inode 记录的元数据几何不一致。</para></summary>
    InodeMetadata,
    /// <summary>A directory uses a data layout that cannot be expanded. <para>目录使用无法展开的数据布局。</para></summary>
    DirectoryDataLayout,
    /// <summary>A directory payload is out of bounds or unreadable. <para>目录负载越界或不可读。</para></summary>
    DirectoryPayload,
    /// <summary>A directory block is malformed. <para>目录块非法。</para></summary>
    DirectoryMalformed,
    /// <summary>A directory entry name is empty, invalid or contains a forbidden character. <para>目录条目名为空、非法或含禁止字符。</para></summary>
    DirectoryName,
    /// <summary>A directory entry reserved byte is not zero. <para>目录条目保留字节不为零。</para></summary>
    DirectoryReservedByte,
    /// <summary>A directory entry file type disagrees with its inode mode. <para>目录条目文件类型与其 inode 模式不一致。</para></summary>
    DirectoryFileType,
    /// <summary>A directory contains duplicate entry names. <para>目录含重复条目名。</para></summary>
    DirectoryDuplicateName,
    /// <summary>Directory entry names are not in ascending byte order. <para>目录条目名未按字节升序排列。</para></summary>
    DirectoryOrder,
    /// <summary>A dot entry points at the wrong directory. <para>点条目指向错误的目录。</para></summary>
    DirectoryDotEntry,
    /// <summary>A directory is referenced as a child more than once or forms a cycle. <para>目录被多次作为子目录引用或形成环。</para></summary>
    DirectoryLoop,
    /// <summary>An extended-attribute table or ibody is malformed or out of bounds. <para>扩展属性表或 ibody 非法或越界。</para></summary>
    XattrMalformed,
    /// <summary>The extended-attribute prefix table is out of bounds or malformed. <para>扩展属性前缀表越界或非法。</para></summary>
    XattrPrefixTable,
    /// <summary>A shared extended-attribute reference is out of bounds or malformed. <para>共享扩展属性引用越界或非法。</para></summary>
    XattrSharedArea,
    /// <summary>An inode carries duplicate extended-attribute names. <para>inode 携带重复扩展属性名。</para></summary>
    XattrDuplicateName,
    /// <summary>The extended-attribute name filter word disagrees with the attribute names. <para>扩展属性名称过滤字与属性名不一致。</para></summary>
    XattrNameFilter,
    /// <summary>A compression map header is malformed or out of bounds. <para>压缩映射头非法或越界。</para></summary>
    CompressionMapHeader,
    /// <summary>A compression index entry or index area is malformed or out of bounds. <para>压缩索引条目或索引区非法或越界。</para></summary>
    CompressionIndex,
    /// <summary>A pcluster reference is out of bounds or inconsistently sized. <para>pcluster 引用越界或尺寸不一致。</para></summary>
    CompressionPcluster,
    /// <summary>An extent record or extent area is malformed or out of bounds. <para>extent 记录或 extent 区非法或越界。</para></summary>
    CompressionExtent,
    /// <summary>A fragment reference is out of bounds or lacks its packed inode. <para>fragment 引用越界或缺少 packed inode。</para></summary>
    CompressionFragment,
    /// <summary>The packed inode is missing, malformed or has an invalid layout. <para>packed inode 缺失、非法或布局无效。</para></summary>
    CompressionPackedInode,
    /// <summary>An inline compressed tail is out of bounds or inconsistently sized. <para>内联压缩尾部越界或尺寸不一致。</para></summary>
    CompressionTail,
    /// <summary>A chunk format word is invalid. <para>chunk 格式字无效。</para></summary>
    ChunkFormat,
    /// <summary>A chunk index table or entry is malformed or out of bounds. <para>chunk 索引表或条目非法或越界。</para></summary>
    ChunkIndex,
    /// <summary>Chunk data is out of bounds. <para>chunk 数据越界。</para></summary>
    ChunkData,
    /// <summary>A chunk references an unknown or unavailable device. <para>chunk 引用未知或不可用的设备。</para></summary>
    ChunkDevice,
    /// <summary>A payload failed to decode during verification. <para>负载在验证时解码失败。</para></summary>
    DataVerifyFailed,
    /// <summary>A decoded payload size differs from the inode size. <para>解码负载大小与 inode 大小不同。</para></summary>
    DataSizeMismatch,
    /// <summary>Payload verification was skipped because a referenced device stream is unavailable. <para>因引用的设备流不可用而跳过负载验证。</para></summary>
    DataDeviceUnavailable,
    /// <summary>Extraction failed for an entry. <para>条目解包失败。</para></summary>
    ExtractionFailed,
    /// <summary>The visited entry budget was exhausted. <para>已访问条目预算耗尽。</para></summary>
    BudgetEntries,
    /// <summary>The enumerated path-character budget was exhausted. <para>枚举路径字符预算耗尽。</para></summary>
    BudgetPathCharacters,
    /// <summary>The directory depth budget was exhausted. <para>目录深度预算耗尽。</para></summary>
    BudgetDepth,
    /// <summary>The issue budget was exhausted. <para>问题数量预算耗尽。</para></summary>
    BudgetIssues,
    /// <summary>The extent and index record budget was exhausted. <para>extent 与索引记录预算耗尽。</para></summary>
    BudgetExtentRecords,
    /// <summary>The verified payload byte budget was exhausted. <para>已验证负载字节预算耗尽。</para></summary>
    BudgetPayloadBytes,
    /// <summary>Verification could not be completed for an environmental reason. <para>因环境原因无法完成验证。</para></summary>
    VerificationIncomplete,
}

/// <summary>Safe metadata repair that can resolve a finding. <para>可解决该发现的元数据安全修复。</para></summary>
public enum ErofsRepairAction
{
    /// <summary>No safe repair is defined for the finding. <para>该发现没有定义安全修复。</para></summary>
    None = 0,

    /// <summary>Recomputes and stores the superblock checksum. <para>重新计算并写入超级块校验和。</para></summary>
    SuperblockChecksum = 1,

    /// <summary>Rewrites a directory entry file-type byte from its inode mode. <para>按 inode 模式重写目录条目文件类型字节。</para></summary>
    DirectoryFileType = 2,

    /// <summary>Rewrites an inline extended-attribute name filter word. <para>重写内联扩展属性名称过滤字。</para></summary>
    XattrNameFilter = 3,
}

/// <summary>File kind derived from an inode mode word. <para>由 inode 模式字导出的文件类型。</para></summary>
public enum ErofsEntryKind
{
    /// <summary>The mode names no defined file type. <para>模式未指名已定义文件类型。</para></summary>
    Unknown = 0,

    /// <summary>Regular file. <para>常规文件。</para></summary>
    RegularFile = 1,

    /// <summary>Directory. <para>目录。</para></summary>
    Directory = 2,

    /// <summary>Symbolic link. <para>符号链接。</para></summary>
    Symlink = 3,

    /// <summary>Character device. <para>字符设备。</para></summary>
    CharacterDevice = 4,

    /// <summary>Block device. <para>块设备。</para></summary>
    BlockDevice = 5,

    /// <summary>Named pipe (FIFO). <para>命名管道（FIFO）。</para></summary>
    Fifo = 6,

    /// <summary>Socket. <para>套接字。</para></summary>
    Socket = 7,
}

/// <summary>On-disk data layout of an inode. <para>inode 的磁盘数据布局。</para></summary>
public enum ErofsDumpDataLayout
{
    /// <summary>Flat block-addressed data. <para>按块寻址的平坦数据。</para></summary>
    Flat = 0,

    /// <summary>Flat prefix with an inline tail. <para>带内联尾部的平坦前缀。</para></summary>
    Inline = 1,

    /// <summary>Compressed layout with full logical-cluster indexes or extents. <para>使用完整逻辑簇索引或 extent 的压缩布局。</para></summary>
    Compressed = 2,

    /// <summary>Compressed layout with compact logical-cluster indexes. <para>使用紧凑逻辑簇索引的压缩布局。</para></summary>
    CompactIndexes = 3,

    /// <summary>Chunk-based layout. <para>chunk 布局。</para></summary>
    ChunkBased = 4,
}

/// <summary>Kind of one extent or pcluster run. <para>单个 extent 或 pcluster 区段的类型。</para></summary>
public enum ErofsDumpExtentKind
{
    /// <summary>Uncompressed data stored at a physical location. <para>存放在物理位置的未压缩数据。</para></summary>
    Plain = 0,

    /// <summary>Encoded pcluster data. <para>编码后的 pcluster 数据。</para></summary>
    Compressed = 1,

    /// <summary>Zero-filled run without stored data. <para>无存储数据的零填充区段。</para></summary>
    Zero = 2,

    /// <summary>Run stored in the packed inode. <para>存放在 packed inode 中的区段。</para></summary>
    Fragment = 3,
}

/// <summary>Storage that holds the bytes of an extent or pcluster. <para>存放 extent 或 pcluster 字节的存储位置。</para></summary>
public enum ErofsDumpStorage
{
    /// <summary>No stored bytes. <para>无存储字节。</para></summary>
    None = 0,

    /// <summary>Primary image bytes. <para>主镜像字节。</para></summary>
    Image = 1,

    /// <summary>Inode metadata bytes, including tails stored beside inode records. <para>inode 元数据字节，含存放在 inode 记录旁的尾部。</para></summary>
    Metadata = 2,

    /// <summary>Packed inode payload bytes. <para>packed inode 负载字节。</para></summary>
    PackedInode = 3,
}

/// <summary>Outcome of a metadata repair run. <para>元数据修复运行的结果。</para></summary>
public enum ErofsRepairStatus
{
    /// <summary>The input was already healthy and no repair was required. <para>输入已健康，无需修复。</para></summary>
    Healthy = 0,

    /// <summary>Safe repairs were applied and the result is healthy. <para>已应用安全修复，结果健康。</para></summary>
    Repaired = 1,

    /// <summary>Safe repairs were applied and the result is healthy with remaining warnings. <para>已应用安全修复，结果健康但仍有警告。</para></summary>
    RepairedWithWarnings = 2,

    /// <summary>One or more findings require recovery beyond safe metadata repair. <para>存在超出安全元数据修复范围的发现。</para></summary>
    Unrepairable = 3,

    /// <summary>No repair was applied because no repairable finding exists. <para>没有可修复发现，未应用修复。</para></summary>
    NoChanges = 4,
}

/// <summary>One consistency finding with its location and repair hint. <para>带位置与修复提示的单条一致性发现。</para></summary>
public sealed class ErofsCheckIssue
{
    /// <summary>Stable finding identifier. <para>稳定发现标识。</para></summary>
    public required ErofsIssueCode Code { get; init; }

    /// <summary>Severity of the finding. <para>发现的严重级别。</para></summary>
    public required ErofsCheckSeverity Severity { get; init; }

    /// <summary>Area of the image the finding belongs to. <para>发现所属的镜像区域。</para></summary>
    public required ErofsCheckCategory Category { get; init; }

    /// <summary>Diagnostic text in English. <para>英文诊断文本。</para></summary>
    public required string Message { get; init; }

    /// <summary>Image-relative path of the affected entry, when one applies. <para>受影响条目的镜像相对路径（适用时）。</para></summary>
    public string? Path { get; init; }

    /// <summary>Inode number of the affected inode, including the metadata-box flag when present. <para>受影响 inode 编号（存在时含元数据盒标志位）。</para></summary>
    public ulong? Inode { get; init; }

    /// <summary>Byte offset inside the primary image when the finding has one. <para>发现对应的主镜像内字节偏移（若存在）。</para></summary>
    public long? Offset { get; init; }

    /// <summary>Safe repair that can resolve the finding. <para>可解决该发现的安全修复。</para></summary>
    public ErofsRepairAction RepairAction { get; init; }

    /// <summary>Whether a safe repair is defined for the finding. <para>是否为该发现定义了安全修复。</para></summary>
    public bool Repairable => RepairAction != ErofsRepairAction.None;
}

/// <summary>Geometry decoded from the superblock and the primary stream. <para>由超级块与主流解码出的几何信息。</para></summary>
public sealed class ErofsImageGeometry
{
    /// <summary>Filesystem block size in bytes. <para>文件系统块字节大小。</para></summary>
    public required int BlockSize { get; init; }

    /// <summary>Declared primary device block count. <para>声明的主设备块数。</para></summary>
    public required ulong BlockCount { get; init; }

    /// <summary>Actual primary stream length in bytes. <para>主流实际字节长度。</para></summary>
    public required long ImageLength { get; init; }

    /// <summary>Metadata base block address. <para>元数据基址块地址。</para></summary>
    public required uint MetaBlockAddress { get; init; }

    /// <summary>Metadata base byte offset, derived from <see cref="MetaBlockAddress"/>. <para>由 <see cref="MetaBlockAddress"/> 导出的元数据基址字节偏移。</para></summary>
    public required long MetaByteOffset { get; init; }

    /// <summary>Shared extended-attribute area start block. <para>共享扩展属性区起始块。</para></summary>
    public required uint XattrBlockAddress { get; init; }

    /// <summary>Root inode number as resolved by the superblock. <para>超级块解析出的根 inode 编号。</para></summary>
    public required ulong RootNid { get; init; }

    /// <summary>Allocated inode count recorded by the superblock. <para>超级块记录的已分配 inode 数。</para></summary>
    public required ulong InodeCount { get; init; }

    /// <summary>Volume creation time in seconds since the Unix epoch. <para>卷创建时间（Unix 纪元起秒数）。</para></summary>
    public required ulong BuildTimeSeconds { get; init; }

    /// <summary>Fixed sub-second component of compact-inode timestamps. <para>紧凑 inode 时间戳的固定亚秒分量。</para></summary>
    public required uint BuildTimeNanoseconds { get; init; }

    /// <summary>Secondary build-time word stored by the superblock. <para>超级块存储的辅助构建时间字。</para></summary>
    public required uint BuildTimeFlags { get; init; }

    /// <summary>Volume UUID bytes decoded as a <see cref="Guid"/>. <para>按 <see cref="Guid"/> 解码的卷 UUID 字节。</para></summary>
    public required Guid Uuid { get; init; }

    /// <summary>Volume label stored by the superblock. <para>超级块存储的卷标。</para></summary>
    public required string VolumeName { get; init; }

    /// <summary>Compatible feature word. <para>兼容特性字。</para></summary>
    public required uint CompatFeatures { get; init; }

    /// <summary>Incompatible feature word. <para>不兼容特性字。</para></summary>
    public required uint IncompatFeatures { get; init; }

    /// <summary>Feature names decoded from both feature words. <para>由两个字解码出的特性名。</para></summary>
    public required IReadOnlyList<string> FeatureNames { get; init; }

    /// <summary>Stored superblock checksum word. <para>存储的超级块校验和字。</para></summary>
    public required uint SuperblockChecksum { get; init; }

    /// <summary>Whether the superblock checksum feature is declared. <para>是否声明超级块校验和特性。</para></summary>
    public required bool HasSuperblockChecksum { get; init; }

    /// <summary>Whether the device-table feature is declared. <para>是否声明设备表特性。</para></summary>
    public required bool HasDeviceTable { get; init; }

    /// <summary>Whether the metadata-box feature is declared. <para>是否声明元数据盒特性。</para></summary>
    public required bool HasMetabox { get; init; }

    /// <summary>Whether the big-pcluster feature is declared. <para>是否声明大 pcluster 特性。</para></summary>
    public required bool HasBigPcluster { get; init; }

    /// <summary>Whether the chunked-file feature is declared. <para>是否声明 chunk 文件特性。</para></summary>
    public required bool HasChunkedFile { get; init; }

    /// <summary>Whether the inline compressed-tail feature is declared. <para>是否声明内联压缩尾部特性。</para></summary>
    public required bool HasZtailpacking { get; init; }

    /// <summary>Whether the fragments feature is declared. <para>是否声明 fragment 特性。</para></summary>
    public required bool HasFragments { get; init; }

    /// <summary>Whether the extended-attribute prefix feature is declared. <para>是否声明扩展属性前缀特性。</para></summary>
    public required bool HasXattrPrefixes { get; init; }

    /// <summary>Whether the wide block-count and root fields are declared. <para>是否声明宽块计数与根字段。</para></summary>
    public required bool Has48Bit { get; init; }

    /// <summary>Whether compression configuration records follow the superblock. <para>超级块后是否跟随压缩配置记录。</para></summary>
    public required bool HasCompressionConfigs { get; init; }

    /// <summary>Compression configuration word from the superblock. <para>超级块的压缩配置字。</para></summary>
    public required ushort CompressionConfigurationBitmap { get; init; }

    /// <summary>Algorithms named by <see cref="CompressionConfigurationBitmap"/> when configuration records are present. <para>存在压缩配置记录时由 <see cref="CompressionConfigurationBitmap"/> 指名的算法。</para></summary>
    public required IReadOnlyList<ErofsCompressionAlgorithm> CompressionAlgorithms { get; init; }

    /// <summary>Extra device slot count declared by the superblock. <para>超级块声明的额外设备槽位数。</para></summary>
    public required ushort ExtraDeviceCount { get; init; }

    /// <summary>Superblock extension slot count. <para>超级块扩展槽位数。</para></summary>
    public required ushort SuperblockExtensionSlots { get; init; }

    /// <summary>Superblock byte length including extension slots. <para>含扩展槽位的超级块字节长度。</para></summary>
    public required int SuperblockByteLength { get; init; }
}

/// <summary>Counts of findings by severity and verification coverage. <para>按严重级别统计的发现数量与验证覆盖。</para></summary>
public sealed class ErofsCheckReport
{
    /// <summary>Decoded geometry, or <see langword="null"/> when the superblock could not be decoded. <para>解码出的几何信息；超级块无法解码时为 <see langword="null"/>。</para></summary>
    public ErofsImageGeometry? Geometry { get; init; }

    /// <summary>Findings in discovery order. <para>按发现顺序排列的问题。</para></summary>
    public required IReadOnlyList<ErofsCheckIssue> Issues { get; init; }

    /// <summary>Whether further findings were suppressed by the issue budget. <para>是否因问题预算而抑制了更多发现。</para></summary>
    public bool IssuesTruncated { get; init; }

    /// <summary>Whether payload decoding was requested. <para>是否请求了负载解码验证。</para></summary>
    public bool PayloadVerificationRequested { get; init; }

    /// <summary>Number of payloads decoded successfully. <para>成功解码的负载数量。</para></summary>
    public int VerifiedPayloadCount { get; init; }

    /// <summary>Total bytes produced by verified payloads. <para>已验证负载产出的总字节数。</para></summary>
    public long VerifiedPayloadBytes { get; init; }

    /// <summary>Number of critical findings. <para>严重级别为 Critical 的发现数。</para></summary>
    public int CriticalCount => Count(ErofsCheckSeverity.Critical);

    /// <summary>Number of error findings. <para>严重级别为 Error 的发现数。</para></summary>
    public int ErrorCount => Count(ErofsCheckSeverity.Error);

    /// <summary>Number of warning findings. <para>严重级别为 Warning 的发现数。</para></summary>
    public int WarningCount => Count(ErofsCheckSeverity.Warning);

    /// <summary>Number of informational findings. <para>严重级别为 Info 的发现数。</para></summary>
    public int InfoCount => Count(ErofsCheckSeverity.Info);

    /// <summary>Whether any critical or error finding exists. <para>是否存在 Critical 或 Error 发现。</para></summary>
    public bool HasErrors => CriticalCount > 0 || ErrorCount > 0;

    /// <summary>Whether the image is free of critical and error findings. <para>镜像是否不含 Critical 与 Error 发现。</para></summary>
    public bool IsHealthy => !HasErrors;

    /// <summary>Capability boundary of the maintenance entry point. <para>维护入口的能力边界。</para></summary>
    public ErofsMaintenanceCapabilities Capabilities => ErofsMaintenanceCapabilities.Instance;

    private int Count(ErofsCheckSeverity severity)
    {
        var count = 0;
        foreach (var issue in Issues)
        {
            if (issue.Severity == severity)
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>Budgets and switches for a read-only consistency check. <para>只读一致性检查的预算与开关。</para></summary>
public sealed class ErofsCheckOptions
{
    /// <summary>Whether every regular file and symlink payload is decoded and verified after structural checks. <para>结构检查后是否解码并验证每个常规文件与符号链接负载。</para></summary>
    public bool VerifyPayloads { get; set; }

    /// <summary>Positive budget for visited directory entries. <para>已访问目录条目的正整数预算。</para></summary>
    public int MaximumEntries { get; set; } = 1_000_000;

    /// <summary>Positive budget for the summed length of enumerated paths. <para>枚举路径总长度的正整数预算。</para></summary>
    public long MaximumPathCharacters { get; set; } = 16_777_216;

    /// <summary>Positive maximum directory depth. <para>目录最大深度的正整数上界。</para></summary>
    public int MaximumDepth { get; set; } = 512;

    /// <summary>Positive maximum number of recorded findings. <para>记录问题数量的正整数上限。</para></summary>
    public int MaximumIssues { get; set; } = 10_000;

    /// <summary>Positive budget for decoded payload bytes during verification. <para>验证期间已解码负载字节的正整数预算。</para></summary>
    public long MaximumVerifiedBytes { get; set; } = 1L << 34;

    /// <summary>Positive budget for extents, pclusters and chunk index entries. <para>extent、pcluster 与 chunk 索引条目的正整数预算。</para></summary>
    public int MaximumExtentRecords { get; set; } = 1_000_000;
}

/// <summary>Budgets and switches for a read-only image dump. <para>只读镜像转储的预算与开关。</para></summary>
public sealed class ErofsDumpOptions
{
    /// <summary>Whether an image with error findings is dumped instead of rejected. <para>存在 Error 发现时是否仍转储而不是拒绝。</para></summary>
    public bool AllowInconsistent { get; set; }

    /// <summary>Positive budget for visited directory entries. <para>已访问目录条目的正整数预算。</para></summary>
    public int MaximumEntries { get; set; } = 1_000_000;

    /// <summary>Positive budget for the summed length of enumerated paths. <para>枚举路径总长度的正整数预算。</para></summary>
    public long MaximumPathCharacters { get; set; } = 16_777_216;

    /// <summary>Positive maximum directory depth. <para>目录最大深度的正整数上界。</para></summary>
    public int MaximumDepth { get; set; } = 512;

    /// <summary>Positive maximum number of recorded findings. <para>记录问题数量的正整数上限。</para></summary>
    public int MaximumIssues { get; set; } = 10_000;

    /// <summary>Positive budget for extents, pclusters and chunk index entries. <para>extent、pcluster 与 chunk 索引条目的正整数预算。</para></summary>
    public int MaximumExtentRecords { get; set; } = 1_000_000;
}

/// <summary>Switches for safe metadata repair. <para>安全元数据修复的开关。</para></summary>
public sealed class ErofsRepairOptions
{
    /// <summary>Check budgets used before and after repair. <para>修复前后使用的检查预算。</para></summary>
    public ErofsCheckOptions CheckOptions { get; set; } = new();

    /// <summary>Whether a mismatched superblock checksum is recomputed. <para>是否重新计算不匹配的超级块校验和。</para></summary>
    public bool RepairSuperblockChecksum { get; set; } = true;

    /// <summary>Whether directory entry file-type bytes are rewritten from inode modes. <para>是否按 inode 模式重写目录条目文件类型字节。</para></summary>
    public bool RepairDirectoryFileTypes { get; set; } = true;

    /// <summary>Whether inline extended-attribute name filter words are rewritten. <para>是否重写内联扩展属性名称过滤字。</para></summary>
    public bool RepairXattrNameFilters { get; set; } = true;
}

/// <summary>Switches for extraction and extraction verification. <para>解包与解包验证的开关。</para></summary>
public sealed class ErofsExtractOptions
{
    /// <summary>Whether existing host files are overwritten. <para>是否覆盖已存在的宿主文件。</para></summary>
    public bool Overwrite { get; set; } = true;

    /// <summary>Whether extracted regular files are verified against their inode sizes. <para>是否按 inode 大小验证已解出的常规文件。</para></summary>
    public bool VerifyExtractedFiles { get; set; } = true;

    /// <summary>Check budgets used before extraction. <para>解包前使用的检查预算。</para></summary>
    public ErofsCheckOptions CheckOptions { get; set; } = new();
}

/// <summary>Capability boundary of EROFS image maintenance. <para>EROFS 镜像维护的能力边界。</para></summary>
public sealed class ErofsMaintenanceCapabilities
{
    /// <summary>Shared instance exposed by entry points and reports. <para>入口与报告共享的实例。</para></summary>
    public static ErofsMaintenanceCapabilities Instance { get; } = new();

    private ErofsMaintenanceCapabilities()
    {
    }

    /// <summary>Whether read-only consistency checking is provided. <para>是否提供只读一致性检查。</para></summary>
    public bool SupportsConsistencyCheck => true;

    /// <summary>Whether structured image statistics are provided. <para>是否提供结构化镜像统计。</para></summary>
    public bool SupportsDump => true;

    /// <summary>Whether safe metadata repair on a private copy is provided. <para>是否提供在私有副本上的安全元数据修复。</para></summary>
    public bool SupportsMetadataRepair => true;

    /// <summary>Whether optional extraction verification is provided. <para>是否提供可选的解包验证。</para></summary>
    public bool SupportsExtractionVerification => true;

    /// <summary>Whether capacity resize is provided. <para>是否提供容量调整。</para></summary>
    public bool SupportsResize => false;

    /// <summary>Whether capacity minimization is provided. <para>是否提供容量最小化。</para></summary>
    public bool SupportsMinimize => false;

    /// <summary>Statements describing the current capability boundary. <para>描述当前能力边界的说明。</para></summary>
    public IReadOnlyList<string> Notes { get; } =
    [
        "EROFS maintenance checks, dumps, repairs metadata and verifies extraction; it does not resize or minimize images.",
        "Repair applies only checksum, directory file-type and extended-attribute name-filter corrections on a private copy.",
        "Images are inspected as a flat block device; EROFS defines no block-group table.",
        "Extraction verifies flat and inline directory payloads; compressed directory payloads are reported as unsupported for extraction.",
        "Payload verification requires all referenced device streams; entries on unavailable devices are reported without failing the structural check.",
    ];
}

/// <summary>One device slot reported by a dump. <para>转储报告中的一个设备槽位。</para></summary>
public sealed class ErofsDumpDevice
{
    /// <summary>Device id; zero is the primary image. <para>设备 id；零为主镜像。</para></summary>
    public required int DeviceId { get; init; }

    /// <summary>Whether this is the primary device. <para>是否为主设备。</para></summary>
    public required bool IsPrimary { get; init; }

    /// <summary>Device tag bytes with trailing zeros removed. <para>去除尾随零后的设备标签字节。</para></summary>
    public required byte[] TagBytes { get; init; }

    /// <summary>Device tag decoded as UTF-8 text. <para>按 UTF-8 文本解码的设备标签。</para></summary>
    public required string Tag { get; init; }

    /// <summary>Device block count. <para>设备块数。</para></summary>
    public required ulong BlockCount { get; init; }

    /// <summary>Unified start block of the device. <para>设备的统一起始块。</para></summary>
    public required ulong UnifiedStartBlock { get; init; }

    /// <summary>Whether a stream for the device was supplied. <para>是否提供了该设备的流。</para></summary>
    public required bool IsPresent { get; init; }

    /// <summary>Supplied stream length in bytes, or <see langword="null"/> when absent. <para>提供的流字节长度；缺失时为 <see langword="null"/>。</para></summary>
    public long? AvailableBytes { get; init; }
}

/// <summary>One long extended-attribute name prefix table record. <para>一条长扩展属性名称前缀表记录。</para></summary>
public sealed class ErofsXattrPrefixRecord
{
    /// <summary>Built-in base prefix index. <para>内置基准前缀索引。</para></summary>
    public required byte BaseIndex { get; init; }

    /// <summary>Infix stored by the record. <para>记录存储的中缀。</para></summary>
    public required string Infix { get; init; }

    /// <summary>Full prefix text formed by the base prefix and the infix. <para>由基准前缀与中缀组成的完整前缀文本。</para></summary>
    public required string Prefix { get; init; }
}

/// <summary>Superblock metadata summary of a dump. <para>转储的超级块元数据摘要。</para></summary>
public sealed class ErofsDumpMetadata
{
    /// <summary>Stored superblock checksum. <para>存储的超级块校验和。</para></summary>
    public required uint Checksum { get; init; }

    /// <summary>Whether the superblock checksum feature is declared. <para>是否声明超级块校验和特性。</para></summary>
    public required bool HasSuperblockChecksum { get; init; }

    /// <summary>Compression configuration word. <para>压缩配置字。</para></summary>
    public required ushort CompressionConfigurationBitmap { get; init; }

    /// <summary>Device-table slot offset in 128-byte units. <para>以 128 字节为单位的设备表槽位偏移。</para></summary>
    public required ushort DeviceSlotOffset { get; init; }

    /// <summary>Packed inode number, or zero when absent. <para>packed inode 编号；不存在时为零。</para></summary>
    public required ulong PackedNid { get; init; }

    /// <summary>Description of the packed inode, or <see langword="null"/> when absent or unreadable. <para>packed inode 的描述；不存在或不可读时为 <see langword="null"/>。</para></summary>
    public ErofsDumpInode? PackedInode { get; init; }

    /// <summary>Metadata-box container inode number, or zero when absent. <para>元数据盒容器 inode 编号；不存在时为零。</para></summary>
    public required ulong MetaboxNid { get; init; }

    /// <summary>Description of the metadata-box container inode, or <see langword="null"/> when absent or unreadable. <para>元数据盒容器 inode 的描述；不存在或不可读时为 <see langword="null"/>。</para></summary>
    public ErofsDumpInode? MetaboxInode { get; init; }

    /// <summary>Uncompressed metadata-box byte length, or <see langword="null"/> when unavailable. <para>元数据盒解压后字节长度；不可用时为 <see langword="null"/>。</para></summary>
    public long? MetaboxDataLength { get; init; }

    /// <summary>Long prefix table record count. <para>长前缀表记录数。</para></summary>
    public required int XattrPrefixCount { get; init; }

    /// <summary>Long prefix table start offset in four-byte units. <para>以四字节为单位的长度前缀表起始偏移。</para></summary>
    public required uint XattrPrefixStart { get; init; }

    /// <summary>Decoded long prefix table records. <para>已解码的长前缀表记录。</para></summary>
    public required IReadOnlyList<ErofsXattrPrefixRecord> XattrPrefixes { get; init; }

    /// <summary>Shared extended-attribute area start block. <para>共享扩展属性区起始块。</para></summary>
    public required uint SharedXattrBlockAddress { get; init; }

    /// <summary>Shared extended-attribute area start byte offset. <para>共享扩展属性区起始字节偏移。</para></summary>
    public required long SharedXattrByteOffset { get; init; }

    /// <summary>Number of shared extended-attribute references resolved. <para>已解析的共享扩展属性引用数。</para></summary>
    public required int SharedXattrReferenceCount { get; init; }

    /// <summary>Highest referenced end offset inside the shared extended-attribute area, or zero when none. <para>共享扩展属性区内被引用的最高结束偏移；无引用时为零。</para></summary>
    public required long SharedXattrUsedBytes { get; init; }
}

/// <summary>One inode description in a dump. <para>转储中的单个 inode 描述。</para></summary>
public sealed class ErofsDumpInode
{
    /// <summary>Image-relative path, or a bracketed role name for hidden carrier inodes. <para>镜像相对路径，或隐藏承载 inode 的方括号角色名。</para></summary>
    public required string Path { get; init; }

    /// <summary>On-disk inode number, including the metadata-box flag when present. <para>磁盘 inode 编号（存在时含元数据盒标志位）。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>File kind decoded from the mode word. <para>由模式字解码出的文件类型。</para></summary>
    public required ErofsEntryKind Kind { get; init; }

    /// <summary>Raw 16-bit mode word. <para>原始 16 位模式字。</para></summary>
    public required ushort Mode { get; init; }

    /// <summary>Content size in bytes. <para>内容字节大小。</para></summary>
    public required ulong Size { get; init; }

    /// <summary>Owner user id. <para>属主用户 id。</para></summary>
    public required uint Uid { get; init; }

    /// <summary>Owner group id. <para>属主用户组 id。</para></summary>
    public required uint Gid { get; init; }

    /// <summary>Link count. <para>链接数。</para></summary>
    public required ulong LinkCount { get; init; }

    /// <summary>Modification time seconds since the Unix epoch. <para>Unix 纪元起的修改时间秒数。</para></summary>
    public required ulong ModificationTimeSeconds { get; init; }

    /// <summary>Modification time nanosecond component. <para>修改时间纳秒分量。</para></summary>
    public required uint ModificationTimeNanoseconds { get; init; }

    /// <summary>Whether the modification time fields are recorded by the inode. <para>修改时间字段是否由 inode 记录。</para></summary>
    public required bool HasModificationTime { get; init; }

    /// <summary>Whether the inode uses the extended record. <para>inode 是否使用扩展记录。</para></summary>
    public required bool IsExtended { get; init; }

    /// <summary>Whether the inode record is resident in the metadata box. <para>inode 记录是否常驻元数据盒。</para></summary>
    public required bool IsMetaboxResident { get; init; }

    /// <summary>Storage layout of the inode data. <para>inode 数据的存储布局。</para></summary>
    public required ErofsDumpDataLayout DataLayout { get; init; }

    /// <summary>Whether the inode data is stored in a compressed layout. <para>inode 数据是否以压缩布局存放。</para></summary>
    public required bool IsCompressed { get; init; }

    /// <summary>Single compression algorithm used by the inode data, or <see langword="null"/> when uncompressed or mixed. <para>inode 数据使用的单一压缩算法；未压缩或混合时为 <see langword="null"/>。</para></summary>
    public ErofsCompressionAlgorithm? CompressionAlgorithm { get; init; }

    /// <summary>Logical cluster size in bytes for compressed or chunk layouts, or <see langword="null"/> otherwise. <para>压缩或 chunk 布局的逻辑簇字节大小；其它布局为 <see langword="null"/>。</para></summary>
    public int? LogicalClusterSize { get; init; }

    /// <summary>Number of pcluster runs described for the inode. <para>为该 inode 描述的 pcluster 区段数。</para></summary>
    public int PclusterCount { get; init; }

    /// <summary>Number of extent records described for the inode. <para>为该 inode 描述的 extent 记录数。</para></summary>
    public int ExtentCount { get; init; }

    /// <summary>Number of chunk index entries described for the inode. <para>为该 inode 描述的 chunk 索引条目数。</para></summary>
    public int ChunkCount { get; init; }

    /// <summary>Physical bytes occupied by the inode data in its containing storage. <para>inode 数据在其所在存储中占用的物理字节数。</para></summary>
    public long StoredBytes { get; init; }

    /// <summary>Number of resolved extended attributes. <para>已解析扩展属性数量。</para></summary>
    public int XattrCount { get; set; }

    /// <summary>Whether the final compressed extent is stored in the inode metadata tail. <para>最后一个压缩区段是否存放在 inode 元数据尾部。</para></summary>
    public bool IsTailPacked { get; set; }

    /// <summary>Whether the inode is a whole-file fragment stored in the packed inode. <para>inode 是否为存放在 packed inode 中的整文件 fragment。</para></summary>
    public bool IsFragment { get; set; }
}

/// <summary>One directory entry in a dump. <para>转储中的单个目录条目。</para></summary>
public sealed class ErofsDumpDirectoryEntry
{
    /// <summary>Entry name. <para>条目名。</para></summary>
    public required string Name { get; init; }

    /// <summary>Image-relative path of the entry target. <para>条目目标的镜像相对路径。</para></summary>
    public required string Path { get; init; }

    /// <summary>Target inode number. <para>目标 inode 编号。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>File kind derived from the target inode mode. <para>由目标 inode 模式导出的文件类型。</para></summary>
    public required ErofsEntryKind Kind { get; init; }

    /// <summary>Raw directory entry file-type byte. <para>原始目录条目文件类型字节。</para></summary>
    public required byte RawFileType { get; init; }

    /// <summary>Whether the entry name is <c>.</c>. <para>条目名是否为 <c>.</c>。</para></summary>
    public bool IsDotEntry => Name == ".";

    /// <summary>Whether the entry name is <c>..</c>. <para>条目名是否为 <c>..</c>。</para></summary>
    public bool IsDotDotEntry => Name == "..";
}

/// <summary>One directory in a dump. <para>转储中的单个目录。</para></summary>
public sealed class ErofsDumpDirectory
{
    /// <summary>Image-relative directory path; the root is <c>.</c>. <para>目录的镜像相对路径；根为 <c>.</c>。</para></summary>
    public required string Path { get; init; }

    /// <summary>Directory inode number. <para>目录 inode 编号。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>Parent directory path, or <see langword="null"/> for the root. <para>父目录路径；根为 <see langword="null"/>。</para></summary>
    public string? ParentPath { get; init; }

    /// <summary>Directory payload size in bytes. <para>目录负载字节大小。</para></summary>
    public required ulong Size { get; init; }

    /// <summary>Directory entries in on-disk order. <para>按磁盘顺序排列的目录条目。</para></summary>
    public required IReadOnlyList<ErofsDumpDirectoryEntry> Entries { get; init; }
}

/// <summary>One extent or pcluster run in a dump. <para>转储中的单个 extent 或 pcluster 区段。</para></summary>
public sealed class ErofsDumpExtent
{
    /// <summary>Image-relative path of the first directory entry that references the inode. <para>引用该 inode 的首个目录条目的镜像相对路径。</para></summary>
    public required string Path { get; init; }

    /// <summary>Inode number. <para>inode 编号。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>Zero-based extent index within the inode. <para>inode 内的零基 extent 序号。</para></summary>
    public required int Index { get; init; }

    /// <summary>Run kind. <para>区段类型。</para></summary>
    public required ErofsDumpExtentKind Kind { get; init; }

    /// <summary>Logical start offset in bytes. <para>逻辑起始字节偏移。</para></summary>
    public required long LogicalOffset { get; init; }

    /// <summary>Logical length in bytes. <para>逻辑字节长度。</para></summary>
    public required long LogicalLength { get; init; }

    /// <summary>Byte offset inside the containing storage; zero for zero runs. <para>在所在存储内的字节偏移；零区段为零。</para></summary>
    public required long PhysicalOffset { get; init; }

    /// <summary>Physical byte length. <para>物理字节长度。</para></summary>
    public required long PhysicalLength { get; init; }

    /// <summary>Storage holding the bytes. <para>存放字节的存储位置。</para></summary>
    public required ErofsDumpStorage Storage { get; init; }

    /// <summary>Codec of a compressed run, or <see langword="null"/> otherwise. <para>压缩区段的编解码器；其它情况为 <see langword="null"/>。</para></summary>
    public ErofsCompressionAlgorithm? Algorithm { get; init; }

    /// <summary>Physical block count declared for a compressed pcluster. <para>压缩 pcluster 声明的物理块数。</para></summary>
    public int CompressedBlocks { get; init; }

    /// <summary>Whether the run is stored in the inode metadata tail. <para>区段是否存放在 inode 元数据尾部。</para></summary>
    public bool TailPacked { get; init; }

    /// <summary>Whether the run is marked as a partial reference. <para>区段是否标记为部分引用。</para></summary>
    public bool PartialReference { get; init; }

    /// <summary>Whether an uncompressed run uses the interlaced layout. <para>未压缩区段是否使用交错布局。</para></summary>
    public bool Interlaced { get; init; }
}

/// <summary>One chunk index entry in a dump. <para>转储中的单个 chunk 索引条目。</para></summary>
public sealed class ErofsDumpChunk
{
    /// <summary>Inode number. <para>inode 编号。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>Zero-based chunk index. <para>零基 chunk 序号。</para></summary>
    public required int Index { get; init; }

    /// <summary>Logical start offset in bytes. <para>逻辑起始字节偏移。</para></summary>
    public required long LogicalOffset { get; init; }

    /// <summary>Logical length in bytes. <para>逻辑字节长度。</para></summary>
    public required long LogicalLength { get; init; }

    /// <summary>Target device id. <para>目标设备 id。</para></summary>
    public required int DeviceId { get; init; }

    /// <summary>Start block inside the target device. <para>目标设备内的起始块。</para></summary>
    public required ulong StartBlock { get; init; }

    /// <summary>Byte offset inside the target device. <para>目标设备内的字节偏移。</para></summary>
    public required long PhysicalOffset { get; init; }

    /// <summary>Whether the chunk is a hole backed by zeros. <para>chunk 是否为全零空洞。</para></summary>
    public required bool IsHole { get; init; }
}

/// <summary>Resolved extended attributes of one inode. <para>单个 inode 已解析的扩展属性。</para></summary>
public sealed class ErofsDumpXattrSet
{
    /// <summary>Image-relative path of the inode. <para>inode 的镜像相对路径。</para></summary>
    public required string Path { get; init; }

    /// <summary>Inode number. <para>inode 编号。</para></summary>
    public required ulong Nid { get; init; }

    /// <summary>Resolved attribute entries. <para>已解析的属性条目。</para></summary>
    public required IReadOnlyList<ErofsXattrEntry> Entries { get; init; }

    /// <summary>Number of entries stored inline in the inode. <para>内联存放在 inode 中的条目数。</para></summary>
    public required int InlineCount { get; init; }

    /// <summary>Number of entries referenced from the shared area. <para>从共享区引用的条目数。</para></summary>
    public required int SharedCount { get; init; }
}

/// <summary>Compression totals for one codec. <para>单个编解码器的压缩统计。</para></summary>
public sealed class ErofsAlgorithmStatistics
{
    /// <summary>Codec. <para>编解码器。</para></summary>
    public required ErofsCompressionAlgorithm Algorithm { get; init; }

    /// <summary>Number of inodes that use the codec. <para>使用该编解码器的 inode 数。</para></summary>
    public required int InodeCount { get; init; }

    /// <summary>Number of pcluster runs encoded with the codec. <para>以该编解码器编码的 pcluster 区段数。</para></summary>
    public required long PclusterCount { get; init; }

    /// <summary>Logical bytes covered by the codec. <para>该编解码器覆盖的逻辑字节数。</para></summary>
    public required long LogicalBytes { get; init; }

    /// <summary>Stored bytes produced by the codec. <para>该编解码器产出的存储字节数。</para></summary>
    public required long StoredBytes { get; init; }
}

/// <summary>Compression and layout totals of the tree inodes. <para>树内 inode 的压缩与布局统计。</para></summary>
public sealed class ErofsCompressionStatistics
{
    /// <summary>Total tree inodes including the root. <para>含根在内的树内 inode 总数。</para></summary>
    public required long InodeCount { get; init; }

    /// <summary>Directory count. <para>目录数。</para></summary>
    public required long DirectoryCount { get; init; }

    /// <summary>Regular file count. <para>常规文件数。</para></summary>
    public required long FileCount { get; init; }

    /// <summary>Symbolic link count. <para>符号链接数。</para></summary>
    public required long SymlinkCount { get; init; }

    /// <summary>Special file count. <para>特殊文件数。</para></summary>
    public required long SpecialFileCount { get; init; }

    /// <summary>Inodes using the flat layout. <para>使用平坦布局的 inode 数。</para></summary>
    public required long FlatInodeCount { get; init; }

    /// <summary>Inodes using the inline layout. <para>使用内联布局的 inode 数。</para></summary>
    public required long InlineInodeCount { get; init; }

    /// <summary>Inodes using the full compressed layout. <para>使用完整压缩布局的 inode 数。</para></summary>
    public required long CompressedInodeCount { get; init; }

    /// <summary>Inodes using the compact-index compressed layout. <para>使用紧凑索引压缩布局的 inode 数。</para></summary>
    public required long CompactIndexInodeCount { get; init; }

    /// <summary>Inodes using the chunk layout. <para>使用 chunk 布局的 inode 数。</para></summary>
    public required long ChunkInodeCount { get; init; }

    /// <summary>Logical bytes of all tree inodes with stored data. <para>所有带存储数据的树内 inode 的逻辑字节数。</para></summary>
    public required long LogicalDataBytes { get; init; }

    /// <summary>Stored bytes of all tree inodes with stored data. <para>所有带存储数据的树内 inode 的存储字节数。</para></summary>
    public required long StoredDataBytes { get; init; }

    /// <summary>Logical-to-stored byte ratio, or zero when no stored bytes exist. <para>逻辑与存储字节比；无存储字节时为零。</para></summary>
    public required double CompressionRatio { get; init; }

    /// <summary>Total pcluster runs (plain, compressed and fragment). <para>pcluster 区段总数（明文、压缩与 fragment）。</para></summary>
    public required long PclusterCount { get; init; }

    /// <summary>Plain pcluster runs. <para>明文 pcluster 区段数。</para></summary>
    public required long PlainPclusterCount { get; init; }

    /// <summary>Encoded pcluster runs. <para>编码 pcluster 区段数。</para></summary>
    public required long CompressedPclusterCount { get; init; }

    /// <summary>Zero extents. <para>零 extent 数。</para></summary>
    public required long ZeroExtentCount { get; init; }

    /// <summary>Fragment extents. <para>fragment extent 数。</para></summary>
    public required long FragmentExtentCount { get; init; }

    /// <summary>Pcluster runs stored in inline metadata tails. <para>存放在内联元数据尾部的 pcluster 区段数。</para></summary>
    public required long TailPackedPclusterCount { get; init; }

    /// <summary>Pcluster runs marked as partial references. <para>标记为部分引用的 pcluster 区段数。</para></summary>
    public required long PartialReferenceCount { get; init; }

    /// <summary>Chunk index entries. <para>chunk 索引条目数。</para></summary>
    public required long ChunkCount { get; init; }

    /// <summary>Chunk entries stored as holes. <para>存为空洞的 chunk 条目数。</para></summary>
    public required long ChunkHoleCount { get; init; }

    /// <summary>Resolved extended-attribute entries across tree inodes. <para>树内 inode 的已解析扩展属性条目总数。</para></summary>
    public required long XattrEntryCount { get; init; }

    /// <summary>Shared extended-attribute entries across tree inodes. <para>树内 inode 的共享扩展属性条目总数。</para></summary>
    public required long SharedXattrEntryCount { get; init; }

    /// <summary>Per-codec totals for codecs present in the image. <para>镜像中出现的逐编解码器统计。</para></summary>
    public required IReadOnlyList<ErofsAlgorithmStatistics> Algorithms { get; init; }
}

/// <summary>Block usage summary of the primary image. <para>主镜像的块使用摘要。</para></summary>
public sealed class ErofsDumpBlockUsage
{
    /// <summary>Declared primary block count. <para>声明的主设备块数。</para></summary>
    public required ulong TotalBlocks { get; init; }

    /// <summary>Metadata base block address. <para>元数据基址块地址。</para></summary>
    public required uint MetadataBaseBlock { get; init; }

    /// <summary>Unique primary blocks referenced by inode data ranges. <para>inode 数据区间引用的主设备唯一块数。</para></summary>
    public required long ReferencedDataBlocks { get; init; }

    /// <summary>Byte length of the merged primary data ranges. <para>合并后的主设备数据区间字节长度。</para></summary>
    public required long ReferencedDataBytes { get; init; }
}

/// <summary>Structured read-only dump of an EROFS image. <para>EROFS 镜像的结构化只读转储。</para></summary>
public sealed class ErofsDumpReport
{
    private readonly Dictionary<string, ErofsDumpInode> _inodesByPath;
    private readonly Dictionary<ulong, ErofsDumpInode> _inodesByNid;
    private readonly Dictionary<string, ErofsDumpDirectory> _directoriesByPath;
    private readonly IReadOnlyList<ErofsDumpExtent> _extents;
    private readonly IReadOnlyList<ErofsDumpChunk> _chunks;
    private readonly IReadOnlyList<ErofsDumpXattrSet> _xattrs;

    internal ErofsDumpReport(ErofsImageGeometry geometry, IReadOnlyList<ErofsDumpDevice> devices,
        ErofsDumpMetadata metadata, ErofsDumpBlockUsage blockUsage, IReadOnlyList<ErofsDumpInode> inodes,
        IReadOnlyList<ErofsDumpDirectory> directories, IReadOnlyList<ErofsDumpExtent> extents,
        IReadOnlyList<ErofsDumpChunk> chunks, IReadOnlyList<ErofsDumpXattrSet> xattrs,
        ErofsCompressionStatistics compression, IReadOnlyList<ErofsCheckIssue> issues)
    {
        Geometry = geometry;
        Devices = devices;
        Metadata = metadata;
        BlockUsage = blockUsage;
        Inodes = inodes;
        Directories = directories;
        _extents = extents;
        _chunks = chunks;
        _xattrs = xattrs;
        Compression = compression;
        Issues = issues;
        _inodesByPath = new Dictionary<string, ErofsDumpInode>(StringComparer.Ordinal);
        _inodesByNid = new Dictionary<ulong, ErofsDumpInode>();
        foreach (var inode in inodes)
        {
            _inodesByPath.TryAdd(inode.Path, inode);
            _inodesByNid.TryAdd(inode.Nid, inode);
        }

        _directoriesByPath = new Dictionary<string, ErofsDumpDirectory>(StringComparer.Ordinal);
        foreach (var directory in directories)
        {
            _directoriesByPath.TryAdd(directory.Path, directory);
        }
    }

    /// <summary>Geometry decoded from the superblock and primary stream. <para>由超级块与主流解码出的几何信息。</para></summary>
    public ErofsImageGeometry Geometry { get; }

    /// <summary>Primary and extra device descriptions. <para>主设备与额外设备描述。</para></summary>
    public IReadOnlyList<ErofsDumpDevice> Devices { get; }

    /// <summary>Superblock metadata summary. <para>超级块元数据摘要。</para></summary>
    public ErofsDumpMetadata Metadata { get; }

    /// <summary>Primary block usage summary. <para>主设备块使用摘要。</para></summary>
    public ErofsDumpBlockUsage BlockUsage { get; }

    /// <summary>Inode descriptions in traversal order. <para>按遍历顺序排列的 inode 描述。</para></summary>
    public IReadOnlyList<ErofsDumpInode> Inodes { get; }

    /// <summary>Directory descriptions in traversal order. <para>按遍历顺序排列的目录描述。</para></summary>
    public IReadOnlyList<ErofsDumpDirectory> Directories { get; }

    /// <summary>Extent and pcluster descriptions, one set per inode. <para>extent 与 pcluster 描述，每个 inode 一组。</para></summary>
    public IReadOnlyList<ErofsDumpExtent> Extents => _extents;

    /// <summary>Chunk index descriptions. <para>chunk 索引描述。</para></summary>
    public IReadOnlyList<ErofsDumpChunk> Chunks => _chunks;

    /// <summary>Extended-attribute sets for inodes that carry attributes. <para>携带属性的 inode 的扩展属性集。</para></summary>
    public IReadOnlyList<ErofsDumpXattrSet> Xattrs => _xattrs;

    /// <summary>Compression and layout totals. <para>压缩与布局统计。</para></summary>
    public ErofsCompressionStatistics Compression { get; }

    /// <summary>Findings observed while dumping. <para>转储期间观察到的问题。</para></summary>
    public IReadOnlyList<ErofsCheckIssue> Issues { get; }

    /// <summary>Capability boundary of the maintenance entry point. <para>维护入口的能力边界。</para></summary>
    public ErofsMaintenanceCapabilities Capabilities => ErofsMaintenanceCapabilities.Instance;

    /// <summary>Finds the first inode reported at an image path. <para>查找指定镜像路径上的首个 inode。</para></summary>
    /// <param name="path">Image-relative path; the root is <c>.</c>. <para>镜像相对路径；根为 <c>.</c>。</para></param>
    /// <returns>The matching inode, or <see langword="null"/> when absent. <para>匹配的 inode；不存在时为 <see langword="null"/>。</para></returns>
    public ErofsDumpInode? FindInode(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _inodesByPath.GetValueOrDefault(path);
    }

    /// <summary>Finds the first inode with an inode number. <para>查找具有指定 inode 编号的首个 inode。</para></summary>
    /// <param name="nid">On-disk inode number including the metadata-box flag when present. <para>磁盘 inode 编号（存在时含元数据盒标志位）。</para></param>
    /// <returns>The matching inode, or <see langword="null"/> when absent. <para>匹配的 inode；不存在时为 <see langword="null"/>。</para></returns>
    public ErofsDumpInode? FindInode(ulong nid) => _inodesByNid.GetValueOrDefault(nid);

    /// <summary>Finds a directory by path. <para>按路径查找目录。</para></summary>
    /// <param name="path">Image-relative directory path; the root is <c>.</c>. <para>镜像相对目录路径；根为 <c>.</c>。</para></param>
    /// <returns>The matching directory, or <see langword="null"/> when absent. <para>匹配的目录；不存在时为 <see langword="null"/>。</para></returns>
    public ErofsDumpDirectory? GetDirectory(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _directoriesByPath.GetValueOrDefault(path);
    }

    /// <summary>Returns direct children of a directory. <para>返回目录的直接子项。</para></summary>
    /// <param name="directoryPath">Image-relative directory path; the root is <c>.</c>. <para>镜像相对目录路径；根为 <c>.</c>。</para></param>
    /// <returns>Child inodes in on-disk entry order; empty when the directory or a child is absent. <para>按磁盘条目顺序排列的子 inode；目录或子项缺失时为空。</para></returns>
    public IReadOnlyList<ErofsDumpInode> GetChildren(string directoryPath)
    {
        var directory = GetDirectory(directoryPath);
        if (directory is null)
        {
            return [];
        }

        var children = new List<ErofsDumpInode>(directory.Entries.Count);
        foreach (var entry in directory.Entries)
        {
            if (entry.IsDotEntry || entry.IsDotDotEntry)
            {
                continue;
            }

            if (_inodesByPath.TryGetValue(entry.Path, out var child))
            {
                children.Add(child);
            }
        }

        return children;
    }

    /// <summary>Returns extents of the inode at a path. <para>返回指定路径 inode 的 extent。</para></summary>
    /// <param name="path">Image-relative path. <para>镜像相对路径。</para></param>
    /// <returns>Extents in on-disk order; empty when the inode is absent or has none. <para>按磁盘顺序排列的 extent；inode 缺失或没有时为空。</para></returns>
    public IReadOnlyList<ErofsDumpExtent> GetExtents(string path)
    {
        var inode = FindInode(path);
        return inode is null ? [] : ExtentsFor(inode.Nid);
    }

    internal IReadOnlyList<ErofsDumpExtent> ExtentsFor(ulong nid)
    {
        var result = new List<ErofsDumpExtent>();
        foreach (var extent in _extents)
        {
            if (extent.Nid == nid)
            {
                result.Add(extent);
            }
        }

        return result;
    }

    /// <summary>Returns chunks of the inode at a path. <para>返回指定路径 inode 的 chunk。</para></summary>
    /// <param name="path">Image-relative path. <para>镜像相对路径。</para></param>
    /// <returns>Chunks in index order; empty when the inode is absent or has none. <para>按索引顺序排列的 chunk；inode 缺失或没有时为空。</para></returns>
    public IReadOnlyList<ErofsDumpChunk> GetChunks(string path)
    {
        var inode = FindInode(path);
        if (inode is null)
        {
            return [];
        }

        var result = new List<ErofsDumpChunk>();
        foreach (var chunk in _chunks)
        {
            if (chunk.Nid == inode.Nid)
            {
                result.Add(chunk);
            }
        }

        return result;
    }

    /// <summary>Returns extended attributes of the inode at a path. <para>返回指定路径 inode 的扩展属性。</para></summary>
    /// <param name="path">Image-relative path. <para>镜像相对路径。</para></param>
    /// <returns>Resolved attribute entries; empty when the inode is absent or has none. <para>已解析属性条目；inode 缺失或没有时为空。</para></returns>
    public IReadOnlyList<ErofsXattrEntry> GetXattrs(string path)
    {
        var inode = FindInode(path);
        if (inode is null)
        {
            return [];
        }

        foreach (var set in _xattrs)
        {
            if (set.Nid == inode.Nid)
            {
                return set.Entries;
            }
        }

        return [];
    }
}

/// <summary>One metadata repair applied to a private image copy. <para>应用到私有镜像副本上的一项元数据修复。</para></summary>
public sealed class ErofsRepairRecord
{
    /// <summary>Repair action applied. <para>应用的修复动作。</para></summary>
    public required ErofsRepairAction Action { get; init; }

    /// <summary>Byte offset inside the primary image. <para>主镜像内字节偏移。</para></summary>
    public required long Offset { get; init; }

    /// <summary>Image-relative path of the affected entry, when one applies. <para>受影响条目的镜像相对路径（适用时）。</para></summary>
    public string? Path { get; init; }

    /// <summary>Inode number of the affected inode, when one applies. <para>受影响 inode 编号（适用时）。</para></summary>
    public ulong? Inode { get; init; }

    /// <summary>Diagnostic description in English. <para>英文诊断描述。</para></summary>
    public required string Description { get; init; }
}

/// <summary>Outcome of a metadata repair run. <para>元数据修复运行的结果。</para></summary>
public sealed class ErofsRepairReport
{
    /// <summary>Input image path. <para>输入镜像路径。</para></summary>
    public required string InputPath { get; init; }

    /// <summary>Destination image path. <para>目标镜像路径。</para></summary>
    public required string OutputPath { get; init; }

    /// <summary>Overall repair outcome. <para>总体修复结果。</para></summary>
    public required ErofsRepairStatus Status { get; init; }

    /// <summary>Whether the repaired image was published to <see cref="OutputPath"/>. <para>修复后的镜像是否已发布到 <see cref="OutputPath"/>。</para></summary>
    public required bool OutputWritten { get; init; }

    /// <summary>Check report of the unchanged input. <para>未改动输入的检查报告。</para></summary>
    public required ErofsCheckReport InitialCheck { get; init; }

    /// <summary>Check report of the published image, of the repaired copy when publication was refused, or of the input when no repair was attempted. <para>已发布镜像的检查报告；发布被拒绝时为修复副本的检查报告；未尝试修复时为输入的检查报告。</para></summary>
    public required ErofsCheckReport FinalCheck { get; init; }

    /// <summary>Repairs applied to the private copy in application order. <para>按应用顺序排列的私有副本修复记录。</para></summary>
    public required IReadOnlyList<ErofsRepairRecord> Repairs { get; init; }

    /// <summary>Capability boundary of the maintenance entry point. <para>维护入口的能力边界。</para></summary>
    public ErofsMaintenanceCapabilities Capabilities => ErofsMaintenanceCapabilities.Instance;
}

/// <summary>Outcome of extraction or extraction verification. <para>解包或解包验证的结果。</para></summary>
public sealed class ErofsExtractionReport
{
    /// <summary>Input image path. <para>输入镜像路径。</para></summary>
    public required string InputPath { get; init; }

    /// <summary>Directory receiving extracted files. <para>接收解出文件的目录。</para></summary>
    public required string OutputDirectory { get; init; }

    /// <summary>Consistency report produced before extraction. <para>解包前生成的一致性报告。</para></summary>
    public required ErofsCheckReport Check { get; init; }

    /// <summary>Total tree entries processed. <para>处理的树条目总数。</para></summary>
    public required int EntryCount { get; init; }

    /// <summary>Regular files extracted. <para>解出的常规文件数。</para></summary>
    public required int FileCount { get; init; }

    /// <summary>Directories created or verified. <para>创建或验证的目录数。</para></summary>
    public required int DirectoryCount { get; init; }

    /// <summary>Symbolic links extracted. <para>解出的符号链接数。</para></summary>
    public required int SymlinkCount { get; init; }

    /// <summary>Special files skipped. <para>跳过的特殊文件数。</para></summary>
    public required int SpecialFileCount { get; init; }

    /// <summary>Bytes of extracted regular files. <para>解出的常规文件字节数。</para></summary>
    public required long ExtractedBytes { get; init; }

    /// <summary>Regular files whose extracted length was verified. <para>已验证解出长度的常规文件数。</para></summary>
    public required int VerifiedRegularFileCount { get; init; }

    /// <summary>Bytes of verified regular files. <para>已验证的常规文件字节数。</para></summary>
    public required long VerifiedBytes { get; init; }

    /// <summary>Number of symlinks materialized as text files because the host refused a link. <para>因宿主拒绝链接而改用文本文件物化的符号链接数。</para></summary>
    public required int SymlinkFallbackCount { get; init; }

    /// <summary>Whether the requested extraction verification completed. <para>请求的解包验证是否完成。</para></summary>
    public required bool IsVerified { get; init; }

    /// <summary>Capability boundary of the maintenance entry point. <para>维护入口的能力边界。</para></summary>
    public ErofsMaintenanceCapabilities Capabilities => ErofsMaintenanceCapabilities.Instance;
}