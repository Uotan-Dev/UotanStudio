using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Build switches of the mkfs tree walk: the subset of <c>erofs_importer_params</c> and <c>erofs_mkfs_btctx</c> that
/// changes which jobs are queued and when their payload is written.
/// <para>mkfs 目录树遍历的构建开关：<c>erofs_importer_params</c> 与 <c>erofs_mkfs_btctx</c> 中改变作业入队与
/// 负载写出时机的子集。</para>
/// </summary>
internal sealed class ErofsPlannerTreeOptions
{
    /// <summary>Whether directory data writes are deferred until the whole tree has been walked
    /// (<c>params-&gt;grouped_dirdata</c>). <para>目录数据是否延后到整棵树遍历完成后再写
    /// （<c>params-&gt;grouped_dirdata</c>）。</para></summary>
    internal bool GroupedDirectoryData { get; init; }

    /// <summary>Whether the build is incremental, which leaves the root nid to the rebuild phase
    /// (<c>ctx-&gt;incremental</c>). <para>构建是否为增量式；增量构建把根 nid 留给重建阶段
    /// （<c>ctx-&gt;incremental</c>）。</para></summary>
    internal bool Incremental { get; init; }

    /// <summary>Whether the tree comes from a source image instead of the host, which suppresses client-side
    /// directory import (<c>ctx-&gt;rebuild</c>). <para>树是否来自源镜像而不是宿主；为真时不再从宿主导入目录
    /// （<c>ctx-&gt;rebuild</c>）。</para></summary>
    internal bool Rebuild { get; init; }


    /// <summary>Whether jobs wait in the FIFO instead of running at their call site, mirroring the
    /// multi-threaded build's single worker. <para>作业是否在 FIFO 中等待而不是在调用点执行，对应多线程构建的
    /// 单个工作者。</para></summary>
    internal bool Asynchronous { get; init; }

    /// <summary>Whether a regular file's data may not be inlined (<c>params-&gt;no_datainline</c>); the
    /// value is mirrored into every node's record state. <para>常规文件的数据是否不得内联
    /// （<c>params-&gt;no_datainline</c>）；该值被复制进每个节点的记录状态。</para></summary>
    internal bool NoDataInline { get; init; }

    /// <summary>Whether directories really omit their <c>.</c> entry (<c>params-&gt;dot_omitted</c>, only the
    /// effect of <c>-E dot-omitted</c>). The directory module reads the flag from the inode rather than from
    /// the options. It must stay <see langword="false"/> unless that option was requested: the shared
    /// <c>EROFS_I_NLINK_1</c>/dot-omitted bit declared through <see cref="ErofsOptions.DotOmitted"/> is an advise
    /// declaration for a capable target and never removes the <c>.</c> entry from the payload, which the official
    /// default build still writes.
    /// <para>目录是否真的省略 <c>.</c> 条目（<c>params-&gt;dot_omitted</c>，仅 <c>-E dot-omitted</c> 的效果）。
    /// 目录模块从 inode 而不是从选项读取该标志。除非请求了该选项，它必须保持 <see langword="false"/>：
    /// <see cref="ErofsOptions.DotOmitted"/> 声明的 <c>EROFS_I_NLINK_1</c>/dot-omitted 位是对支持该位的目标的
    /// advise 声明，从不删除负载里的 <c>.</c> 条目，官方默认构建仍会写出它。</para></summary>
    internal bool DotOmitted { get; init; }

    /// <summary>Whether directories are handed to the compression module (<c>params-&gt;compress_dir</c>).
    /// Without a compression planner a set value stops at the call point with
    /// <see cref="ErofsPlannerStatus.NotSupported"/>; with one, the directory payload still has to come through
    /// <see cref="IErofsDirectoryPayloadSource"/>, because the compression module cannot generate it.
    /// <para>目录是否交给压缩模块（<c>params-&gt;compress_dir</c>）。没有压缩规划器时，置位会在调用点以
    /// <see cref="ErofsPlannerStatus.NotSupported"/> 停止；有压缩规划器时，目录负载仍必须经
    /// <see cref="IErofsDirectoryPayloadSource"/> 交出，因为压缩模块无法生成它。</para></summary>
    internal bool CompressDirectories { get; init; }

    /// <summary>Whether the caller attached every extended attribute to the already imported tree, so the
    /// walk must run the pre-walk shared-xattr and prefix-table phases before the root record is reserved.
    /// <para>调用方是否已把全部扩展属性挂到已导入的树上，遍历是否必须在预留根记录之前执行遍历前的共享 xattr 与
    /// 前缀表阶段。</para></summary>
    internal bool PrepareXattrAreas { get; init; }

    /// <summary>Whether regular files are handed to the compression module before their plain data is
    /// written. Without a compression planner a set value stops at the call point with
    /// <see cref="ErofsPlannerStatus.NotSupported"/>. <para>常规文件是否在写出平坦数据之前交给压缩模块。
    /// 没有压缩规划器时，置位会在调用点以 <see cref="ErofsPlannerStatus.NotSupported"/> 停止。</para></summary>
    internal bool CompressFiles { get; init; }
}

/// <summary>
/// The mkfs tree walk. It reproduces the observable allocation order by combining the directory chain of
/// <see cref="ErofsDirectoryQueue"/> with the FIFO of <see cref="ErofsMkfsJobQueue"/>: directories are visited
/// depth-first in pre-order, jobs run in submission order, and a directory's record is reserved before its
/// data blocks while a non-directory's data blocks come first.
/// <para>mkfs 目录树遍历。它把 <see cref="ErofsDirectoryQueue"/> 的目录链与 <see cref="ErofsMkfsJobQueue"/> 的 FIFO
/// 结合起来复现可观测的分配顺序：目录按深度优先前序访问、作业按提交顺序执行，目录的记录先于其数据块预留，
/// 而非目录的数据块在前。</para>
/// </summary>
internal sealed class ErofsPlannerTreeDriver
{
    /// <summary>The <c>EROFS_INODE_DATALAYOUT_MAX</c> sentinel a prepared directory carries until it is turned into a
    /// real layout. <para>已准备目录在变成真实布局之前携带的 <c>EROFS_INODE_DATALAYOUT_MAX</c> 哨兵。</para></summary>
    private const ErofsDataLayout DirectoryLayoutUndecided = (ErofsDataLayout)5;

    private readonly ErofsPlanContext _context;
    private readonly IErofsInodePlanner _inodePlanner;
    private readonly IErofsDirectoryPlanner _directoryPlanner;
    private readonly IErofsXattrPlanner _xattrPlanner;
    private readonly ErofsNodeCollector _collector;
    private readonly ErofsPlannerTreeOptions _options;
    private readonly ErofsCompressPlanner? _compressPlanner;
    private readonly IErofsChunkPlanner? _chunkPlanner;
    private readonly ErofsDirectoryPlanner? _payloadPlanner;
    private readonly ErofsMkfsJobQueue _jobs;
    private readonly Dictionary<ErofsInode, ErofsInodeRecordState> _states = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ErofsInode, DirectoryLink> _links = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ErofsInode> _visited = new(ReferenceEqualityComparer.Instance);
    private ErofsInode? _root;

    /// <summary>Creates the driver for one build.
    /// <para>为单次构建创建驱动。</para></summary>
    /// <param name="context">Planning state owning the buffer manager. <para>持有缓冲管理器的规划状态。</para></param>
    /// <param name="inodePlanner">Inode-record module. <para>inode 记录模块。</para></param>
    /// <param name="directoryPlanner">Directory module. <para>目录模块。</para></param>
    /// <param name="xattrPlanner">Extended-attribute module. <para>扩展属性模块。</para></param>
    /// <param name="collector">Host tree importer. <para>宿主树导入器。</para></param>
    /// <param name="options">Walk switches. <para>遍历开关。</para></param>
    /// <param name="compressPlanner">Compression module, or <see langword="null"/> for an image without
    /// compressed inodes. <para>压缩模块；为 <see langword="null"/> 时镜像不含压缩 inode。</para></param>
    /// <param name="chunkPlanner">Chunk-based file module, or <see langword="null"/> for an image without chunk-based
    /// files. <para>chunk-based 文件模块；为 <see langword="null"/> 时镜像不含 chunk-based 文件。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>任一参数为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsPlannerTreeDriver(ErofsPlanContext context, IErofsInodePlanner inodePlanner,
        IErofsDirectoryPlanner directoryPlanner, IErofsXattrPlanner xattrPlanner, ErofsNodeCollector collector,
        ErofsPlannerTreeOptions options, ErofsCompressPlanner? compressPlanner = null,
        IErofsChunkPlanner? chunkPlanner = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inodePlanner);
        ArgumentNullException.ThrowIfNull(directoryPlanner);
        ArgumentNullException.ThrowIfNull(xattrPlanner);
        ArgumentNullException.ThrowIfNull(collector);
        ArgumentNullException.ThrowIfNull(options);
        _context = context;
        _inodePlanner = inodePlanner;
        _directoryPlanner = directoryPlanner;
        _xattrPlanner = xattrPlanner;
        _collector = collector;
        _options = options;
        _compressPlanner = compressPlanner;
        _chunkPlanner = chunkPlanner;
        // A compressed directory needs its payload bytes plus the record state of the dot entries; only the
        // concrete directory module can produce them (IErofsDirectoryPayloadSource).
        // 压缩目录需要自己的负载字节以及点项所需的记录状态；只有具体的目录模块能产出它们
        // （IErofsDirectoryPayloadSource）。
        _payloadPlanner = directoryPlanner as ErofsDirectoryPlanner;
        _jobs = new ErofsMkfsJobQueue(Execute, options.Asynchronous);
    }

    /// <summary>Root directory of the walk, or <see langword="null"/> before <see cref="Run(string)"/>.
    /// <para>遍历的根目录；<see cref="Run(string)"/> 之前为 <see langword="null"/>。</para></summary>
    internal ErofsInode? Root => _root;

    /// <summary>Per-node record state of every inode the walk touched.
    /// <para>遍历触及的每个 inode 的逐节点记录状态。</para></summary>
    internal IReadOnlyDictionary<ErofsInode, ErofsInodeRecordState> RecordStates => _states;

    /// <summary>Walks one host directory into the planned image (<c>erofs_mkfs_dump_tree</c> plus
    /// <c>erofs_mkfs_handle_inode(root)</c>). <para>把一个宿主目录遍历进已规划的镜像
    /// （<c>erofs_mkfs_dump_tree</c> 加上 <c>erofs_mkfs_handle_inode(root)</c>）。</para></summary>
    /// <param name="sourcePath">Host directory that becomes the image root.
    /// <para>作为镜像根的宿主目录。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个负状态。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the root record is missing after its job,
    /// or when the walk reaches a node whose record was never reserved.
    /// <para>根作业之后缺少根记录，或遍历到达记录从未预留的节点时抛出。</para></exception>
    internal int Run(string sourcePath)
    {
        ArgumentNullException.ThrowIfNull(sourcePath);
        var status = _collector.CaptureRoot(sourcePath, out var root);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        return Run(root!);
    }

    /// <summary>Walks an already imported tree, which is how a caller that collected the whole tree up front
    /// (for the shared-xattr census) hands the same inode instances to the walk
    /// (<c>erofs_mkfs_dump_tree</c>). <para>遍历一棵已导入的树，供需要先整树收集（共享 xattr 普查）的调用方把
    /// 同一批 inode 实例交给遍历（<c>erofs_mkfs_dump_tree</c>）。</para></summary>
    /// <param name="root">Root of the imported tree. <para>已导入树的根。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个负状态。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the root record is missing after its job,
    /// or when the walk reaches a node whose record was never reserved.
    /// <para>根作业之后缺少根记录，或遍历到达记录从未预留的节点时抛出。</para></exception>
    internal int Run(ErofsInode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var status = ErofsPlannerStatus.Success;
        _root = root;
        // The shared-xattr area and then the long-prefix table are loaded before the root inode is handled; on a small
        // image both land in block 0 and shift every later record, so they run here and never after the walk or after
        // the superblock checksum.
        // 共享 xattr 区与随后的长前缀表在处理根 inode 之前装载；小镜像里两者都落在块 0 并平移之后的所有记录，
        // 因此必须在这里执行，绝不放在遍历之后或超级块校验和之后。
        if (_options.PrepareXattrAreas)
        {
            status = _xattrPlanner.LoadSharedXattrs(_context);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            status = _xattrPlanner.FlushNamePrefixes(_context);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            if (_xattrPlanner is not IErofsPlannerXattrAreaWriter areaWriter)
            {
                // The reserved areas cannot be read back through the contract; refusing beats writing an
                // image whose xattr areas are structurally valid but empty.
                // 预留区无法经契约读回；拒绝优于写出 xattr 区结构合法但内容为空的镜像。
                return ErofsPlannerStatus.NotSupported;
            }

            status = areaWriter.WriteXattrAreas(_context);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        // The root marks itself as its own parent so the visited test is a single pointer comparison.
        // 根把自身标记为父节点，使“已访问”判定只是一次指针比较。
        _root.Parent = _root;
        _visited.Add(_root);
        status = HandleInode(_root);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (!_options.Incremental)
        {
            status = _jobs.Drain();
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            var rootState = StateOf(_root);
            var rootHead = rootState.Head
                ?? throw new InvalidOperationException("The root record must be reserved before its nid is fixed.");
            _context.RootNid = ErofsNidAllocator.FixUpMetaBlockAddress(_context, rootHead, rootState.InMetabox);
            rootState.Nid = _context.RootNid;
            _root.Nid = _context.RootNid;
            // sbi->meta_blkaddr starts at zero for a plain image and only moves when the root nid would not fit, so
            // nothing moves it here. The planning context starts at -1 (the value that models a root record at
            // offset 0), so the plain result is published once the root position proves it applies.
            // 平坦镜像的 sbi->meta_blkaddr 从 0 开始，只在根 nid 装不下时移动，因此这里不改动它。规划上下文以 -1
            // 起始（建模偏移 0 根记录的值），因此在根位置证明适用之后把平坦结果写回。
            if (!rootState.InMetabox && _context.MetaBlockAddress == -1)
            {
                var manager = _context.Manager
                    ?? throw new InvalidOperationException("The metadata base needs the buffer manager.");
                if (manager.Tell(rootHead, false) != 0)
                {
                    _context.MetaBlockAddress = 0;
                }
            }
        }

        IErofsDirectoryQueueNode? chain = LinkOf(_root);
        while (chain is not null)
        {
            var directoryLink = (DirectoryLink)chain;
            var directory = directoryLink.Inode;
            var subdirectories = new List<IErofsDirectoryQueueNode>();
            status = ErofsPlannerStatus.Success;
            foreach (var child in directory.Children.ToArray())
            {
                if (!_visited.Add(child))
                {
                    // A hard link to an inode another directory already handled only adds a link.
                    // 指向其他目录已处理 inode 的硬链接只增加一个链接数。
                    if (!_options.Rebuild)
                    {
                        child.Nlink++;
                    }

                    continue;
                }

                status = HandleInode(child);
                if (ErofsPlannerStatus.Failed(status))
                {
                    break;
                }

                if (child.IsDirectory)
                {
                    subdirectories.Add(LinkOf(child));
                }
            }

            var next = ErofsDirectoryQueue.Splice(directoryLink, subdirectories);
            var dataJob = new ErofsMkfsJob { Type = ErofsMkfsJobType.DirectoryData, Inode = StateOf(directory) };
            int dataStatus;
            if (_options.GroupedDirectoryData)
            {
                _jobs.PushPending(dataJob);
                dataStatus = ErofsPlannerStatus.Success;
            }
            else
            {
                dataStatus = _jobs.Go(dataJob);
            }
            if (ErofsPlannerStatus.Failed(status) || ErofsPlannerStatus.Failed(dataStatus))
            {
                return ErofsPlannerStatus.Failed(status) ? status : dataStatus;
            }

            chain = next;
        }

        status = _jobs.FlushPending();
        var drained = _jobs.Drain();
        return ErofsPlannerStatus.Failed(status) ? status : drained;
    }

    private int Execute(ErofsMkfsJob job)
    {
        switch (job.Type)
        {
            case ErofsMkfsJobType.Nondirectory:
                return HandleNondirectory(job);
            case ErofsMkfsJobType.Directory:
                return CreateDirectory(job);
            case ErofsMkfsJobType.DirectoryData:
                return WriteDirectoryData(job);
            default:
                return ErofsPlannerStatus.InvalidArgument;
        }
    }

    private int HandleInode(ErofsInode inode)
    {
        var state = StateOf(inode);
        state.Layout = inode.DataLayout;
        var status = _inodePlanner.ResolveRecordWidth(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        inode.InodeISize = state.InodeIsize;
        if (!inode.IsDirectory)
        {
            return _jobs.Go(new ErofsMkfsJob { Type = ErofsMkfsJobType.Nondirectory, Inode = state });
        }

        // erofs_mkfs_import_localdir() runs inside erofs_prepare_dir_inode(); the entries must exist before
        // the directory's link count and payload size are computed.
        // erofs_mkfs_import_localdir() 在 erofs_prepare_dir_inode() 内运行；子项必须先存在，才能计算目录的
        // 链接数与负载大小。
        if (!_options.Rebuild)
        {
            status = _collector.CollectChildren(inode);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        // The directory module reads dot_omitted from the inode, not from the options.
        // 目录模块从 inode 而不是从选项读取 dot_omitted。
        inode.DotOmitted = _options.DotOmitted;
        status = _directoryPlanner.PrepareDirectoryInode(_context, inode);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // erofs_prepare_dir_inode() may widen the record after the width decision (the nlink > USHRT_MAX
        // rule belongs to that function); mirror the width it decided into the record state.
        // erofs_prepare_dir_inode() 可能在宽度判定之后拓宽记录（nlink > USHRT_MAX 规则属于该函数）；
        // 把它最终决定的宽度镜像进记录状态。
        if (inode.InodeISize != 0 && inode.InodeISize != state.InodeIsize)
        {
            state.InodeIsize = inode.InodeISize;
        }

        return _jobs.Go(new ErofsMkfsJob { Type = ErofsMkfsJobType.Directory, Inode = state });
    }

    private int CreateDirectory(ErofsMkfsJob job)
    {
        var state = job.Inode!;
        var inode = (ErofsInode)(state.Owner
            ?? throw new InvalidOperationException("A directory job must carry its inode as the record owner."));
        var status = PrepareXattrIbody(inode);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (IsUndecidedLayout(inode.DataLayout))
        {
            // erofs_mkfs_create_directory() switches the prepared directory to FLAT_INLINE and then lets
            // erofs_begin_compress_dir() decide whether it keeps a compressed layout.
            // erofs_mkfs_create_directory() 先把已准备目录改为 FLAT_INLINE，再由 erofs_begin_compress_dir()
            // 决定它是否保持压缩布局。
            inode.DataLayout = ErofsDataLayout.Inline;
            if (_options.CompressDirectories)
            {
                if (_compressPlanner is null)
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                var compressionStatus = _compressPlanner.BeginCompressDirectory(_context, inode);
                if (compressionStatus != ErofsPlannerStatus.Success
                    && compressionStatus != ErofsCompressPlanner.Fallback)
                {
                    return compressionStatus;
                }
            }

            state.Layout = inode.DataLayout;
            if (state.Layout == ErofsDataLayout.Compressed)
            {
                // The inline-tail decision is keyed on is_inode_layout_compression(), which for the planned state is
                // this flag; forgetting it would flip a compressed directory back to the plain layout when it carries
                // no inline data.
                // 内联尾部判定依据 is_inode_layout_compression()，在规划状态中即本标志；漏置会在压缩目录没有内联数据
                // 时把它翻回平坦布局。
                state.IsCompressed = true;
                state.ExtentIsize = inode.ExtentISize;
            }
        }
        else if (inode.DataLayout == ErofsDataLayout.Flat)
        {
            state.Layout = ErofsDataLayout.Flat;
        }
        else
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        inode.DataLayout = state.Layout;
        if (state.Layout is ErofsDataLayout.Inline or ErofsDataLayout.Flat)
        {
            state.InlineSize = (int)(inode.Size & (ulong)(_context.BlockSize - 1));
            inode.Idata = new ErofsFlatIdata { BlockAddress = uint.MaxValue };
        }
        else
        {
            // A compressed directory carries no separate tail: its payload is packed as a fragment.
            // 压缩目录不携带独立尾部：其负载作为 fragment 打包。
            state.InlineSize = 0;
        }
        status = _inodePlanner.PrepareInodeBuffer(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // The record must not be written before the directory payload exists.
        // 在目录负载存在之前不得写出记录。
        var head = state.Head
            ?? throw new InvalidOperationException("A directory record must be reserved before it is deferred.");
        head.Operations = ErofsBufferOps.SkipWrite;
        return ErofsPlannerStatus.Success;
    }

    private int HandleNondirectory(ErofsMkfsJob job)
    {
        var state = job.Inode!;
        var inode = (ErofsInode)(state.Owner
            ?? throw new InvalidOperationException("A non-directory job must carry its inode as the record owner."));
        var status = PrepareXattrIbody(inode);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (inode.IsSymlink)
        {
            var target = System.Text.Encoding.UTF8.GetBytes(inode.SymlinkTarget);
            inode.Size = (ulong)target.Length;
            status = WriteBufferData(inode, state, target);
        }
        else if (inode.Size == 0)
        {
            state.Layout = ErofsDataLayout.Flat;
            state.InlineSize = 0;
            inode.DataLayout = ErofsDataLayout.Flat;
            inode.Idata = inode.IsDevice
                ? new ErofsFlatIdata { BlockAddress = inode.DeviceRdev }
                : new ErofsFlatIdata();
            status = ErofsPlannerStatus.Success;
        }
        else if (_options.CompressFiles)
        {
            status = WriteCompressedFile(inode, state);
        }
        else if (_chunkPlanner is not null)
        {
            status = WriteChunkedFile(inode, state);
        }
        else
        {
            status = WriteFileData(inode, state);
        }

        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = _inodePlanner.PrepareInodeBuffer(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (state.IsCompressed)
        {
            if (state.InlineHead is not null)
            {
                // An inline compressed tail licenses Z_EROFS_FEATURE_INCOMPAT_ZTAILPACKING
                // (erofs_prepare_inode_buffer()).
                // 内联压缩尾部许可 Z_EROFS_FEATURE_INCOMPAT_ZTAILPACKING（erofs_prepare_inode_buffer()）。
                _compressPlanner?.MarkZtailpacking();
            }
            else if (state.InlineSize > 0)
            {
                // The tail did not fit beside the record, so it takes its own block
                // (erofs_write_tail_end(), inode.c:1123-1173).
                // 尾部没能放在记录旁，因此占用自己的块（erofs_write_tail_end()，inode.c:1123-1173）。
                var tailStatus = _compressPlanner is null
                    ? ErofsPlannerStatus.NotSupported
                    : _compressPlanner.WriteCompressedTailEnd(_context, inode, state);
                if (ErofsPlannerStatus.Failed(tailStatus))
                {
                    return tailStatus;
                }
            }
        }

        return _inodePlanner.WriteTailEnd(_context, inode, state);
    }

    private int WriteDirectoryData(ErofsMkfsJob job)
    {
        var state = job.Inode!;
        var inode = (ErofsInode)(state.Owner
            ?? throw new InvalidOperationException("A directory job must carry its inode as the record owner."));

        // Each child nid is resolved while a directory block is generated. The directory module owns the block
        // generation, so the driver resolves the same nids in the same child order immediately before the payload is
        // written; the mapping side effect happens at the same point of the walk.
        // 子项 nid 在生成目录块时逐个解析。目录块生成归目录模块所有，因此驱动在写出负载之前按同一子项顺序解析
        // 同一批 nid；映射副作用发生在遍历的同一位置。
        foreach (var child in inode.Children)
        {
            var childState = StateOf(child);
            // The record state owns the "unallocated" marker; the model's nid defaults to zero, which is a
            // meaningful slot for the allocator only after it was assigned here.
            // “未分配”标记归记录状态所有；模型的 nid 默认为零，该零值只有在这里被赋值之后才对分配器有意义。
            var assigned = childState.Nid != ErofsLayoutConstants.UnallocatedNid
                ? childState.Nid
                : child.Nid != 0
                    ? child.Nid
                    : ErofsLayoutConstants.UnallocatedNid;
            var nid = ErofsNidAllocator.LookupNid(_context, childState.Head, assigned, childState.InMetabox, false);
            childState.Nid = nid;
            child.Nid = nid;
        }

        // erofs_write_dir_file() hands a compressed directory to erofs_write_compress_dir() and keeps the
        // unencoded writer for every other layout.
        // erofs_write_dir_file() 把压缩目录交给 erofs_write_compress_dir()，其余布局仍走未编码写出器。
        IErofsDirectoryPayloadSource? payloadSource = null;
        if (state.Layout == ErofsDataLayout.Compressed && _payloadPlanner is not null)
        {
            payloadSource = new ErofsDirectoryPayloadAdapter(_payloadPlanner, state);
        }

        var status = state.Layout == ErofsDataLayout.Compressed
            ? (_compressPlanner is null
                ? ErofsPlannerStatus.NotSupported
                : _compressPlanner.WriteCompressDirectory(_context, inode, state, payloadSource))
            : _directoryPlanner.WriteDirectoryFile(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        status = _inodePlanner.WriteTailEnd(_context, inode, state);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        var head = state.Head
            ?? throw new InvalidOperationException("A directory record must be reserved before it is written.");
        head.Operations = new DeferredRecordWriter(_inodePlanner, _context, inode, state);
        return ErofsPlannerStatus.Success;
    }

    private int PrepareXattrIbody(ErofsInode inode)
    {
        var size = _xattrPlanner.PrepareXattrIbody(_context, inode, _options.Incremental && IsRoot(inode));
        if (ErofsPlannerStatus.Failed(size))
        {
            return size;
        }

        inode.XattrISize = size;
        var state = StateOf(inode);
        state.XattrIsize = size;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Plans one regular file through the compression module, falling back to the plain writer when the
    /// compressed plan does not save space (<c>erofs_mkfs_job_write_file()</c>, inode.c:1501).
    /// <para>经压缩模块规划一个常规文件；压缩方案不能节省空间时回退到平坦写出
    /// （<c>erofs_mkfs_job_write_file()</c>，inode.c:1501）。</para></summary>
    private int WriteCompressedFile(ErofsInode inode, ErofsInodeRecordState state)
    {
        var planner = _compressPlanner
            ?? throw new InvalidOperationException("Compressed files need a compression planner.");
        var status = planner.WriteCompressedFile(_context, inode, state);
        if (status != ErofsCompressPlanner.Fallback)
        {
            return status;
        }

        // erofs_mkfs_job_write_file() retries the whole file through erofs_write_unencoded_file(), which turns a
        // --chunksize build into a chunk-based file instead of a flat one.
        // erofs_mkfs_job_write_file() 会把整个文件改由 erofs_write_unencoded_file() 重写，而在 --chunksize 构建下
        // 该入口产出 chunk-based 文件而不是平坦文件。
        return _chunkPlanner is null ? WriteFileData(inode, state) : WriteChunkedFile(inode, state);
    }

    /// <summary>Plans one regular file as chunk-based (<c>erofs_blob_write_chunked_file()</c>): the chunk module stages
    /// the chunks in the blob and fixes the layout, the extent size and the chunk format word, while the record keeps
    /// no inline tail at all (<c>erofs_prepare_inode_buffer()</c> sends a chunk-based inode down the no-inline path).
    /// <para>把一个常规文件按 chunk-based 规划（<c>erofs_blob_write_chunked_file()</c>）：chunk 模块把 chunk 暂存进 blob
    /// 并确定布局、extent 尺寸与 chunk 格式字，而记录完全不带内联尾部（<c>erofs_prepare_inode_buffer()</c> 让
    /// chunk-based inode 走无内联分支）。</para></summary>
    /// <param name="inode">Regular file receiving the chunk layout. <para>接收 chunk 布局的常规文件。</para></param>
    /// <param name="state">Record state that mirrors the layout back into the recorder.
    /// <para>把布局镜像回记录器的记录状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first negative status.
    /// <para>成功为 <see cref="ErofsPlannerStatus.Success"/>，否则为首个负状态。</para></returns>
    private int WriteChunkedFile(ErofsInode inode, ErofsInodeRecordState state)
    {
        if (!inode.IsRegularFile)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var planner = _chunkPlanner
            ?? throw new InvalidOperationException("Chunk-based files need a chunk planner.");
        var status = planner.WriteChunkedFile(_context, inode);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        state.Layout = ErofsDataLayout.ChunkBased;
        state.InlineSize = 0;
        inode.DataLayout = ErofsDataLayout.ChunkBased;
        return ErofsPlannerStatus.Success;
    }

    private int WriteFileData(ErofsInode inode, ErofsInodeRecordState state)
    {
        if (!inode.IsRegularFile)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var blockSize = (ulong)_context.BlockSize;
        var blocks = inode.Size / blockSize;
        var tail = (int)(inode.Size % blockSize);
        var status = AllocateData(inode, state, blocks);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        state.Layout = ErofsDataLayout.Inline;
        state.InlineSize = tail;
        inode.DataLayout = ErofsDataLayout.Inline;
        if (blocks != 0)
        {
            status = CopyHostFile(inode, _context.Position(inode.Idata is ErofsFlatIdata flat ? flat.BlockAddress : 0),
                (long)(blocks * blockSize));
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        inode.InlineData = tail == 0 ? [] : ReadHostFileTail(inode, tail);
        return ErofsPlannerStatus.Success;
    }

    private int WriteBufferData(ErofsInode inode, ErofsInodeRecordState state, byte[] buffer)
    {
        var blockSize = _context.BlockSize;
        var blocks = (ulong)buffer.Length / (ulong)blockSize;
        var tail = buffer.Length % blockSize;
        var status = AllocateData(inode, state, blocks);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        state.Layout = ErofsDataLayout.Inline;
        state.InlineSize = tail;
        inode.DataLayout = ErofsDataLayout.Inline;
        if (blocks != 0)
        {
            var position = inode.Idata is ErofsFlatIdata flat ? _context.Position(flat.BlockAddress) : 0;
            status = WriteBytes(position, buffer.AsSpan(0, (int)(blocks * (ulong)blockSize)));
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        inode.InlineData = tail == 0 ? [] : buffer.AsSpan(buffer.Length - tail).ToArray();
        return ErofsPlannerStatus.Success;
    }

    private int AllocateData(ErofsInode inode, ErofsInodeRecordState state, ulong blocks)
    {
        if (blocks == 0)
        {
            inode.Idata = new ErofsFlatIdata { BlockAddress = uint.MaxValue };
            inode.FlatBlocks = 0;
            return ErofsPlannerStatus.Success;
        }

        var manager = _context.Manager
            ?? throw new InvalidOperationException("Data blocks can only be reserved while a buffer manager owns the image.");
        var head = manager.Allocate(ErofsBufferType.Data, _context.Position(blocks), 0, out var status);
        if (head is null)
        {
            return status;
        }

        head.Operations = ErofsBufferOps.SkipWrite;
        state.DataHead = head;
        manager.MapBlock(head.Block);
        var blockAddress = head.Block!.BlockAddress;
        if (blockAddress > uint.MaxValue)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        inode.Idata = new ErofsFlatIdata { BlockAddress = (uint)blockAddress };
        inode.FlatBlockAddr = (long)blockAddress;
        inode.FlatBlocks = (long)blocks;
        return ErofsPlannerStatus.Success;
    }

    private int CopyHostFile(ErofsInode inode, ulong position, long length)
    {
        if (length == 0 || _context.Device is not IErofsPlannerByteSink)
        {
            return ErofsPlannerStatus.Success;
        }

        var buffer = new byte[1 << 16];
        try
        {
            using var stream = new FileStream(inode.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                buffer.Length, FileOptions.SequentialScan);
            long copied = 0;
            while (copied < length)
            {
                var wanted = (int)Math.Min(buffer.Length, length - copied);
                var read = stream.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    return ErofsPlannerStatus.InputOutput;
                }

                var status = WriteBytes(position + (ulong)copied, buffer.AsSpan(0, read));
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }

                copied += read;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ErofsPlannerStatus.InputOutput;
        }

        return ErofsPlannerStatus.Success;
    }

    private byte[] ReadHostFileTail(ErofsInode inode, int length)
    {
        var tail = new byte[length];
        if (_context.Device is not IErofsPlannerByteSink)
        {
            // A dry run only needs the layout; reading the bytes would be wasted work.
            // 试运行只需要布局；读取字节只是浪费工作。
            return tail;
        }
        try
        {
            using var stream = new FileStream(inode.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            stream.Seek(-length, SeekOrigin.End);
            stream.ReadExactly(tail);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A missing tail leaves the buffer zero-filled; the sink, when present, reports the mismatch
            // through the record it writes. 缺失的尾部保持零填充；存在出口时由写出的记录暴露该不一致。
            _ = exception;
        }

        return tail;
    }

    private int WriteBytes(ulong position, ReadOnlySpan<byte> data)
        => _context.Device is IErofsPlannerByteSink sink
            ? sink.Write(position, data)
            : ErofsPlannerStatus.Success;

    private ErofsInodeRecordState StateOf(ErofsInode inode)
    {
        if (_states.TryGetValue(inode, out var existing))
        {
            return existing;
        }

        var state = new ErofsInodeRecordState
        {
            Owner = inode,
            IsDirectory = inode.IsDirectory,
            IsCompressed = inode.IsCompressed,
            NoDataInline = _options.NoDataInline,
            Layout = inode.DataLayout,
        };
        _states.Add(inode, state);
        return state;
    }

    private DirectoryLink LinkOf(ErofsInode inode)
    {
        if (_links.TryGetValue(inode, out var existing))
        {
            return existing;
        }

        var link = new DirectoryLink(inode);
        _links.Add(inode, link);
        return link;
    }

    private bool IsRoot(ErofsInode inode) => ReferenceEquals(inode, _root);

    // A prepared directory is marked with EROFS_INODE_DATALAYOUT_MAX (5); the directory module uses the last byte
    // value (7) for the same sentinel, so every layout past the defined enum means undecided.
    // 已准备目录用 EROFS_INODE_DATALAYOUT_MAX（5）标记；目录模块对同一哨兵使用最后一个字节值（7），
    // 因此任何超出已定义枚举的布局都表示尚未决定。
    private static bool IsUndecidedLayout(ErofsDataLayout layout) => (byte)layout >= (byte)DirectoryLayoutUndecided;

    /// <summary>Link in the single <c>next_dirwrite</c> chain the walk advances.
    /// <para>遍历推进的唯一 <c>next_dirwrite</c> 链中的链接。</para></summary>
    private sealed class DirectoryLink : IErofsDirectoryQueueNode
    {
        internal DirectoryLink(ErofsInode inode)
        {
            Inode = inode;
        }

        internal ErofsInode Inode { get; }

        public IErofsDirectoryQueueNode? NextDirectory { get; set; }
    }

    /// <summary>Record writer installed after a directory's data and tail have been written; it defers
    /// the serialization to <see cref="IErofsInodePlanner.FlushInode"/>.
    /// <para>在目录数据与尾部写出之后安装的记录写入器；它把序列化推迟到
    /// <see cref="IErofsInodePlanner.FlushInode"/>。</para></summary>
    private sealed class DeferredRecordWriter : ErofsBufferOps
    {
        private readonly IErofsInodePlanner _planner;
        private readonly ErofsPlanContext _context;
        private readonly ErofsInode _inode;
        private readonly ErofsInodeRecordState _state;

        internal DeferredRecordWriter(IErofsInodePlanner planner, ErofsPlanContext context, ErofsInode inode,
            ErofsInodeRecordState state)
        {
            _planner = planner;
            _context = context;
            _inode = inode;
            _state = state;
        }

        internal override int Flush(ErofsBufferHead head, bool abort)
        {
            if (!abort)
            {
                var status = _planner.FlushInode(_context, _inode, _state);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }
            }

            if (ReferenceEquals(_state.Head, head))
            {
                _state.Head = null;
            }

            GenericEnd(head);
            return ErofsPlannerStatus.Success;
        }
    }
}