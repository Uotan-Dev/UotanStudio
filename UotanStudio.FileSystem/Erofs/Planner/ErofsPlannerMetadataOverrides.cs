using System.Text;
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
/// image-relative path built from the parent links. A configured <see cref="ErofsOptions.FileContextsPath"/> opens
/// the shared SELinux context engine: the lookup key is the
/// root-relative path prefixed by <see cref="ErofsOptions.MountPoint"/> when set, any source
/// <c>security.selinux</c> attribute is dropped, and a found context is added without a terminating NUL at its
/// sorted position. A preloaded exact-path table is only consulted when no engine is configured and never
/// replaces a label an existing attribute already carries.</para>
/// <para>目录树按前序遍历，使父节点先于子节点改写，每个节点用由父链构造的镜像内相对路径作为键。配置了
/// <see cref="ErofsOptions.FileContextsPath"/> 时打开共享的 SELinux 上下文引擎：
/// 查找键为根相对路径，设置了 <see cref="ErofsOptions.MountPoint"/> 时先加其前缀；
/// 已有源 <c>security.selinux</c> 属性会被丢弃，命中的上下文以不带终止 NUL 的字节加入排序后的位置。预加载的精确
/// 路径表只在未配置引擎时查询，且绝不替换已有属性携带的标签。</para>
/// </remarks>
internal static class ErofsPlannerMetadataOverrides
{
    /// <summary>Full name of the SELinux context attribute stored on disk.
    /// <para>磁盘上保存的 SELinux 上下文属性全名。</para></summary>
    private const string SelinuxXattrName = "security.selinux";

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
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="root"/> or <paramref name="options"/> is
    /// <see langword="null"/>. <para><paramref name="root"/> 或 <paramref name="options"/> 为 <see langword="null"/>
    /// 时抛出。</para></exception>
    /// <exception cref="FileNotFoundException">The configured file-contexts path and its compiled companion do not
    /// exist. <para>配置的 file-contexts 路径及其编译伴随文件均不存在。</para></exception>
    /// <exception cref="InvalidDataException">The file-contexts file is malformed, a lookup failed with an error
    /// other than <c>ENOENT</c>, or an attribute cannot be encoded.
    /// <para>file-contexts 文件格式错误、查找遇到 <c>ENOENT</c> 以外的错误，或属性无法编码。</para></exception>
    internal static void Apply(ErofsInode root, ErofsOptions options)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(options);
        var engine = options.FileContextsPath is { } fileContextsPath
            ? SelinuxFileContexts.Open(fileContextsPath)
            : null;
        var preservedLabels = engine is null && options.FileContexts is { Count: > 0 } table ? table : null;
        var fsConfig = options.FsConfig;
        if (fsConfig is null && options.FsConfigPath is not null)
        {
            fsConfig = options.FsConfig ??= FileSystemMetadataOverrides.LoadFsConfig(options.FsConfigPath);
        }

        if (fsConfig is not { Count: > 0 } && engine is null && preservedLabels is null) return;
        var ordered = new List<ErofsInode>();
        CollectPreOrder(root, ordered);
        foreach (var node in ordered)
        {
            var relative = BuildImagePath(node);
            if (fsConfig is { Count: > 0 }
                && FileSystemMetadataOverrides.TryGetFsConfig(fsConfig, BuildFsConfigPath(relative, options.MountPoint), out var entry))
            {
                node.Uid = entry.Uid;
                node.Gid = entry.Gid;
                node.ModeOverride = entry.Mode;
                node.HasModeOverride = true;
            }

            if (engine is not null)
            {
                var lookupPath = BuildFileContextsPath(relative, options.MountPoint);
                var result = engine.Lookup(lookupPath, node.Mode);
                if (!result.IsFound && result.Status is not (SelinuxLookupStatus.NoMatch or SelinuxLookupStatus.Excluded))
                {
                    throw new InvalidDataException(
                        $"SELinux file-contexts lookup failed for '{lookupPath}' ({result.Status}): " +
                        (result.Diagnostic ?? "the lookup key is invalid."));
                }

                ApplyLabel(node, result.IsFound ? result.Label : null, options, replaceExisting: true);
            }
            else if (preservedLabels is not null && TryGetPreservedLabel(preservedLabels, relative, out var label))
            {
                ApplyLabel(node, label, options, replaceExisting: false);
            }
        }
    }

    /// <summary>
    /// Merges one SELinux label into a node's attribute list, keeping every other attribute. Engine mode removes a
    /// pre-existing <c>security.selinux</c> entry first and then adds the found label; preserved-table mode adds a
    /// label only when the node carries no <c>security.selinux</c> entry yet. A changed list is sorted by key and
    /// value bytes and re-encoded for the collection phase.
    /// <para>把一个 SELinux 标签并入节点的属性表，保留其余全部属性。引擎模式先移除已有的
    /// <c>security.selinux</c> 条目再加入命中的标签；保留表模式仅在节点尚无 <c>security.selinux</c> 条目时加入。
    /// 发生变化后的列表按键后值字节序排序，并为收集阶段重新编码。</para>
    /// </summary>
    /// <param name="node">Node whose attributes change. <para>属性发生变化的节点。</para></param>
    /// <param name="label">SELinux context to store, or <see langword="null"/> to store none.
    /// <para>要保存的 SELinux 上下文；为 <see langword="null"/> 时不保存。</para></param>
    /// <param name="options">Validated build options seeding the encoding prefixes and filter.
    /// <para>为编码前缀与过滤字提供起点的经校验构建选项。</para></param>
    /// <param name="replaceExisting">Whether an existing <c>security.selinux</c> entry is removed unconditionally,
    /// even when no new label is available. <para>是否无条件移除已有的 <c>security.selinux</c> 条目，即使没有新标签。</para></param>
    private static void ApplyLabel(ErofsInode node, string? label, ErofsOptions options, bool replaceExisting)
    {
        var entries = node.XattrEntries;
        var present = false;
        if (entries is { Count: > 0 })
        {
            foreach (var entry in entries)
            {
                if (string.Equals(entry.Name, SelinuxXattrName, StringComparison.Ordinal))
                {
                    present = true;
                    break;
                }
            }
        }

        if (!replaceExisting && (present || label is null)) return;
        if (replaceExisting && !present && label is null) return;
        var merged = new List<ErofsXattrEntry>(entries?.Count ?? 0);
        if (entries is { Count: > 0 })
        {
            foreach (var entry in entries)
            {
                if (replaceExisting && string.Equals(entry.Name, SelinuxXattrName, StringComparison.Ordinal))
                {
                    continue;
                }

                merged.Add(entry);
            }
        }

        if (label is not null)
        {
            merged.Add(new ErofsXattrEntry
            {
                Name = SelinuxXattrName,
                Value = Encoding.UTF8.GetBytes(label),
                NameIndex = ErofsXattr.NameIndexSecurity,
            });
        }

        if (merged.Count == 0)
        {
            node.XattrEntries = null;
            node.XattrIbody = [];
            node.XattrPrefixes = null;
            return;
        }

        ErofsHostXattrReader.SortEntries(merged);
        BindXattrEncoding(node,
            ErofsXattr.Encode(merged, PrefixSeed(options), NameFilterRequested(options)),
            merged);
    }

    /// <summary>
    /// Builds the full path the file-contexts engine receives:
    /// <c>"/" + relative</c> without a mount point and <c>"/" + mountPoint + "/" + relative</c> with one. One
    /// trailing slash of the mount point is dropped first.
    /// <para>构造传给 file-contexts 引擎的完整路径：无挂载点时是
    /// <c>"/" + relative</c>，有挂载点时是 <c>"/" + mountPoint + "/" + relative</c>。挂载点的一个尾随斜杠先去
    /// 掉。</para>
    /// </summary>
    /// <param name="relative">Image-relative path, empty for the root. <para>镜像内相对路径，根为空字符串。</para></param>
    /// <param name="mountPoint">Configured mount-point prefix, or <see langword="null"/> for no prefix.
    /// <para>配置的挂载点前缀；为 <see langword="null"/> 时无前缀。</para></param>
    /// <returns>The lookup key handed to the engine. <para>交给引擎的查找键。</para></returns>
    private static string BuildFileContextsPath(string relative, string? mountPoint)
    {
        if (mountPoint is null) return "/" + relative;
        var prefix = TrimOneTrailingSlash(mountPoint);
        return "/" + prefix + "/" + relative;
    }

    /// <summary>
    /// Builds the path the canned <c>fs_config</c> table is keyed by: without a mount point the image-relative path
    /// itself, and with one the mount point joined in front, except that the root drops the mount point. The table
    /// lookup normalizes both keys alike, so the joined text carries the same separators as the lookup path.
    /// <para>构造 canned <c>fs_config</c> 表的查找路径：无挂载点时即镜像内相对路径；有挂载点时前置挂载点，
    /// 但根节点丢弃挂载点。表查找对两侧
    /// 键做同样规整，因此拼接文本带有与查找路径相同的分隔符。</para>
    /// </summary>
    /// <param name="relative">Image-relative path, empty for the root. <para>镜像内相对路径，根为空字符串。</para></param>
    /// <param name="mountPoint">Configured mount-point prefix, or <see langword="null"/> for no prefix.
    /// <para>配置的挂载点前缀；为 <see langword="null"/> 时无前缀。</para></param>
    /// <returns>The path looked up in the fs_config table. <para>在 fs_config 表中查找的路径。</para></returns>
    private static string BuildFsConfigPath(string relative, string? mountPoint)
    {
        if (mountPoint is null || relative.Length == 0) return relative;
        return TrimOneTrailingSlash(mountPoint) + "/" + relative;
    }

    /// <summary>
    /// Drops one trailing slash from the mount point.
    /// <para>去掉挂载点的一个尾随斜杠。</para>
    /// </summary>
    /// <param name="mountPoint">Configured mount-point text. <para>配置的挂载点文本。</para></param>
    /// <returns>The text without one trailing slash. <para>去掉一个尾随斜杠后的文本。</para></returns>
    private static string TrimOneTrailingSlash(string mountPoint)
        => mountPoint.Length > 0 && mountPoint[^1] == '/' ? mountPoint[..^1] : mountPoint;

    /// <summary>
    /// Looks up one image-relative path in a preloaded exact-path label table, normalizing backslashes and
    /// surrounding slashes exactly like the preserved table keys and mapping <c>"."</c> to the root.
    /// <para>在预加载的精确路径标签表中查找单个镜像内相对路径：与保留表键一样规整反斜杠与首尾斜杠，并把
    /// <c>"."</c> 映射到根。</para>
    /// </summary>
    /// <param name="table">Preloaded label table keyed by normalized image path.
    /// <para>以规整后的镜像路径为键的预加载标签表。</para></param>
    /// <param name="relativePath">Image-relative path of the node. <para>节点的镜像内相对路径。</para></param>
    /// <param name="label">Matched label when <see langword="true"/>; empty otherwise.
    /// <para>返回 <see langword="true"/> 时为命中的标签；否则为空字符串。</para></param>
    /// <returns><see langword="true"/> when the table carries an entry for the normalized path.
    /// <para>表中有该规整路径的条目时返回 <see langword="true"/>。</para></returns>
    private static bool TryGetPreservedLabel(IReadOnlyDictionary<string, string> table, string relativePath,
        out string label)
    {
        var normalized = relativePath.Replace('\\', '/').Trim('/');
        if (normalized == ".") normalized = string.Empty;
        if (table.TryGetValue(normalized, out var found))
        {
            label = found;
            return true;
        }

        label = string.Empty;
        return false;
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
        node.XattrPrefixes = encoding.PrefixTable is { Count: > 0 } prefixes ? [.. prefixes] : null;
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