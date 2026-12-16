using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Allocates inode records. One call decides, together and in this order: the record width, the buffer head
/// that reserves the record (and therefore the nid), the optional inline tail attached behind it, and the
/// inode serial number taken from the shared counter.
/// <para>分配 inode 记录。一次调用按下列顺序同时决定：记录宽度、预留记录（从而决定 nid）的缓冲头、
/// 附在其后的可选内联尾部，以及取自共享计数器的 inode 序号。</para>
/// </summary>
/// <remarks>
/// <para>The nid is not computed here: the nid allocator derives it when a dentry first needs it; because that
/// lookup maps the record's block, the moment it happens also affects later block placement. The record head
/// fixes the position, and nothing may move the record afterwards.</para>
/// <para>nid 不在此计算：由 nid 分配器在目录项首次需要时得出；由于该查找会映射记录所在的块，
/// 查找发生的时刻同样影响后续块放置。记录头固定了位置，此后记录不可移动。</para>
/// </remarks>
internal static class ErofsInodeRecordAllocator
{
    /// <summary>Reserves a tail block for inline data that did not fit beside the record
    /// (<c>erofs_prepare_tail_block()</c>). <para>为放不进记录旁的内联数据预留尾部块
    /// （<c>erofs_prepare_tail_block()</c>）。</para></summary>
    /// <param name="context">Planning state owning the manager. <para>持有管理器的规划状态。</para></param>
    /// <param name="inode">Record state whose data head or lazy flag is updated.
    /// <para>其数据头或延迟标志被更新的记录状态。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.InputOutput"/> when
    /// the pending data block cannot grow by exactly one block.
    /// <para><see cref="ErofsPlannerStatus.Success"/>，或待定数据块未能恰好长出一个块时的
    /// <see cref="ErofsPlannerStatus.InputOutput"/>。</para></returns>
    internal static int PrepareTailBlock(ErofsPlanContext context, ErofsInodeRecordState inode)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        if (inode.InlineSize == 0)
        {
            return ErofsPlannerStatus.Success;
        }

        var dataHead = inode.DataHead;
        if (dataHead is not null)
        {
            var manager = context.Manager
                ?? throw new InvalidOperationException("A tail block can only be reserved while a buffer manager owns the image.");
            var ballooned = manager.Balloon(dataHead, (ulong)context.BlockSize);
            if (ballooned != context.BlockSize)
            {
                // The block must be able to grow by exactly one block.
                // 该块必须能恰好长出一个块。
                return ErofsPlannerStatus.InputOutput;
            }
        }
        else
        {
            inode.LazyTailBlock = true;
        }

        if (inode.IsCompressed)
        {
            inode.Blocks += 1;
        }
        return ErofsPlannerStatus.Success;
    }
    /// <summary>Decides the record width and stores it into the state
    /// (<c>erofs_should_use_inode_extended()</c> plus the width assignment <c>erofs_mkfs_handle_inode()</c> does).
    /// <para>决定记录宽度并写入状态（<c>erofs_should_use_inode_extended()</c> 加上
    /// <c>erofs_mkfs_handle_inode()</c> 所做的宽度赋值）。</para></summary>
    /// <param name="context">Planning state supplying the 48-bit flag and the epoch.
    /// <para>提供 48 位标志与 epoch 的规划状态。</para></param>
    /// <param name="inode">Record state receiving <see cref="ErofsInodeRecordState.InodeIsize"/>.
    /// <para>接收 <see cref="ErofsInodeRecordState.InodeIsize"/> 的记录状态。</para></param>
    /// <param name="limits">Attributes that decide the width; its mtime may be clamped.
    /// <para>决定宽度的属性；其 mtime 可能被钳位。</para></param>
    /// <param name="forceExtended"><c>EROFS_FORCE_INODE_EXTENDED</c> requested.
    /// <para>请求了 <c>EROFS_FORCE_INODE_EXTENDED</c>。</para></param>
    /// <param name="forceCompact"><c>EROFS_FORCE_INODE_COMPACT</c> requested.
    /// <para>请求了 <c>EROFS_FORCE_INODE_COMPACT</c>。</para></param>
    /// <param name="isPackedInode">Whether the inode lives in the shared packed inode, which never widens.
    /// <para>该 inode 是否位于共享 packed inode（永不拓宽）。</para></param>
    /// <param name="isSpecialIdentifier">Whether the source path is a special identifier such as
    /// <c>&lt;NOROOT&gt;</c>, which keeps the compact form. <para>源路径是否为 <c>&lt;NOROOT&gt;</c> 一类特殊标识，
    /// 这类 inode 保持紧凑形。</para></param>
    /// <param name="ignoreMtime">Whether a differing mtime is clamped to the epoch instead of widening the
    /// record (<c>params-&gt;ignore_mtime</c>). <para>mtime 不同时是钳到 epoch 而不是拓宽记录
    /// （<c>params-&gt;ignore_mtime</c>）。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or <see cref="ErofsPlannerStatus.InvalidArgument"/> when
    /// the extended form is required while the compact form is forced.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；在强制紧凑形却需要扩展形时为
    /// <see cref="ErofsPlannerStatus.InvalidArgument"/>。</para></returns>
    internal static int ResolveRecordWidth(ErofsPlanContext context, ErofsInodeRecordState inode,
        ErofsInodeRecordLimits limits, bool forceExtended, bool forceCompact, bool isPackedInode,
        bool isSpecialIdentifier, bool ignoreMtime)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(limits);
        var mtimeDiffers = !isSpecialIdentifier && !context.Has48Bit && limits.Mtime != (long)context.Epoch;
        var extended = forceExtended
            || limits.Size > uint.MaxValue
            || limits.Uid > ushort.MaxValue
            || limits.Gid > ushort.MaxValue
            || limits.Nlink > ushort.MaxValue
            || (!isPackedInode && mtimeDiffers);
        if (extended && !isPackedInode && mtimeDiffers)
        {
            if (ignoreMtime)
            {
                // The width decision clamps the timestamp to the epoch instead of widening the record.
                // 宽度判定改为把时间戳钳到 epoch，而不是拓宽记录。
                limits.Mtime = (long)context.Epoch;
                extended = forceExtended
                    || limits.Size > uint.MaxValue
                    || limits.Uid > ushort.MaxValue
                    || limits.Gid > ushort.MaxValue
                    || limits.Nlink > ushort.MaxValue;
            }
        }

        if (extended && forceCompact)
        {
            return ErofsPlannerStatus.NotSupported;
        }

        inode.InodeIsize = extended ? 64 : ErofsLayoutConstants.CompactInodeSize;
        return ErofsPlannerStatus.Success;
    }
    /// <summary>Allocates the record with its optional inline tail and takes the inode serial number
    /// (<c>erofs_prepare_inode_buffer()</c>). <para>分配记录及其可选内联尾部并取得 inode 序号
    /// （<c>erofs_prepare_inode_buffer()</c>）。</para></summary>
    /// <param name="context">Planning state owning the manager and the serial counter.
    /// <para>持有管理器与序号计数器的规划状态。</para></param>
    /// <param name="inode">Record state updated with the head, inline head, layout, nid and serial.
    /// <para>被写入缓冲头、内联头、布局、nid 与序号的记录状态。</para></param>
    /// <param name="recordWriter">Flush handler that writes the record, installed on the new head.
    /// <para>写出记录的刷出处理器，安装到新的头上。</para></param>
    /// <param name="isSpecialIdentifier">Whether the source path is a special identifier, which keeps the
    /// record out of the metadata box. <para>源路径是否为特殊标识，这类 inode 的记录不进入元数据盒。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the negative status that stopped the allocation.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或使分配中止的负状态。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when the record was already allocated or no manager
    /// owns the image. <para>记录已分配或没有管理器拥有镜像时抛出。</para></exception>
    internal static int PrepareInodeBuffer(ErofsPlanContext context, ErofsInodeRecordState inode,
        ErofsBufferOps recordWriter, bool isSpecialIdentifier)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inode);
        ArgumentNullException.ThrowIfNull(recordWriter);
        var manager = context.Manager
            ?? throw new InvalidOperationException("An inode record can only be reserved while a buffer manager owns the image.");
        if (inode.Head is not null || inode.InlineHead is not null)
        {
            throw new InvalidOperationException("An inode record must be reserved exactly once.");
        }

        var inodesize = inode.InodeIsize + inode.XattrIsize;
        if (inode.ExtentIsize != 0)
        {
            inodesize = (int)ErofsPlannerMath.RoundUpMultiple((ulong)inodesize, 8) + inode.ExtentIsize;
        }

        // A record enters the metadata box whenever the box exists, mirroring sbi->mxgr feeding
        // erofs_metadata_bmgr(); a special identifier is never moved there.
        // 只要元数据盒存在，记录就进入元数据盒，对应 sbi->mxgr 决定 erofs_metadata_bmgr() 的用法；
        // 特殊标识永不被移入其中。
        if (context.HasMetadataBox && !isSpecialIdentifier)
        {
            inode.InMetabox = true;
        }

        // Decide whether the record may carry its tail inline at all.
        // 决定记录是否可以携带内联尾部。
        var tryInline = inode.Layout != ErofsDataLayout.Flat
            && inode.Layout != ErofsDataLayout.ChunkBased;
        if (tryInline && !inode.IsCompressed)
        {
            if (inode.NoDataInline && !inode.IsDirectory)
            {
                inode.Layout = ErofsDataLayout.Flat;
                tryInline = false;
            }
            else if (inode.InlineSize == 0)
            {
                // Block-aligned payloads are plain even though the inline attempt would succeed.
                // 块对齐的负载使用平坦布局，尽管内联尝试本会成功。
                inode.Layout = ErofsDataLayout.Flat;
            }
        }

        ErofsBufferHead? head;
        if (tryInline)
        {
            head = manager.Allocate(ErofsBufferType.Inode, (ulong)inodesize, (uint)inode.InlineSize, out var status);
            if (status == ErofsPlannerStatus.NoSpace)
            {
                // No block can hold record plus tail: give up inlining and reserve a separate tail block.
                // 没有块能同时容纳记录与尾部：放弃内联，另预留一个尾部块。
                if (!inode.IsCompressed)
                {
                    inode.Layout = ErofsDataLayout.Flat;
                }
                var tailStatus = PrepareTailBlock(context, inode);
                if (tailStatus < 0)
                {
                    return tailStatus;
                }
                head = manager.Allocate(ErofsBufferType.Inode, (ulong)inodesize, 0, out status);
                if (head is null)
                {
                    return status;
                }
            }
            else if (head is null)
            {
                return status;
            }
            else if (inode.InlineSize != 0)
            {
                if (!inode.IsCompressed)
                {
                    inode.Layout = ErofsDataLayout.Inline;
                }

                var inlineHead = manager.Attach(
                    head, ErofsBufferType.Meta, (uint)inode.InlineSize, out var attachStatus);
                if (inlineHead is null)
                {
                    return attachStatus;
                }
                inlineHead.Operations = ErofsBufferOps.SkipWrite;
                inode.InlineHead = inlineHead;
            }
        }
        else
        {
            var tailStatus = PrepareTailBlock(context, inode);
            if (tailStatus < 0)
            {
                return tailStatus;
            }
            head = manager.Allocate(ErofsBufferType.Inode, (ulong)inodesize, 0, out var status);
            if (head is null)
            {
                return status;
            }
        }

        head.FsPrivate = inode.Owner ?? inode;
        head.Operations = recordWriter;
        inode.Head = head;
        // The serial number is taken here, at the moment the record is reserved; the same call also fixes
        // the position the nid is later derived from.
        // 序号在此取得，与预留记录同一时刻发生；同一次调用也固定了稍后推导 nid 的位置。
        inode.InodeNumber = ++context.InodeSerial;
        return ErofsPlannerStatus.Success;
    }
}