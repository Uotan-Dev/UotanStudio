namespace UotanStudio.Comm.Protocols.Edl.FlashBundle;

/// <summary>
/// Represents a program or erase entry parsed from rawprogram XML.
/// <para>表示从 rawprogram XML 解析的 program 或 erase 条目。</para>
/// </summary>
public sealed class RawProgramEntry
{
    /// <summary>Gets whether this is an erase operation rather than an image or placeholder.
    /// <para>获取此条目是否为擦除操作，而非镜像或占位项。</para></summary>
    /// <value>Only an explicit <c>erase</c> element sets this during parsing.
    /// <para>解析时只有显式 <c>erase</c> 元素会设置此标志。</para></value>
    public bool IsErase { get; internal set; }

    internal bool UsesImplicitNandPartition { get; init; }

    /// <summary>
    /// Gets or sets the sector size in bytes for this program entry.
    /// <para>获取或设置此 program 条目的扇区大小（字节）。</para>
    /// </summary>
    /// <value>Value of the SECTOR_SIZE_IN_BYTES attribute; 0 when the XML omits it, in which case the bundle uses the configured or overridden sector size.
    /// <para>SECTOR_SIZE_IN_BYTES 属性的值；XML 未给出时为 0，此时本包使用配置或覆盖的扇区大小。</para></value>
    public long SectorSizeInBytes { get; set; }

    /// <summary>
    /// Gets or sets the number of partition sectors to program.
    /// <para>获取或设置待编程的分区扇区数量。</para>
    /// </summary>
    /// <value>Value of num_partition_sectors; 0 derives the count from the source length rounded up to a sector, and a filename-less entry with 0 sectors is skipped instead of erased.
    /// <para>num_partition_sectors 的值；0 表示按源文件长度向上取整到扇区推导；无文件名且为 0 的条目会被跳过而不是擦除。</para></value>
    public long NumPartitionSectors { get; set; }

    /// <summary>
    /// Gets or sets the filename of the image to program.
    /// <para>获取或设置待编程镜像的文件名。</para>
    /// </summary>
    /// <value>An empty program filename is a placeholder unless <see cref="FlashBundleOptions.EraseEmptyPrograms"/> is enabled.
    /// <para>program 的文件名为空表示占位项，除非启用了 <see cref="FlashBundleOptions.EraseEmptyPrograms"/>。</para></value>
    public string Filename { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the physical partition number on the target storage.
    /// <para>获取或设置目标存储的物理分区编号。</para>
    /// </summary>
    /// <value>Non-negative physical_partition_number (LUN on UFS); required for program, optional for NAND erase.
    /// <para>非负的 physical_partition_number（UFS 的 LUN）；program 必填，NAND 擦除可省略。</para></value>
    public int PhysicalPartitionNumber { get; set; }

    /// <summary>
    /// Gets or sets the start sector address, which can be numeric or a label string.
    /// <para>获取或设置起始扇区地址，可以是数字或标签字符串。</para>
    /// </summary>
    /// <value>Required XML address: decimal, <c>0x</c>-prefixed hex, or a <c>NUM_DISK_SECTORS-</c> relative form with an optional trailing dot.
    /// <para>XML 必填地址：十进制、<c>0x</c> 前缀十六进制或可带结尾句点的 <c>NUM_DISK_SECTORS-</c> 相对形式。</para></value>
    public string StartSector { get; set; } = "0";

    /// <summary>
    /// Gets or sets the file sector offset within the image file.
    /// <para>获取或设置镜像文件内的文件扇区偏移。</para>
    /// </summary>
    /// <value>Value of file_sector_offset; programming starts at that sector inside the source file, and the offset must be 0 for sparse images.
    /// <para>file_sector_offset 的值；编程从源文件内该扇区开始，sparse 镜像必须为 0。</para></value>
    public long FileSectorOffset { get; set; }

    /// <summary>
    /// Gets or sets the partition label name.
    /// <para>获取或设置分区标签名称。</para>
    /// </summary>
    /// <value>Value of the label attribute or empty; drives the case-insensitive label inclusion and exclusion filters and the progress display name.
    /// <para>label 属性的值或空字符串；驱动不区分大小写的标签包含/排除过滤，并用于进度显示名称。</para></value>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the image file is in sparse format.
    /// <para>获取或设置一个值，指示镜像文件是否为 sparse 格式。</para>
    /// </summary>
    /// <value>True when the sparse attribute is <c>true</c> or <c>1</c>; false entries are still sniffed for the sparse header magic before choosing the transfer path.
    /// <para>当 sparse 属性为 <c>true</c> 或 <c>1</c> 时为 true；即使为 false，选择传输路径前仍会嗅探 sparse 头魔数。</para></value>
    public bool IsSparse { get; set; }

    /// <summary>
    /// Gets or sets the uncompressed file size in bytes when the image is sparse.
    /// <para>获取或设置当镜像为 sparse 格式时的未压缩文件大小（字节）。</para>
    /// </summary>
    /// <value>Value of UNSPARSE_FILE_SIZE; 0 when the XML omits it, otherwise preflight requires it to equal the sparse image's logical length.
    /// <para>UNSPARSE_FILE_SIZE 的值；XML 未给出时为 0，否则预检要求其等于 sparse 镜像的逻辑长度。</para></value>
    public long UnsparseFileSize { get; set; }

    /// <summary>
    /// Gets or sets the number of pages per block (for NAND storage).
    /// <para>获取或设置每块的页数（用于 NAND 存储）。</para>
    /// </summary>
    /// <value>Value of the PAGES_PER_BLOCK attribute, 0 when the XML omits it; kept from the manifest for NAND geometry.
    /// <para>PAGES_PER_BLOCK 属性的值，XML 未给出时为 0；按清单保留以供 NAND 几何使用。</para></value>
    public int PagesPerBlock { get; set; }

    /// <summary>
    /// Gets or sets the last sector number (for NAND storage).
    /// <para>获取或设置最后扇区编号（用于 NAND 存储）。</para>
    /// </summary>
    /// <value>Value of the last_sector attribute, 0 when the XML omits it; kept from the manifest for NAND geometry.
    /// <para>last_sector 属性的值，XML 未给出时为 0；按清单保留以供 NAND 几何使用。</para></value>
    public long LastSector { get; set; }

    /// <summary>
    /// Gets or sets the slot number for dual-slot devices. Null indicates no slot specified.
    /// <para>获取或设置双槽位设备的槽位编号。Null 表示未指定槽位。</para>
    /// </summary>
    /// <value>Value of the slot attribute when present, otherwise <see langword="null"/>; the bundle's effective slot comes from <see cref="FlashBundleOptions.Slot"/> or the Firehose configuration.
    /// <para>存在 slot 属性时为其值，否则为 <see langword="null"/>；本包生效的槽位取自 <see cref="FlashBundleOptions.Slot"/> 或 Firehose 配置。</para></value>
    public int? Slot { get; set; }

    /// <summary>
    /// Gets or sets the full path to the source image file on disk (resolved against the
    /// firmware directory during parsing).
    /// <para>获取或设置磁盘上源镜像文件的完整路径（解析时按固件目录解析）。</para>
    /// </summary>
    /// <value>Resolved image path; empty for erase operations and placeholders.
    /// <para>解析后的镜像路径；擦除操作和占位项为空。</para></value>
    public string SourceFile { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the write digest declared by the manifest for this program entry.
    /// <para>获取或设置清单为本 program 条目声明的写入摘要。</para>
    /// </summary>
    /// <value>
    /// Value of the digest attribute, or <see langword="null"/> when the entry is not digest-bound. When
    /// present it must be the hexadecimal SHA-256 of exactly the bytes the program path puts on the wire, and
    /// the bundle refuses to write before comparing them.
    /// <para>digest 属性的值；条目不受摘要约束时为 <see langword="null"/>。存在时必须等于即将上线字节的
    /// SHA-256 十六进制表示，且本包在写入前必须完成比对。</para>
    /// </value>
    public string? Digest { get; set; }

    /// <summary>
    /// Gets or sets the base64 signature of <see cref="Digest"/> declared by the manifest.
    /// <para>获取或设置清单声明的、针对 <see cref="Digest"/> 的 Base64 签名。</para>
    /// </summary>
    /// <value>
    /// Value of the digest_signature attribute, or <see langword="null"/> when absent. A digest-bound entry
    /// without a signature stays executable by the ordinary program path, because the target never receives a
    /// signature it did not ask for.
    /// <para>digest_signature 属性的值，缺失时为 <see langword="null"/>。没有签名的摘要绑定条目仍按普通
    /// 编程路径执行，因为目标不会接收它并未请求的签名。</para>
    /// </value>
    public string? DigestSignature { get; set; }

    /// <summary>
    /// Gets or sets the declared signature size in bytes.
    /// <para>获取或设置声明的签名字节大小。</para>
    /// </summary>
    /// <value>
    /// Value of the signature_size attribute; 0 when the XML omits it, and the bundle requires it to equal the
    /// decoded length of <see cref="DigestSignature"/> before emitting a signed digest command.
    /// <para>signature_size 属性的值；XML 未给出时为 0，且在发出带签名的摘要命令之前必须等于
    /// <see cref="DigestSignature"/> 的解码长度。</para>
    /// </value>
    public long SignatureSize { get; set; }

    /// <summary>
    /// Gets whether this entry declares a write digest that must be verified before and after programming.
    /// <para>获取本条目是否声明了必须在编程前后校验的写入摘要。</para>
    /// </summary>
    /// <value><see langword="true"/> when <see cref="Digest"/> carries a non-blank value.
    /// <para><see cref="Digest"/> 含非空白值时为 <see langword="true"/>。</para></value>
    public bool IsDigestBound => !string.IsNullOrWhiteSpace(Digest);

    /// <summary>
    /// Returns a string representation of the raw program entry.
    /// <para>返回 rawprogram 条目的字符串表示。</para>
    /// </summary>
    /// <returns>A string describing the program entry. <para>描述 program 条目的字符串。</para></returns>
    public override string ToString() =>
        $"RawProgram[Label={Label}, File={Filename}, StartSector={StartSector}, Sectors={NumPartitionSectors}]";
}