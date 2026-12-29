namespace UotanStudio.Firmware.Formats.HisiFwpkg;

/// <summary>
/// One image entry declared by a HiSilicon FWPKG package.
/// <para>海思 FWPKG 包声明的一个镜像条目。</para>
/// </summary>
/// <param name="Index">Zero-based position of the entry in the package table.
/// <para>条目在包表中的从零开始位置。</para></param>
/// <param name="Name">Decoded NUL-terminated image name as stored in the package; legacy entries decode as GB18030 (GBK superset) and new-format entries as UTF-8, malformed bytes become <c>U+FFFD</c>, and the field's last byte is reserved for NUL. May be empty, relative or contain path separators.
/// <para>从包中解码出的以 NUL 结尾的镜像名；旧版条目按 GB18030（GBK 超集）解码、新格式条目按 UTF-8 解码，畸形字节变为 <c>U+FFFD</c>，字段末尾字节保留给 NUL。可能为空、为相对路径或包含路径分隔符。</para></param>
/// <param name="OutputFileName">Sanitized file name, unique case-insensitively among the package's entries, safe to write directly inside the output directory.
/// <para>净化后的文件名，在包内各条目之间忽略大小写唯一，可直接安全写入输出目录。</para></param>
/// <param name="StartIndex">Declared absolute byte offset of the stored payload, validated against the package bounds.
/// <para>声明的已存储负载绝对字节偏移，已针对包边界校验。</para></param>
/// <param name="ImageSize">Payload length in bytes; <c>0</c> denotes an empty entry.
/// <para>负载字节长度；<c>0</c> 表示空条目。</para></param>
/// <param name="BurnAddress">Target flash address for the image; stored verbatim.
/// <para>烧写该镜像的 Flash 地址；原样存储。</para></param>
/// <param name="BurnSize">Erase or burn length specified by the entry; may exceed <paramref name="ImageSize"/>.
/// <para>条目指定的擦除或烧写长度；可能大于 <paramref name="ImageSize"/>。</para></param>
/// <param name="ImageType">Named image kind, or <see cref="HisiFwpkgImageType.Unknown"/> when the stored word is not in the known set.
/// <para>命名的镜像种类；存储字不在已知集合中时为 <see cref="HisiFwpkgImageType.Unknown"/>。</para></param>
/// <param name="TypeCode">Raw 32-bit type word as stored, preserved even for unknown kinds.
/// <para>原样存储的 32 位类型字，未知种类也保留。</para></param>
public sealed record HisiFwpkgImage(
    int Index,
    string Name,
    string OutputFileName,
    uint StartIndex,
    uint ImageSize,
    uint BurnAddress,
    uint BurnSize,
    HisiFwpkgImageType ImageType,
    uint TypeCode);

/// <summary>
/// Parsed HiSilicon FWPKG package header and its image table, with the CRC-16 verification outcome.
/// <para>解析后的海思 FWPKG 包头与其镜像表，以及 CRC-16 校验结果。</para>
/// </summary>
/// <param name="Flag">Header flag read at offset 0; determines the legacy or new layout.
/// <para>在偏移 0 读取的头部标志；决定旧格式或新格式布局。</para></param>
/// <param name="IsNewFormat">Whether the new layout with a 260-byte version name and 260-byte entry names is used.
/// <para>是否使用带 260 字节版本名与 260 字节条目名的布局。</para></param>
/// <param name="VersionName">Version name of a new-format package decoded as UTF-8 with malformed bytes replaced by <c>U+FFFD</c>; empty for the legacy layout or an empty field.
/// <para>按 UTF-8 解码的新格式包版本名，畸形字节替换为 <c>U+FFFD</c>；旧格式布局或字段为空时为空字符串。</para></param>
/// <param name="StoredCrc">CRC-16 word stored at offset 4 of the header.
/// <para>头部偏移 4 存储的 CRC-16 字。</para></param>
/// <param name="ComputedCrc">CRC-16 recomputed from <c>imageNum</c> through the end of the entry table with polynomial <c>0x1021</c>, init <c>0x0000</c>.
/// <para>使用多项式 <c>0x1021</c>、初值 <c>0x0000</c>，从 <c>imageNum</c> 重算到条目表末尾的 CRC-16。</para></param>
/// <param name="CrcMatches">Whether <see cref="StoredCrc"/> equals <see cref="ComputedCrc"/>; a mismatch still yields a parsed model.
/// <para><see cref="StoredCrc"/> 是否等于 <see cref="ComputedCrc"/>；不一致时仍返回解析后的模型。</para></param>
/// <param name="ImageCount">Declared image count; bounded to <see cref="HisiFwpkgFormat.MaximumImageCount"/> during parsing.
/// <para>声明的镜像数量；解析时限制在 <see cref="HisiFwpkgFormat.MaximumImageCount"/> 以内。</para></param>
/// <param name="TotalFileSize">Declared total package length in bytes, validated between the header end and the real file length.
/// <para>声明的包总字节长度，已校验位于头部末尾与实际文件长度之间。</para></param>
/// <param name="HeaderSize">Size in bytes of the common header, version name and entry table combined; payload offsets start at or after this value.
/// <para>公共头、版本名与条目表合计的字节数；负载偏移从该值或之后开始。</para></param>
/// <param name="Images">Parsed entries in table order. <para>按表顺序排列的已解析条目。</para></param>
public sealed record HisiFwpkgPackage(
    uint Flag,
    bool IsNewFormat,
    string VersionName,
    ushort StoredCrc,
    ushort ComputedCrc,
    bool CrcMatches,
    ushort ImageCount,
    uint TotalFileSize,
    int HeaderSize,
    IReadOnlyList<HisiFwpkgImage> Images);