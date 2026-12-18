namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Superblock feature bits of the F2FS format.
/// <para>F2FS 格式的超级块特性位。</para>
/// </summary>
[Flags]
internal enum F2fsPlannerFeature : uint
{
    None = 0,

    Encrypt = 0x0001,

    BlkZoned = 0x0002,

    AtomicWrite = 0x0004,

    ExtraAttr = 0x0008,

    ProjectQuota = 0x0010,

    InodeChecksum = 0x0020,

    FlexibleInlineXattr = 0x0040,

    QuotaInode = 0x0080,

    InodeCrtime = 0x0100,

    LostFound = 0x0200,

    Verity = 0x0400,

    SuperblockChecksum = 0x0800,

    Casefold = 0x1000,

    Compression = 0x2000,

    ReadOnly = 0x4000,

    DeviceAlias = 0x8000,
}

/// <summary>
/// Parses a comma-separated feature list into <see cref="F2fsPlannerFeature"/> values and reports which bits this planner supports.
/// <para>把逗号分隔的特性列表解析为 <see cref="F2fsPlannerFeature"/> 值，并报告本规划器支持哪些位。</para>
/// </summary>
internal static class F2fsPlannerFeatures
{
    internal const uint SupportedMask = (uint)(F2fsPlannerFeature.Encrypt | F2fsPlannerFeature.ExtraAttr
        | F2fsPlannerFeature.ProjectQuota | F2fsPlannerFeature.InodeChecksum | F2fsPlannerFeature.FlexibleInlineXattr
        | F2fsPlannerFeature.QuotaInode | F2fsPlannerFeature.InodeCrtime | F2fsPlannerFeature.LostFound
        | F2fsPlannerFeature.Verity | F2fsPlannerFeature.SuperblockChecksum | F2fsPlannerFeature.Casefold
        | F2fsPlannerFeature.Compression | F2fsPlannerFeature.ReadOnly);

    internal const uint UnsupportedMask = (uint)(F2fsPlannerFeature.BlkZoned | F2fsPlannerFeature.AtomicWrite
        | F2fsPlannerFeature.DeviceAlias);

    private static readonly Dictionary<string, F2fsPlannerFeature> ByName = new(StringComparer.Ordinal)
    {
        ["encrypt"] = F2fsPlannerFeature.Encrypt,
        ["extra_attr"] = F2fsPlannerFeature.ExtraAttr,
        ["project_quota"] = F2fsPlannerFeature.ProjectQuota,
        ["inode_checksum"] = F2fsPlannerFeature.InodeChecksum,
        ["flexible_inline_xattr"] = F2fsPlannerFeature.FlexibleInlineXattr,
        ["quota"] = F2fsPlannerFeature.QuotaInode,
        ["inode_crtime"] = F2fsPlannerFeature.InodeCrtime,
        ["lost_found"] = F2fsPlannerFeature.LostFound,
        ["verity"] = F2fsPlannerFeature.Verity,
        ["sb_checksum"] = F2fsPlannerFeature.SuperblockChecksum,
        ["casefold"] = F2fsPlannerFeature.Casefold,
        ["compression"] = F2fsPlannerFeature.Compression,
        ["ro"] = F2fsPlannerFeature.ReadOnly,
    };

    /// <summary>
    /// Parses a comma- or space-separated feature list using the settable feature names; unknown or non-settable names are rejected.
    /// <para>按可设置名称解析逗号或空格分隔的特性列表；未知或不可设置的名称会被拒绝。</para>
    /// </summary>
    /// <param name="text">Feature list such as <c>encrypt,extra_attr</c>. <para>特性列表，例如 <c>encrypt,extra_attr</c>。</para></param>
    /// <returns>The union of the requested feature bits. <para>请求的特性位并集。</para></returns>
    /// <exception cref="FileSystemUnsupportedFeatureException">A name is unknown, non-settable (<c>blkzoned</c>) or not implemented by this planner; unsupported bits are reported explicitly rather than silently dropped.
    /// <para>名称未知、不可设置（<c>blkzoned</c>）或本规划器未实现；不受支持的位会被明确报告而不是静默丢弃。</para></exception>
    internal static F2fsPlannerFeature Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = F2fsPlannerFeature.None;
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && text[index] == ' ')
            {
                index++;
            }

            if (index >= text.Length)
            {
                break;
            }

            var start = index;
            while (index < text.Length && text[index] != ',' && text[index] != ' ')
            {
                index++;
            }

            var name = text[start..index];
            if (index < text.Length && text[index] == ',')
            {
                index++;
            }

            if (!ByName.TryGetValue(name, out var feature))
            {
                throw new FileSystemUnsupportedFeatureException($"Unsupported F2FS feature '{name}'.");
            }

            if ((SupportedMask & (uint)feature) == 0)
            {
                throw new FileSystemUnsupportedFeatureException($"F2FS feature '{name}' is not supported by the planner.");
            }

            result |= feature;
        }

        return result;
    }
}