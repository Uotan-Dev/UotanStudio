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
    /// <summary>Writes bytes at an absolute image position, extending the image when needed.
    /// <para>在绝对镜像位置写出字节，必要时扩展镜像。</para></summary>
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
/// Build-time switches of the inode module: the record reservation, the tail write and the record-width
/// decision read these.
/// <para>inode 模块的构建期开关：记录预留、尾部写出与记录宽度判定会读取这些开关。</para>
/// </summary>
internal sealed class ErofsInodePlannerOptions
{
    /// <summary>Force-inode-version option. <see cref="ErofsInodeFormat.Compact"/>
    /// additionally implies <see cref="IgnoreMtime"/>; a caller that builds the options itself has to reproduce
    /// that pairing.
    /// <para>强制 inode 形态的选项。<see cref="ErofsInodeFormat.Compact"/> 还隐含
    /// <see cref="IgnoreMtime"/>；自行构造选项的调用方必须复现这一配对。</para></summary>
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
    /// <summary>Byte offset of the extended record's block-address high-half slot, the four-byte-aligned word
    /// between the mode and size fields (<c>struct erofs_inode_extended</c>).
    /// <para>扩展记录的块地址高半部槽的字节偏移，即模式字段与大小字段之间的四字节对齐字
    /// （<c>struct erofs_inode_extended</c>）。</para></summary>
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

        var recordManager = ErofsMetaboxPlanner.OwnerOf(head, manager);
        var position = recordManager.Tell(head, false);
        var slot = state.InMetabox
            ? unchecked((state.Nid & ErofsLayoutConstants.NidMask) << ErofsLayoutConstants.SlotBits)
            : ErofsNidAllocator.GetSlotPosition(context, state.Nid);
        if (position != slot)
        {
            throw new InvalidOperationException(
                $"The reserved inode record at {position} does not match its nid slot at {slot}.");
        }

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
    /// Writes the high half of the block address into the extended record's block-address high-half slot. An
    /// inode that carries no data block keeps the null block address in its union, whose high half is all ones;
    /// only a filesystem that has the 48-bit layout writes it, because a non-48-bit image keeps that slot cleared.
    /// A compressed inode stores its block count in the union instead and a chunk-based inode its format word,
    /// so neither reaches this rule.
    /// <para>把块地址的高半部写入扩展记录的块地址高半部槽。没有数据块的 inode 在联合体中保留空块地址，
    /// 其高半部为全一；只有具备 48 位布局的文件系统才写出它，非 48 位镜像保持该槽清零。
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

        BinaryPrimitives.WriteUInt16LittleEndian(record[BlockAddressHighHalfOffset..], ushort.MaxValue);
    }

    /// <summary>Whether the inode's in-memory block address is the null block address, the only value the
    /// high-half rule reacts to. A device inode keeps its device number in the same union, which is not an
    /// address and therefore never qualifies.
    /// <para>该 inode 的内存块地址是否为空块地址，这是高半部规则唯一反应的取值。
    /// 设备 inode 在同一联合体中存放设备号，那不是地址，因此永远不会命中。</para></summary>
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