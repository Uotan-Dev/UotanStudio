namespace UotanStudio.FileSystem.Erofs.Models.Inodes;

internal enum ErofsInodeMetadataCreationType
{
    /// <summary>Record in the plain metadata area using the compact width.
    /// <para>记录位于普通元数据区，采用紧凑宽度。</para></summary>
    PlainCompact = 0,

    /// <summary>Record in the plain metadata area using the extended width.
    /// <para>记录位于普通元数据区，采用扩展宽度。</para></summary>
    PlainExtended = 1,

    /// <summary>Record resident in the METABOX container using the compact width.
    /// <para>记录常驻 METABOX 容器，采用紧凑宽度。</para></summary>
    MetaboxCompact = 2,

    /// <summary>Record resident in the METABOX container using the extended width.
    /// <para>记录常驻 METABOX 容器，采用扩展宽度。</para></summary>
    MetaboxExtended = 3,

    /// <summary>Record moved into the separate metadata zone using the compact width.
    /// <para>记录移入独立元数据区，采用紧凑宽度。</para></summary>
    MetazoneCompact = 4,

    /// <summary>Record moved into the separate metadata zone using the extended width.
    /// <para>记录移入独立元数据区，采用扩展宽度。</para></summary>
    MetazoneExtended = 5,
}

internal static class ErofsInodeMetadataCreationTypeExtensions
{
    extension(ErofsInodeMetadataCreationType type)
    {
        internal bool IsMetabox => type is ErofsInodeMetadataCreationType.MetaboxCompact or ErofsInodeMetadataCreationType.MetaboxExtended;

        internal bool IsMetazone => type is ErofsInodeMetadataCreationType.MetazoneCompact or ErofsInodeMetadataCreationType.MetazoneExtended;

        internal bool IsExtended => type is ErofsInodeMetadataCreationType.PlainExtended
            or ErofsInodeMetadataCreationType.MetaboxExtended
            or ErofsInodeMetadataCreationType.MetazoneExtended;
    }

    extension(ErofsInodeMetadataCreationType)
    {
        /// <summary>Builds the creation form from the record location and width flags.
        /// <para>由记录位置与宽度标志构造创建形态。</para></summary>
        /// <param name="inMetabox">Whether the record is resident in the METABOX container.
        /// <para>记录是否常驻 METABOX 容器。</para></param>
        /// <param name="metazone">Whether the metadata area was moved into the separate metadata zone; ignored
        /// when <paramref name="inMetabox"/> is set.
        /// <para>元数据区是否被移入独立元数据区；<paramref name="inMetabox"/> 置起时忽略。</para></param>
        /// <param name="extended">Whether the record uses the 64-byte extended width.
        /// <para>记录是否采用 64 字节扩展宽度。</para></param>
        /// <returns>The matching member.<para>对应的成员。</para></returns>
        internal static ErofsInodeMetadataCreationType From(bool inMetabox, bool metazone, bool extended)
        {
            return (inMetabox, metazone, extended) switch
            {
                (true, _, true) => ErofsInodeMetadataCreationType.MetaboxExtended,
                (true, _, false) => ErofsInodeMetadataCreationType.MetaboxCompact,
                (false, true, true) => ErofsInodeMetadataCreationType.MetazoneExtended,
                (false, true, false) => ErofsInodeMetadataCreationType.MetazoneCompact,
                (_, _, true) => ErofsInodeMetadataCreationType.PlainExtended,
                _ => ErofsInodeMetadataCreationType.PlainCompact,
            };
        }

        /// <summary>Parses the stored member name of a creation form.
        /// <para>解析创建形态保存的成员名。</para></summary>
        /// <param name="text">Stored text; <see langword="null"/> or an unknown name is rejected.
        /// <para>保存的文本；<see langword="null"/> 或未知名称被拒绝。</para></param>
        /// <param name="value">Parsed member when the call succeeds, otherwise the default value.
        /// <para>成功时为解析出的成员，否则为默认值。</para></param>
        /// <returns><see langword="true"/> when the text names a defined member.
        /// <para>文本指名已定义成员时为 <see langword="true"/>。</para></returns>
        internal static bool TryParse(string? text, out ErofsInodeMetadataCreationType value)
        {
            return Enum.TryParse<ErofsInodeMetadataCreationType>(text, ignoreCase: false, out value)
                && Enum.IsDefined(value);
        }
    }
}