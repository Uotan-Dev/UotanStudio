namespace UotanStudio.FileSystem.Ext4;

/// <summary>
/// Shared on-disk constants of the ext4 extended-attribute (xattr) format, used by both the parser and the builder.
/// <para>ext4 扩展属性（xattr）格式的共享磁盘常量，供解析器与构建器共同使用。</para>
/// </summary>
internal static class Ext4Xattr
{
    /// <summary>
    /// Magic at the start of an external xattr block and of the inode's inline xattr header.
    /// <para>外部 xattr 块与 inode 内联 xattr 头部起始处的幻数。</para>
    /// </summary>
    internal const uint Magic = 0xEA020000;

    /// <summary>
    /// Header size of an external extended-attribute block in bytes.
    /// <para>外部扩展属性块头部大小（字节）。</para>
    /// </summary>
    internal const int ExternalHeaderSize = 32;

    /// <summary>
    /// Header size of one extended-attribute entry in bytes.
    /// <para>单个扩展属性条目头部大小（字节）。</para>
    /// </summary>
    internal const int EntryHeaderSize = 16;

    /// <summary>
    /// Maximum accepted extended-attribute value size in bytes.
    /// <para>接受的扩展属性值大小上限（字节）。</para>
    /// </summary>
    internal const int MaxValueSize = 64 * 1024;

    /// <summary>
    /// Offset of the checksum field inside an external extended-attribute block header.
    /// <para>外部扩展属性块头部中校验和字段的偏移。</para>
    /// </summary>
    internal const int ChecksumOffset = 16;
}