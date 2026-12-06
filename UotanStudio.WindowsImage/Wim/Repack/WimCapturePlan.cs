namespace UotanStudio.WindowsImage.Wim.Repack;

/// <summary>Describes one verified resource that will be written into a rebuilt WIM. <para>描述将写入重建 WIM 的一个已校验资源。</para></summary>
public sealed record WimPlannedResource
{
    /// <summary>Gets the path of the source WIM owning the resource bytes. <para>获取拥有资源字节的源 WIM 路径。</para></summary>
    public required string SourcePath { get; init; }

    /// <summary>Gets the original resource table entry. <para>获取原始资源表条目。</para></summary>
    public required WimResourceInfo Entry { get; init; }

    /// <summary>Gets the verified SHA-1 of the uncompressed resource bytes. <para>获取未压缩资源字节经校验的 SHA-1。</para></summary>
    public required byte[] Hash { get; init; }

    /// <summary>Gets the resource flags that will be preserved, minus the compressed bit. <para>获取将保留的资源标志，已去掉压缩位。</para></summary>
    public required byte Flags { get; init; }

    /// <summary>Gets the owning WIM part number. <para>获取所属 WIM 分片编号。</para></summary>
    public required ushort PartNumber { get; init; }

    /// <summary>Gets or initializes the reference count accumulated from duplicate entries. <para>获取或初始化由重复条目累计的引用计数。</para></summary>
    public uint ReferenceCount { get; set; }

    /// <summary>Gets or initializes the byte offset assigned in the output WIM. <para>获取或初始化在输出 WIM 中分配的字节偏移。</para></summary>
    public long Offset { get; internal set; }

    /// <summary>Gets a value indicating whether this is an image metadata resource. <para>获取该资源是否为映像元数据资源。</para></summary>
    public bool IsMetadata => (Flags & 0x02) != 0;
}

/// <summary>Holds the verified layout of a WIM rebuild before any output file is touched. <para>在触碰任何输出文件之前保存 WIM 重建的已校验布局。</para></summary>
public sealed record WimCapturePlan
{
    /// <summary>Gets the absolute source WIM paths in manifest order. <para>按清单顺序获取源 WIM 的绝对路径。</para></summary>
    public required IReadOnlyList<string> SourcePaths { get; init; }

    /// <summary>Gets the deduplicated resource entries with their output offsets. <para>获取去重后的资源条目及其输出偏移。</para></summary>
    public required IReadOnlyList<WimPlannedResource> Resources { get; init; }

    /// <summary>Gets the UTF-16LE manifest bytes written to the output XML resource. <para>获取写入输出 XML 资源的 UTF-16LE 清单字节。</para></summary>
    public required byte[] XmlBytes { get; init; }

    /// <summary>Gets the 16-byte WIM identifier copied from the first source. <para>获取从第一个源复制的 16 字节 WIM 标识符。</para></summary>
    public required byte[] GuidBytes { get; init; }

    /// <summary>Gets the WIM version shared by all sources. <para>获取所有源共有的 WIM 版本。</para></summary>
    public required uint Version { get; init; }

    /// <summary>Gets the sanitized WIM header flags used for the uncompressed output. <para>获取用于未压缩输出的净化后 WIM 头标志。</para></summary>
    public required uint Flags { get; init; }

    /// <summary>Gets the source part number preserved in the output header. <para>获取在输出头中保留的源分片编号。</para></summary>
    public required ushort PartNumber { get; init; }

    /// <summary>Gets the source total part count preserved in the output header. <para>获取在输出头中保留的源分片总数。</para></summary>
    public required ushort TotalParts { get; init; }

    /// <summary>Gets the number of images in the rebuilt manifest. <para>获取重建清单中的映像数量。</para></summary>
    public required int ImageCount { get; init; }

    /// <summary>Gets the one-based boot image index in the rebuilt manifest. <para>获取重建清单中从一开始的启动映像索引。</para></summary>
    public required int BootIndex { get; init; }

    /// <summary>Gets the SHA-1 of the boot image metadata, or <see langword="null"/> when no source declares one. <para>获取启动映像元数据的 SHA-1；没有源声明启动映像时为 <see langword="null"/>。</para></summary>
    public required byte[]? BootMetadataHash { get; init; }

    /// <summary>Gets the output offset of the resource table. <para>获取资源表在输出中的偏移。</para></summary>
    public required long TableOffset { get; init; }

    /// <summary>Gets the output offset of the XML manifest resource. <para>获取 XML 清单资源在输出中的偏移。</para></summary>
    public required long XmlOffset { get; init; }

    /// <summary>Gets the output offset of the first resource payload. <para>获取第一个资源负载在输出中的偏移。</para></summary>
    public required long DataOffset { get; init; }

    /// <summary>Gets the expected output file length. <para>获取预期的输出文件长度。</para></summary>
    public required long OutputLength { get; init; }

    /// <summary>Gets the number of verified source resources before deduplication. <para>获取去重前已校验源资源的数量。</para></summary>
    public required long InputResourceCount { get; init; }

    /// <summary>Gets the requested output storage form. <para>获取请求的输出存储形态。</para></summary>
    public required WimOutputCompression OutputCompression { get; init; }
}