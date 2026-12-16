using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Metadata;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Timestamp policy the import applies to a collected inode (<c>cfg.c_timeinherit</c>).
/// <para>导入阶段应用到已收集 inode 的时间戳策略（<c>cfg.c_timeinherit</c>）。</para>
/// </summary>
public enum ErofsTimestampPolicy
{
    /// <summary>Keep the host modification time (<c>TIMESTAMP_NONE</c>).
    /// <para>保留宿主修改时间（<c>TIMESTAMP_NONE</c>）。</para></summary>
    None = 0,

    /// <summary>Move timestamps at or after the build time to the build time (<c>TIMESTAMP_CLAMPING</c>).
    /// <para>把不早于构建时间的时间戳改为构建时间（<c>TIMESTAMP_CLAMPING</c>）。</para></summary>
    Clamping = 1,

    /// <summary>Give every inode the build time (<c>TIMESTAMP_FIXED</c>, the effect of <c>-T</c>).
    /// <para>给每个 inode 使用构建时间（<c>TIMESTAMP_FIXED</c>，即 <c>-T</c> 的效果）。</para></summary>
    Fixed = 2,
}

/// <summary>
/// Import parameters of the tree collector: the subset of <c>erofs_importer_params</c> the import reads while a host
/// directory is imported.
/// <para>树收集器的导入参数：导入宿主目录时读取的 <c>erofs_importer_params</c> 子集。</para>
/// </summary>
internal sealed class ErofsNodeCollectOptions
{
    /// <summary>Whether every inode is owned by root (<c>--all-root</c>).
    /// <para>是否把所有 inode 的属主设为 root（<c>--all-root</c>）。</para></summary>
    internal bool AllRoot { get; init; }

    /// <summary>Forced owner id (<c>params-&gt;fixed_uid</c>), or <see langword="null"/> to keep the host id.
    /// <para>强制属主 id（<c>params-&gt;fixed_uid</c>）；<see langword="null"/> 时保留宿主 id。</para></summary>
    internal uint? FixedUid { get; init; }

    /// <summary>Forced group id (<c>params-&gt;fixed_gid</c>), or <see langword="null"/> to keep the host id.
    /// <para>强制属组 id（<c>params-&gt;fixed_gid</c>）；<see langword="null"/> 时保留宿主 id。</para></summary>
    internal uint? FixedGid { get; init; }

    /// <summary>Value added to every owner id (<c>params-&gt;uid_offset</c>).
    /// <para>加到每个属主 id 上的值（<c>params-&gt;uid_offset</c>）。</para></summary>
    internal uint UidOffset { get; init; }

    /// <summary>Value added to every group id (<c>params-&gt;gid_offset</c>).
    /// <para>加到每个属组 id 上的值（<c>params-&gt;gid_offset</c>）。</para></summary>
    internal uint GidOffset { get; init; }

    /// <summary>Whether hard links are dereferenced into distinct inodes (<c>params-&gt;hard_dereference</c>).
    /// <para>是否把硬链接解引用为不同 inode（<c>params-&gt;hard_dereference</c>）。</para></summary>
    internal bool HardDereference { get; init; }

    /// <summary>Timestamp policy applied to the host time. <para>应用到宿主时间的时间戳策略。</para></summary>
    internal ErofsTimestampPolicy TimestampPolicy { get; init; } = ErofsTimestampPolicy.None;

    /// <summary>Base of compact-inode timestamps (<c>sbi-&gt;epoch</c>).
    /// <para>紧凑 inode 时间戳的基准（<c>sbi-&gt;epoch</c>）。</para></summary>
    internal ulong Epoch { get; init; }

    /// <summary>Seconds added to the epoch for the build time (<c>sbi-&gt;build_time</c>).
    /// <para>加在纪元上构成构建时间的秒数（<c>sbi-&gt;build_time</c>）。</para></summary>
    internal uint BuildTime { get; init; }

    /// <summary>Sub-second part shared by compact inodes (<c>sbi-&gt;fixed_nsec</c>).
    /// <para>紧凑 inode 共用的亚秒部分（<c>sbi-&gt;fixed_nsec</c>）。</para></summary>
    internal uint FixedNanoseconds { get; init; }

    /// <summary>Image-relative exclusion rules applied before a child is read (<c>erofs_is_exclude_path</c>).
    /// <para>在读取子项之前应用的镜像内排除规则（<c>erofs_is_exclude_path</c>）。</para></summary>
    internal ErofsExclusions Exclusions { get; init; } = ErofsExclusions.Empty;

    /// <summary>Absolute host paths to leave out, or <see langword="null"/> for none.
    /// <para>要排除的宿主绝对路径；无则为 <see langword="null"/>。</para></summary>
    internal IReadOnlySet<string>? ExcludedHostPaths { get; init; }

    /// <summary>Observer called once per newly imported inode with its image-relative path, before the node
    /// is linked into its parent; the caller applies fs_config, file contexts or an edit plan there.
    /// <para>每导入一个新 inode 时以其镜像内相对路径调用的观察者，调用发生在节点挂入父项之前；调用方在此应用
    /// fs_config、file contexts 或编辑计划。</para></summary>
    internal Action<ErofsInode, string>? InodeCollected { get; init; }

    /// <summary>Whether each imported node reads its extended attributes from the host. Only Linux carries those
    /// names through <c>llistxattr()</c>/<c>lgetxattr()</c>; every other host reports none.
    /// <para>导入每个节点时是否从宿主读取其扩展属性。只有 Linux 经 <c>llistxattr()</c>/<c>lgetxattr()</c>
    /// 提供这些名称；其他宿主一律报告为空。</para></summary>
    internal bool ReadHostXattrs { get; init; }

    /// <summary>Extended attributes to attach by image-relative path (the root is the empty string), on top of
    /// the host scan; an entry whose name already exists replaces it. This is the cross-platform source a host
    /// without <c>user.*</c> attributes cannot provide. <para>按镜像内相对路径（根为空字符串）附加的扩展属性，
    /// 叠加在宿主扫描之上；同名条目替换已有条目。这是没有 <c>user.*</c> 属性的宿主无法提供的跨平台来源。</para></summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<ErofsXattrEntry>>? FileXattrs { get; init; }

    /// <summary>Source manifest entries the collector publishes instead of the host representation, keyed by
    /// image-relative path (the root is the empty string), or <see langword="null"/> to read every attribute from the
    /// host. <para>收集器据以取代宿主表示的源清单条目，按镜像内相对路径（根为空字符串）索引；为
    /// <see langword="null"/> 时全部属性从宿主读取。</para></summary>
    /// <remarks>
    /// <para>An entry is authoritative for its kind, identity, permissions, timestamp, link target, device number,
    /// hard-link group and extended attributes, so the host contributes only the entry name and, for a regular file,
    /// the content bytes; a host placeholder standing in for a symbolic link, a device node or a FIFO is ignored. An
    /// entry the manifest does not name keeps the host metadata and the inherited-attribute rule of a host-only walk.
    /// The importer parameters of this class still apply on top of a manifest value, just as they apply on top of the
    /// metadata a host entry reports.</para>
    /// <para>条目对其类型、身份、权限、时间戳、链接目标、设备号、硬链接归组与扩展属性具有权威性，因此宿主只贡献
    /// 条目名，常规文件另贡献内容字节；代表符号链接、设备节点或 FIFO 的宿主占位物一律忽略。清单未指名的条目保留
    /// 宿主元数据与纯宿主遍历的属性继承规则。本类的导入参数仍叠加在清单值之上，正如它们叠加在宿主条目的元数据之上。</para>
    /// </remarks>
    internal IReadOnlyDictionary<string, FileSystemSourceEntry>? SourceEntries { get; init; }

    /// <summary>Host-relative paths of manifest entries the extraction had to rename, keyed by image-relative path
    /// with <c>/</c> separators, or <see langword="null"/> when every host name equals its image name.
    /// <para>解包不得不重命名的清单条目的宿主相对路径，按镜像内相对路径索引并以 <c>/</c> 分隔；为
    /// <see langword="null"/> 时每个宿主名都等于其镜像名。</para></summary>
    /// <remarks>Only meaningful together with <see cref="SourceEntries"/>; the collector resolves every visited host
    /// path through this map and builds directory entries with the image name.
    /// <para>仅与 <see cref="SourceEntries"/> 一起有意义；收集器经该表解析每个访问到的宿主路径，并以镜像名建立目录项。</para></remarks>
    internal IReadOnlyDictionary<string, string>? SourceHostPaths { get; init; }
}

/// <summary>
/// Imports one host directory tree. One instance belongs to one build: it keeps the hard-link identity map and the
/// image path of every node, so a directory can be imported exactly when the walk reaches it and a hard link
/// resolves to the inode it first created.
/// <para>导入单个宿主目录树。每次构建一个实例：它保存硬链接身份映射与每个节点的镜像内路径，因此目录可以在遍历
/// 到达时按需导入，硬链接也解析到它首次创建的 inode。</para>
/// </summary>
internal sealed partial class ErofsNodeCollector
{
    private readonly ErofsNodeCollectOptions _options;
    private readonly Dictionary<(ulong Device, ulong Inode), ErofsInode> _hardlinks = new();
    private readonly Dictionary<ErofsInode, string> _imagePaths = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ErofsInode> _importedChildren = new(ReferenceEqualityComparer.Instance);

    /// <summary>Manifest entries keyed by image-relative path, or <see langword="null"/> for a host-only import.
    /// <para>按镜像内相对路径索引的清单条目；纯宿主导入时为 <see langword="null"/>。</para></summary>
    private readonly IReadOnlyDictionary<string, FileSystemSourceEntry>? _manifest;

    /// <summary>Host-relative host path of each renamed manifest entry, keyed by its image-relative path.
    /// <para>每个被重命名清单条目的宿主相对路径，按其镜像内相对路径索引。</para></summary>
    private readonly IReadOnlyDictionary<string, string>? _imageToHostPaths;

    /// <summary>Image-relative path of each visited host-relative path, the reverse of
    /// <see cref="ErofsNodeCollectOptions.SourceHostPaths"/>.
    /// <para>每个访问到的宿主相对路径对应的镜像内相对路径，即 <see cref="ErofsNodeCollectOptions.SourceHostPaths"/> 的反向映射。</para></summary>
    private readonly Dictionary<string, string> _hostToImagePaths = new(StringComparer.Ordinal);

    /// <summary>Absolute host root the walk started from, used to turn visited paths into relative host paths.
    /// <para>遍历的宿主根绝对路径，用于把访问到的路径转为宿主相对路径。</para></summary>
    private string _sourceRoot = string.Empty;

    /// <summary>Manifest entries indexed by the image path of their parent directory.
    /// <para>按父目录镜像内路径索引的清单条目。</para></summary>
    private readonly Dictionary<string, List<FileSystemSourceEntry>> _manifestChildren = new(StringComparer.Ordinal);

    /// <summary>Inodes created from a manifest hard-link group, keyed by the group.
    /// <para>由清单硬链接组创建的 inode，按组索引。</para></summary>
    private readonly Dictionary<int, ErofsInode> _manifestHardlinks = new();

    /// <summary>Identity a manifest entry published, keyed by the inode it created, so an fs_config or file_contexts
    /// override cannot replace what the manifest recorded. <para>清单条目已发布的身份，按其所创建的 inode 索引，使
    /// fs_config 或 file_contexts 覆盖无法取代清单记录的内容。</para></summary>
    private readonly Dictionary<ErofsInode, (uint Uid, uint Gid, ushort Mode)> _manifestIdentity =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>Creates a collector over one build's import parameters.
    /// <para>在单次构建的导入参数之上创建收集器。</para></summary>
    /// <param name="options">Validated import parameters. <para>经校验的导入参数。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is
    /// <see langword="null"/>.<para><paramref name="options"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsNodeCollector(ErofsNodeCollectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _manifest = options.SourceEntries is { Count: > 0 } manifest ? manifest : null;
        if (_manifest is null)
        {
            return;
        }

        if (options.SourceHostPaths is { Count: > 0 } hostPaths)
        {
            _imageToHostPaths = hostPaths;
            foreach (var (imagePath, hostPath) in hostPaths)
            {
                _hostToImagePaths[hostPath] = imagePath;
            }
        }

        // Children are indexed by their parent once, so a directory the host cannot enumerate, or a whole subtree the
        // host does not carry at all, is still imported in the name order the walk establishes.
        // 子项按父目录索引一次，因此宿主无法枚举的目录、甚至宿主完全没有的整棵子树，仍按遍历建立的名字顺序导入。
        foreach (var entry in _manifest.Values)
        {
            if (entry.Path.Length == 0)
            {
                continue;
            }

            var separator = entry.Path.LastIndexOf('/');
            var parentImagePath = separator < 0 ? string.Empty : entry.Path[..separator];
            if (!_manifestChildren.TryGetValue(parentImagePath, out var siblings))
            {
                siblings = [];
                _manifestChildren[parentImagePath] = siblings;
            }

            siblings.Add(entry);
        }
    }

    /// <summary>Image-relative path of every imported inode, exposed so a caller that rewrites metadata after the walk
    /// can restore the manifest authority by path. <para>每个已导入 inode 的镜像内相对路径，供遍历之后改写元数据的
    /// 调用方按路径恢复清单权威。</para></summary>
    /// <value>One entry per imported inode; a hard link shares the path of the entry that created its inode.
    /// <para>每个已导入 inode 一项；硬链接共享创建其 inode 的那个条目的路径。</para></value>
    internal IReadOnlyDictionary<ErofsInode, string> CollectedImagePaths => _imagePaths;

    /// <summary>Restores the identity every manifest entry published, undoing an fs_config or file_contexts override
    /// that disagreed with it. <para>恢复每个清单条目已发布的身份，撤销与其不一致的 fs_config 或 file_contexts
    /// 覆盖。</para></summary>
    /// <remarks>
    /// <para>The manifest is the authority for ownership and permissions, so a build that consumes one publishes the
    /// recorded values even when the caller also supplied an override table for the same path. Importer parameters
    /// such as <c>--all-root</c> and the uid/gid offsets are already folded into the recorded identity and stay in
    /// force, because they were applied when the inode was created.</para>
    /// <para>清单是属主与权限的权威，因此消费清单的构建即使调用方对同一路径另外给出了覆盖表，也发布记录的值。
    /// <c>--all-root</c> 与 uid/gid 偏移等导入参数已折进记录的身份并在创建 inode 时生效，因此继续有效。</para>
    /// </remarks>
    internal void RestoreManifestIdentity()
    {
        foreach (var (inode, identity) in _manifestIdentity)
        {
            inode.Uid = identity.Uid;
            inode.Gid = identity.Gid;
            if (inode.IsDevice)
            {
                inode.DeviceMode = identity.Mode;
            }

            inode.Mode = identity.Mode;
        }
    }

    /// <summary>Imports the build root from a host directory (<c>lstat</c> + <c>erofs_fill_inode</c>).
    /// <para>从宿主目录导入构建根（<c>lstat</c> + <c>erofs_fill_inode</c>）。</para></summary>
    /// <param name="sourcePath">Host directory that becomes the image root.
    /// <para>作为镜像根的宿主目录。</para></param>
    /// <param name="root">Receives the imported root inode. <para>接收导入的根 inode。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int CaptureRoot(string sourcePath, out ErofsInode? root)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        var fullPath = Path.GetFullPath(sourcePath);
        _sourceRoot = fullPath;
        return Capture(fullPath, string.Empty, string.Empty, null, out root);
    }

    /// <summary>Imports the children of one directory into <see cref="ErofsInode.Children"/>
    /// (<c>erofs_mkfs_import_localdir()</c>). The list ends up in name byte order, which is the order
    /// <c>erofs_prepare_dir_file()</c> leaves it in after the merge sort; importing twice is a no-op.
    /// <para>把单个目录的子项导入 <see cref="ErofsInode.Children"/>（<c>erofs_mkfs_import_localdir()</c>）。
    /// 列表最终按名字字节序排列，即 <c>erofs_prepare_dir_file()</c> 归并排序后的顺序；重复导入不产生效果。</para></summary>
    /// <param name="directory">Directory whose host entries are imported.
    /// <para>待导入宿主表项的目录。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int CollectChildren(ErofsInode directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!directory.IsDirectory)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (!_importedChildren.Add(directory))
        {
            return ErofsPlannerStatus.Success;
        }

        // A caller that collected the tree itself (the shared-xattr census runs before the walk) already
        // filled the list; appending a second set would duplicate entries.
        // 自行收集整树的调用方（共享 xattr 普查先于遍历）已经填好列表；再追加一批会产生重复条目。
        if (directory.Children.Count != 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var parentImagePath = _imagePaths.TryGetValue(directory, out var imagePath) ? imagePath : string.Empty;
        var parentHostPath = RelativeHostPath(directory.FullPath);

        // A directory the manifest names is imported even when the host carries nothing for it, because the manifest
        // decided the kind; only a directory neither side knows is missing. An existing host directory is still
        // enumerated, since the host owns the visited names and, for a regular file, the content; a name the host had
        // to rename is looked up through the manifest's host-path map instead.
        // 清单指名的目录即使在宿主上完全不存在也要导入，因为类型由清单决定；只有双方都不知道的目录才算缺失。宿主上
        // 存在的目录仍会被枚举，因为访问到的名字与常规文件内容由宿主提供；宿主不得不重命名的名字改经清单的宿主路径表解析。
        var hostDirectory = Directory.Exists(directory.FullPath);
        if (!hostDirectory && LookupEntry(parentImagePath) is not { Kind: FileSystemSourceEntryKind.Directory })
        {
            return ErofsPlannerStatus.InputOutput;
        }

        var entries = new List<(string Name, string FullPath, string ImagePath)>();
        var hostNames = new HashSet<string>(StringComparer.Ordinal);
        if (hostDirectory)
        {
            foreach (var childPath in Directory.EnumerateFileSystemEntries(directory.FullPath))
            {
                var childName = Path.GetFileName(childPath);
                if (childName.Length == 0)
                {
                    continue;
                }

                var childHostPath = parentHostPath.Length == 0 ? childName : $"{parentHostPath}/{childName}";
                var childImagePath = ResolveChildImagePath(parentImagePath, parentHostPath, childName);
                if (_imageToHostPaths?.TryGetValue(childImagePath, out var mappedHostPath) == true
                    && !string.Equals(mappedHostPath, childHostPath, StringComparison.Ordinal))
                {
                    continue;
                }

                if (_options.Exclusions.IsExcluded(childImagePath))
                {
                    continue;
                }

                var childFullPath = Path.GetFullPath(childPath);
                if (_options.ExcludedHostPaths?.Contains(childFullPath) == true)
                {
                    continue;
                }

                // A live edit plan is the membership authority: a host entry it did not project must not reach the
                // image, and this test composes with the exclusion rules rather than replacing them.
                // 活动编辑计划是成员集合的权威：它未投影的宿主条目绝不能进入镜像，本判定与排除规则叠加而不是替换。
                if (Rebuilding.FileSystemEditPlan.Current is { } plan && !plan.Includes(childFullPath))
                {
                    continue;
                }

                var imageName = NameOfManifestPath(childImagePath);
                hostNames.Add(imageName);
                entries.Add((imageName, childFullPath, childImagePath));
            }
        }

        // The manifest also decides which entries exist. A path it names that the host does not carry at all — a
        // symbolic link, a device node, a FIFO or a socket an unsupporting extraction never wrote — is merged here so
        // the walk publishes it; a host entry the manifest does not name keeps the inherited-attribute rule.
        // 清单同时决定存在哪些条目。它指名而宿主完全没有的路径——不支持这些类型的解包从未写出的符号链接、设备节点、
        // FIFO 或套接字——在此并入，使遍历发布它；清单未指名的宿主条目沿用属性继承规则。
        if (_manifestChildren.TryGetValue(parentImagePath, out var manifestChildren))
        {
            foreach (var manifestEntry in manifestChildren)
            {
                var childName = NameOfManifestPath(manifestEntry.Path);
                if (!hostNames.Add(childName))
                {
                    continue;
                }

                var childImagePath = parentImagePath.Length == 0 ? childName : $"{parentImagePath}/{childName}";
                if (_options.Exclusions.IsExcluded(childImagePath))
                {
                    continue;
                }

                // The host contributes only the content here, so the path is assembled even when nothing exists at it;
                // a manifest entry the extraction renamed resolves through its recorded host-relative path.
                // 宿主在此只贡献内容，因此即使该位置什么都没有也照样拼出路径；解包重命名过的清单条目改经其记录的宿主相对
                // 路径解析。
                var childHostPath = ResolveChildHostPath(childImagePath, parentHostPath, childName);
                var childFullPath = Path.GetFullPath(Path.Combine(_sourceRoot,
                    childHostPath.Replace('/', Path.DirectorySeparatorChar)));
                if (_options.ExcludedHostPaths?.Contains(childFullPath) == true)
                {
                    continue;
                }

                entries.Add((childName, childFullPath, childImagePath));
            }
        }

        // Sorting here keeps the relative order a name-ordered walk produces while making the walk independent of
        // the host enumeration order.
        // 在此排序保持真实子项按名字的相对顺序，同时让遍历不依赖宿主枚举顺序。
        entries.Sort(static (left, right) => CompareNames(left.Name, right.Name));
        foreach (var entry in entries)
        {
            var status = Capture(entry.FullPath, entry.Name, entry.ImagePath, directory, out var child);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            // The entry keeps its resolved image name even when the inode is shared with an earlier hard link; the
            // child list holds one instance per entry and this list carries their names in step.
            // 即使与更早的硬链接共享 inode，条目也保留解析出的镜像名；子项表按条目持有一个实例，
            // 本列表同步携带它们的名字。
            directory.Children.Add(child!);
            directory.ChildEntryNames.Add(entry.Name);
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Imports a whole subtree eagerly, the shape the shared-xattr census needs before the walk
    /// starts; the import is idempotent, so the later walk over the same instances imports nothing.
    /// <para>整棵子树即时导入，即共享 xattr 普查在遍历开始之前所需的形态；导入是幂等的，因此之后对同一批实例的
    /// 遍历不会再导入任何内容。</para></summary>
    /// <param name="directory">Directory whose subtree is imported. <para>待导入其子树的目录。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    internal int CollectAll(ErofsInode directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var status = CollectChildren(directory);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        foreach (var child in directory.Children)
        {
            if (!child.IsDirectory)
            {
                continue;
            }

            status = CollectAll(child);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Compares two entry names by their UTF-8 bytes, the order <c>erofs_dentry_mergesort()</c>
    /// establishes with <c>memcmp()</c>. <para>按 UTF-8 字节比较两个条目名，即 <c>erofs_dentry_mergesort()</c>
    /// 用 <c>memcmp()</c> 建立的顺序。</para></summary>
    /// <param name="left">Left name. <para>左侧名字。</para></param>
    /// <param name="right">Right name. <para>右侧名字。</para></param>
    /// <returns>A negative value, zero or a positive value as <paramref name="left"/> sorts before, equal
    /// to or after <paramref name="right"/>. <para><paramref name="left"/> 排在 <paramref name="right"/> 之前、
    /// 相等或之后时分别为负值、零或正值。</para></returns>
    internal static int CompareNames(string left, string right)
        => Encoding.UTF8.GetBytes(left).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(right));

    /// <summary>Imports one entry, from the manifest when it names the path and from the host otherwise.
    /// <para>导入单个条目：清单指名该路径时取自清单，否则取自宿主。</para></summary>
    /// <param name="fullPath">Host path the entry was assembled from. <para>拼出该条目的宿主路径。</para></param>
    /// <param name="name">Entry name inside its parent. <para>在父目录中的条目名。</para></param>
    /// <param name="imagePath">Image-relative path of the entry. <para>条目的镜像内相对路径。</para></param>
    /// <param name="parent">Parent directory, or <see langword="null"/> for the root.
    /// <para>父目录；根为 <see langword="null"/>。</para></param>
    /// <param name="node">Receives the imported inode, which is shared with an earlier hard link when the identity
    /// matches. <para>接收导入的 inode；身份匹配时与更早的硬链接共享。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int Capture(string fullPath, string name, string imagePath, ErofsInode? parent, out ErofsInode? node)
        => LookupEntry(imagePath) is { } entry
            ? CaptureFromManifest(fullPath, name, imagePath, parent, entry, out node)
            : CaptureFromHost(fullPath, name, imagePath, parent, out node);

    /// <summary>Imports one entry from the host.
    /// <para>从宿主导入单个条目。</para></summary>
    /// <param name="fullPath">Host path to read. <para>待读取的宿主路径。</para></param>
    /// <param name="name">Entry name inside its parent. <para>在父目录中的条目名。</para></param>
    /// <param name="imagePath">Image-relative path of the entry. <para>条目的镜像内相对路径。</para></param>
    /// <param name="parent">Parent directory, or <see langword="null"/> for the root.
    /// <para>父目录；根为 <see langword="null"/>。</para></param>
    /// <param name="node">Receives the imported inode. <para>接收导入的 inode。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int CaptureFromHost(string fullPath, string name, string imagePath, ErofsInode? parent,
        out ErofsInode? node)
    {
        node = null;
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(fullPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        var isSymlink = (attributes & FileAttributes.ReparsePoint) != 0;
        var isDirectory = !isSymlink && (attributes & FileAttributes.Directory) != 0;
        var hasUnixMode = ReadHostMetadata(fullPath, out var metadata);
        if (!isDirectory && !_options.HardDereference && metadata.Inode != 0
            && _hardlinks.TryGetValue((metadata.Device, metadata.Inode), out var alias))
        {
            node = alias;
            return ErofsPlannerStatus.Success;
        }

        string symlinkTarget = string.Empty;
        ulong size = 0;
        if (isSymlink)
        {
            try
            {
                symlinkTarget = new FileInfo(fullPath).LinkTarget ?? string.Empty;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            size = (ulong)Encoding.UTF8.GetByteCount(symlinkTarget);
        }
        else if (!isDirectory && !metadata.IsSpecialFile)
        {
            size = metadata.Size >= 0
                ? (ulong)metadata.Size
                : (ulong)new FileInfo(fullPath).Length;
        }

        var uid = _options.AllRoot ? 0u : _options.FixedUid ?? metadata.Uid;
        var gid = _options.AllRoot ? 0u : _options.FixedGid ?? metadata.Gid;
        uid = unchecked(uid + _options.UidOffset);
        gid = unchecked(gid + _options.GidOffset);
        var (mtime, mtimeNanoseconds) = ApplyTimestampPolicy(metadata.Mtime, metadata.MtimeNanoseconds);
        var mode = hasUnixMode
            ? metadata.Mode
            : DefaultMode(isDirectory, isSymlink, metadata);

        var inode = new ErofsInode
        {
            Name = name,
            FullPath = fullPath,
            Parent = parent,
            SourcePath = fullPath,
            Uid = uid,
            Gid = gid,
            CTime = (ulong)mtime,
            CTimeNsec = mtimeNanoseconds,
            Size = size,
            Mode = mode,
            OriginalInode = metadata.Inode,
        };

        if (isSymlink)
        {
            inode.IsSymlink = true;
            inode.SymlinkTarget = symlinkTarget;
        }
        else if (isDirectory)
        {
            inode.IsDirectory = true;
        }
        else if (metadata.IsSpecialFile)
        {
            inode.IsDevice = true;
            inode.DeviceRdev = metadata.DeviceRdev;
            inode.DeviceMode = metadata.DeviceMode;
            inode.Mode = metadata.DeviceMode;
        }

        if (!isDirectory && metadata.Inode != 0)
        {
            _hardlinks[(metadata.Device, metadata.Inode)] = inode;
        }

        // The shared-xattr census runs before the walk starts, so every attribute must already hang on the inode
        // when the node is created rather than when the walk reaches it (inode.c:2104 scans inside the handler,
        // but the census at xattr.c:789 reads the host tree first and sees the same values).
        // 共享 xattr 普查在遍历开始前运行，因此属性必须在创建节点时而不是遍历到达时挂到 inode 上
        // （inode.c:2104 在处理函数内扫描，而 xattr.c:789 的普查先读宿主树，看到的是同一组值）。
        var xattrStatus = BindXattrs(inode, imagePath);
        if (ErofsPlannerStatus.Failed(xattrStatus))
        {
            return xattrStatus;
        }

        _imagePaths[inode] = imagePath;
        _options.InodeCollected?.Invoke(inode, imagePath);
        node = inode;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Imports one entry from the manifest, where the recorded kind, identity, permissions, timestamp, link
    /// target, device number, hard-link group and attributes replace everything <c>lstat()</c> would have said.
    /// <para>从清单导入单个条目：记录的类型、身份、权限、时间戳、链接目标、设备号、硬链接归组与属性取代
    /// <c>lstat()</c> 本会给出的全部内容。</para></summary>
    /// <param name="fullPath">Host path assembled for the entry; a regular file must carry its content there.
    /// <para>为条目拼出的宿主路径；常规文件必须在该位置提供内容。</para></param>
    /// <param name="name">Entry name inside its parent. <para>在父目录中的条目名。</para></param>
    /// <param name="imagePath">Image-relative path of the entry. <para>条目的镜像内相对路径。</para></param>
    /// <param name="parent">Parent directory, or <see langword="null"/> for the root.
    /// <para>父目录；根为 <see langword="null"/>。</para></param>
    /// <param name="entry">Manifest entry naming this path. <para>指名该路径的清单条目。</para></param>
    /// <param name="node">Receives the imported inode, which is shared with an earlier alias of the same hard-link
    /// group. <para>接收导入的 inode；与同一硬链接组更早的别名共享。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InputOutput"/> when a regular
    /// file carries no content on the host. <para><see cref="ErofsPlannerStatus.Success"/>；常规文件在宿主上没有任何
    /// 内容时为 <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    private int CaptureFromManifest(string fullPath, string name, string imagePath, ErofsInode? parent,
        FileSystemSourceEntry entry, out ErofsInode? node)
    {
        node = null;
        if (!_options.HardDereference && entry.Kind != FileSystemSourceEntryKind.Directory
            && entry.HardlinkGroup is { } group && _manifestHardlinks.TryGetValue(group, out var alias))
        {
            // A manifest group is the only hard-link identity here: the host (device, inode) pair belongs to the
            // extraction, which writes every alias as its own file, so it must not merge or split the recorded group.
            // 此处唯一的硬链接身份是清单分组：宿主 (device, inode) 对属于解包产物（它把每个别名写成独立文件），因此
            // 既不能归并也不能拆分已记录的分组。
            node = alias;
            return ErofsPlannerStatus.Success;
        }

        string symlinkTarget = string.Empty;
        ulong size = 0;
        switch (entry.Kind)
        {
            case FileSystemSourceEntryKind.Symlink:
                symlinkTarget = entry.SymlinkTarget ?? string.Empty;
                size = (ulong)Encoding.UTF8.GetByteCount(symlinkTarget);
                break;
            case FileSystemSourceEntryKind.RegularFile:
                if (!TryReadContentLength(fullPath, out size))
                {
                    // A regular file's content is the one thing the manifest never carries, so a name without a
                    // body is an incomplete extraction rather than something to publish empty.
                    // 常规文件的内容是清单唯一不携带的东西，因此只有名字没有正文意味着解包不完整，而不是应当发布空文件。
                    return ErofsPlannerStatus.InputOutput;
                }

                break;
            default:
                // A directory, a device node, a FIFO and a socket all publish a zero size (inode.c:1341-1343).
                // 目录、设备节点、FIFO 与套接字都发布零长度（inode.c:1341-1343）。
                break;
        }

        var uid = _options.AllRoot ? 0u : _options.FixedUid ?? entry.Uid;
        var gid = _options.AllRoot ? 0u : _options.FixedGid ?? entry.Gid;
        uid = unchecked(uid + _options.UidOffset);
        gid = unchecked(gid + _options.GidOffset);

        // The recorded time enters the inheritance rule exactly as lstat() output does, so -T still stamps the build
        // time on every inode and --ignore-mtime still clamps a future one.
        // 记录的时间像 lstat() 输出一样进入继承规则，因此 -T 仍给每个 inode 印上构建时间，--ignore-mtime 仍把未来的
        // 时间钳到构建时间。
        var (mtime, mtimeNanoseconds) = ApplyTimestampPolicy(entry.MtimeSeconds, entry.MtimeNanoseconds);
        var mode = (entry.Mode & ErofsInode.ModeTypeMask) != 0
            ? entry.Mode
            : (ushort)(FileSystemSourceEntry.TypeBitsOf(entry.Kind) | entry.Permissions);

        var inode = new ErofsInode
        {
            Name = name,
            FullPath = fullPath,
            Parent = parent,
            SourcePath = fullPath,
            Uid = uid,
            Gid = gid,
            CTime = (ulong)mtime,
            CTimeNsec = mtimeNanoseconds,
            Size = size,
            Mode = mode,
        };

        switch (entry.Kind)
        {
            case FileSystemSourceEntryKind.Directory:
                inode.IsDirectory = true;
                break;
            case FileSystemSourceEntryKind.Symlink:
                inode.IsSymlink = true;
                inode.SymlinkTarget = symlinkTarget;
                break;
            default:
                // The device number is recorded for both device kinds and stays zero for a FIFO or a socket, which is
                // what is published for them.
                // 设备号只对两种设备类型有记录，FIFO 与套接字保持为零。
                inode.DeviceMode = mode;
                inode.IsDevice = true;
                inode.DeviceRdev = entry.Rdev;
                break;
        }

        if (entry.Kind != FileSystemSourceEntryKind.Directory && entry.HardlinkGroup is { } hardlinkGroup)
        {
            _manifestHardlinks[hardlinkGroup] = inode;
        }

        var xattrStatus = BindManifestXattrs(inode, imagePath, entry);
        if (ErofsPlannerStatus.Failed(xattrStatus))
        {
            return xattrStatus;
        }

        _manifestIdentity[inode] = (uid, gid, mode);
        _imagePaths[inode] = imagePath;
        _options.InodeCollected?.Invoke(inode, imagePath);
        node = inode;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Attaches the attributes the manifest records for one path, with the caller's explicit mapping as the
    /// override, so a host that carries no extended attributes still publishes them.
    /// <para>挂上清单为单个路径记录的属性，并以调用方的显式映射作为覆盖，使完全不带扩展属性的宿主也能发布它们。</para></summary>
    /// <param name="inode">Node that receives the attributes. <para>接收属性的节点。</para></param>
    /// <param name="imagePath">Image-relative path the explicit mapping is looked up by.
    /// <para>用于查找显式映射的镜像内相对路径。</para></param>
    /// <param name="entry">Manifest entry naming the path. <para>指名该路径的清单条目。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>; the merge cannot fail.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；合并不会失败。</para></returns>
    private int BindManifestXattrs(ErofsInode inode, string imagePath, FileSystemSourceEntry entry)
    {
        List<ErofsXattrEntry>? entries = null;
        if (entry.Xattrs is { Count: > 0 } recorded)
        {
            entries = new List<ErofsXattrEntry>(recorded.Count);
            foreach (var attribute in recorded)
            {
                entries.Add(new ErofsXattrEntry { Name = attribute.Key, Value = attribute.Value });
            }
        }

        if (_options.FileXattrs is { Count: > 0 } configured
            && configured.TryGetValue(imagePath, out var overrides) && overrides is { Count: > 0 })
        {
            entries ??= [];
            MergeExplicit(entries, overrides);
        }

        if (entries is { Count: > 0 })
        {
            // The registry re-sorts every node's list into key-then-value byte order, but the shared-area census reads
            // the list as recorded, so the same order is established here once for both views.
            // 登记表会把每个节点的列表重排为键后值的字节序，而共享区普查按记录顺序读取列表，因此在此为两种视角统一建立
            // 同一顺序。
            ErofsHostXattrReader.SortEntries(entries);
            inode.XattrEntries = entries;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Finds the manifest entry of one image-relative path. <para>查找单个镜像内相对路径的清单条目。</para></summary>
    /// <param name="imagePath">Image-relative path, empty for the root.
    /// <para>镜像内相对路径，根为空字符串。</para></param>
    /// <returns>The entry, or <see langword="null"/> when the build carries no manifest or it does not name the path.
    /// <para>该条目；构建不携带清单或清单未指名该路径时为 <see langword="null"/>。</para></returns>
    private FileSystemSourceEntry? LookupEntry(string imagePath)
        => _manifest is not null && _manifest.TryGetValue(imagePath, out var entry) ? entry : null;

    /// <summary>Returns the host-relative path of one directory inside the build root, using <c>/</c> separators.
    /// <para>返回构建根内单个目录的宿主相对路径，以 <c>/</c> 分隔。</para></summary>
    /// <param name="fullPath">Absolute host path of the directory. <para>目录的宿主绝对路径。</para></param>
    /// <returns>The root-relative path with <c>/</c> separators, or the empty string for the root itself.
    /// <para>以 <c>/</c> 分隔的根相对路径；根自身为空字符串。</para></returns>
    private string RelativeHostPath(string fullPath)
    {
        if (_sourceRoot.Length == 0)
        {
            return string.Empty;
        }

        var relative = Path.GetRelativePath(_sourceRoot, fullPath).Replace('\\', '/');
        return relative == "." ? string.Empty : relative;
    }

    /// <summary>Resolves the image-relative path of one visited host child through the reverse host-path map, falling
    /// back to the parent image path plus the visited name when the map has no entry for it.
    /// <para>经反向宿主路径表解析一个访问到的宿主子项的镜像内相对路径；表无该项时回退为父镜像路径加访问到的名字。</para></summary>
    /// <param name="parentImagePath">Image-relative path of the parent directory. <para>父目录的镜像内相对路径。</para></param>
    /// <param name="parentHostPath">Host-relative path of the parent directory. <para>父目录的宿主相对路径。</para></param>
    /// <param name="childName">Name read from the host directory. <para>从宿主目录读到的名字。</para></param>
    /// <returns>The image-relative path of the child. <para>子项的镜像内相对路径。</para></returns>
    private string ResolveChildImagePath(string parentImagePath, string parentHostPath, string childName)
    {
        var childHostPath = parentHostPath.Length == 0 ? childName : $"{parentHostPath}/{childName}";
        if (_hostToImagePaths.TryGetValue(childHostPath, out var mapped))
        {
            return mapped;
        }

        return parentImagePath.Length == 0 ? childName : $"{parentImagePath}/{childName}";
    }

    /// <summary>Resolves the host-relative path of one manifest child through its recorded host path, falling back
    /// to the parent host path plus the image name when the manifest carries no renamed host path for it.
    /// <para>经记录的宿主路径解析一个清单子项的宿主相对路径；清单未为其记录重命名宿主路径时回退为父宿主路径加镜像名。</para></summary>
    /// <param name="childImagePath">Image-relative path of the child. <para>子项的镜像内相对路径。</para></param>
    /// <param name="parentHostPath">Host-relative path of the parent directory. <para>父目录的宿主相对路径。</para></param>
    /// <param name="childName">Image name of the child. <para>子项的镜像名。</para></param>
    /// <returns>The host-relative path with <c>/</c> separators. <para>以 <c>/</c> 分隔的宿主相对路径。</para></returns>
    private string ResolveChildHostPath(string childImagePath, string parentHostPath, string childName)
    {
        if (_imageToHostPaths?.TryGetValue(childImagePath, out var mapped) == true)
        {
            return mapped;
        }

        return parentHostPath.Length == 0 ? childName : $"{parentHostPath}/{childName}";
    }

    /// <summary>Last segment of one image-relative path, which is the entry name inside its parent.
    /// <para>单个镜像内相对路径的最后一段，即其在父目录中的条目名。</para></summary>
    /// <param name="path">Image-relative path with no trailing separator.
    /// <para>不含尾部分隔符的镜像内相对路径。</para></param>
    /// <returns>The entry name. <para>条目名。</para></returns>
    private static string NameOfManifestPath(string path) => path[(path.LastIndexOf('/') + 1)..];

    /// <summary>Reads the length of the content one regular file provides. <para>读取单个常规文件提供的内容长度。</para></summary>
    /// <param name="fullPath">Host path assembled for a regular file. <para>为常规文件拼出的宿主路径。</para></param>
    /// <param name="length">Receives the content length in bytes. <para>接收内容字节长度。</para></param>
    /// <returns><see langword="true"/> when a file stands at the path and its content can be read.
    /// <para>该路径上有文件且其内容可读时为 <see langword="true"/>。</para></returns>
    private static bool TryReadContentLength(string fullPath, out ulong length)
    {
        length = 0;
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || Directory.Exists(fullPath) || info.Length < 0)
            {
                return false;
            }

            length = (ulong)info.Length;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Attaches the host attributes and the configured explicit mapping to one imported inode, the
    /// union of <c>erofs_scan_file_xattrs()</c> (xattr.c:658) and the caller-supplied per-path entries.
    /// <para>把宿主属性与配置的显式映射挂到单个已导入的 inode 上，即 <c>erofs_scan_file_xattrs()</c>
    /// （xattr.c:658）与调用方按路径给出的条目的并集。</para></summary>
    /// <param name="inode">Node that receives the attributes. <para>接收属性的节点。</para></param>
    /// <param name="imagePath">Image-relative path used to look up the explicit mapping.
    /// <para>用于查找显式映射的镜像内相对路径。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the negative status the host read reported.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或宿主读取报告的负状态。</para></returns>
    private int BindXattrs(ErofsInode inode, string imagePath)
    {
        List<ErofsXattrEntry>? entries = null;
        if (_options.ReadHostXattrs)
        {
            var status = ErofsHostXattrReader.Read(inode.FullPath, out var hostEntries);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            entries = hostEntries;
        }

        if (_options.FileXattrs is { Count: > 0 } configured
            && configured.TryGetValue(imagePath, out var overrides) && overrides is { Count: > 0 })
        {
            entries ??= [];
            MergeExplicit(entries, overrides);
            ErofsHostXattrReader.SortEntries(entries);
        }

        if (entries is { Count: > 0 })
        {
            inode.XattrEntries = entries;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Merges one explicit mapping into a collected list: an entry replaces the same-named attribute and
    /// a new name is appended, so the mapping overrides a host value without duplicating it.
    /// <para>把一条显式映射并入已收集的列表：同名条目替换、新名称追加，因此映射覆盖宿主值而不产生重复。</para></summary>
    /// <param name="entries">Collected list modified in place. <para>就地修改的已收集列表。</para></param>
    /// <param name="overrides">Explicit entries for one path. <para>某个路径的显式条目。</para></param>
    private static void MergeExplicit(List<ErofsXattrEntry> entries, IReadOnlyList<ErofsXattrEntry> overrides)
    {
        foreach (var entry in overrides)
        {
            var replaced = false;
            for (var i = 0; i < entries.Count; i++)
            {
                if (!string.Equals(entries[i].Name, entry.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                entries[i] = entry;
                replaced = true;
                break;
            }

            if (!replaced)
            {
                entries.Add(entry);
            }
        }
    }

    private (long Seconds, uint Nanoseconds) ApplyTimestampPolicy(long mtime, uint nanoseconds)
    {
        if (_options.TimestampPolicy == ErofsTimestampPolicy.None)
        {
            return (mtime, nanoseconds);
        }

        var buildTime = (long)(_options.Epoch + _options.BuildTime);
        if (_options.TimestampPolicy == ErofsTimestampPolicy.Clamping && mtime < buildTime)
        {
            return (mtime, nanoseconds);
        }

        return (buildTime, _options.FixedNanoseconds);
    }

    private static ushort DefaultMode(bool isDirectory, bool isSymlink, in HostMetadata metadata)
    {
        if (isSymlink)
        {
            return (ushort)(ErofsInode.ModeSymlink | 0x1FF);
        }

        if (isDirectory)
        {
            return (ushort)(ErofsInode.ModeDirectory | 0x1ED);
        }

        if (metadata.IsSpecialFile)
        {
            return metadata.DeviceMode;
        }

        return (ushort)(ErofsInode.ModeRegularFile | 0x1A4);
    }

    /// <summary>Reads one host entry with <c>lstat</c> on Linux and with the platform file APIs elsewhere,
    /// mirroring the fallback <c>ErofsBuilder</c> uses for hosts without POSIX metadata.
    /// <para>在 Linux 上用 <c>lstat</c>、在其他平台用平台文件 API 读取单个宿主表项，对应 <c>ErofsBuilder</c>
    /// 在没有 POSIX 元数据的宿主上使用的回退。</para></summary>
    private static bool ReadHostMetadata(string fullPath, out HostMetadata metadata)
    {
        metadata = default;
        if (!OperatingSystem.IsLinux())
        {
            try
            {
                var info = new FileInfo(fullPath);
                var attributes = info.Attributes;
                var isReparse = (attributes & FileAttributes.ReparsePoint) != 0;
                var isDirectory = !isReparse && (attributes & FileAttributes.Directory) != 0;
                var lastWrite = info.LastWriteTimeUtc;
                metadata = new HostMetadata
                {
                    Size = info.Exists ? info.Length : 0,
                    Mtime = lastWrite > DateTime.UnixEpoch
                        ? new DateTimeOffset(lastWrite).ToUnixTimeSeconds()
                        : 0,
                    // A POSIX host reports 0755 for a directory, 0644 for a regular file and 0777 for a symlink once
                    // the tree is normalised, so the fallback publishes the same values instead of zero.
                    // 归一后的 POSIX 宿主对目录报 0755、常规文件报 0644、符号链接报 0777；回退直接发布同一组值而不是零。
                    Mode = isReparse
                        ? (ushort)(ErofsInode.ModeSymlink | 0x1FF)
                        : isDirectory
                            ? (ushort)(ErofsInode.ModeDirectory | 0x1ED)
                            : (ushort)(ErofsInode.ModeRegularFile | 0x1A4),
                };

                // Hard links are one inode, which is merged by (st_dev, st_ino); Windows exposes the same
                // identity as the volume serial number plus the file index, so a linked tree merges identically.
                // 硬链接是同一个 inode，按 (st_dev, st_ino) 合并；Windows 以卷序列号加文件索引给出同一身份，
                // 因此带硬链接的树会同样合并。
                if (!isReparse && !isDirectory && TryReadWindowsIdentity(fullPath, out var device, out var identity))
                {
                    metadata.Device = device;
                    metadata.Inode = identity;
                }

                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        try
        {
            if (LStat(fullPath, out var stat) != 0)
            {
                return false;
            }

            var fileType = stat.st_mode & 0xF000u;
            metadata = new HostMetadata
            {
                Device = stat.st_dev,
                Inode = stat.st_ino,
                Mode = (ushort)stat.st_mode,
                Uid = (uint)stat.st_uid,
                Gid = (uint)stat.st_gid,
                Size = stat.st_size,
                Mtime = stat.st_mtime,
                MtimeNanoseconds = (uint)stat.st_mtime_nsec,
                IsSpecialFile = fileType is 0x2000 or 0x6000 or 0x1000 or 0xC000,
                DeviceRdev = EncodeDeviceId(stat.st_rdev),
                DeviceMode = (ushort)stat.st_mode,
            };
            return true;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Encodes a glibc <c>st_rdev</c> as the 32-bit <c>i_rdev</c> the format stores
    /// (<c>erofs_new_encode_dev()</c>): major at bit 8 and the high minor bits at bit 24.
    /// <para>把 glibc 的 <c>st_rdev</c> 编码为格式存放的 32 位 <c>i_rdev</c>（<c>erofs_new_encode_dev()</c>）：
    /// 主号位于第 8 位，次号高位位于第 24 位。</para></summary>
    private static uint EncodeDeviceId(ulong stRdev)
    {
        var major = (uint)(((stRdev >> 8) & 0xfff) | ((stRdev >> 32) & 0xffff0000));
        var minor = (uint)((stRdev & 0xff) | ((stRdev >> 12) & 0xfff00));
        return (minor & 0xff) | (major << 8) | ((minor & ~0xffu) << 12);
    }

    /// <summary>Reads the volume serial number and the file index of one Windows file, the pair that identifies a
    /// hard link the way <c>(st_dev, st_ino)</c> does on Linux.
    /// <para>读取单个 Windows 文件的卷序列号与文件索引，这一对值在 Windows 上等价于 Linux 的 <c>(st_dev, st_ino)</c>
    /// 硬链接身份。</para></summary>
    /// <param name="fullPath">Path of a regular file. <para>常规文件的路径。</para></param>
    /// <param name="device">Volume serial number that hosts the file. <para>承载该文件的卷序列号。</para></param>
    /// <param name="identity">File index within that volume. <para>该卷内的文件索引。</para></param>
    /// <returns><see langword="true"/> when both values were read and the index is non-zero.
    /// <para>两个值都读到且索引非零时返回 <see langword="true"/>。</para></returns>
    private static bool TryReadWindowsIdentity(string fullPath, out ulong device, out ulong identity)
    {
        device = 0;
        identity = 0;
        try
        {
            using var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (!GetFileInformationByHandle(handle, out var information))
            {
                return false;
            }

            device = information.VolumeSerialNumber;
            identity = ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow;
            return identity != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [LibraryImport("libc", EntryPoint = "lstat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LStat(string path, out LinuxStat buffer);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public ulong CreationTime;
        public ulong LastAccessTime;
        public ulong LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private struct HostMetadata
    {
        public ulong Device;
        public ulong Inode;
        public ushort Mode;
        public uint Uid;
        public uint Gid;
        public long Size;
        public long Mtime;
        public uint MtimeNanoseconds;
        public bool IsSpecialFile;
        public uint DeviceRdev;
        public ushort DeviceMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxStat
    {
        public ulong st_dev;
        public ulong st_ino;
        public ulong st_nlink;
        public uint st_mode;
        public int st_uid;
        public int st_gid;
        public int __pad0;
        public ulong st_rdev;
        public long st_size;
        public long st_blksize;
        public long st_blocks;
        public long st_atime;
        public long st_atime_nsec;
        public long st_mtime;
        public long st_mtime_nsec;
        public long st_ctime;
        public long st_ctime_nsec;
        public long __unused0;
        public long __unused1;
        public long __unused2;
    }
}