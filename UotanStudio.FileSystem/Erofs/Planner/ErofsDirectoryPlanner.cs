using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The directory module of the planner: dot entries, the name-byte merge sort, the directory <c>i_size</c>, the
/// deferred data-block reservation and the block-by-block dirent serialization. One instance serves one image.
/// <para>规划器的目录模块：点项、按名字字节的归并排序、目录 <c>i_size</c>、延后的数据块预留与逐块 dirent
/// 序列化。每次镜像一个实例。</para>
/// </summary>
/// <remarks>
/// <para>The tree walk owns the child table: <c>ErofsInode.Children</c> plays the role of <c>dir-&gt;i_subdirs</c>.
/// The module therefore keeps one dentry table per directory of its own: it holds the encoded name bytes, the
/// dirent file type, the nid cache and the list links the merge sort rewrites. The name of each entry comes from
/// <c>ErofsInode.ChildEntryNames</c>, the list the importer fills in step with <c>Children</c>, because a hard link
/// lets several entries name one shared inode record. <c>Children</c> and that name list are reordered to the sorted
/// order afterwards, so the tree walk later iterates the same list in dirent order.</para>
/// <para>遍历拥有子项表：<c>ErofsInode.Children</c> 承担 <c>dir-&gt;i_subdirs</c> 的角色。因此本模块为每个目录
/// 维护自己的 dentry 表：编码后的名字字节、dirent 文件类型、nid 缓存与归并排序会改写的链表。每个条目的名字取自
/// 导入器与 <c>Children</c> 同步填好的 <c>ErofsInode.ChildEntryNames</c>，因为硬链接允许多个条目指名同一个共享的
/// inode 记录。随后 <c>Children</c> 与该名字表会被重排成排序后的顺序，使随后的树遍历按 dirent 顺序读同一个表。</para>
/// </remarks>
internal sealed class ErofsDirectoryPlanner : IErofsDirectoryPlanner
{
    /// <summary>Layout marker stored as <c>EROFS_INODE_DATALAYOUT_MAX</c>: compression planning has not decided the
    /// directory layout yet, so it is replaced with the inline layout and the compressor is asked afterwards.
    /// <see cref="ErofsDataLayout"/> has no named member for it because the value is not a layout; cast the field back
    /// to compare. <para>以 <c>EROFS_INODE_DATALAYOUT_MAX</c> 存放的布局标记：压缩规划尚未决定目录布局，因此它会被
    /// 换成内联布局，之后才询问压缩器。<see cref="ErofsDataLayout"/> 没有对应成员，因为该值不是布局；
    /// 比较时把字段转回该类型即可。</para></summary>
    internal const ErofsDataLayout UndecidedLayout = (ErofsDataLayout)7;

    /// <summary>Name bytes one directory entry may carry (<c>EROFS_NAME_LEN</c>, <c>include/erofs_fs.h:302</c>).
    /// <para>单个目录项允许携带的名字字节数（<c>EROFS_NAME_LEN</c>，<c>include/erofs_fs.h:302</c>）。</para></summary>
    private const int NameLengthLimit = 255;

    /// <summary>Size of <c>struct erofs_dirent</c> (<c>include/erofs_fs.h:282-287</c>).
    /// <para><c>struct erofs_dirent</c> 的字节数（<c>include/erofs_fs.h:282-287</c>）。</para></summary>
    private const int DirentSize = ErofsDirectoryEntry.DirentSize;

    /// <summary>Byte step of the merge sort (<c>EROFS_DENTRY_MERGESORT_STEP</c>, <c>lib/inode.c:240</c>).
    /// <para>归并排序的字节步长（<c>EROFS_DENTRY_MERGESORT_STEP</c>，<c>lib/inode.c:240</c>）。</para></summary>
    private const int MergeSortStep = 1;

    private readonly ErofsPlanContext _context;
    private readonly ErofsMetaboxPlanner? _metadata;
    private readonly Dictionary<ErofsInode, DirectoryPlan> _plans = [];

    /// <summary>Creates the module for one image. <para>为单个镜像创建本模块。</para></summary>
    /// <param name="context">Planning state that owns the buffer manager and carries the block geometry.
    /// <para>拥有缓冲管理器并携带块几何的规划状态。</para></param>
    /// <param name="metadata">Metadata module that decides whether directory payload blocks live in the metadata
    /// zone (<c>params-&gt;dirdata_in_metazone</c>), or <see langword="null"/> for a plain image.
    /// <para>决定目录负载块是否位于元数据区的元数据模块（<c>params-&gt;dirdata_in_metazone</c>）；普通镜像为
    /// <see langword="null"/>。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsDirectoryPlanner(ErofsPlanContext context, ErofsMetaboxPlanner? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _metadata = metadata;
    }

    /// <summary>Fills the subdirectory list, the link count and the entry count of one directory and finalizes its
    /// table. <para>填装单个目录的子目录表、链接数与子项计数，并定案其表。</para></summary>
    /// <param name="context">Planning context of this image. <para>本镜像的规划上下文。</para></param>
    /// <param name="directory">Directory whose <see cref="ErofsInode.Children"/> the tree driver already imported.
    /// <para>其 <see cref="ErofsInode.Children"/> 已由树驱动导入的目录。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>成功为 0，否则为负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the argument is not a directory, when the directory
    /// was already prepared, or when the child table contradicts the link count.
    /// <para>参数不是目录、该目录已准备过，或子项表与链接数矛盾时抛出。</para></exception>
    public int PrepareDirectoryInode(ErofsPlanContext context, ErofsInode directory)
    {
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(directory);
        if (!directory.IsDirectory)
        {
            throw new InvalidOperationException("Only a directory inode can be prepared as a directory.");
        }

        var plan = GetOrCreatePlan(directory);
        if (plan.ChildrenImported)
        {
            throw new InvalidOperationException("A directory inode must be prepared exactly once.");
        }

        EnsureChildEntries(directory, plan);

        // i_nlink starts at two for the implicit "." and ".." links and gains one per subdirectory; the dot entries
        // themselves are added later, when the table is finalized.
        // i_nlink 从两个隐式链接（"." 与 ".."）起步，并为每个子目录加一；点项本身稍后定案时加入。
        var linkCount = 2UL + (ulong)plan.ChildDirectoryCount;
        Ensure((ulong)plan.SubdirectoryCount + 2 >= linkCount,
            "The directory link count exceeds what its child table can account for.");

        // The local directory is imported by the tree driver before this method runs, so the table the driver handed
        // over replaces the import. The rebuild, incremental and whiteout branches belong to build modes this planner
        // does not model.
        // 宿主目录由树驱动在本方法之前导入，因此由驱动交来的表替代该导入。rebuild、增量与 whiteout 分支属于本规划器
        // 尚未建模的构建模式。
        var status = PrepareDirectoryFile(context, directory);
        if (status < ErofsPlannerStatus.Success)
        {
            return status;
        }

        // The root/incremental 48-bit fallback of inode.c:1973-1974 belongs to an incremental build.
        // inode.c:1973-1974 的根/增量 48 位回退属于增量构建。
        directory.Nlink = linkCount;

        var width = ResolveInodeWidth(directory);
        if (linkCount > ushort.MaxValue && width == ErofsInode.CompactSize)
        {
            // Too many subdirectories for the compact 16-bit nlink: either widen the record or, when the dot
            // entries are omitted anyway, publish nlink one instead (inode.c:1977-1987).
            // 子目录数超出紧凑 16 位 nlink：要么拓宽记录，要么在本来省略点项时直接发布 nlink 一
            // （inode.c:1977-1987）。
            if (directory.DotOmitted)
            {
                directory.InodeISize = ErofsInode.ExtendedSize;
            }
            else
            {
                directory.Nlink = 1;
            }
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Adds the dot entries, sorts the table by name bytes and computes the directory <c>i_size</c>.
    /// <para>加入点项、按名字字节排序整表并计算目录 <c>i_size</c>。</para></summary>
    /// <param name="context">Planning context of this image. <para>本镜像的规划上下文。</para></param>
    /// <param name="directory">Directory whose table is finalized. <para>待定案表的目录。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>成功为 0，否则为负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    /// <remarks>
    /// <para>A second call returns success and leaves the table untouched instead of adding the dot entries twice.</para>
    /// <para>第二次调用直接返回成功、不改动表，而不是把点项加两遍。</para>
    /// </remarks>
    public int PrepareDirectoryFile(ErofsPlanContext context, ErofsInode directory)
    {
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(directory);
        var plan = GetOrCreatePlan(directory);
        if (plan.Finalised)
        {
            return ErofsPlannerStatus.Success;
        }

        EnsureChildEntries(directory, plan);

        var dotOmitted = directory.DotOmitted;
        if (!dotOmitted)
        {
            // "." points at the directory itself and ".." at its parent (inode.c:326-341).
            // "." 指向目录自身，".." 指向其父目录（inode.c:326-341）。
            AddDentry(plan, ".", directory, ErofsInode.FileTypeDirectory, isDot: true);
        }

        AddDentry(plan, "..", directory.Parent ?? directory, ErofsInode.FileTypeDirectory, isDot: true);

        if (plan.SubdirectoryCount != 0)
        {
            MergeSort(plan.Head, 0);
        }

        // erofs_prepare_dir_file(): nr_subdirs += 1 + !dot_omitted (inode.c:345).
        // erofs_prepare_dir_file()：nr_subdirs += 1 + !dot_omitted（inode.c:345）。
        var remainingEntries = (ulong)plan.SubdirectoryCount + 1 + (dotOmitted ? 0UL : 1UL);
        var blockSize = (ulong)context.BlockSize;
        var size = 0UL;
        for (var node = plan.Head.Next; !ReferenceEquals(node, plan.Head); node = node.Next)
        {
            var dentry = (Dentry)node.Container!;
            var entryLength = (ulong)dentry.NameLength + (ulong)DirentSize;
            if (context.BlockOffset(size) + entryLength > blockSize)
            {
                // Entries never cross a block: the gap before the next block is added to i_size
                // (inode.c:351-353). 条目不跨块：下一块之前的空余被计入 i_size（inode.c:351-353）。
                size = ErofsPlannerMath.RoundUpPowerOfTwo(size, blockSize);
            }

            size += entryLength;
            Ensure(remainingEntries != 0, "The directory table holds more entries than the child count accounts for.");
            remainingEntries -= 1;
        }

        Ensure(remainingEntries == 0, "The directory table holds fewer entries than the child count accounts for.");

        directory.Size = size;

        // Any previously decided layout is invalidated with EROFS_INODE_DATALAYOUT_MAX, so compression planning knows
        // it still has to run.
        // 用 EROFS_INODE_DATALAYOUT_MAX 作废先前决定的布局，使压缩规划知道自己仍需运行。
        directory.DataLayout = UndecidedLayout;
        plan.Finalised = true;

        // The child order of the model has to follow the sorted dirent order, because the tree walk reads that list.
        // 模型的子项顺序必须跟随排序后的 dirent 顺序，因为树遍历读的正是该表。
        ReorderChildren(directory, plan);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Writes the directory payload into the blocks reserved for it.
    /// <para>把目录负载写进为它预留的块。</para></summary>
    /// <param name="context">Planning context of this image. <para>本镜像的规划上下文。</para></param>
    /// <param name="directory">Directory whose payload is written. <para>待写负载的目录。</para></param>
    /// <param name="state">Record state of <paramref name="directory"/>; its data head is reserved here and left
    /// attached for <see cref="IErofsInodePlanner.WriteTailEnd"/>. <para>该目录的记录状态；数据头在此预留，并保持
    /// 附着以留给 <see cref="IErofsInodePlanner.WriteTailEnd"/>。</para></param>
    /// <returns>Zero on success, or a negative <see cref="ErofsPlannerStatus"/> value.
    /// <para>成功为 0，否则为负的 <see cref="ErofsPlannerStatus"/> 值。</para></returns>
    /// <remarks>
    /// <para>A child nid is resolved one step earlier by the tree driver, and no allocation happens in between, so the
    /// resulting nids and block addresses are identical; this method therefore consumes <see cref="ErofsInode.Nid"/>
    /// and resolves only the two dot entries itself.</para>
    /// <para>子项 nid 由树驱动提前一步解析，其间没有任何分配，因此得到的 nid 与块地址相同；本方法因此直接使用
    /// <see cref="ErofsInode.Nid"/>，只自行解析两个点项。</para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the table was not finalized, when the inline size of
    /// the record state contradicts <c>i_size</c>, when a child nid is still unallocated, when the data head was
    /// already reserved, or when the planning device cannot receive payload bytes.
    /// <para>表未定案、记录状态的内联尺寸与 <c>i_size</c> 矛盾、某个子项 nid 仍未分配、数据头已预留，或规划设备无法
    /// 接收负载字节时抛出。</para></exception>
    public int WriteDirectoryFile(ErofsPlanContext context, ErofsInode directory, ErofsInodeRecordState state)
    {
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(state);
        if (!_plans.TryGetValue(directory, out var plan) || !plan.Finalised)
        {
            throw new InvalidOperationException(
                "The directory table is not finalized: prepare the directory before writing its payload.");
        }

        // erofs_write_unencoded_data() reserves the payload through erofs_metadata_bmgr(sbi, in_metazone):
        // params->dirdata_in_metazone sends a directory's blocks into the metadata zone.
        // erofs_write_unencoded_data() 经 erofs_metadata_bmgr(sbi, in_metazone) 预留负载：
        // params->dirdata_in_metazone 把目录的块送进元数据区。
        var manager = _metadata?.DataManager(isDirectory: true) ?? ManagerOrThrow();
        var blockSize = context.BlockSize;
        if (state.IsCompressed)
        {
            // erofs_write_dir_file() hands a compressed directory to erofs_write_compress_dir(), which belongs to the
            // compression module (lib/inode.c:744-745).
            // erofs_write_dir_file() 把压缩目录交给 erofs_write_compress_dir()，那属于压缩模块
            // （lib/inode.c:744-745）。
            return ErofsPlannerStatus.NotSupported;
        }

        var inlineSize = (int)(directory.Size % (ulong)blockSize);
        Ensure(state.InlineSize == inlineSize,
            "The record state's inline size must equal i_size mod the block size before the payload is written.");
        Ensure(state.DataHead is null,
            "The directory data head must not be reserved before the directory payload is written.");

        var sink = _metadata is { DirectoryDataInMetazone: true } && _metadata.MetazoneSink is { } zoneSink
            ? zoneSink
            : ResolveByteSink(context);
        var remaining = directory.Size - (ulong)inlineSize;
        var blockCount = (int)(remaining >> context.BlockBits);
        var cursor = plan.Head.Next;

        // This combination cannot be built. A directory payload with its own blocks is allocated in the metadata zone,
        // so the record claims device id 1 in i_blkaddr; the record itself lives in the metabox and is therefore
        // flushed before the metazone start block is published, so the flush returns -EBUSY and the block stays pending
        // forever. The box is then read at its unterminated file length and the image carries zeroed records (container
        // size 21224 instead of 24576, i_mode read back as 0). Refusing is the only result that is a usable image.
        // 该组合无法构建：目录负载自有数据块时被分配进元数据区，记录因此在 i_blkaddr 中声明设备号 1；而记录本身位于
        // metabox，会在元数据区起始块发布之前被刷出，于是刷出返回 -EBUSY，该块永久留作待定。随后盒按其未终结的文件长度
        // 读取，镜像中出现全零记录（容器 21224 而非 24576，i_mode 读回为 0）。拒绝是唯一仍产出可用镜像的结果。
        if (blockCount != 0 && _metadata is { DirectoryDataInMetazone: true, HasMetabox: true })
        {
            throw new FileSystemUnsupportedFeatureException(
                "EROFS 1.9.4 truncates the metadata box container when a metadata-zone directory payload needs its own "
                + "data block: the deferred record is never flushed and the image is unreadable. Build without "
                + "Metabox together with DirectoryDataInMetazone for a directory larger than one block.");
        }

        // erofs_write_unencoded_data(): idata_size = i_size % blksiz, then allocate the block-aligned prefix
        // (lib/inode.c:662-668). erofs_write_unencoded_data()：idata_size = i_size % blksiz，然后分配按块对齐的
        // 前缀（lib/inode.c:662-668）。
        var position = 0UL;
        if (blockCount == 0)
        {
            // erofs_allocate_inode_bh_data() with nblocks == 0: the inode has only tail-end data
            // (lib/inode.c:209-213). erofs_allocate_inode_bh_data() 在 nblocks == 0 时表示该 inode 只有尾部数据
            // （lib/inode.c:209-213）。
            var empty = EnsureFlatIdata(directory);
            empty.BlockAddress = uint.MaxValue;
            empty.Blocks = 0;
        }
        else
        {
            var head = manager.Allocate(ErofsBufferType.Directory, context.Position((ulong)blockCount), 0,
                out var allocated);
            if (head is null)
            {
                return allocated;
            }

            head.Operations = ErofsBufferOps.SkipWrite;
            state.DataHead = head;
            manager.MapBlock(head.Block);
            var block = head.Block
                ?? throw new InvalidOperationException("The allocated directory buffer must be attached to a block.");
            Ensure(block.BlockAddress != ErofsLayoutConstants.NullAddress,
                "The directory data block must be pinned before its payload is written.");

            var flat = EnsureFlatIdata(directory);
            flat.BlockAddress = unchecked((uint)block.BlockAddress);
            flat.Blocks = unchecked((uint)blockCount);
            if (ReferenceEquals(manager, _metadata?.MetazoneManager))
            {
                _metadata?.MarkMetazoneData(directory);
            }

            // erofs_io_xcopy() writes at erofs_btell(bh, false) and advances block by block.
            // erofs_io_xcopy() 从 erofs_btell(bh, false) 起逐块写出。
            position = manager.Tell(head, false);
            Ensure(position != ErofsLayoutConstants.NullAddress,
                "The directory data position must be known before its payload is written.");
        }

        // The dirwriter resolves the dot entries while it generates the first block, i.e. after the data block was
        // allocated and pinned (lib/inode.c:547-565). 点项在 dirwriter 生成首个块时解析，即数据块已分配并钉住之后
        // （lib/inode.c:547-565）。
        ResolveDotEntryNids(context, directory, state, plan);

        if (blockCount != 0)
        {
            var buffer = new byte[blockSize];
            for (var index = 0; index < blockCount; index++)
            {
                Ensure(!ReferenceEquals(cursor, plan.Head),
                    "The directory table ran out of entries before the block-aligned prefix was written.");
                FillDirectoryBlock(context, plan, ref cursor, blockSize, buffer);
                if (sink is not null)
                {
                    var written = sink.Write(position + ((ulong)index * (ulong)blockSize), buffer);
                    if (written < ErofsPlannerStatus.Success)
                    {
                        return written;
                    }
                }
            }
        }

        // The tail-end bytes stay in memory for erofs_write_tail_end(), which either inlines them behind the record
        // or writes a tail block (lib/inode.c:692-703 and 1103-1184).
        // 尾部字节留在内存中交给 erofs_write_tail_end()：要么内联到记录之后，要么写进尾块
        // （lib/inode.c:692-703 与 1103-1184）。
        if (inlineSize != 0)
        {
            Ensure(!ReferenceEquals(cursor, plan.Head),
                "The directory table ran out of entries before the tail-end block was generated.");
            var tail = new byte[inlineSize];
            FillDirectoryBlock(context, plan, ref cursor, inlineSize, tail);
            directory.InlineData = tail;
        }

        Ensure(ReferenceEquals(cursor, plan.Head),
            "The directory table still holds entries after every byte of i_size was generated.");
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Serializes a directory payload into one byte buffer without reserving any data block, which is what the
    /// compressed-directory path consumes. <para>把一个目录负载序列化成单个字节缓冲且不预留任何数据块，
    /// 这正是压缩目录路径所消费的内容。</para></summary>
    /// <param name="context">Planning context supplying the block size. <para>提供块大小的规划上下文。</para></param>
    /// <param name="directory">Directory whose payload is serialized. <para>待序列化负载的目录。</para></param>
    /// <param name="state">Record state of <paramref name="directory"/>, used to resolve the two dot entries.
    /// <para>该目录的记录状态，用于解析两个点项。</para></param>
    /// <param name="payload">Receives exactly <c>i_size</c> bytes of directory payload.
    /// <para>接收恰好 <c>i_size</c> 字节的目录负载。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    /// <remarks>
    /// <para>The compressed-directory path consumes the dirwriter stream, which resolves the dot entries while it
    /// generates the first block and never allocates a data block for the payload. The child nids are already resolved
    /// by the tree driver, and a nid lookup has no allocation side effect, so this method reproduces the same nids and
    /// the same bytes.</para>
    /// <para>压缩目录路径消费 dirwriter 流，它在生成首个块时解析点项，且从不为该负载分配数据块。子项 nid 已由树驱动
    /// 解析，而 nid 查找没有分配副作用，因此本方法复现同样的 nid 与同样的字节。</para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the table was not finalized, when <c>i_size</c> does
    /// not fit a buffer, or when a child nid is still unallocated.
    /// <para>表未定案、<c>i_size</c> 放不进缓冲、或某个子项 nid 仍未分配时抛出。</para></exception>
    internal int GetDirectoryPayload(ErofsPlanContext context, ErofsInode directory, ErofsInodeRecordState state,
        out byte[] payload)
    {
        ValidateContext(context);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(state);
        payload = [];
        if (!_plans.TryGetValue(directory, out var plan) || !plan.Finalised)
        {
            throw new InvalidOperationException(
                "The directory table is not finalized: prepare the directory before packing its payload.");
        }

        if (directory.Size > int.MaxValue)
        {
            return ErofsPlannerStatus.Overflow;
        }

        var blockSize = context.BlockSize;
        var size = (int)directory.Size;
        var inlineSize = size % blockSize;
        var blockCount = size / blockSize;

        // erofs_dirwriter_vfread() resolves the dot entries while it generates the first block (inode.c:542-564).
        // erofs_dirwriter_vfread() 在生成首个块时解析点项（inode.c:542-564）。
        ResolveDotEntryNids(context, directory, state, plan);

        var buffer = new byte[size];
        var cursor = plan.Head.Next;
        var position = 0;
        for (var index = 0; index < blockCount; index++)
        {
            Ensure(!ReferenceEquals(cursor, plan.Head),
                "The directory table ran out of entries before the block-aligned prefix was generated.");
            FillDirectoryBlock(context, plan, ref cursor, blockSize, buffer.AsSpan(position, blockSize));
            position += blockSize;
        }

        if (inlineSize != 0)
        {
            Ensure(!ReferenceEquals(cursor, plan.Head),
                "The directory table ran out of entries before the tail-end block was generated.");
            FillDirectoryBlock(context, plan, ref cursor, inlineSize, buffer.AsSpan(position, inlineSize));
        }

        Ensure(ReferenceEquals(cursor, plan.Head),
            "The directory table still holds entries after every byte of i_size was generated.");
        payload = buffer;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Creates the dentry table of a directory from its imported child list
    /// (<c>erofs_prepare_dir_inode()</c>'s count loop plus <c>erofs_mkfs_import_localdir()</c>).
    /// <para>按目录已导入的子项表创建 dentry 表（<c>erofs_prepare_dir_inode()</c> 的计数循环加上
    /// <c>erofs_mkfs_import_localdir()</c>）。</para></summary>
    /// <param name="directory">Directory whose children become dentries. <para>其子项转成 dentry 的目录。</para></param>
    /// <param name="plan">Plan receiving the table. <para>接收该表的计划。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when the entry names are not positionally aligned with
    /// the child inodes, which would name the wrong inode. <para>条目名与子 inode 未按位置对齐时抛出，否则条目会
    /// 指名错误的 inode。</para></exception>
    private static void EnsureChildEntries(ErofsInode directory, DirectoryPlan plan)
    {
        if (plan.ChildrenImported)
        {
            return;
        }

        plan.ChildrenImported = true;
        // A hard link gives one inode record several directory entries, so the name cannot live on the inode: the
        // importer stores one name per entry in a list parallel to Children. A tree assembled by hand leaves that
        // list empty, and each child's own name is the entry name.
        // 硬链接让同一个 inode 记录拥有多个目录条目，因此名字不能存放在 inode 上：导入器把每个条目的名字放在与
        // Children 平行的列表中。手工构造的树保持该列表为空，此时每个子 inode 自身的名字即条目名。
        var entryNames = directory.ChildEntryNames;
        if (entryNames.Count != 0 && entryNames.Count != directory.Children.Count)
        {
            throw new InvalidOperationException(
                "The directory entry names must stay positionally aligned with the child inodes.");
        }

        for (var index = 0; index < directory.Children.Count; index++)
        {
            var child = directory.Children[index];
            var name = entryNames.Count == 0 ? child.Name : entryNames[index];
            // A "." or ".." record that reached the subdirectory list is dropped; the tree driver never imports them,
            // so this only guards a hand-built tree.
            // 混进子目录表的 "." 或 ".." 会被摘除；树驱动从不导入它们，因此这里只防御手工构造的树。
            if (IsDotOrDotDot(name))
            {
                continue;
            }

            FileSystemNameLimits.ValidateEntryName(name, "EROFS");
            AddDentry(plan, name, child, child.FileType, isDot: false);
            plan.SubdirectoryCount += 1;
            if (child.IsDirectory)
            {
                plan.ChildDirectoryCount += 1;
            }
        }
    }

    /// <summary>Appends one dentry to a directory table (<c>erofs_d_alloc()</c>, <c>lib/inode.c:174-197</c>).
    /// <para>向目录表追加一个 dentry（<c>erofs_d_alloc()</c>，<c>lib/inode.c:174-197</c>）。</para></summary>
    /// <param name="plan">Plan receiving the dentry. <para>接收该 dentry 的计划。</para></param>
    /// <param name="name">Entry name, already validated for a child entry. <para>条目名；子条目名已通过校验。</para></param>
    /// <param name="inode">Inode the entry names. <para>该条目指名的 inode。</para></param>
    /// <param name="fileType">Dirent file type of the entry. <para>该条目的 dirent 文件类型。</para></param>
    /// <param name="isDot">Whether the entry is one of the synthesized dot entries.
    /// <para>该条目是否为合成的点项。</para></param>
    private static void AddDentry(DirectoryPlan plan, string name, ErofsInode inode, byte fileType, bool isDot)
    {
        var dentry = new Dentry(name, inode, fileType, isDot);
        ErofsBufferList.AddTail(dentry.Links, plan.Head);
    }

    /// <summary>Reports whether a name is one of the dot entries (<c>is_dot_dotdot()</c>,
    /// <c>include/erofs/internal.h:385-391</c>). <para>判断名称是否为点项（<c>is_dot_dotdot()</c>，
    /// <c>include/erofs/internal.h:385-391</c>）。</para></summary>
    /// <param name="name">Entry name to test. <para>待测条目名。</para></param>
    /// <returns><see langword="true"/> for <c>.</c> and <c>..</c>. <para><c>.</c> 与 <c>..</c> 为
    /// <see langword="true"/>。</para></returns>
    private static bool IsDotOrDotDot(string name) => name is "." or "..";

    /// <summary>Reorders the model's child list to the dirent order.
    /// <para>把模型的子项表重排成 dirent 顺序。</para></summary>
    /// <param name="directory">Directory whose list is reordered. <para>待重排子项表的目录。</para></param>
    /// <param name="plan">Finalized plan holding the sorted table. <para>持有已排序表的已定案计划。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when the sorted table and the child list do not hold the
    /// same entries, which would silently drop or duplicate a child. <para>排序表与子项表持有的条目不一致时抛出，否则
    /// 会静默丢失或重复子项。</para></exception>
    private static void ReorderChildren(ErofsInode directory, DirectoryPlan plan)
    {
        var ordered = new List<ErofsInode>(plan.SubdirectoryCount);
        // The dentry list carries the names itself, while the model keeps those names in a list parallel to Children,
        // so both sides move together and stay positionally aligned.
        // dentry 表自身携带名字，而模型的这些名字放在与 Children 平行的列表中，因此两侧一起移动才能保持位置对齐。
        var names = new List<string>(plan.SubdirectoryCount);
        for (var node = plan.Head.Next; !ReferenceEquals(node, plan.Head); node = node.Next)
        {
            var dentry = (Dentry)node.Container!;
            if (!dentry.IsDot)
            {
                ordered.Add(dentry.Inode);
                names.Add(dentry.Name);
            }
        }

        var counts = new Dictionary<ErofsInode, int>(directory.Children.Count);
        foreach (var child in directory.Children)
        {
            counts[child] = counts.GetValueOrDefault(child) + 1;
        }

        foreach (var child in ordered)
        {
            if (!counts.TryGetValue(child, out var count) || count == 0)
            {
                throw new InvalidOperationException(
                    "The sorted directory table names a child the directory does not hold.");
            }

            counts[child] = count - 1;
        }

        foreach (var pair in counts)
        {
            if (pair.Value != 0)
            {
                throw new InvalidOperationException(
                    "The directory holds a child the sorted directory table does not name.");
            }
        }

        directory.Children.Clear();
        directory.Children.AddRange(ordered);
        if (directory.ChildEntryNames.Count != 0)
        {
            directory.ChildEntryNames.Clear();
            directory.ChildEntryNames.AddRange(names);
        }
    }

    /// <summary>Resolves the nids of the two dot entries before the first block is generated
    /// (<c>erofs_d_invalidate()</c> over the "." and ".." dentries, <c>lib/inode.c:424-433</c> and <c>526-573</c>).
    /// <para>在生成首个块之前解析两个点项的 nid（对 "." 与 ".." dentry 执行 <c>erofs_d_invalidate()</c>，
    /// <c>lib/inode.c:424-433</c> 与 <c>526-573</c>）。</para></summary>
    /// <param name="context">Planning context owning the manager. <para>持有管理器的规划上下文。</para></param>
    /// <param name="directory">Directory being written. <para>正在写出的目录。</para></param>
    /// <param name="state">Record state of <paramref name="directory"/>. <para>该目录的记录状态。</para></param>
    /// <param name="plan">Finalized plan holding the dot entries. <para>持有两个点项的已定案计划。</para></param>
    private static void ResolveDotEntryNids(ErofsPlanContext context, ErofsInode directory,
        ErofsInodeRecordState state, DirectoryPlan plan)
    {
        var current = FindDotEntry(plan, ".");
        if (current is not null)
        {
            var nid = ErofsNidAllocator.LookupNid(context, state.Head, state.Nid, state.InMetabox,
                IsRoot(directory));
            Ensure(nid != ErofsLayoutConstants.UnallocatedNid,
                "The nid of the \".\" entry is still unallocated: the directory record must be reserved first.");
            state.Nid = nid;
            directory.Nid = nid;
            current.Nid = nid;
            current.NidValid = true;
        }

        var parentEntry = FindDotEntry(plan, "..");
        if (parentEntry is null)
        {
            return;
        }

        var parent = directory.Parent ?? directory;
        var parentState = ReferenceEquals(parent, directory) ? state : null;
        var parentNid = ErofsNidAllocator.LookupNid(context, parentState?.Head,
            parentState?.Nid ?? parent.Nid, parentState?.InMetabox ?? parent.InMetabox, IsRoot(parent));
        Ensure(parentNid != ErofsLayoutConstants.UnallocatedNid,
            "The nid of the \"..\" entry is still unallocated: the parent record must be reserved first.");
        parentEntry.Nid = parentNid;
        parentEntry.NidValid = true;
    }

    /// <summary>Finds one of the synthesized dot entries (<c>null</c> when <c>dot_omitted</c> removed it).
    /// <para>查找某个合成的点项（<c>dot_omitted</c> 移除它时为 <c>null</c>）。</para></summary>
    /// <param name="plan">Finalized plan to search. <para>待搜索的已定案计划。</para></param>
    /// <param name="name"><c>.</c> or <c>..</c>. <para><c>.</c> 或 <c>..</c>。</para></param>
    /// <returns>The matching dentry, or <see langword="null"/>. <para>匹配的 dentry；没有时为
    /// <see langword="null"/>。</para></returns>
    private static Dentry? FindDotEntry(DirectoryPlan plan, string name)
    {
        for (var node = plan.Head.Next; !ReferenceEquals(node, plan.Head); node = node.Next)
        {
            var dentry = (Dentry)node.Container!;
            if (dentry.IsDot && dentry.Name == name)
            {
                return dentry;
            }
        }

        return null;
    }

    /// <summary>Generates one directory block into <paramref name="destination"/> and advances the cursor
    /// (<c>erofs_dirwriter_vfread()</c>, <c>lib/inode.c:536-571</c>).
    /// <para>生成一个目录块写入 <paramref name="destination"/> 并推进游标（<c>erofs_dirwriter_vfread()</c>，
    /// <c>lib/inode.c:536-571</c>）。</para></summary>
    /// <param name="context">Planning context supplying the block size. <para>提供块大小的规划上下文。</para></param>
    /// <param name="plan">Plan whose table feeds the block. <para>为该块提供条目的计划。</para></param>
    /// <param name="cursor">First dentry of the block; advanced past the entries the block accepted.
    /// <para>该块的首个 dentry；推进到该块接受条目之后。</para></param>
    /// <param name="blockLength">Bytes of the block to generate: the block size for a full block, the inline tail
    /// size for the last one. <para>要生成的块字节数：整块为块大小，末块为内联尾部大小。</para></param>
    /// <param name="destination">Buffer receiving exactly <paramref name="blockLength"/> bytes.
    /// <para>接收恰好 <paramref name="blockLength"/> 字节的缓冲。</para></param>
    private static void FillDirectoryBlock(ErofsPlanContext context, DirectoryPlan plan, ref ErofsListNode cursor,
        int blockLength, Span<byte> destination)
    {
        // p = used = 0, then whole entries (12 + namelen) are counted until the block would overflow; the entry that
        // overflows is not part of this block but its nid is still resolved.
        // p = used = 0，然后按整项（12 + namelen）累加直到块会溢出；溢出的条目不属于本块，但其 nid 仍被解析。
        var blockSize = context.BlockSize;
        var first = cursor;
        var current = cursor;
        var nameOffset = 0;
        var used = 0;
        do
        {
            var dentry = (Dentry)current.Container!;
            var entryLength = dentry.NameLength + DirentSize;
            ResolveEntryNid(dentry);
            used += entryLength;
            if (used > blockSize)
            {
                break;
            }

            current = current.Next;
            nameOffset += DirentSize;
        }
        while (!ReferenceEquals(current, plan.Head));

        FillDirBlock(destination, blockLength, nameOffset, first, current);
        cursor = current;
    }

    /// <summary>Serializes a run of dentries and their name area into one block (<c>fill_dirblock()</c>,
    /// <c>lib/inode.c:365-387</c>). <para>把一段 dentry 及其名字区序列化进一个块（<c>fill_dirblock()</c>，
    /// <c>lib/inode.c:365-387</c>）。</para></summary>
    /// <param name="destination">Block buffer. <para>块缓冲。</para></param>
    /// <param name="blockLength">Bytes of the block that belong to the payload.
    /// <para>属于负载的块字节数。</para></param>
    /// <param name="nameOffset">Offset of the name area, i.e. 12 times the dirent count.
    /// <para>名字区的偏移，即 dirent 数量乘以 12。</para></param>
    /// <param name="first">First dentry of the block. <para>该块的首个 dentry。</para></param>
    /// <param name="end">First dentry past the block, or the table head. <para>该块之后的第一个 dentry，或表头。</para></param>
    private static void FillDirBlock(Span<byte> destination, int blockLength, int nameOffset, ErofsListNode first,
        ErofsListNode end)
    {
        var position = 0;
        var namePosition = nameOffset;
        for (var node = first; !ReferenceEquals(node, end); node = node.Next)
        {
            var dentry = (Dentry)node.Container!;
            var nameLength = dentry.NameLength;
            BinaryPrimitives.WriteUInt64LittleEndian(destination[position..], dentry.Nid);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[(position + 8)..], checked((ushort)namePosition));
            destination[position + 10] = dentry.FileType;
            destination[position + 11] = 0;
            dentry.NameBytes.CopyTo(destination[namePosition..]);
            position += DirentSize;
            namePosition += nameLength;
        }

        Ensure(namePosition <= blockLength,
            "The directory block cannot hold the dirents and names assigned to it.");
        destination[namePosition..blockLength].Clear();
    }

    /// <summary>Copies the inode's already resolved nid into one dentry (<c>erofs_d_invalidate()</c> without the
    /// lookup, <c>lib/inode.c:428-432</c>). <para>把 inode 已解析的 nid 复制进某个 dentry（去掉查找的
    /// <c>erofs_d_invalidate()</c>，<c>lib/inode.c:428-432</c>）。</para></summary>
    /// <param name="dentry">Entry whose nid is filled in. <para>待填入 nid 的条目。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when the named inode still has no nid, which means the tree
    /// driver skipped the lookup that must precede this write. <para>被指名的 inode 仍无 nid 时抛出，表示树驱动漏掉了
    /// 必须早于本次写出的查找。</para></exception>
    private static void ResolveEntryNid(Dentry dentry)
    {
        if (dentry.NidValid)
        {
            return;
        }

        var nid = dentry.Inode.Nid;
        Ensure(nid != ErofsLayoutConstants.UnallocatedNid,
            $"The nid of the directory entry '{dentry.Name}' is still unallocated: resolve child nids with "
            + "ErofsNidAllocator.LookupNid before writing the directory payload.");
        dentry.Nid = nid;
        dentry.NidValid = true;
    }

    /// <summary>Compares one byte of two names the way the merge sort's <c>memcmp()</c> of width one does
    /// (<c>lib/inode.c:264-265</c>). <para>按归并排序宽度为一的 <c>memcmp()</c> 比较两个名字的某一字节
    /// （<c>lib/inode.c:264-265</c>）。</para></summary>
    /// <param name="left">Entry whose byte is subtracted. <para>其字节作为被减数的条目。</para></param>
    /// <param name="right">Entry whose byte is subtracted from. <para>其字节作为减数的条目。</para></param>
    /// <param name="index">Byte index inside the name. <para>名字内的字节下标。</para></param>
    /// <returns>The signed difference of the two unsigned bytes. <para>两个无符号字节的带符号差值。</para></returns>
    private static int CompareNameByte(Dentry left, Dentry right, int index)
        => NameByteAt(left, index) - NameByteAt(right, index);

    /// <summary>Returns one byte of a name, treating everything past its last byte as the NUL padding
    /// <c>erofs_d_alloc()</c> writes (<c>lib/inode.c:190</c>). <para>返回名字的某个字节，末字节之后按
    /// <c>erofs_d_alloc()</c> 写入的 NUL 填充处理（<c>lib/inode.c:190</c>）。</para></summary>
    /// <param name="dentry">Entry whose name is read. <para>待读名字的条目。</para></param>
    /// <param name="index">Byte index inside the name. <para>名字内的字节下标。</para></param>
    /// <returns>The byte value, or zero past the end. <para>字节值；越界时为零。</para></returns>
    private static int NameByteAt(Dentry dentry, int index)
        => index < dentry.NameBytes.Length ? dentry.NameBytes[index] : 0;

    /// <summary>Reports whether an inode is the root directory (<c>IS_ROOT()</c>).
    /// <para>判断 inode 是否为根目录（<c>IS_ROOT()</c>）。</para></summary>
    /// <param name="inode">Inode to test. <para>待测 inode。</para></param>
    /// <returns><see langword="true"/> when the inode has no parent or its parent is itself, which are the two ways a
    /// root is marked. <para>inode 无父或父为自身时为 <see langword="true"/>，这是标记根的两种方式。</para></returns>
    private static bool IsRoot(ErofsInode inode) => inode.Parent is null || ReferenceEquals(inode.Parent, inode);

    /// <summary>Returns the flat addressing state of an inode, replacing a compressed one the way a union member is
    /// reinterpreted (<c>struct erofs_inode.u</c>). <para>返回 inode 的平坦寻址状态；必要时替换压缩状态，对应
    /// <c>struct erofs_inode.u</c> 联合体成员的重新解释。</para></summary>
    /// <param name="inode">Inode whose <c>u</c> field is addressed. <para>待寻址 <c>u</c> 字段的 inode。</para></param>
    /// <returns>The flat state stored in the inode. <para>存放在该 inode 中的平坦状态。</para></returns>
    private static ErofsFlatIdata EnsureFlatIdata(ErofsInode inode)
    {
        if (inode.Idata is ErofsFlatIdata flat)
        {
            return flat;
        }

        var created = new ErofsFlatIdata();
        inode.Idata = created;
        return created;
    }

    /// <summary>Resolves the byte sink the directory payload is written through.
    /// <para>解析写出目录负载所用的字节出口。</para></summary>
    /// <param name="context">Planning context whose device may carry the sink.
    /// <para>其设备可能携带该出口的规划上下文。</para></param>
    /// <returns>The sink, or <see langword="null"/> for a dry run that plans blocks without touching the image.
    /// <para>该出口；为 <see langword="null"/> 表示只规划块而不触碰镜像的试运行。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when a device is attached but does not implement
    /// <see cref="IErofsPlannerByteSink"/>, which would drop the payload silently.
    /// <para>已附着设备但未实现 <see cref="IErofsPlannerByteSink"/> 时抛出，否则会静默丢弃负载。</para></exception>
    private static IErofsPlannerByteSink? ResolveByteSink(ErofsPlanContext context)
    {
        if (context.Device is null)
        {
            return null;
        }

        return context.Device as IErofsPlannerByteSink
            ?? throw new InvalidOperationException(
                "The attached planning device must implement IErofsPlannerByteSink to receive directory payload bytes.");
    }

    /// <summary>Returns the record width currently decided for an inode, preferring the model field the driver
    /// mirrors (<c>inode-&gt;inode_isize</c>). <para>返回当前为该 inode 决定的记录宽度，优先使用驱动镜像的模型字段
    /// （<c>inode-&gt;inode_isize</c>）。</para></summary>
    /// <param name="inode">Inode whose width is read. <para>待读宽度的 inode。</para></param>
    /// <returns><see cref="ErofsInode.CompactSize"/> or <see cref="ErofsInode.ExtendedSize"/>.
    /// <para><see cref="ErofsInode.CompactSize"/> 或 <see cref="ErofsInode.ExtendedSize"/>。</para></returns>
    private static int ResolveInodeWidth(ErofsInode inode)
        => inode.InodeISize == 0 ? ErofsInode.CompactSize : inode.InodeISize;

    /// <summary>Returns the plan of a directory, creating an empty one on first use.
    /// <para>返回目录的计划，首次使用时创建一个空计划。</para></summary>
    /// <param name="directory">Directory whose plan is wanted. <para>需要其计划的目录。</para></param>
    /// <returns>The plan owned by this planner. <para>本规划器拥有的计划。</para></returns>
    private DirectoryPlan GetOrCreatePlan(ErofsInode directory)
    {
        if (_plans.TryGetValue(directory, out var existing))
        {
            return existing;
        }

        var created = new DirectoryPlan();
        _plans.Add(directory, created);
        return created;
    }

    /// <summary>Ensures a method was handed the context this planner was created for.
    /// <para>确保方法收到的是创建本规划器时的那个上下文。</para></summary>
    /// <param name="context">Context passed by the driver. <para>驱动传入的上下文。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is <see langword="null"/>.
    /// <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    /// <exception cref="InvalidOperationException">Thrown when a different context is passed.
    /// <para>传入了另一个上下文时抛出。</para></exception>
    private void ValidateContext(ErofsPlanContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context, _context))
        {
            throw new InvalidOperationException(
                "A directory planner serves exactly one planning context; create one instance per image.");
        }
    }

    /// <summary>Returns the buffer manager of this image. <para>返回本镜像的缓冲管理器。</para></summary>
    /// <returns>The manager the context owns. <para>上下文拥有的管理器。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the context has no manager yet.
    /// <para>上下文尚无管理器时抛出。</para></exception>
    private ErofsBufferManager ManagerOrThrow()
        => _context.Manager
            ?? throw new InvalidOperationException(
                "A directory payload can only be planned while a buffer manager owns the image.");

    /// <summary>Fails with a message when an internal invariant does not hold.
    /// <para>内部不变式不成立时带消息失败。</para></summary>
    /// <param name="condition">Invariant that must hold. <para>必须成立的不变式。</para></param>
    /// <param name="message">Diagnostic describing the broken invariant. <para>描述被破坏不变式的诊断。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="condition"/> is
    /// <see langword="false"/>. <para><paramref name="condition"/> 为 <see langword="false"/> 时抛出。</para></exception>
    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Sorts a directory table by name bytes. <para>按名字字节排序目录表。</para></summary>
    /// <param name="entries">List head of the table; it is emptied and rebuilt in sorted order.
    /// <para>目录表的表头；它被清空并按排序后的顺序重建。</para></param>
    /// <param name="offset">Byte index the current comparison starts at.
    /// <para>当前比较起始的字节下标。</para></param>
    /// <remarks>
    /// <para>The ring is turned into a NULL-terminated chain so the merge knows where the remaining run ends, which is
    /// why a node link may hold <see langword="null"/> here; <see cref="NodeSlot"/> stands in for the
    /// <c>struct list_head **greatp</c> cursor that both reads and advances a link.</para>
    /// <para>环被改成以 NULL 结尾的链，以便归并知道剩余段在哪里结束，因此这里的节点链接可以为
    /// <see langword="null"/>；<see cref="NodeSlot"/> 替代既读取又推进链接的 <c>struct list_head **greatp</c>
    /// 游标。</para>
    /// </remarks>
    private static void MergeSort(ErofsListNode entries, int offset)
    {
        var great = NodeSlot.ForVariable(entries.Next);
        entries.Prev.Next = null!;
        entries.Next = entries;
        entries.Prev = entries;

        do
        {
            var greatPosition = great;
            var pivot = EntryOf(great.Value);
            great.Value = great.Value!.Next;

            // le[1] starts as the pivot alone and le[0] empty (inode.c:258-260).
            // le[1] 起始只含枢轴，le[0] 为空（inode.c:258-260）。
            var less = new ErofsListNode();
            var equal = new ErofsListNode();
            equal.Next = pivot.Links;
            equal.Prev = pivot.Links;
            pivot.Links.Next = equal;
            pivot.Links.Prev = equal;

            do
            {
                var entry = EntryOf(greatPosition.Value);
                var comparison = CompareNameByte(entry, pivot, offset);
                if (comparison > 0)
                {
                    greatPosition = NodeSlot.ForNextOf(entry.Links);
                    continue;
                }

                // Equal and smaller entries leave the remaining chain; greater ones keep it.
                // 相等与更小的条目离开剩余链；更大的条目留在链上。
                var successor = entry.Links.Next;
                greatPosition.Value = successor;
                ErofsBufferList.AddTail(entry.Links, comparison < 0 ? less : equal);
            }
            while (greatPosition.Value is not null);

            var nextOffset = offset + MergeSortStep;
            var separated = great.Value is not null || !ErofsBufferList.IsEmpty(less);
            while (NameByteAt(pivot, nextOffset - 1) != 0)
            {
                if (separated)
                {
                    if (equal.Prev != equal.Next)
                    {
                        MergeSort(equal, nextOffset);
                    }

                    break;
                }

                // No run was separated, so the next byte decides: walk the equal bucket and move every entry it
                // can order without a recursive call (inode.c:283-301).
                // 没有分离出剩余段，因此由下一个字节决定：遍历相等桶，把下一字节即可定序的条目移走
                // （inode.c:283-301）。
                pivot = EntryOf(equal.Next);
                var current = pivot.Links.Next;
                while (!ReferenceEquals(current, equal))
                {
                    var successor = current.Next;
                    var entry = EntryOf(current);
                    var comparison = CompareNameByte(entry, pivot, nextOffset);
                    if (comparison != 0)
                    {
                        Unlink(entry.Links);
                        if (comparison < 0)
                        {
                            ErofsBufferList.AddTail(entry.Links, less);
                        }
                        else
                        {
                            greatPosition.Value = entry.Links;
                            entry.Links.Next = null!;
                            greatPosition = NodeSlot.ForNextOf(entry.Links);
                        }

                        separated = true;
                    }

                    current = successor;
                }

                offset = nextOffset;
                nextOffset += MergeSortStep;
            }

            if (!ErofsBufferList.IsEmpty(less))
            {
                if (less.Prev != less.Next)
                {
                    MergeSort(less, offset);
                }

                Splice(less, entries.Prev, entries);
            }

            Splice(equal, entries.Prev, entries);
        }
        while (great.Value is not null && great.Value.Next is not null);

        if (great.Value is not null)
        {
            ErofsBufferList.AddTail(great.Value, entries);
        }
    }

    /// <summary>Unlinks a list node without re-initializing it (<c>__list_del()</c>).
    /// <para>摘除链表节点但不重新初始化（<c>__list_del()</c>）。</para></summary>
    /// <param name="node">Node to unlink. <para>待摘除的节点。</para></param>
    private static void Unlink(ErofsListNode node)
    {
        node.Prev.Next = node.Next;
        node.Next.Prev = node.Prev;
    }

    /// <summary>Splices a list between two positions (<c>__list_splice()</c>).
    /// <para>把链表拼接进两个位置之间（<c>__list_splice()</c>）。</para></summary>
    /// <param name="list">List head whose entries are moved; it is left uninitialized.
    /// <para>其条目被移走的表头；保持未初始化。</para></param>
    /// <param name="previous">Node the first moved entry follows. <para>被移动首项的前驱节点。</para></param>
    /// <param name="next">Node the last moved entry precedes. <para>被移动末项的后继节点。</para></param>
    private static void Splice(ErofsListNode list, ErofsListNode previous, ErofsListNode next)
    {
        var first = list.Next;
        var last = list.Prev;
        first.Prev = previous;
        previous.Next = first;
        last.Next = next;
        next.Prev = last;
    }

    /// <summary>Recovers the dentry embedded in a list node (<c>list_entry()</c>).
    /// <para>取回内嵌在链表节点中的 dentry（<c>list_entry()</c>）。</para></summary>
    /// <param name="node">Node belonging to a dentry. <para>属于某个 dentry 的节点。</para></param>
    /// <returns>The embedding dentry. <para>内嵌的 dentry。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the link is <see langword="null"/>, which only a
    /// corrupted table can produce. <para>链接为 <see langword="null"/> 时抛出，只有损坏的表才会如此。</para></exception>
    private static Dentry EntryOf(ErofsListNode? node)
        => node is null
            ? throw new InvalidOperationException("The directory merge sort reached a missing list link.")
            : (Dentry)node.Container!;

    /// <summary>
    /// The planned entry table of one directory: the list the merge sort reorders plus the counts
    /// <c>erofs_prepare_dir_inode()</c> derives from the imported children.
    /// <para>单个目录的已规划条目表：归并排序重排的链表，以及 <c>erofs_prepare_dir_inode()</c> 由已导入子项得出的
    /// 计数。</para>
    /// </summary>
    private sealed class DirectoryPlan
    {
        /// <summary>List head of the table (<c>dir-&gt;i_subdirs</c>). <para>表的链表头（<c>dir-&gt;i_subdirs</c>）。</para></summary>
        internal ErofsListNode Head { get; } = new();

        /// <summary>Number of imported children (<c>nr_subdirs</c> before the dot entries are added).
        /// <para>已导入子项的数量（加入点项之前的 <c>nr_subdirs</c>）。</para></summary>
        internal int SubdirectoryCount { get; set; }

        /// <summary>Number of imported children that are directories, i.e. the links beyond <c>.</c> and <c>..</c>.
        /// <para>已导入子项中属于目录的数量，即 <c>.</c> 与 <c>..</c> 之外的链接。</para></summary>
        internal int ChildDirectoryCount { get; set; }

        /// <summary>Whether the child table was imported into dentries already.
        /// <para>子项表是否已导入 dentry。</para></summary>
        internal bool ChildrenImported { get; set; }

        /// <summary>Whether the dot entries were added, the table sorted and <c>i_size</c> computed.
        /// <para>是否已加入点项、排序整表并算出 <c>i_size</c>。</para></summary>
        internal bool Finalised { get; set; }
    }

    /// <summary>
    /// One entry of a planned directory table (<c>struct erofs_dentry</c>). The encoding keeps the encoded name bytes,
    /// the file type, the nid cache and the list links itself.
    /// <para>已规划目录表中的一个条目（<c>struct erofs_dentry</c>）。本编码自行保存编码后的名字字节、文件类型、
    /// nid 缓存与链表链接。</para>
    /// </summary>
    private sealed class Dentry
    {
        /// <summary>Creates one entry. <para>创建一个条目。</para></summary>
        /// <param name="name">Entry name; already validated for a child entry.
        /// <para>条目名；子条目名已通过校验。</para></param>
        /// <param name="inode">Inode the entry names (<c>d-&gt;inode</c>). <para>条目指名的 inode（<c>d-&gt;inode</c>）。</para></param>
        /// <param name="fileType">Dirent file type (<c>d-&gt;type</c>). <para>dirent 文件类型（<c>d-&gt;type</c>）。</para></param>
        /// <param name="isDot">Whether the entry is a synthesized dot entry.
        /// <para>该条目是否为合成的点项。</para></param>
        internal Dentry(string name, ErofsInode inode, byte fileType, bool isDot)
        {
            Name = name;
            NameBytes = Encoding.UTF8.GetBytes(name);
            Inode = inode;
            FileType = fileType;
            IsDot = isDot;
            Links.Container = this;
        }

        /// <summary>Node in the directory table (<c>d-&gt;d_child</c>). <para>目录表中的节点（<c>d-&gt;d_child</c>）。</para></summary>
        internal ErofsListNode Links { get; } = new();

        /// <summary>Entry name as text, kept for diagnostics. <para>条目名的文本形式，用于诊断。</para></summary>
        internal string Name { get; }

        /// <summary>Entry name as the bytes the dirent stores. <para>条目名在 dirent 中存放的字节。</para></summary>
        internal byte[] NameBytes { get; }

        /// <summary>Inode the entry names. <para>条目指名的 inode。</para></summary>
        internal ErofsInode Inode { get; }

        /// <summary>Dirent file type (<c>d-&gt;type</c>). <para>dirent 文件类型（<c>d-&gt;type</c>）。</para></summary>
        internal byte FileType { get; }

        /// <summary>Whether this is one of the synthesized dot entries. <para>是否为合成的点项之一。</para></summary>
        internal bool IsDot { get; }

        /// <summary>Length of the entry name in bytes (<c>d-&gt;namelen</c>).
        /// <para>条目名的字节长度（<c>d-&gt;namelen</c>）。</para></summary>
        internal int NameLength => NameBytes.Length;

        /// <summary>Nid written into the dirent (<c>d-&gt;nid</c>). <para>写进 dirent 的 nid（<c>d-&gt;nid</c>）。</para></summary>
        internal ulong Nid { get; set; }

        /// <summary>Whether <see cref="Nid"/> was resolved already (<c>EROFS_DENTRY_FLAG_VALIDNID</c>).
        /// <para><see cref="Nid"/> 是否已解析（<c>EROFS_DENTRY_FLAG_VALIDNID</c>）。</para></summary>
        internal bool NidValid { get; set; }
    }

    /// <summary>
    /// A writable reference to a list link (<c>struct list_head **greatp</c>): it addresses either a local variable or
    /// the <see cref="ErofsListNode.Next"/> field of a node, so one assignment moves the cursor along the remaining run
    /// without copying the node.
    /// <para>指向某个链表链接的可写引用（<c>struct list_head **greatp</c>）：它要么指向局部变量，要么指向某个节点的
    /// <see cref="ErofsListNode.Next"/> 字段，因此一次赋值就能把游标沿剩余段推进，而不必复制节点。</para>
    /// </summary>
    private sealed class NodeSlot
    {
        private readonly ErofsListNode? _owner;
        private ErofsListNode? _variable;

        private NodeSlot(ErofsListNode? owner, ErofsListNode? variable)
        {
            _owner = owner;
            _variable = variable;
        }

        /// <summary>Creates a slot addressing a stand-alone variable (<c>&amp;great</c>).
        /// <para>创建指向独立变量的槽位（<c>&amp;great</c>）。</para></summary>
        /// <param name="value">Initial value of the variable. <para>该变量的初值。</para></param>
        /// <returns>The slot. <para>该槽位。</para></returns>
        internal static NodeSlot ForVariable(ErofsListNode? value) => new(null, value);

        /// <summary>Creates a slot addressing a node's successor link (<c>&amp;d-&gt;d_child.next</c>).
        /// <para>创建指向某节点后继链接的槽位（<c>&amp;d-&gt;d_child.next</c>）。</para></summary>
        /// <param name="owner">Node whose <see cref="ErofsListNode.Next"/> is addressed.
        /// <para>其 <see cref="ErofsListNode.Next"/> 被指向的节点。</para></param>
        /// <returns>The slot. <para>该槽位。</para></returns>
        internal static NodeSlot ForNextOf(ErofsListNode owner) => new(owner, null);

        /// <summary>Value of the addressed link. <para>所指向链接的值。</para></summary>
        internal ErofsListNode? Value
        {
            get => _owner is null ? _variable : _owner.Next;
            set
            {
                if (_owner is null)
                {
                    _variable = value;
                }
                else
                {
                    _owner.Next = value!;
                }
            }
        }
    }
}

/// <summary>
/// Pairs a directory payload request with the record state its dot entries need: the compression module only knows
/// the directory inode (<see cref="IErofsDirectoryPayloadSource"/>), while the nids of <c>.</c> and <c>..</c> are
/// derived from the record head and the assigned nid held by <see cref="ErofsInodeRecordState"/>.
/// <para>把目录负载请求与该目录点项所需的记录状态配对：压缩模块只知道目录 inode
/// （<see cref="IErofsDirectoryPayloadSource"/>），而 <c>.</c> 与 <c>..</c> 的 nid 由
/// <see cref="ErofsInodeRecordState"/> 中的记录头与已分配 nid 推导。</para>
/// </summary>
internal sealed class ErofsDirectoryPayloadAdapter : IErofsDirectoryPayloadSource
{
    private readonly ErofsDirectoryPlanner _planner;
    private readonly ErofsInodeRecordState _state;

    /// <summary>Creates the adapter for one directory. <para>为单个目录创建适配器。</para></summary>
    /// <param name="planner">Module that owns the finalised dentry table.
    /// <para>持有已定案 dentry 表的模块。</para></param>
    /// <param name="state">Record state of the directory being packed.
    /// <para>待打包目录的记录状态。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>任一参数为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsDirectoryPayloadAdapter(ErofsDirectoryPlanner planner, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(state);
        _planner = planner;
        _state = state;
    }

    /// <inheritdoc/>
    public int GetDirectoryPayload(ErofsPlanContext context, ErofsInode directory, out byte[] payload)
        => _planner.GetDirectoryPayload(context, directory, _state, out payload);
}