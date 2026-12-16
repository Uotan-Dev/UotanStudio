using System.Numerics;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The block allocator. The manager never precomputes offsets; it hands out buffer heads that reserve space inside
/// buffer blocks, balloons them as their owners learn their real size, and flushes blocks in allocation order, which
/// is exactly the order that decides the image bytes.
/// <para>块分配器。管理器从不预先计算偏移；它发放缓冲头，由头在缓冲块内预留空间、随所有者得知真实大小而气球
/// 扩张，并按分配顺序刷出块，而正是这个顺序决定镜像字节。</para>
/// </summary>
/// <remarks>
/// <para>Allocation order semantics: a data buffer is inserted right
/// after the last mapped block, a metadata buffer at the tail; a fresh block is only created when no existing
/// block can take the request, and the best existing block is the one with the largest occupancy after the
/// request, not the first that fits. Flushing walks the block list from the oldest block and stops at the
/// requested block (exclusive), so a later allocation can only be flushed after everything before it.</para>
/// <para>分配顺序语义：数据缓冲插在最后一个已映射块之后，元数据缓冲插在表尾；只有当没有
/// 现存块能容纳请求时才新建块，且最优块是容纳请求后占用最大的块，而不是第一个装得下的块。刷出从最旧的
/// 块开始遍历块链表，并在指定位块（不含）处停止，因此后分配的块只能在前面的块之后刷出。</para>
/// </remarks>
internal sealed class ErofsBufferManager
{
    private const int BitsPerLong = 64;

    private readonly ErofsPlanContext _context;
    private readonly ErofsListNode[] _watermeter;
    private readonly ulong[] _bucketMap;
    private readonly Dictionary<ErofsListNode, int> _bucketSlots;
    private readonly ErofsBufferBlock _blockHead;
    private ulong _tailBlockAddress;
    private ulong _metadataBlockCount;
    private ErofsBufferBlock _lastMappedBlock;

    /// <summary>Creates the buckets and the empty block list, mirroring <c>erofs_buffer_init()</c>.
    /// <para>创建水位桶与空块链表，对应 <c>erofs_buffer_init()</c>。</para></summary>
    /// <param name="context">Planning state the manager reads block geometry from.
    /// <para>管理器据此读取块几何的规划状态。</para></param>
    /// <param name="startBlock">First block the manager may hand out (<c>tail_blkaddr</c> at creation).
    /// <para>管理器可分配的首个块（创建时的 <c>tail_blkaddr</c>）。</para></param>
    private ErofsBufferManager(ErofsPlanContext context, ulong startBlock)
    {
        _context = context;
        var blockSize = context.BlockSize;
        var rows = ErofsBufferAlignment.PlacementKindCount * 2;
        _watermeter = new ErofsListNode[rows * blockSize];
        _bucketSlots = new Dictionary<ErofsListNode, int>(_watermeter.Length);
        for (var row = 0; row < rows; row++)
        {
            for (var bucket = 0; bucket < blockSize; bucket++)
            {
                var slot = (row * blockSize) + bucket;
                var node = new ErofsListNode();
                _watermeter[slot] = node;
                _bucketSlots.Add(node, slot);
            }
        }

        _bucketMap = new ulong[_watermeter.Length / BitsPerLong];
        _blockHead = new ErofsBufferBlock(ErofsBufferType.Meta, this);
        _tailBlockAddress = startBlock;
        _lastMappedBlock = _blockHead;
    }

    /// <summary>Creates a manager and hands it to the context, which stores it in <c>sbi-&gt;bmgr</c>.
    /// <para>创建管理器并交给上下文，由上下文存进 <c>sbi-&gt;bmgr</c>。</para></summary>
    /// <param name="context">Planning state the manager serves. <para>管理器服务的规划状态。</para></param>
    /// <param name="startBlock">First block the manager may hand out; <c>0</c> for a fresh image and the
    /// image's block count for an incremental build. <para>管理器可分配的首个块；新镜像为 <c>0</c>，
    /// 增量构建为镜像的块数。</para></param>
    /// <returns>The new manager, also reachable through <see cref="ErofsPlanContext.Manager"/>.
    /// <para>新建的管理器，也可经 <see cref="ErofsPlanContext.Manager"/> 访问。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is
    /// <see langword="null"/>. <para><paramref name="context"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal static ErofsBufferManager Create(ErofsPlanContext context, ulong startBlock)
    {
        ArgumentNullException.ThrowIfNull(context);
        var manager = new ErofsBufferManager(context, startBlock);
        context.Manager = manager;
        return manager;
    }

    /// <summary>Planning state this manager advances (<c>bmgr-&gt;sbi</c>).
    /// <para>本管理器推进的规划状态（<c>bmgr-&gt;sbi</c>）。</para></summary>
    internal ErofsPlanContext Context => _context;

    /// <summary>First block past every mapped block (<c>bmgr-&gt;tail_blkaddr</c>).
    /// <para>所有已映射块之后的第一个块（<c>bmgr-&gt;tail_blkaddr</c>）。</para></summary>
    internal ulong TailBlockAddress => _tailBlockAddress;

    /// <summary>Number of metadata blocks flushed or dropped so far (<c>bmgr-&gt;metablkcnt</c>).
    /// <para>至今已刷出或丢弃的元数据块数（<c>bmgr-&gt;metablkcnt</c>）。</para></summary>
    internal ulong MetadataBlockCount => _metadataBlockCount;

    /// <summary>Block multiple data blocks are aligned to (<c>bmgr-&gt;dsunit</c>); <c>0</c> or <c>1</c> disables
    /// the alignment. <para>数据块对齐到的块倍数（<c>bmgr-&gt;dsunit</c>）；<c>0</c> 或 <c>1</c> 关闭该对齐。</para></summary>
    internal int DataUnit { get; set; }

    /// <summary>Byte position of a head's data, or of the end of its data (<c>erofs_btell()</c>).
    /// <para>某个头数据的字节位置，或其数据末尾的位置（<c>erofs_btell()</c>）。</para></summary>
    /// <param name="head">Attached head to locate. <para>待定位的已附着头。</para></param>
    /// <param name="end"><see langword="true"/> to report the end of the head's data, which is the offset of
    /// its successor in the block. <para><see langword="true"/> 表示报告该头数据的末尾，即块内其后继的偏移。</para></param>
    /// <returns>The absolute byte position, or <see cref="ErofsLayoutConstants.NullAddress"/> while the head's
    /// block is unmapped. <para>绝对字节位置；头的块尚未映射时为 <see cref="ErofsLayoutConstants.NullAddress"/>。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="head"/> is not attached to a
    /// block. <para><paramref name="head"/> 未附着到块时抛出。</para></exception>
    internal ulong Tell(ErofsBufferHead head, bool end)
    {
        ArgumentNullException.ThrowIfNull(head);
        var block = head.Block
            ?? throw new InvalidOperationException("A buffer head must be attached to a block before it can be located.");
        if (block.BlockAddress == ErofsLayoutConstants.NullAddress)
        {
            return ErofsLayoutConstants.NullAddress;
        }

        var offset = end ? ErofsBufferList.HeadOf(ErofsBufferList.Next(head.Links)).Offset : head.Offset;
        return _context.Position(block.BlockAddress) + offset;
    }

    /// <summary>Grows the tail head of a block by a known size (<c>erofs_bh_balloon()</c>).
    /// <para>按已知大小扩展块尾部的头（<c>erofs_bh_balloon()</c>）。</para></summary>
    /// <param name="head">Head that must be the block's tail entry. <para>必须是块尾表项的那个头。</para></param>
    /// <param name="increment">Bytes to reserve beyond the head's current end.
    /// <para>在该头当前末尾之后预留的字节数。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status;
    /// <see cref="ErofsPlannerStatus.InvalidArgument"/> when <paramref name="head"/> is not the tail entry.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态；<paramref name="head"/> 不是尾表项时为
    /// <see cref="ErofsPlannerStatus.InvalidArgument"/>。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="head"/> is not attached.
    /// <para><paramref name="head"/> 未附着时抛出。</para></exception>
    internal int Balloon(ErofsBufferHead head, ulong increment)
    {
        ArgumentNullException.ThrowIfNull(head);
        var block = head.Block
            ?? throw new InvalidOperationException("Only an attached buffer head can be ballooned.");
        if (!ReferenceEquals(ErofsBufferList.Next(head.Links), block.Buffers.Links))
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        return AttachInternal(block, null, increment, 1, 0, false);
    }

    /// <summary>Allocates a buffer head of a requested kind (<c>erofs_balloc()</c>).
    /// <para>按请求种类分配缓冲头（<c>erofs_balloc()</c>）。</para></summary>
    /// <param name="type">Kind of buffer wanted; drives both alignment and block kind.
    /// <para>所需缓冲的种类；同时决定对齐与块种类。</para></param>
    /// <param name="size">Bytes the buffer needs. <para>缓冲所需的字节数。</para></param>
    /// <param name="inlineExt">Bytes of inline extension data that must stay in the same block, such as
    /// inline xattrs or a compressed extent. <para>必须留在同一块内的内联扩展数据字节，例如内联 xattr 或
    /// 压缩 extent。</para></param>
    /// <param name="status">Receives <see cref="ErofsPlannerStatus.Success"/> or the negative status that made
    /// the allocation fail. <para>接收 <see cref="ErofsPlannerStatus.Success"/> 或使分配失败的负状态。</para></param>
    /// <returns>The new head, or <see langword="null"/> when no block could take the request.
    /// <para>新的头；没有块能容纳请求时为 <see langword="null"/>。</para></returns>
    /// <remarks>The returned head has no flush handler yet: the owning planner module installs one, and until
    /// then a flush would be program error, which is why callers assign <c>bh-&gt;op</c> immediately.
    /// <para>返回的头尚未安装刷出处理器：由拥有它的规划模块安装；在那之前参与刷出属程序错误，
    /// 这也是调用方总是立刻给 <c>bh-&gt;op</c> 赋值的原因。</para></remarks>
    internal ErofsBufferHead? Allocate(ErofsBufferType type, ulong size, uint inlineExt, out int status)
    {
        var alignSize = ErofsBufferAlignment.GetAlignSize(type, _context.BlockSize, out var resolved);
        if (alignSize < 0)
        {
            status = alignSize;
            return null;
        }

        EnsurePlacementType(resolved);
        var found = FindForAttach(resolved, size, inlineExt, alignSize, out var block);
        if (found < 0)
        {
            status = found;
            return null;
        }

        if (block is null)
        {
            block = new ErofsBufferBlock(resolved, this);
            if (resolved == ErofsBufferType.Data)
            {
                ErofsBufferList.AddAfter(block.Links, _lastMappedBlock.Links);
            }
            else
            {
                ErofsBufferList.AddTail(block.Links, _blockHead.Links);
            }
        }

        var head = new ErofsBufferHead();
        var ret = AttachInternal(block, head, size, alignSize, inlineExt, false);
        if (ret < 0)
        {
            status = ret;
            return null;
        }

        status = ErofsPlannerStatus.Success;
        return head;
    }

    /// <summary>Appends a buffer head behind an existing tail head of the same block (<c>erofs_battach()</c>).
    /// <para>在同一个块的现有尾表项之后追加缓冲头（<c>erofs_battach()</c>）。</para></summary>
    /// <param name="head">Head that must currently be the block's tail entry.
    /// <para>当前必须是块尾表项的那个头。</para></param>
    /// <param name="type">Kind of the appended buffer; drives its alignment.
    /// <para>追加缓冲的种类；决定其对齐。</para></param>
    /// <param name="size">Bytes the appended buffer needs. <para>追加缓冲所需的字节数。</para></param>
    /// <param name="status">Receives <see cref="ErofsPlannerStatus.Success"/> or the negative status.
    /// <para>接收 <see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></param>
    /// <returns>The appended head, or <see langword="null"/> when the tail cannot grow.
    /// <para>追加的头；尾部无法生长时为 <see langword="null"/>。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="head"/> is not attached.
    /// <para><paramref name="head"/> 未附着时抛出。</para></exception>
    internal ErofsBufferHead? Attach(ErofsBufferHead head, ErofsBufferType type, uint size, out int status)
    {
        ArgumentNullException.ThrowIfNull(head);
        var block = head.Block
            ?? throw new InvalidOperationException("Only an attached buffer head can grow its block.");
        var alignSize = ErofsBufferAlignment.GetAlignSize(type, _context.BlockSize, out _);
        if (alignSize < 0)
        {
            status = alignSize;
            return null;
        }

        if (!ReferenceEquals(ErofsBufferList.Next(head.Links), block.Buffers.Links))
        {
            status = ErofsPlannerStatus.InvalidArgument;
            return null;
        }

        var appended = new ErofsBufferHead();
        var ret = AttachInternal(block, appended, size, alignSize, 0, false);
        if (ret < 0)
        {
            status = ret;
            return null;
        }

        status = ErofsPlannerStatus.Success;
        return appended;
    }

    /// <summary>Pins every unmapped block up to and including the requested one, returning the tail block
    /// address (<c>erofs_mapbh()</c>). <para>把直到并包含指定位块的所有未映射块钉住，并返回尾部块地址
    /// （<c>erofs_mapbh()</c>）。</para></summary>
    /// <param name="block">Last block to pin, or <see langword="null"/> to pin every pending block.
    /// <para>要钉住的最后一个块；为 <see langword="null"/> 时钉住所有待定块。</para></param>
    /// <returns>The block address to use for the next allocation.
    /// <para>下一次分配应使用的块地址。</para></returns>
    internal ulong MapBlock(ErofsBufferBlock? block)
    {
        var current = _lastMappedBlock;
        if (block is not null && block.BlockAddress != ErofsLayoutConstants.NullAddress)
        {
            return block.BlockAddress;
        }

        do
        {
            current = NextBlock(current);
            if (ReferenceEquals(current, _blockHead))
            {
                break;
            }

            Ensure(current.BlockAddress == ErofsLayoutConstants.NullAddress,
                "Every block between the last mapped block and the requested one must still be unmapped.");
            MapBlockInternal(current);
        }
        while (!ReferenceEquals(current, block));

        return _tailBlockAddress;
    }

    /// <summary>Writes out every block allocated before the requested one (<c>erofs_bflush()</c>).
    /// <para>写出在指定位块之前分配的所有块（<c>erofs_bflush()</c>）。</para></summary>
    /// <param name="block">Block that must stay pending, or <see langword="null"/> to flush everything.
    /// <para>必须保持待定的块；为 <see langword="null"/> 时刷出全部。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the negative status of the first failing handler.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个失败处理器返回的负状态。</para></returns>
    internal int Flush(ErofsBufferBlock? block) => FlushInternal(block, false);

    /// <summary>Drops one head and frees its block when that was the last buffer (<c>erofs_bdrop()</c>).
    /// <para>丢弃一个头，并在它是最后一个缓冲时释放其块（<c>erofs_bdrop()</c>）。</para></summary>
    /// <param name="head">Head to drop. <para>待丢弃的头。</para></param>
    /// <param name="tryRevoke"><see langword="true"/> to roll the tail block address back when this drop
    /// empties the last block, which is how a reservation is undone.
    /// <para><see langword="true"/> 表示当本次丢弃清空最后一个块时回退尾部块地址，预留就是这样撤销的。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="head"/> is not attached.
    /// <para><paramref name="head"/> 未附着时抛出。</para></exception>
    internal void Drop(ErofsBufferHead head, bool tryRevoke)
    {
        ArgumentNullException.ThrowIfNull(head);
        var block = head.Block
            ?? throw new InvalidOperationException("Only an attached buffer head can be dropped.");
        var blockAddress = block.BlockAddress;
        var rollback = tryRevoke && blockAddress != ErofsLayoutConstants.NullAddress
            && _tailBlockAddress == (blockAddress + block.Buffers.Nblocks);

        head.Operations = ErofsBufferOps.DropDirectly;
        ErofsBufferOps.GenericEnd(head);

        if (!ErofsBufferList.IsEmpty(block.Buffers.Links))
        {
            return;
        }

        if (!rollback && block.Type != ErofsBufferType.Data)
        {
            _metadataBlockCount += block.Buffers.Nblocks;
        }
        FreeBlock(block);
        if (rollback)
        {
            _tailBlockAddress = blockAddress;
        }
    }

    /// <summary>Aborts every pending block and releases the manager.
    /// <para>放弃所有待定块并释放管理器。</para></summary>
    /// <exception cref="InvalidOperationException">Thrown when a block cannot be aborted away or the block
    /// list is not empty afterwards, because both conditions are allocator invariants.
    /// <para>块无法被放弃掉、或之后块链表非空时抛出，两者都是分配器不变式。</para></exception>
    internal void Exit()
    {
        var status = FlushInternal(null, true);
        Ensure(status == ErofsPlannerStatus.Success, "Aborting must flush every remaining buffer block.");
        Ensure(ErofsBufferList.IsEmpty(_blockHead.Links), "Aborting must leave no buffer block behind.");
    }

    /// <summary>Flushes one head, mapping <c>-EBUSY</c> into a deferral when the flush is not aborting.
    /// <para>刷出一个头，并在非放弃刷出时把 <c>-EBUSY</c> 转成延后。</para></summary>
    /// <param name="head">Head to flush. <para>待刷出的头。</para></param>
    /// <param name="abort">Whether the image is being abandoned. <para>是否正在放弃镜像。</para></param>
    /// <param name="skip">Set when the head must survive this flush, which keeps its whole block pending.
    /// <para>该头必须跨过本次刷出时置位，从而让其整个块保持待定。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private static int FlushBuffer(ErofsBufferHead head, bool abort, ref bool skip)
    {
        if (ReferenceEquals(head.Operations, ErofsBufferOps.SkipWrite))
        {
            if (!abort)
            {
                skip = true;
                return ErofsPlannerStatus.Success;
            }
            head.Operations = ErofsBufferOps.DropDirectly;
        }

        var operations = head.Operations
            ?? throw new InvalidOperationException("A buffer head must carry a flush handler when it is flushed.");
        var ret = operations.Flush(head, abort);
        if (ret == ErofsPlannerStatus.DeviceBusy && !abort)
        {
            skip = true;
            return ErofsPlannerStatus.Success;
        }

        return ret;
    }

    /// <summary>Writes out blocks in allocation order, stopping before the requested one
    /// (<c>__erofs_bflush()</c>). <para>按分配顺序写出块，并在指定位块之前停止（<c>__erofs_bflush()</c>）。</para></summary>
    /// <param name="stop">Block to leave pending, or <see langword="null"/> to flush everything.
    /// <para>要保持待定的块；为 <see langword="null"/> 时刷出全部。</para></param>
    /// <param name="abort">Whether the image is being abandoned. <para>是否正在放弃镜像。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or a negative status.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或负状态。</para></returns>
    private int FlushInternal(ErofsBufferBlock? stop, bool abort)
    {
        var blockSize = _context.BlockSize;
        var block = NextBlock(_blockHead);
        while (!ReferenceEquals(block, _blockHead))
        {
            var following = NextBlock(block);
            if (ReferenceEquals(block, stop))
            {
                break;
            }

            // The end of the block is decided before its heads are flushed, so a head that balloons a later
            // block during its own flush cannot move this block's padding.
            // 块末尾在其各头刷出之前就已确定，因此刷出期间让后续块气球的头不会移动本块的填充位置。
            MapBlockInternal(block);
            var blockAddress = block.BlockAddress + _context.BlockRoundUp(block.Buffers.Offset);
            var skip = false;
            var head = ErofsBufferList.HeadOf(block.Buffers.Links.Next);
            while (!ReferenceEquals(head, block.Buffers))
            {
                var followingHead = ErofsBufferList.HeadOf(ErofsBufferList.Next(head.Links));
                var ret = FlushBuffer(head, abort, ref skip);
                if (ret < 0)
                {
                    return ret;
                }
                head = followingHead;
            }

            if (!skip)
            {
                var padding = blockSize - (int)(block.Buffers.Offset & (ulong)(blockSize - 1));
                if (padding != blockSize)
                {
                    var status = _context.Device?.Fallocate(
                        _context.Position(blockAddress) - (ulong)padding, padding, true)
                        ?? ErofsPlannerStatus.Success;
                    if (status < 0)
                    {
                        return status;
                    }
                }

                if (block.Type != ErofsBufferType.Data)
                {
                    _metadataBlockCount += block.Buffers.Nblocks;
                }
                FreeBlock(block);
            }

            block = following;
        }

        return ErofsPlannerStatus.Success;
    }

    /// <summary>Pins one unmapped block to the tail (<c>__erofs_mapbh()</c>).
    /// <para>把一个未映射块钉到尾部（<c>__erofs_mapbh()</c>）。</para></summary>
    /// <param name="block">Block to pin. <para>待钉住的块。</para></param>
    private void MapBlockInternal(ErofsBufferBlock block)
    {
        var blockAddress = _tailBlockAddress;
        if (block.BlockAddress == ErofsLayoutConstants.NullAddress)
        {
            block.BlockAddress = blockAddress;
            if (DataUnit > 1 && block.Type == ErofsBufferType.Data)
            {
                var previous = PreviousBlock(block);
                block.BlockAddress = ErofsPlannerMath.RoundUpMultiple(blockAddress, (ulong)DataUnit);
                if (!ReferenceEquals(previous, _blockHead)
                    && (previous.BlockAddress + previous.Buffers.Nblocks) >= blockAddress)
                {
                    Ensure((previous.BlockAddress + previous.Buffers.Nblocks) <= blockAddress,
                        "A data unit must not swallow an already allocated block.");
                    previous.Buffers.Nblocks = block.BlockAddress - previous.BlockAddress;
                }
            }

            _lastMappedBlock = block;
            UpdateWatermark(block, false);
        }

        blockAddress = block.BlockAddress + block.Buffers.Nblocks;
        if (blockAddress > _tailBlockAddress)
        {
            _tailBlockAddress = blockAddress;
        }
    }

    /// <summary>Frees a block that holds no buffer any more (<c>erofs_bfree()</c>).
    /// <para>释放不再持有任何缓冲的块（<c>erofs_bfree()</c>）。</para></summary>
    /// <param name="block">Block to free. <para>待释放的块。</para></param>
    private void FreeBlock(ErofsBufferBlock block)
    {
        Ensure(ErofsBufferList.IsEmpty(block.Buffers.Links), "A buffer block must be empty before it is freed.");
        if (ReferenceEquals(block, _lastMappedBlock))
        {
            _lastMappedBlock = PreviousBlock(block);
        }

        UpdateWatermark(block, true);
        ErofsBufferList.Delete(block.Links);
    }

    /// <summary>Moves a block to the bucket of its new occupied tail length, or out of every bucket
    /// (<c>erofs_update_bwatermeter()</c>). <para>把块移到其新占用尾部长度对应的桶，或移出所有桶
    /// （<c>erofs_update_bwatermeter()</c>）。</para></summary>
    /// <param name="block">Block whose occupancy changed. <para>占用发生变化的块。</para></param>
    /// <param name="free">Whether the block leaves the buckets entirely. <para>块是否完全离开水位桶。</para></param>
    private void UpdateWatermark(ErofsBufferBlock block, bool free)
    {
        var blockSize = _context.BlockSize;
        var mapped = block.BlockAddress != ErofsLayoutConstants.NullAddress;
        if (ReferenceEquals(block.Sibling.Next, block.Sibling.Prev))
        {
            // The bucket coordinate is looked up by the sentinel, which resolves it to the array and bucket index.
            // 桶坐标经哨兵查表得出，结果落到对应数组与下标。
            if (_bucketSlots.TryGetValue(block.Sibling.Next, out var slot))
            {
                var slotType = (ErofsBufferType)(slot / (2 * blockSize));
                var slotMapped = ((slot / blockSize) % 2) == 1;
                ClearBucketBit(slotType, slotMapped, slot % blockSize);
            }
            else if (!ReferenceEquals(block.Sibling.Next, block.Sibling))
            {
                throw new InvalidOperationException("A bucketed buffer block must link to a watermeter bucket.");
            }
        }

        ErofsBufferList.Delete(block.Sibling);
        if (free)
        {
            return;
        }

        var bucket = (int)(block.Buffers.Offset & (ulong)(blockSize - 1));
        ErofsBufferList.AddTail(block.Sibling, BucketHead(block.Type, mapped, bucket));
        SetBucketBit(block.Type, mapped, bucket);
    }

    /// <summary>Finds the block that wastes the least space for a request
    /// (<c>erofs_bfind_for_attach()</c>). <para>为请求找出浪费空间最少的块（<c>erofs_bfind_for_attach()</c>）。</para></summary>
    /// <param name="type">Placement kind of the request. <para>请求的放置种类。</para></param>
    /// <param name="size">Bytes the request needs. <para>请求所需的字节数。</para></param>
    /// <param name="inlineExt">Bytes of inline extension data that must stay in the same block.
    /// <para>必须留在同一块内的内联扩展数据字节。</para></param>
    /// <param name="alignSize">Alignment the request needs. <para>请求所需的对齐。</para></param>
    /// <param name="candidate">The chosen block, or <see langword="null"/> when a new block is needed.
    /// <para>选中的块；需要新建块时为 <see langword="null"/>。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>; the search itself does not fail.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；搜索本身不会失败。</para></returns>
    private int FindForAttach(ErofsBufferType type, ulong size, uint inlineExt, int alignSize,
        out ErofsBufferBlock? candidate)
    {
        var blockSize = _context.BlockSize;
        var blockMask = blockSize - 1;
        candidate = null;
        if (alignSize == blockSize)
        {
            // Requests aligned to a whole block always start a fresh block.
            // 按整块对齐的请求总是新起一个块。
            return ErofsPlannerStatus.Success;
        }

        var usedMax = 0;
        ErofsBufferBlock? best = null;
        var mapped = ErofsBufferAlignment.PlacementKindCount;
        var usedBase = ErofsPlannerMath.RoundDownMultiple(
            blockSize - (int)((size + inlineExt) & (ulong)blockMask), alignSize);
        var end = DataUnit > 1 ? (usedBase + alignSize) - 1 : blockSize;
        if (DataUnit <= 1 && size + inlineExt >= (ulong)blockSize)
        {
            // A request larger than a block cannot live in the mapped row.
            // 大于一个块的请求不可能待在已映射行里。
            --mapped;
        }

        var index = usedBase + blockSize;
        while (mapped != 0)
        {
            --mapped;
            while (FindNextBucket(type, mapped != 0, ref index, end))
            {
                var used = index & blockMask;
                var bucket = BucketHead(type, mapped != 0, used);
                Ensure(!ErofsBufferList.IsEmpty(bucket), "A watermeter bit must name a non-empty bucket.");
                var current = ErofsBufferList.BlockOf(bucket.Next);

                // The last mapped block is tried on its own after the row scan, so skip it here.
                // 最后一个已映射块在行扫描之后单独尝试，因此此处跳过它。
                if (mapped != 0 && NextBlock(current).BlockAddress == ErofsLayoutConstants.NullAddress)
                {
                    Ensure(ReferenceEquals(current, _lastMappedBlock),
                        "Only the last mapped block may directly precede the unmapped tail.");
                    // The sibling is compared against the bucket head because the next link can yield that head
                    // when the block is alone in its bucket; the identity is checked before recovering the block.
                    // sibling 与桶头比较，因为当块独占桶时下一链接会给出桶头；先比较身份再取回块。
                    var nextSibling = ErofsBufferList.Next(current.Sibling);
                    if (ReferenceEquals(nextSibling, bucket))
                    {
                        --index;
                        continue;
                    }
                    current = ErofsBufferList.BlockOf(nextSibling);
                }

                Ensure(current.Type == type, "A watermeter bucket must hold blocks of one placement kind.");
                Ensure((current.BlockAddress != ErofsLayoutConstants.NullAddress) == (mapped != 0),
                    "A watermeter row must agree with the block's mapped state.");
                Ensure(used == (int)(current.Buffers.Offset & (ulong)blockMask),
                    "A block must sit in the bucket of its occupied tail.");

                var ret = AttachInternal(current, null, size, alignSize, inlineExt, true);
                if (ret < 0)
                {
                    --index;
                    continue;
                }

                used = ret + (int)inlineExt;
                Ensure(used <= blockSize, "A dry run must report an occupancy inside one block.");
                if (used > usedMax)
                {
                    usedMax = used;
                    best = current;
                }
                break;
            }

            end = (usedBase + alignSize) - 1;
            index = usedBase + blockSize;

            var last = _lastMappedBlock;
            if (mapped != 0 && !ReferenceEquals(last, _blockHead) && last.Type == type)
            {
                var ret = AttachInternal(last, null, size, alignSize, inlineExt, true);
                if (ret >= 0)
                {
                    var used = ret + (int)inlineExt;
                    Ensure(used <= blockSize, "A dry run must report an occupancy inside one block.");
                    if (used > usedMax)
                    {
                        usedMax = used;
                        best = last;
                    }
                }
            }
        }

        candidate = best;
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Walks the bucket bitmaps downwards from a starting bucket (<c>__find_next_bucket()</c>).
    /// <para>从起始桶向下遍历桶位图（<c>__find_next_bucket()</c>）。</para></summary>
    /// <param name="type">Placement kind being scanned. <para>正在扫描的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is scanned. <para>是否扫描已映射行。</para></param>
    /// <param name="index">Cursor to advance; updated to the bucket found.
    /// <para>待推进的游标；更新为找到的桶。</para></param>
    /// <param name="end">Lowest bucket the search may report. <para>搜索可报告的最小桶。</para></param>
    /// <returns><see langword="true"/> when another occupied bucket exists at or above
    /// <paramref name="end"/>. <para>在 <paramref name="end"/> 及以上仍存在已占用桶时为 <see langword="true"/>。</para></returns>
    private bool FindNextBucket(ErofsBufferType type, bool mapped, ref int index, int end)
    {
        var blockSize = _context.BlockSize;
        var blockMask = blockSize - 1;
        var low = index;
        if (low <= end)
        {
            Ensure(low == end, "A bucket scan must start above its end.");
            return false;
        }

        low = blockMask - (low & blockMask);
        var high = blockMask - (end & blockMask);
        if (low >= high)
        {
            low = FindNextBucketBit(type, mapped, blockSize, low);
            if (low < blockSize)
            {
                index = ErofsPlannerMath.RoundDownPowerOfTwo(index, blockSize) + blockMask - low;
                return true;
            }
            low = 0;
            index -= blockSize;
        }

        low = FindNextBucketBit(type, mapped, high, low);
        if (low >= high)
        {
            return false;
        }

        index = ErofsPlannerMath.RoundDownPowerOfTwo(index, blockSize) + blockMask - low;
        return true;
    }

    /// <summary>Returns the first set bucket bit at or after a position
    /// (<c>erofs_find_next_bit()</c>). <para>返回该位置及之后第一个置位的桶位（<c>erofs_find_next_bit()</c>）。</para></summary>
    /// <param name="type">Placement kind whose row is scanned. <para>被扫描行所属的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is scanned. <para>是否扫描已映射行。</para></param>
    /// <param name="bitCount">Exclusive upper bound of the scan. <para>扫描的上界（不含）。</para></param>
    /// <param name="start">First bit to consider. <para>首个纳入考虑的位。</para></param>
    /// <returns>The bit index, or <paramref name="bitCount"/> when no bit is set.
    /// <para>位下标；没有置位时为 <paramref name="bitCount"/>。</para></returns>
    private int FindNextBucketBit(ErofsBufferType type, bool mapped, int bitCount, int start)
    {
        if (start >= bitCount)
        {
            return bitCount;
        }

        var rowBase = RowWordBase(type, mapped);
        var word = _bucketMap[rowBase + (start / BitsPerLong)];
        word &= ulong.MaxValue << (start % BitsPerLong);
        var index = (start / BitsPerLong) * BitsPerLong;
        while (word == 0)
        {
            index += BitsPerLong;
            if (index >= bitCount)
            {
                return bitCount;
            }
            word = _bucketMap[rowBase + (index / BitsPerLong)];
        }

        var first = index + BitOperations.TrailingZeroCount(word);
        return first < bitCount ? first : bitCount;
    }

    /// <summary>Marks a bucket occupied in the bitmap (<c>erofs_set_bbktmap()</c>).
    /// <para>在位图中把某个桶标记为已占用（<c>erofs_set_bbktmap()</c>）。</para></summary>
    /// <param name="type">Placement kind of the row. <para>该行的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is updated. <para>是否更新已映射行。</para></param>
    /// <param name="bucket">Bucket index to mark. <para>待标记的桶下标。</para></param>
    private void SetBucketBit(ErofsBufferType type, bool mapped, int bucket)
    {
        var bit = _context.BlockSize - (bucket + 1);
        Ensure(bit >= 0, "A watermeter bucket index must stay inside one block.");
        _bucketMap[RowWordBase(type, mapped) + (bit / BitsPerLong)] |= 1UL << (bit % BitsPerLong);
    }

    /// <summary>Clears a bucket in the bitmap (<c>erofs_clear_bbktmap()</c>).
    /// <para>在位图中清除某个桶（<c>erofs_clear_bbktmap()</c>）。</para></summary>
    /// <param name="type">Placement kind of the row. <para>该行的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is updated. <para>是否更新已映射行。</para></param>
    /// <param name="bucket">Bucket index to clear. <para>待清除的桶下标。</para></param>
    private void ClearBucketBit(ErofsBufferType type, bool mapped, int bucket)
    {
        var bit = _context.BlockSize - (bucket + 1);
        Ensure(bit >= 0, "A watermeter bucket index must stay inside one block.");
        _bucketMap[RowWordBase(type, mapped) + (bit / BitsPerLong)] &= ~(1UL << (bit % BitsPerLong));
    }

    /// <summary>Appends a request to a block, either for real or as a dry run (<c>__erofs_battach()</c>).
    /// <para>把请求追加到某个块，实际追加或仅试算（<c>__erofs_battach()</c>）。</para></summary>
    /// <param name="block">Block receiving the request. <para>接收请求的块。</para></param>
    /// <param name="head">Head to attach, or <see langword="null"/> when only the block grows.
    /// <para>待附着的头；仅让块生长时为 <see langword="null"/>。</para></param>
    /// <param name="increment">Bytes the request occupies. <para>请求占用的字节数。</para></param>
    /// <param name="alignSize">Alignment the request needs. <para>请求所需的对齐。</para></param>
    /// <param name="inlineExt">Bytes of inline extension data that must stay in the same block.
    /// <para>必须留在同一块内的内联扩展数据字节。</para></param>
    /// <param name="dryRun">Whether the block must stay untouched. <para>是否必须不改动该块。</para></param>
    /// <returns>The occupied byte count including padding, or a negative status when the request does not fit.
    /// <para>包含填充的已占用字节数；请求放不下时为负状态。</para></returns>
    private int AttachInternal(ErofsBufferBlock block, ErofsBufferHead? head, ulong increment, int alignSize,
        uint inlineExt, bool dryRun)
    {
        var blockMask = (ulong)(_context.BlockSize - 1);
        var blockOffset = block.Buffers.Offset;
        var alignedOffset = ErofsPlannerMath.RoundUpPowerOfTwo(blockOffset, (ulong)alignSize);
        var tailUpdate = false;
        var blockAddress = 0UL;

        Ensure(alignSize > 0 && (alignSize & (alignSize - 1)) == 0, "A buffer alignment must be a power of two.");
        // Inline data must never span block boundaries, so a reader can always reach it with one block read.
        // 内联数据绝不能跨越块边界，这样读取方总能用一次块读取得它。
        if ((_context.BlockOffset(alignedOffset + increment + blockMask) + inlineExt) > blockMask)
        {
            return ErofsPlannerStatus.NoSpace;
        }

        var outOfBounds = ErofsPlannerMath.CompareSign(
            alignedOffset + increment + inlineExt, block.Buffers.Nblocks << _context.BlockBits);
        if (outOfBounds >= 0)
        {
            if (outOfBounds != 0 && NextBlock(block).BlockAddress != ErofsLayoutConstants.NullAddress)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            blockAddress = block.BlockAddress;
            if (blockAddress != ErofsLayoutConstants.NullAddress)
            {
                tailUpdate = _tailBlockAddress == (blockAddress + block.Buffers.Nblocks);
                if (outOfBounds != 0 && !tailUpdate)
                {
                    return ErofsPlannerStatus.InvalidArgument;
                }
            }
        }

        if (!dryRun)
        {
            if (head is not null)
            {
                head.Offset = alignedOffset;
                head.Block = block;
                ErofsBufferList.AddTail(head.Links, block.Buffers.Links);
            }

            blockOffset = alignedOffset + increment;
            block.Buffers.Offset = blockOffset;
            block.Buffers.Nblocks = Math.Max(block.Buffers.Nblocks, _context.BlockRoundUp(blockOffset));
            if (tailUpdate)
            {
                _tailBlockAddress = blockAddress + block.Buffers.Nblocks;
            }
            UpdateWatermark(block, false);
        }

        return (int)(((alignedOffset + increment + blockMask) & blockMask) + 1);
    }

    /// <summary>Bucket list holding blocks whose occupied tail length equals an index.
    /// <para>存放已占用尾部长度等于某下标的块的水位桶链表。</para></summary>
    /// <param name="type">Placement kind of the row. <para>该行的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is addressed. <para>是否访问已映射行。</para></param>
    /// <param name="bucket">Bucket index inside the row. <para>行内的桶下标。</para></param>
    /// <returns>The bucket's list head. <para>该桶的链表头。</para></returns>
    private ErofsListNode BucketHead(ErofsBufferType type, bool mapped, int bucket)
        => _watermeter[((((int)type * 2) + (mapped ? 1 : 0)) * _context.BlockSize) + bucket];

    /// <summary>First bitmap word of a row. <para>某一行的首个位图字。</para></summary>
    /// <param name="type">Placement kind of the row. <para>该行的放置种类。</para></param>
    /// <param name="mapped">Whether the mapped row is addressed. <para>是否访问已映射行。</para></param>
    /// <returns>The word index where the row's bits start. <para>该行位起始的字下标。</para></returns>
    private int RowWordBase(ErofsBufferType type, bool mapped)
        => ((((int)type * 2) + (mapped ? 1 : 0)) * _context.BlockSize) / BitsPerLong;

    /// <summary>Returns the block after a given one in allocation order.
    /// <para>返回分配顺序中给定块之后的块。</para></summary>
    /// <param name="block">Reference block. <para>参照块。</para></param>
    /// <returns>The following block, or the list sentinel at the end.
    /// <para>后继块；到末尾时为链表哨兵。</para></returns>
    private ErofsBufferBlock NextBlock(ErofsBufferBlock block)
        => ErofsBufferList.BlockOf(ErofsBufferList.Next(block.Links));

    /// <summary>Returns the block before a given one in allocation order.
    /// <para>返回分配顺序中给定块之前的块。</para></summary>
    /// <param name="block">Reference block. <para>参照块。</para></param>
    /// <returns>The preceding block, or the list sentinel at the start.
    /// <para>前驱块；到起始时为链表哨兵。</para></returns>
    private ErofsBufferBlock PreviousBlock(ErofsBufferBlock block)
        => ErofsBufferList.BlockOf(ErofsBufferList.Previous(block.Links));

    /// <summary>Rejects a kind that is not a placement kind (<c>DBG_BUGON(type &lt; 0 || type &gt; META)</c>).
    /// <para>拒绝不是放置种类的种类（<c>DBG_BUGON(type &lt; 0 || type &gt; META)</c>）。</para></summary>
    /// <param name="type">Resolved placement kind. <para>已解析的放置种类。</para></param>
    /// <exception cref="InvalidOperationException">Thrown for a kind other than data or metadata.
    /// <para>种类不是数据或元数据时抛出。</para></exception>
    private static void EnsurePlacementType(ErofsBufferType type)
    {
        if (type != ErofsBufferType.Data && type != ErofsBufferType.Meta)
        {
            throw new InvalidOperationException("A buffer block must be bucketed as data or metadata.");
        }
    }

    /// <summary>Fails loudly on a broken allocator invariant.
    /// <para>在分配器不变式被破坏时显式失败。</para></summary>
    /// <param name="condition">Invariant that must hold. <para>必须成立的不变式。</para></param>
    /// <param name="message">English diagnostic naming the invariant.
    /// <para>说明该不变式的英文诊断。</para></param>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="condition"/> is false.
    /// <para><paramref name="condition"/> 为假时抛出。</para></exception>
    private static void Ensure(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}