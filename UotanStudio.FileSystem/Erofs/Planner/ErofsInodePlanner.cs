using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Optional byte sink for the inode and tree planners. The buffer manager only pads blocks through
/// <see cref="IErofsPlannerDevice"/>, so the module that owns the bytes writes them through this optional
/// surface when the device also implements it; a device that does not implement it turns the run into a
/// pure allocation plan.
/// <para>inode 与树规划器可选的字节出口。缓冲管理器只经 <see cref="IErofsPlannerDevice"/> 填充块，因此拥有
/// 字节的模块在设备同时实现本接口时经它写出；设备不实现本接口时整次运行退化为纯分配规划。</para>
/// </summary>
internal interface IErofsPlannerByteSink
{
    /// <summary>Writes bytes at an absolute image position, extending the image when needed
    /// (<c>erofs_io_pwrite</c>). <para>在绝对镜像位置写出字节，必要时扩展镜像（<c>erofs_io_pwrite</c>）。</para></summary>
    /// <param name="position">Absolute byte position to write at. <para>写入的绝对字节位置。</para></param>
    /// <param name="data">Bytes to write. <para>待写出的字节。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    int Write(ulong position, ReadOnlySpan<byte> data);
}

/// <summary>
/// Optional seam through which the extended-attribute module emits the two byte areas it reserved during the
/// pre-walk phases. The contract exposes the sizes but not the reserved bytes, so a module that owns them
/// implements this interface and writes them through <see cref="IErofsPlannerByteSink"/>; the walk then never
/// produces an image whose xattr areas are structurally valid but empty.
/// <para>扩展属性模块在遍历前阶段预留的两段字节区所经的可选接缝。契约给出尺寸但不给出预留字节，因此拥有它们的
/// 模块实现本接口并经 <see cref="IErofsPlannerByteSink"/> 写出；这样遍历绝不会产出 xattr 区结构合法但内容为空的
/// 镜像。</para>
/// </summary>
internal interface IErofsPlannerXattrAreaWriter
{
    /// <summary>Writes the shared-xattr area and the long-prefix table at the offsets the module reserved.
    /// <para>把共享 xattr 区与长前缀表写到模块预留的偏移。</para></summary>
    /// <param name="context">Planning state whose device may receive bytes. <para>其设备可接收字节的规划状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    int WriteXattrAreas(ErofsPlanContext context);
}

/// <summary>
/// Build-time switches of the inode module: the subset of <c>erofs_importer_params</c> the record reservation, the
/// tail write and the record-width decision read.
/// <para>inode 模块的构建期开关：记录预留、尾部写出与记录宽度判定读取的 <c>erofs_importer_params</c> 子集。</para>
/// </summary>
internal sealed class ErofsInodePlannerOptions
{
    /// <summary>Force-inode-version option (<c>params-&gt;force_inodeversion</c>). <see cref="ErofsInodeFormat.Compact"/>
    /// additionally implies <see cref="IgnoreMtime"/>, because the command line turns on <c>ignore_mtime</c> with the
    /// same <c>-E</c> token (<c>mkfs/main.c:533-537</c>); a caller that builds the options itself has to reproduce
    /// that pairing.
    /// <para>强制 inode 形态的选项（<c>params-&gt;force_inodeversion</c>）。<see cref="ErofsInodeFormat.Compact"/> 还隐含
    /// <see cref="IgnoreMtime"/>，因为命令行用同一个 <c>-E</c> 记号同时打开 <c>ignore_mtime</c>（<c>mkfs/main.c:533-537</c>）；
    /// 自行构造选项的调用方必须复现这一配对。</para></summary>
    internal ErofsInodeFormat InodeFormat { get; init; } = ErofsInodeFormat.Auto;

    /// <summary>Whether a differing mtime is clamped to the epoch instead of widening the record
    /// (<c>params-&gt;ignore_mtime</c>). <para>mtime 不同时是否钳到 epoch 而不是拓宽记录
    /// （<c>params-&gt;ignore_mtime</c>）。</para></summary>
    internal bool IgnoreMtime { get; init; }

    /// <summary>Whether a regular file's data may not be inlined (<c>params-&gt;no_datainline</c>).
    /// <para>常规文件的数据是否不得内联（<c>params-&gt;no_datainline</c>）。</para></summary>
    internal bool NoDataInline { get; init; }

    /// <summary>Extended-attribute module used to export an inline ibody at flush time, or
    /// <see langword="null"/> to trust the bytes already stored on the inode.
    /// <para>刷出时用于导出内联 ibody 的扩展属性模块；为 <see langword="null"/> 时信任 inode 上已存的字节。</para></summary>
    internal IErofsXattrPlanner? XattrPlanner { get; init; }

    /// <summary>Compression module that supplies the metadata bytes reserved behind a compressed record, or
    /// <see langword="null"/> for an image without compressed inodes.
    /// <para>提供压缩记录之后预留元数据字节的压缩模块；为 <see langword="null"/> 时镜像不含压缩 inode。</para></summary>
    internal IErofsPlannerCompressMetaSource? CompressMetaSource { get; init; }

    /// <summary>Metadata module that decides which buffer manager a record is reserved from and which store its
    /// bytes are written to, or <see langword="null"/> for an image without a metadata box or zone.
    /// <para>决定记录从哪个缓冲管理器预留、其字节写进哪个存储的元数据模块；镜像没有元数据盒或元数据区时为
    /// <see langword="null"/>。</para></summary>
    internal ErofsMetaboxPlanner? Metadata { get; init; }

    /// <summary>Chunk-based file module that resolves the chunk format word and serializes the chunk index table, or
    /// <see langword="null"/> for an image without chunk-based inodes. The record flush calls it at exactly these two
    /// points.
    /// <para>解析 chunk 格式字并序列化 chunk 索引表的 chunk-based 文件模块；镜像不含 chunk-based inode 时为
    /// <see langword="null"/>。记录刷出正是在这两处调用它。</para></summary>
    internal IErofsChunkPlanner? ChunkPlanner { get; init; }
}

/// <summary>
/// The inode-record module. It reserves the record together with the inline tail and the inode serial number, marks the
/// record deferred while a directory is not yet written, decides the record width, and serializes the record when the
/// buffer manager flushes its block.
/// <para>inode 记录模块。它连同内联尾部与 inode 序号一起预留记录，在目录数据尚未写出时把记录标记为延后，
/// 判定记录宽度，并在缓冲管理器刷出其块时序列化记录。</para>
/// </summary>
internal sealed class ErofsInodePlanner : IErofsInodePlanner
{
    /// <summary>Byte offset of the extended record's <c>i_nb</c> slot, the four-byte-aligned word between
    /// <c>i_mode</c> and <c>i_size</c> (<c>struct erofs_inode_extended</c>, erofs_fs.h:182).
    /// <para>扩展记录 <c>i_nb</c> 槽的字节偏移，即 <c>i_mode</c> 与 <c>i_size</c> 之间的四字节对齐字
    /// （<c>struct erofs_inode_extended</c>，erofs_fs.h:182）。</para></summary>
    private const int BlockAddressHighHalfOffset = 6;

    private readonly ErofsInodePlannerOptions _options;

    /// <summary>Creates an inode planner over one build's switches.
    /// <para>在单次构建的开关之上创建 inode 规划器。</para></summary>
    /// <param name="options">Validated switches. <para>经校验的开关。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="options"/> is
    /// <see langword="null"/>.<para><paramref name="options"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsInodePlanner(ErofsInodePlannerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc/>
    public int ResolveRecordWidth(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        var limits = new ErofsInodeRecordLimits
        {
            Size = inode.Size,
            Uid = inode.Uid,
            Gid = inode.Gid,
            Nlink = (uint)Math.Min(inode.Nlink, uint.MaxValue),
            Mtime = MtimeOf(context, inode),
        };
        var status = ErofsInodeRecordAllocator.ResolveRecordWidth(
            context,
            state,
            limits,
            forceExtended: _options.InodeFormat == ErofsInodeFormat.Extended,
            forceCompact: _options.InodeFormat == ErofsInodeFormat.Compact,
            isPackedInode: inode.IsPacked,
            isSpecialIdentifier: IsSpecialIdentifier(inode),
            ignoreMtime: _options.IgnoreMtime);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // The ignore-mtime rule clamps the timestamp as a side effect of deciding the width.
        // “忽略 mtime”规则在判定宽度的同时把时间戳钳位，这里把结果写回模型。
        if (limits.Mtime != MtimeOf(context, inode))
        {
            inode.CTime = unchecked((ulong)limits.Mtime);
            inode.Generation = 0;
        }

        inode.InodeISize = state.InodeIsize;
        ApplyFormatBits(inode, state);
        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int PrepareInodeBuffer(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        var manager = context.Manager ?? throw new InvalidOperationException(
            "An inode record can only be reserved while a buffer manager owns the image.");

        if (Needs48Bit(inode))
        {
            if (!context.Has48Bit)
            {
                return ErofsPlannerStatus.NoSpace;
            }

            if (state.InodeIsize == ErofsInode.CompactSize && inode.Nlink != 1)
            {
                state.InodeIsize = ErofsInode.ExtendedSize;
            }
        }

        inode.InodeISize = state.InodeIsize;
        if (state.XattrIsize == 0)
        {
            state.XattrIsize = inode.XattrISize;
        }
        else
        {
            inode.XattrISize = state.XattrIsize;
        }

        if (state.ExtentIsize == 0)
        {
            state.ExtentIsize = inode.ExtentISize;
        }
        else
        {
            inode.ExtentISize = state.ExtentIsize;
        }

        // The record is reserved from the metadata box, the metadata zone or the image manager. The allocator reads
        // that manager from the context, so the context is pointed at the record's manager for the duration of the
        // call; every other consumer keeps reading the image manager. 记录从元数据盒、元数据区或镜像管理器预留，
        // 分配器经上下文读取该管理器，因此调用期间把上下文指向记录所属管理器，其余消费者仍读取镜像管理器。
        var recordManager = _options.Metadata?.RecordManager(IsSpecialIdentifier(inode)) ?? manager;
        var swapped = !ReferenceEquals(recordManager, manager);
        var writer = new ErofsInodeRecordWriter(this, context, inode, state);
        int status;
        if (swapped)
        {
            context.Manager = recordManager;
        }

        try
        {
            status = ErofsInodeRecordAllocator.PrepareInodeBuffer(context, state, writer, IsSpecialIdentifier(inode));
        }
        finally
        {
            if (swapped)
            {
                context.Manager = manager;
            }
        }

        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        // The record's block is pinned at nid lookup, not when the record is reserved: a block created here stays
        // pending, so a later data allocation takes the address in front of it and the metadata block only lands behind
        // that data. Pinning at reservation instead put the record first and shifted both the data extents and every
        // following nid (visible with a small block size, where one record block and one multi-block file compete for
        // the same address). The nid lookup resolves the owning manager from the block, while a lookup through the
        // image manager only sees plain records, so only a record in the metadata box or the metadata zone is pinned
        // here, in its own manager; a plain record stays pending until its nid is looked up.
        // 记录块在查找 nid 时才钉住，而不是在预留记录时：此处新建的块保持待定，之后的数据分配取得它前面的地址，
        // 元数据块只落在那批数据之后。若在预留时钉住则记录抢先落位，数据 extent 与随后每个 nid 都会平移
        // （块较小时一个记录块与一个多块文件争同一地址，因而可见）。nid 查找会从块解析所属管理器，而从镜像管理器
        // 进入的查找只看到普通记录，因此只有元数据盒或元数据区中的记录才在此处、在其所属管理器中钉住；
        // 普通记录保持待定，等其 nid 被查找时再钉住。
        if (swapped)
        {
            _options.Metadata?.MapHead(state.Head);
        }

        inode.DataLayout = state.Layout;
        ApplyFormatBits(inode, state);
        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int WriteTailEnd(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        var manager = context.Manager
            ?? throw new InvalidOperationException("A tail end can only be written while a buffer manager owns the image.");

        if (state.InlineSize == 0)
        {
            DropDataHead(context, state);
            return ErofsPlannerStatus.Success;
        }

        if (state.InlineHead is not null)
        {
            state.InlineHead.FsPrivate = state.Owner ?? inode;
            state.InlineHead.Operations = new ErofsInlineWriter(this, context, inode, state);
            DropDataHead(context, state);
            return ErofsPlannerStatus.Success;
        }

        int status;
        var dataHead = state.DataHead;
        // The tail block is reserved through the metadata-zone manager, where only a directory payload may live; an
        // already reserved head is ballooned in its own manager.
        // 经元数据区管理器预留尾块（只有目录负载可能位于元数据区）；已预留的头则在其所属管理器中气球扩张。
        var dataManager = dataHead is null
            ? _options.Metadata?.DataManager(inode.IsDirectory) ?? manager
            : ErofsMetaboxPlanner.OwnerOf(dataHead, manager);
        if (dataHead is null)
        {
            dataHead = dataManager.Allocate(
                inode.IsDirectory ? ErofsBufferType.Directory : ErofsBufferType.Data,
                (ulong)context.BlockSize,
                0,
                out status);
            if (dataHead is null)
            {
                return status;
            }

            dataHead.Operations = ErofsBufferOps.SkipWrite;
            state.DataHead = dataHead;
            dataManager.MapBlock(dataHead.Block);
            SetFlatBlockAddress(inode, dataHead.Block!.BlockAddress);
            if (ReferenceEquals(dataManager, _options.Metadata?.MetazoneManager))
            {
                _options.Metadata?.MarkMetazoneData(inode);
            }
        }
        else if (state.LazyTailBlock)
        {
            var ballooned = dataManager.Balloon(dataHead, (ulong)context.BlockSize);
            if (ballooned != context.BlockSize)
            {
                return ErofsPlannerStatus.InputOutput;
            }

            state.LazyTailBlock = false;
        }

        dataManager.MapBlock(dataHead.Block);
        var position = dataManager.Tell(dataHead, true) - (ulong)context.BlockSize;
        var tail = TailBytes(inode, state.InlineSize);
        status = WriteBytes(dataManager, position, tail);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (tail.Length < context.BlockSize)
        {
            status = WriteBytes(dataManager, position + (ulong)tail.Length,
                new byte[context.BlockSize - tail.Length]);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        state.InlineSize = 0;
        inode.InlineData = [];
        DropDataHead(context, state);
        return ErofsPlannerStatus.Success;
    }

    /// <inheritdoc/>
    public int FlushInode(ErofsPlanContext context, ErofsInode inode, ErofsInodeRecordState state)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(state);
        var manager = context.Manager
            ?? throw new InvalidOperationException("An inode record can only be written while a buffer manager owns the image.");
        var head = state.Head
            ?? throw new InvalidOperationException("The inode record must be reserved before it is written.");
        if (state.Nid == ErofsLayoutConstants.UnallocatedNid)
        {
            throw new InvalidOperationException(
                $"The inode record of '{inode.FullPath}' must have a nid before it is written.");
        }

        // erofs_iflush() writes the record through erofs_metadata_bmgr(sbi, inode->in_metabox)->vf: the image for a
        // plain record, the container store for a box resident and the zone store for a zone resident.
        // erofs_iflush() 经 erofs_metadata_bmgr(sbi, inode->in_metabox)->vf 写出记录：普通记录写镜像，盒常驻写容器
        // 存储，区常驻写区存储。
        var recordManager = ErofsMetaboxPlanner.OwnerOf(head, manager);
        var position = recordManager.Tell(head, false);
        // erofs_iloc() uses base 0 for a metadata-box record and erofs_pos(meta_blkaddr) for every other one.
        // erofs_iloc() 对元数据盒记录使用基准 0，对其余记录使用 erofs_pos(meta_blkaddr)。
        var slot = state.InMetabox
            ? unchecked((state.Nid & ErofsLayoutConstants.NidMask) << ErofsLayoutConstants.SlotBits)
            : ErofsNidAllocator.GetSlotPosition(context, state.Nid);
        if (position != slot)
        {
            throw new InvalidOperationException(
                $"The reserved inode record at {position} does not match its nid slot at {slot}.");
        }

        // erofs_inode_map_flat_blkaddr() runs before the record is serialized; -EBUSY leaves the whole block pending.
        // erofs_inode_map_flat_blkaddr() 在记录序列化之前运行；-EBUSY 让整个块保持待定。
        int status;
        if (_options.Metadata is { } metadata)
        {
            status = metadata.ResolveMetazoneDataAddress(inode);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        switch (state.Layout)
        {
            case ErofsDataLayout.ChunkBased:
                // erofs_iflush() runs erofs_inode_fixup_chunkformat() before the record is serialized, so the chunk
                // format word it may widen is already final; the index table itself is written further below.
                // erofs_iflush() 在记录序列化之前运行 erofs_inode_fixup_chunkformat()，因此它可能拓宽的 chunk 格式字
                // 在此已是终值；索引表本身在下方写出。
                if (_options.ChunkPlanner is not { } chunkPlanner)
                {
                    return ErofsPlannerStatus.NotSupported;
                }

                status = chunkPlanner.FixupChunkFormat(inode);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }

                break;
            case ErofsDataLayout.Compressed:
            case ErofsDataLayout.CompactIndexes:
                inode.CompressedBlocks = (uint)state.Blocks;
                break;
            default:
                if (inode.DeviceId != 0)
                {
                    // A multi-device block address is rebased through the device table, which is not planned here.
                    // 多设备块地址要经设备表重定基，本轮不规划。
                    return ErofsPlannerStatus.NotSupported;
                }

                break;
        }

        inode.Ino = unchecked((uint)state.InodeNumber);
        inode.InodeISize = state.InodeIsize;
        ApplyFormatBits(inode, state);
        inode.DataLayout = state.Layout;
        inode.MetaOffset = (long)position;
        if (state.InodeIsize == ErofsInode.ExtendedSize)
        {
            inode.Generation = 0;
        }
        else
        {
            // Compact records store the non-negative delta against the epoch in a 32-bit field; the
            // subtraction wraps exactly like the C assignment to the on-disk little-endian word.
            // 紧凑记录把相对 epoch 的非负增量存进 32 位字段；减法按 C 赋值到盘上小端字的方式回绕。
            inode.Generation = unchecked((uint)(inode.CTime - context.Epoch));
        }

        var record = new byte[state.InodeIsize];
        inode.WriteTo(record);
        WriteBlockAddressHighHalf(context, inode, state, record);
        status = WriteBytes(recordManager, position, record);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        if (state.XattrIsize != 0)
        {
            var ibody = new byte[state.XattrIsize];
            if (_options.XattrPlanner is { } xattrPlanner)
            {
                status = xattrPlanner.ExportXattrIbody(context, inode, ibody);
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }
            }
            else
            {
                inode.XattrIbody.AsSpan(0, Math.Min(inode.XattrIbody.Length, ibody.Length)).CopyTo(ibody);
            }

            status = WriteBytes(recordManager, position + (ulong)state.InodeIsize, ibody);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }
        }

        if (state.ExtentIsize == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        if (state.Layout == ErofsDataLayout.ChunkBased)
        {
            // erofs_write_chunk_indexes(): the table starts at the record base rounded up to one entry, which is
            // four bytes for the block map and eight for the chunk index, while the reservation above rounded the
            // same offset up to eight bytes for the compressed extent area.
            // erofs_write_chunk_indexes()：索引表自记录基点向一个表项取整处开始，块映射为四字节、chunk 索引为八字节，
            // 而上方的预留为压缩 extent 区把同一偏移向八字节取整。
            var chunkPlanner = _options.ChunkPlanner
                ?? throw new InvalidOperationException("A chunk-based record needs the chunk module to write its index.");
            var unit = inode.UsesChunkIndexes ? ErofsInode.ChunkIndexEntrySize : ErofsInode.BlockMapEntrySize;
            var tableOffset = ErofsPlannerMath.RoundUpMultiple(
                (ulong)(state.InodeIsize + state.XattrIsize), (ulong)unit);
            var table = new byte[state.ExtentIsize];
            status = chunkPlanner.WriteChunkIndexTable(inode, table);
            if (ErofsPlannerStatus.Failed(status))
            {
                return status;
            }

            return WriteBytes(recordManager, position + tableOffset, table);
        }

        // The compression metadata starts at the record base rounded up to eight bytes, exactly where
        // erofs_iflush() puts inode->compressmeta; the bytes in between stay zero.
        // 压缩元数据自记录基点向八字节取整处开始，正是 erofs_iflush() 放置 inode->compressmeta 的位置；
        // 两者之间的字节保持为零。
        var metaOffset = ErofsPlannerMath.RoundUpMultiple((ulong)(state.InodeIsize + state.XattrIsize), 8);
        var meta = new byte[state.ExtentIsize];
        if (_options.CompressMetaSource is not { } source)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        status = source.CopyCompressMeta(context, inode, meta);
        if (ErofsPlannerStatus.Failed(status))
        {
            return status;
        }

        return WriteBytes(recordManager, position + metaOffset, meta);
    }

    /// <summary>
    /// Writes the high half of the block address into the extended record's <c>i_nb</c> slot. An inode that carries no
    /// data block keeps <c>EROFS_NULL_ADDR</c> in <c>i_u</c>, whose high half is all ones; only a filesystem that has
    /// the 48-bit layout writes it, because a non-48-bit image keeps that slot cleared. A compressed inode stores its
    /// block count in the union instead and a chunk-based inode its format word, so neither reaches this rule.
    /// <para>把块地址的高半部写入扩展记录的 <c>i_nb</c> 槽。没有数据块的 inode 在 <c>i_u</c> 中保留
    /// <c>EROFS_NULL_ADDR</c>，其高半部为全一；只有具备 48 位布局的文件系统才写出它，非 48 位镜像保持该槽清零。
    /// 压缩 inode 在该联合体中存放块数、chunk-based inode 存放格式字，二者都不会走到这条规则。</para>
    /// </summary>
    /// <param name="context">Planning state that knows the 48-bit layout. <para>知晓 48 位布局的规划状态。</para></param>
    /// <param name="inode">Inode whose record was just serialized. <para>刚完成序列化的 inode。</para></param>
    /// <param name="state">Record state carrying the width and the layout. <para>携带宽度与布局的记录状态。</para></param>
    /// <param name="record">Serialized record the slot is written into. <para>被写入该槽的已序列化记录。</para></param>
    private static void WriteBlockAddressHighHalf(ErofsPlanContext context, ErofsInode inode,
        ErofsInodeRecordState state, Span<byte> record)
    {
        if (!context.Has48Bit || state.InodeIsize != ErofsInode.ExtendedSize
            || !HasNullBlockAddress(inode, state))
        {
            return;
        }

        // EROFS_NULL_ADDR is -1ULL, so its high half is 0xFFFF and that is the value the slot receives.
        // EROFS_NULL_ADDR 为 -1ULL，因此其高半部是 0xFFFF，也正是该槽收到的值。
        BinaryPrimitives.WriteUInt16LittleEndian(record[BlockAddressHighHalfOffset..], ushort.MaxValue);
    }

    /// <summary>Whether the inode's in-memory block address is <c>EROFS_NULL_ADDR</c>, the only value the
    /// high-half rule reacts to (<c>inode-&gt;u.i_blkaddr &gt; UINT32_MAX</c> in inode.c:826). A device inode keeps
    /// its device number in the same union, which is not an address and therefore never qualifies.
    /// <para>该 inode 的内存块地址是否为 <c>EROFS_NULL_ADDR</c>，这是高半部规则唯一反应的取值
    /// （inode.c:826 的 <c>inode-&gt;u.i_blkaddr &gt; UINT32_MAX</c>）。设备 inode 在同一联合体中存放设备号，那不是
    /// 地址，因此永远不会命中。</para></summary>
    /// <param name="inode">Inode to inspect. <para>待检查的 inode。</para></param>
    /// <param name="state">Record state carrying the layout. <para>携带布局的记录状态。</para></param>
    /// <returns><see langword="true"/> when the record addresses no data block and may carry the high half.
    /// <para>记录不寻址任何数据块、可携带该高半部时为 <see langword="true"/>。</para></returns>
    private static bool HasNullBlockAddress(ErofsInode inode, ErofsInodeRecordState state)
        => !inode.IsDevice
            && state.Layout is ErofsDataLayout.Flat or ErofsDataLayout.Inline
            && inode.Idata is ErofsFlatIdata { BlockAddress: uint.MaxValue };

    private static long MtimeOf(ErofsPlanContext context, ErofsInode inode)
        => inode.CTime != 0
            ? (long)inode.CTime
            : (long)(context.Epoch + inode.Generation);

    private static bool IsSpecialIdentifier(ErofsInode inode)
        => inode.IsPacked || inode.IsMetaboxContainer;

    private static void ApplyFormatBits(ErofsInode inode, ErofsInodeRecordState state)
    {
        var format = (ushort)(state.InodeIsize == ErofsInode.ExtendedSize ? ErofsInode.FlagExtended : 0);
        if (inode.IsDirectory && inode.DotOmitted)
        {
            format |= ErofsInode.AdviseBitNlinkOneOrDotOmitted;
        }

        inode.IFormat = format;
    }

    private static bool Needs48Bit(ErofsInode inode)
    {
        if (inode.DataLayout == ErofsDataLayout.ChunkBased)
        {
            return inode.Chunk48Bit;
        }

        if (inode.IsCompressed)
        {
            return false;
        }

        // The on-disk block address carries a device id above bit 48; a nonzero device id therefore
        // needs the wide form exactly like an address above 32 bits does.
        // 盘上块地址在第 48 位以上携带设备号；非零设备号因此与超过 32 位的地址一样需要宽形态。
        return inode.DeviceId != 0;
    }

    private static void SetFlatBlockAddress(ErofsInode inode, ulong blockAddress)
    {
        if (blockAddress > uint.MaxValue && blockAddress != ErofsLayoutConstants.NullAddress)
        {
            throw new InvalidOperationException(
                $"The data block address {blockAddress} does not fit the 32-bit inode field.");
        }

        inode.Idata = new ErofsFlatIdata
        {
            BlockAddress = blockAddress == ErofsLayoutConstants.NullAddress ? uint.MaxValue : (uint)blockAddress,
        };
    }

    private void DropDataHead(ErofsPlanContext context, ErofsInodeRecordState state)
    {
        if (state.DataHead is not { } dataHead)
        {
            return;
        }

        var manager = context.Manager
            ?? throw new InvalidOperationException("A data head can only be dropped while a buffer manager owns the image.");
        ErofsMetaboxPlanner.OwnerOf(dataHead, manager).Drop(dataHead, false);
        state.DataHead = null;
    }

    private static byte[] TailBytes(ErofsInode inode, int size)
    {
        if (inode.InlineData.Length == size)
        {
            return inode.InlineData;
        }

        var tail = new byte[size];
        inode.InlineData.AsSpan(0, Math.Min(inode.InlineData.Length, size)).CopyTo(tail);
        return tail;
    }

    private static int WriteBytes(ErofsBufferManager manager, ulong position, ReadOnlySpan<byte> data)
        => ErofsMetaboxPlanner.SinkOf(manager) is { } sink
            ? sink.Write(position, data)
            : ErofsPlannerStatus.Success;

    private sealed class ErofsInodeRecordWriter : ErofsBufferOps
    {
        private readonly ErofsInodePlanner _planner;
        private readonly ErofsPlanContext _context;
        private readonly ErofsInode _inode;
        private readonly ErofsInodeRecordState _state;

        internal ErofsInodeRecordWriter(ErofsInodePlanner planner, ErofsPlanContext context, ErofsInode inode,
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

    private sealed class ErofsInlineWriter : ErofsBufferOps
    {
        private readonly ErofsInodePlanner _planner;
        private readonly ErofsPlanContext _context;
        private readonly ErofsInode _inode;
        private readonly ErofsInodeRecordState _state;

        internal ErofsInlineWriter(ErofsInodePlanner planner, ErofsPlanContext context, ErofsInode inode,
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
                var manager = _context.Manager
                    ?? throw new InvalidOperationException("An inline tail can only be written while a buffer manager owns the image.");
                var owner = ErofsMetaboxPlanner.OwnerOf(head, manager);
                var position = owner.Tell(head, false);
                var status = WriteBytes(owner, position, TailBytes(_inode, _state.InlineSize));
                if (ErofsPlannerStatus.Failed(status))
                {
                    return status;
                }
            }

            if (ReferenceEquals(_state.InlineHead, head))
            {
                _state.InlineHead = null;
            }

            GenericEnd(head);
            return ErofsPlannerStatus.Success;
        }
    }
}