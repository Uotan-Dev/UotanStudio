using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Applies the Android-style metadata overrides (fs_config uid/gid/mode and file_contexts SELinux labels) to a
/// collected node tree before the planner walks it. The overrides decide the inode record width and the payload
/// bytes, so they run after collection and before the shared-xattr census.
/// <para>在规划器遍历目录树之前，把 Android 风格的元数据覆盖（fs_config 的 uid/gid/mode 与 file_contexts 的 SELinux
/// 标签）应用到已收集的节点树。覆盖决定 inode 记录宽度与负载字节，因此在收集之后、共享 xattr 普查之前运行。</para>
/// </summary>
/// <remarks>
/// <para>The tree is visited in pre-order so a parent is rewritten before its children, and each node is keyed by its
/// image-relative path built from the parent links. This is the behaviour the former builder-resident helper provided,
/// preserved byte for byte: the same ordering, the same path spelling and the same xattr encoding seed.</para>
/// <para>目录树按前序遍历，使父节点先于子节点改写，每个节点用由父链构造的镜像内相对路径作为键。这与原先位于打包器内
/// 的助手的行为逐字一致：同样的顺序、同样的路径写法与同样的 xattr 编码起点。</para>
/// </remarks>
internal static class ErofsPlannerMetadataOverrides
{
    /// <summary>
    /// Applies fs_config (uid/gid/mode) and file_contexts (security.selinux inline xattr) overrides from the
    /// Android-style metadata files onto the collected tree.
    /// <para>将 Android 风格元数据文件中的 fs_config（uid/gid/mode）与 file_contexts
    /// （security.selinux inline xattr）覆盖应用到收集完成的目录树。</para>
    /// </summary>
    /// <param name="root">Collected tree root; its parent links are rebuilt by the pre-order walk.
    /// <para>已收集的目录树根；其父链由前序遍历重建。</para></param>
    /// <param name="options">Build options carrying the loaded tables or the paths to load them from.
    /// <para>携带已载入的表或待载入路径的构建选项。</para></param>
    internal static void Apply(ErofsInode root, ErofsOptions options)
    {
        if (options.FsConfig is null && options.FileContexts is null
            && options.FsConfigPath is null && options.FileContextsPath is null) return;
        var fsConfig = options.FsConfig ??= FileSystemMetadataOverrides.LoadFsConfig(options.FsConfigPath);
        var contexts = options.FileContexts ??= FileSystemMetadataOverrides.LoadFileContexts(options.FileContextsPath);
        var ordered = new List<ErofsInode>();
        CollectPreOrder(root, ordered);
        foreach (var node in ordered)
        {
            var relative = BuildImagePath(node);
            if (fsConfig.Count > 0 && FileSystemMetadataOverrides.TryGetFsConfig(fsConfig, relative, out var entry))
            {
                node.Uid = entry.Uid;
                node.Gid = entry.Gid;
                node.ModeOverride = entry.Mode;
                node.HasModeOverride = true;
            }

            if (contexts.Count > 0 && node.XattrIbody.Length == 0 &&
                FileSystemMetadataOverrides.TryGetLabel(contexts, relative, out var label))
            {
                List<ErofsXattrEntry> labelEntries =
                [
                    new ErofsXattrEntry
                    {
                        Name = "security.selinux",
                        Value = FileSystemMetadataOverrides.ToSelinuxXattrValue(label),
                        NameIndex = ErofsXattr.NameIndexSecurity,
                    }
                ];
                BindXattrEncoding(node,
                    ErofsXattr.Encode(labelEntries, PrefixSeed(options), NameFilterRequested(options)),
                    labelEntries);
            }
        }
    }

    /// <summary>
    /// Rewrites the parent links of the whole tree and appends every node in pre-order, so a parent is
    /// overridden before its children.
    /// <para>重写整棵树的父链并按前序追加每个节点，使父节点先于子节点被覆盖。</para>
    /// </summary>
    /// <param name="node">Node to visit. <para>待访问的节点。</para></param>
    /// <param name="ordered">Accumulator receiving the nodes in visit order.
    /// <para>按访问顺序接收节点的累加器。</para></param>
    private static void CollectPreOrder(ErofsInode node, List<ErofsInode> ordered)
    {
        ordered.Add(node);
        foreach (var child in node.Children)
        {
            child.Parent = node;
            CollectPreOrder(child, ordered);
        }
    }

    /// <summary>
    /// The records an encode starts from, for the collection phase that runs before the image context exists:
    /// the inherited source records, the configured name prefixes and the fingerprint prefix, all registered
    /// verbatim so a name that carries a configured prefix is already compressible on the first pass rather
    /// than only after the prefix table is planned.
    /// <para>编码的起始记录集合，供镜像上下文建立之前的收集阶段使用：继承的源记录、配置的名称前缀与指纹
    /// 前缀，全部逐字注册，使携带配置前缀的名称在首轮编码时即可被压缩，而不必等到前缀表规划之后。</para>
    /// </summary>
    /// <param name="options">Validated build options.<para>经校验的构建选项。</para></param>
    /// <returns>The seed records in table order.<para>按表序的起始记录。</para></returns>
    private static List<(byte BaseIndex, string Infix)> PrefixSeed(ErofsOptions options)
    {
        var seed = new List<(byte BaseIndex, string Infix)>(options.SourceXattrPrefixes ?? []);
        if (options.XattrNamePrefixes is { Count: > 0 } configured)
        {
            foreach (var prefixText in configured)
            {
                AddPrefixRecord(seed, prefixText);
            }
        }

        if (options.IshareXattrPrefix is { Length: > 0 } prefix)
        {
            AddPrefixRecord(seed, prefix);
        }

        return seed;
    }

    /// <summary>
    /// Appends a configured prefix to a seed table unless an earlier record already reconstructs the same
    /// text, keeping every index in the table unique and stable between the collection and layout phases.
    /// <para>把一个配置的前缀追加到起始表；若已有记录能还原出相同文本则跳过，使收集阶段与布局阶段共享同一
    /// 组唯一且稳定的表内索引。</para>
    /// </summary>
    /// <param name="seed">Seed table to append to.<para>待追加的起始表。</para></param>
    /// <param name="prefix">Whole prefix text to register verbatim.<para>逐字注册的完整前缀文本。</para></param>
    private static void AddPrefixRecord(List<(byte BaseIndex, string Infix)> seed, string prefix)
    {
        if (!seed.Any(record => ErofsXattr.PrefixText(record) == prefix))
        {
            seed.Add(ErofsXattr.SplitPrefix(prefix));
        }
    }

    /// <summary>
    /// Whether this build writes per-inode xattr name filters, for the collection phase that runs before the
    /// image context exists.
    /// <para>本次构建是否写出逐 inode 的 xattr 名称过滤器，供镜像上下文建立之前的收集阶段使用。</para>
    /// </summary>
    /// <param name="options">Validated build options.<para>经校验的构建选项。</para></param>
    /// <returns><see langword="true"/> when the filter words are written.
    /// <para>写出过滤字时为 <see langword="true"/>。</para></returns>
    private static bool NameFilterRequested(ErofsOptions options)
        => options.XattrNameFilter
            || options.SourceXattrFilterFeature
            || (options.FeaturesAuthoritative && options.Features.Contains(ErofsFeature.XattrFilter));

    /// <summary>
    /// Stores the encoded inline ibody of one node together with the long-prefix records its names registered.
    /// The ibody is final, but the prefix records are a per-node contribution the image flushes as one shared
    /// table, so identical records from several nodes collapse into one table row.
    /// <para>保存单个节点编码后的 inline ibody 及其名称登记的长前缀记录。ibody 已是最终形态，而前缀
    /// 记录是逐节点贡献，镜像将其合并为一张共享表，因此多个节点的相同记录会合并为一行。</para>
    /// </summary>
    /// <param name="node">Node receiving the encoded attribute body.<para>接收编码后属性体的节点。</para></param>
    /// <param name="encoding">Encoded ibody and the prefix records it registered.
    /// <para>编码后的 ibody 及其登记的前缀记录。</para></param>
    /// <param name="entries">Entries the body was encoded from, stored on the node for later planning.
    /// <para>用于编码该体的条目，保存在节点上供后续规划使用。</para></param>
    private static void BindXattrEncoding(ErofsInode node, ErofsXattrEncoding encoding,
        IReadOnlyList<ErofsXattrEntry> entries)
    {
        node.XattrIbody = encoding.Ibody;
        node.XattrEntries = [.. entries];
        if (encoding.PrefixTable is { Count: > 0 } prefixes)
        {
            node.XattrPrefixes = [.. prefixes];
        }
    }

    /// <summary>
    /// Image-relative path of a node, with slash separators and an empty root.
    /// <para>节点的镜像内相对路径，以斜杠分隔，根为空字符串。</para>
    /// </summary>
    /// <param name="node">Node whose parent links give the path.<para>由父链给出路径的节点。</para></param>
    /// <returns>The image-relative path, empty for the root.<para>镜像内相对路径，根为空字符串。</para></returns>
    private static string BuildImagePath(ErofsInode node)
    {
        var parts = new List<string>();
        for (var current = node; current.Parent is not null; current = current.Parent)
        {
            parts.Add(current.Name);
        }

        parts.Reverse();
        return string.Join('/', parts);
    }
}