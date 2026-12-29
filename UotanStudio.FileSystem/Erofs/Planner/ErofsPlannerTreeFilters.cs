using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal static class ErofsPlannerTreeFilters
{
    internal const string OverlayOriginAttribute = "trusted.overlay.origin";

    internal const string OverlayOpaqueAttribute = "trusted.overlay.opaque";

    internal const string OverlayImpureAttribute = "trusted.overlay.impure";

    private static readonly string[] OverlayAttributes =
    [
        OverlayOpaqueAttribute,
        OverlayOriginAttribute,
        OverlayImpureAttribute,
    ];

    /// <summary>Prunes the collected tree to the entries the include rules keep, preserving the ancestor directories
    /// needed to reach a kept entry and keeping the root always. <para>把已收集目录树裁剪到包含规则保留的条目，保留
    /// 到达保留条目所必需的祖先目录，并始终保留根。</para></summary>
    /// <param name="root">Collected image root. <para>已收集的镜像根。</para></param>
    /// <param name="inclusions">Compiled include rules. <para>已编译的包含规则。</para></param>
    internal static void ApplyInclusions(ErofsInode root, ErofsInclusions inclusions)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(inclusions);
        if (!inclusions.HasRules)
        {
            return;
        }

        PruneIncluded(root, string.Empty, inclusions, isRoot: true);
    }

    /// <summary>Removes whiteout entries or marks their parent directories, and strips overlay metadata attributes
    /// when requested. <para>按请求移除 whiteout 条目或标记其父目录，并剥离 overlay 元数据属性。</para></summary>
    /// <param name="root">Collected image root. <para>已收集的镜像根。</para></param>
    /// <param name="stripOverlayMetadata">Whether whiteout entries and overlay attributes are removed.
    /// <para>是否移除 whiteout 条目与 overlay 属性。</para></param>
    internal static void ApplyOverlayMetadata(ErofsInode root, bool stripOverlayMetadata)
    {
        ArgumentNullException.ThrowIfNull(root);
        ApplyOverlayNode(root, stripOverlayMetadata);
    }

    /// <summary>Reports whether one inode is a whiteout entry: a character device whose device number is zero.
    /// <para>判断单个 inode 是否为 whiteout 条目：设备号为零的字符设备。</para></summary>
    /// <param name="inode">Node to inspect. <para>待检查节点。</para></param>
    /// <returns><see langword="true"/> for a character device with device number zero.
    /// <para>设备号为零的字符设备为 <see langword="true"/>。</para></returns>
    internal static bool IsWhiteout(ErofsInode inode)
    {
        ArgumentNullException.ThrowIfNull(inode);
        return inode.IsDevice && inode.IsCharacterDevice && inode.DeviceRdev == 0;
    }

    private static bool PruneIncluded(ErofsInode node, string imagePath, ErofsInclusions inclusions, bool isRoot)
    {
        var matched = inclusions.Matches(imagePath);
        if (matched && node.IsDirectory && !isRoot)
        {
            return true;
        }

        if (!node.IsDirectory)
        {
            return matched;
        }

        var keptAny = matched || isRoot;
        var keptChildren = new List<ErofsInode>();
        var keptNames = new List<string>();
        for (var index = 0; index < node.Children.Count; index++)
        {
            var child = node.Children[index];
            var name = index < node.ChildEntryNames.Count ? node.ChildEntryNames[index] : child.Name;
            var childPath = imagePath.Length == 0 ? name : $"{imagePath}/{name}";
            if (!PruneIncluded(child, childPath, inclusions, isRoot: false))
            {
                continue;
            }

            keptChildren.Add(child);
            keptNames.Add(name);
            keptAny = true;
        }

        if (keptChildren.Count != node.Children.Count)
        {
            node.Children.Clear();
            node.ChildEntryNames.Clear();
            node.Children.AddRange(keptChildren);
            node.ChildEntryNames.AddRange(keptNames);
        }

        return keptAny;
    }

    private static void ApplyOverlayNode(ErofsInode node, bool stripOverlayMetadata)
    {
        if (stripOverlayMetadata)
        {
            StripOverlayAttributes(node);
        }

        if (!node.IsDirectory)
        {
            return;
        }

        var hasWhiteouts = false;
        var keptChildren = new List<ErofsInode>();
        var keptNames = new List<string>();
        for (var index = 0; index < node.Children.Count; index++)
        {
            var child = node.Children[index];
            var name = index < node.ChildEntryNames.Count ? node.ChildEntryNames[index] : child.Name;
            if (IsWhiteout(child))
            {
                if (stripOverlayMetadata)
                {
                    continue;
                }

                hasWhiteouts = true;
            }
            else
            {
                ApplyOverlayNode(child, stripOverlayMetadata);
            }

            keptChildren.Add(child);
            keptNames.Add(name);
        }

        if (keptChildren.Count != node.Children.Count)
        {
            node.Children.Clear();
            node.ChildEntryNames.Clear();
            node.Children.AddRange(keptChildren);
            node.ChildEntryNames.AddRange(keptNames);
        }

        if (hasWhiteouts && !stripOverlayMetadata)
        {
            AddOriginAttribute(node);
        }
    }

    private static void StripOverlayAttributes(ErofsInode node)
    {
        if (node.XattrEntries is not { Count: > 0 } entries)
        {
            return;
        }

        var kept = entries
            .Where(entry => !OverlayAttributes.Contains(entry.Name, StringComparer.Ordinal))
            .ToList();
        node.XattrEntries = kept.Count == 0 ? null : kept;
    }

    private static void AddOriginAttribute(ErofsInode node)
    {
        var entries = node.XattrEntries ??= [];
        if (entries.Exists(entry => string.Equals(entry.Name, OverlayOriginAttribute, StringComparison.Ordinal)))
        {
            return;
        }

        entries.Add(new ErofsXattrEntry { Name = OverlayOriginAttribute, Value = [] });
        ErofsHostXattrReader.SortEntries(entries);
    }
}