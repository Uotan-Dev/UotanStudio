using System.Text.Json.Serialization;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Rebuilding;

internal sealed class PreservedInodeEntry
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public ulong Inode { get; set; }
    public uint Flags { get; set; }
    public uint DeviceId { get; set; }
    public ushort Mode { get; set; }
    public uint Uid { get; set; }
    public uint Gid { get; set; }
    public string? SymlinkTarget { get; set; }
    public Dictionary<string, byte[]>? Xattrs { get; set; }
    public FileSystemInodeMetadata? Metadata { get; set; }

    /// <summary>Gets or sets the entry kind the capture recorded, as a locale-free member name: <c>File</c>,
    /// <c>Directory</c>, <c>Symlink</c>, <c>CharacterDevice</c>, <c>BlockDevice</c>, <c>Fifo</c> or <c>Socket</c>.
    /// It repeats the kind already carried by the high bits of <see cref="Mode"/> and exists so a rebuild never has
    /// to infer a kind from how a host decided to represent the entry; a document that predates the field leaves it
    /// <see langword="null"/> and the mode stays the only source.
    /// <para>获取或设置采集记录的条目类型，以不依赖语言环境的成员名表示：<c>File</c>、<c>Directory</c>、
    /// <c>Symlink</c>、<c>CharacterDevice</c>、<c>BlockDevice</c>、<c>Fifo</c> 或 <c>Socket</c>。它复述
    /// <see cref="Mode"/> 高位已携带的类型，存在的原因是让重建永远不必从宿主如何表示该条目去推断类型；早于该
    /// 字段的文档保持 <see langword="null"/>，此时模式仍是唯一来源。</para></summary>
    public string? EntryType { get; set; }

    /// <summary>Gets or sets the identifier every path naming the same inode shares, or <see langword="null"/>
    /// when the entry has no hard-link sibling.
    /// <para>获取或设置同一 inode 的每个路径共享的标识；条目没有硬链接同级时为 <see langword="null"/>。</para></summary>
    /// <value>A positive capture-assigned group number that is stable across the document but unrelated to the
    /// source inode number, so a rebuild keeps the relationship without replaying <see cref="Inode"/>.
    /// <para>采集分配的正分组号，在一次文档内稳定但无关源 inode 编号，使重建维持该关系而不重放
    /// <see cref="Inode"/>。</para></value>
    public int? HardlinkGroup { get; set; }

    /// <summary>Gets the identity the rebuild groups hard links by: the explicit group inside its own value
    /// space, or the recorded source inode for a document that predates the group field; zero means no sibling.
    /// <para>获取重建据以归并硬链接的标识：显式分组位于独立取值空间，早于该字段的文档则用记录的源 inode；
    /// 零表示没有同级。</para></summary>
    internal ulong HardlinkIdentity
        => HardlinkGroup is { } group ? 1UL << 63 | (uint)group : Inode;

    /// <summary>Projects this persisted entry onto the manifest entry the planners consume: the recorded kind is
    /// resolved once here, from the mode word when it carries one and from <see cref="EntryType"/> otherwise, and
    /// the timestamp, device number and attributes travel with it so a consumer never reads them from the host.
    /// <para>把本持久化条目投影为规划器消费的清单条目：类型在此一次性解析（模式字携带类型位时取自模式字，
    /// 否则取自 <see cref="EntryType"/>），时间戳、设备号与属性一并携带，使消费方永远不从宿主读取它们。</para></summary>
    /// <returns>The manifest entry for this path. <para>该路径的清单条目。</para></returns>
    /// <exception cref="InvalidDataException">The entry names no kind, names a kind its mode word contradicts, or
    /// carries a value only another kind can hold. <para>条目未指名类型、指名的类型与模式字矛盾，或携带了只有
    /// 其它类型才有的取值。</para></exception>
    internal FileSystemSourceEntry ToSourceEntry()
    {
        var kind = FileSystemSourceEntry.ResolveKind(Mode, EntryType);
        var entry = new FileSystemSourceEntry
        {
            Path = FileSystemEditPlan.Normalize(Path),
            Kind = kind,
            Mode = (Mode & 0xF000) != 0 ? Mode : (ushort)(Mode | FileSystemSourceEntry.TypeBitsOf(kind)),
            Uid = Uid,
            Gid = Gid,
            MtimeSeconds = Metadata?.ModificationTime?.Seconds ?? 0,
            MtimeNanoseconds = Metadata?.ModificationTime?.Nanoseconds ?? 0,
            SymlinkTarget = kind == FileSystemSourceEntryKind.Symlink ? SymlinkTarget ?? string.Empty : null,
            Rdev = kind is FileSystemSourceEntryKind.CharacterDevice or FileSystemSourceEntryKind.BlockDevice
                ? DeviceId
                : 0,
            HardlinkGroup = kind == FileSystemSourceEntryKind.RegularFile ? HardlinkGroup : null,
            Xattrs = Xattrs is { Count: > 0 } attributes ? attributes : null,
        };
        entry.Validate();
        return entry;
    }
}

/// <summary>
/// Filesystem preservation payload published inside the extraction metadata file. It merges the
/// structured override tables with the verified capture record, so one JSON document carries every
/// input a preserved rebuild needs and no sibling file or directory is written.
/// <para>发布在解包元数据文件内的文件系统保留负载。它把结构化覆盖表与已校验的采集记录合并到
/// 一处，使单个 JSON 文档即可承载受保留重建所需的全部输入，不再写出兄弟文件或目录。</para>
/// </summary>
internal sealed class FileSystemPreservationData
{
    /// <summary>Gets the payload schema version.<para>获取负载模式版本。</para></summary>
    public int Version { get; set; } = 1;
    /// <summary>Gets the format name the capture was taken from.<para>获取采集自的格式名。</para></summary>
    public string Format { get; set; } = "";
    /// <summary>Gets the partition name.<para>获取分区名。</para></summary>
    public string Partition { get; set; } = "";
    /// <summary>Gets the source image length in bytes.<para>获取源镜像字节长度。</para></summary>
    public long SourceLength { get; set; }
    /// <summary>Gets the digest of the whole source image, recorded so a preserved rebuild can report byte
    /// identity against the actual input instead of inferring it from its own output; empty when the capture
    /// recorded none.
    /// <para>获取整份源镜像的摘要；记录该值使受保留重建能针对真实输入报告字节一致性，而不是从自身产出推断；
    /// 采集时未记录则为空。</para></summary>
    public string SourceDigest { get; set; } = "";
    /// <summary>Gets the digest of the metadata document excluding this payload; a mismatch means the
    /// surrounding metadata was edited outside the supported edit paths.
    /// <para>获取不含本负载的元数据文档摘要；不一致表示上层元数据被受支持编辑路径之外的改动修改过。</para></summary>
    public string ConfigurationHash { get; set; } = "";
    /// <summary>Gets the serialized metadata document captured before this payload was attached.
    /// <para>获取附加本负载之前采集的元数据文档序列化结果。</para></summary>
    public string ConfigurationJson { get; set; } = "";
    /// <summary>Gets the aliased host path per image path for names the host cannot express directly.
    /// <para>获取宿主无法直接表达的名称所对应的镜像路径到宿主路径映射。</para></summary>
    public Dictionary<string, string> ImagePaths { get; set; } = [];
    /// <summary>Gets the partition key-value table (superblock/format keys).<para>获取分区键值表（superblock/格式键）。</para></summary>
    public Dictionary<string, string> PartitionInfo { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Gets the POSIX attribute table keyed by image path.<para>获取以镜像路径为键的 POSIX 属性表。</para></summary>
    public Dictionary<string, FsConfigEntry> FsConfig { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Gets the SELinux label table keyed by image path.<para>获取以镜像路径为键的 SELinux 标签表。</para></summary>
    public Dictionary<string, string> FileContexts { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Gets the inode entries read from the source image.<para>获取从源镜像读取的 inode 条目。</para></summary>
    public List<PreservedInodeEntry> ParsedEntries { get; set; } = [];
    /// <summary>Gets the source rebuild parameters captured at extraction.<para>获取解包时采集的源重建参数。</para></summary>
    public RebuildParameters? Rebuild { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FileSystemPreservationData))]
[JsonSerializable(typeof(RebuildParameters))]
[JsonSerializable(typeof(ErofsRebuildParameters))]
internal partial class FileSystemPreservationJsonContext : JsonSerializerContext;