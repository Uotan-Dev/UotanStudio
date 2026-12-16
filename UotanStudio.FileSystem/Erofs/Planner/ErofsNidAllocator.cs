namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Derives nids from buffer-head positions. A nid is never allocated from a counter: it falls out of where the
/// inode record was attached inside the metadata area, which is why the allocator order decides every nid and
/// therefore every directory entry the image contains.
/// <para>由缓冲头位置推导 nid。nid 从不来自计数器：它由 inode 记录被附着在元数据区内的位置决定，
/// 因此分配顺序决定了每个 nid，也决定了镜像包含的每个目录项。</para>
/// </summary>
internal static class ErofsNidAllocator
{
    /// <summary>Assigns the nid of one inode from its attached buffer head.
    /// <para>由已附着的缓冲头为某个 inode 分配 nid（<c>erofs_lookupnid()</c>）。</para></summary>
    /// <param name="context">Planning state holding the metadata base and the manager.
    /// <para>持有元数据基准与管理器的规划状态。</para></param>
    /// <param name="inodeHead">Head reserving the inode record, or <see langword="null"/> when the inode has no
    /// record of its own. <para>预留 inode 记录的缓冲头；inode 没有自己的记录时为 <see langword="null"/>。</para></param>
    /// <param name="assignedNid">The nid already stored for the inode, or
    /// <see cref="ErofsLayoutConstants.UnallocatedNid"/> to derive one now; the value lives in
    /// <c>inode-&gt;nid</c>. <para>该 inode 已保存的 nid，或
    /// <see cref="ErofsLayoutConstants.UnallocatedNid"/> 表示现在推导；该值保存在 <c>inode-&gt;nid</c>。</para></param>
    /// <param name="inMetabox">Whether the record lives in the metadata box, which makes its nid relative to
    /// the box and sets the metabox bit. <para>记录是否位于元数据盒；位于其中时 nid 相对该盒并置上元数据盒位。</para></param>
    /// <param name="isRoot">Whether the inode is the root directory, which clamps a non-48-bit root nid to the
    /// already decided one. <para>该 inode 是否为根目录；是时对非 48 位布局把根 nid 钳到已决定的值。</para></param>
    /// <returns>The nid to store, possibly the argument unchanged.
    /// <para>应保存的 nid，可能原样返回参数。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when a nid must be derived without a manager, when the
    /// inode sits before the metadata area without a metadata box, or when a metadata-box root appears in a
    /// non-48-bit image. <para>无管理器却需推导 nid、inode 落在元数据区之前且没有元数据盒、或元数据盒根
    /// 出现在非 48 位镜像中时抛出。</para></exception>
    internal static ulong LookupNid(ErofsPlanContext context, ErofsBufferHead? inodeHead, ulong assignedNid,
        bool inMetabox, bool isRoot)
    {
        ArgumentNullException.ThrowIfNull(context);
        var nid = assignedNid;
        if (inodeHead is not null && nid == ErofsLayoutConstants.UnallocatedNid)
        {
            var manager = context.Manager
                ?? throw new InvalidOperationException("A nid can only be derived while a buffer manager owns the image.");
            manager.MapBlock(inodeHead.Block);
            var offset = manager.Tell(inodeHead, false);
            var metaOffset = 0L;
            if (!inMetabox)
            {
                // The metadata base is erofs_pos(sbi, meta_blkaddr) with a signed meta_blkaddr, so the
                // not-yet-decided value -1 lands one block before the image start.
                // 元数据基准以带符号的 meta_blkaddr 经 erofs_pos(sbi, meta_blkaddr) 计算，因此尚未决定的值 -1
                // 落在镜像起点前一个块的位置。
                metaOffset = (long)context.Position(unchecked((ulong)(long)context.MetaBlockAddress));
                // The comparison is signed, and the guard belongs to the metadata zone (m2gr), not the metadata
                // box: the invariant is off >= meta_offset unless m2gr is set. With meta_blkaddr still at -1 a
                // zone-backed build legitimately places records at small offsets, so an unsigned compare against the
                // sign-extended value would reject every such record.
                // 比较是有符号的，且守卫属于元数据区（m2gr）而非元数据盒：该不变式是 off &gt;= meta_offset，
                // 除非置起了 m2gr。meta_blkaddr 仍为 -1 时，带元数据区的构建本来就会把记录放在小偏移上，
                // 若把该值符号扩展后按无符号比较，会把这些记录全部误判为越界。
                if ((long)offset < metaOffset && !context.HasMetazone)
                {
                    throw new InvalidOperationException(
                        "An inode outside the metadata box must not precede the metadata area.");
                }
            }

            nid = ((offset - (ulong)metaOffset) >> ErofsLayoutConstants.SlotBits) | MetaboxBit(inMetabox);
        }

        if (!isRoot)
        {
            return nid;
        }

        if (inMetabox)
        {
            if (!context.Has48Bit)
            {
                throw new InvalidOperationException(
                    "A metadata-box root nid requires the 48-bit layout.");
            }
        }
        else if (!context.Has48Bit && nid > ErofsLayoutConstants.MaxCompactRootNid)
        {
            // A 16-bit rootnid field cannot address this record, so the image keeps the nid it already
            // published for the root. 16 位 rootnid 字段无法寻址该记录，因此镜像沿用已公布给根目录的
            // nid（<c>sbi-&gt;root_nid</c>）。
            return context.RootNid;
        }

        return nid;
    }

    /// <summary>
    /// Fixes the metadata base from the root inode's position and returns the root nid
    /// (<c>erofs_fixup_meta_blkaddr()</c>). When the root record would need a nid above 16 bits the metadata
    /// area is moved forward so the root nid stays addressable; a metadata-box root instead promotes the image
    /// to the 48-bit layout.
    /// <para>按根 inode 的位置确定元数据基准并返回根 nid（<c>erofs_fixup_meta_blkaddr()</c>）。当根记录需要
    /// 超过 16 位的 nid 时，元数据区被前移以保持根 nid 可寻址；元数据盒中的根则改为把镜像提升为 48 位布局。</para>
    /// </summary>
    /// <param name="context">Planning state whose <see cref="ErofsPlanContext.MetaBlockAddress"/> may be set.
    /// <para>其 <see cref="ErofsPlanContext.MetaBlockAddress"/> 可能被写入的规划状态。</para></param>
    /// <param name="rootHead">Head reserving the root inode record. <para>预留根 inode 记录的缓冲头。</para></param>
    /// <param name="inMetabox">Whether the root record lives in the metadata box.
    /// <para>根记录是否位于元数据盒。</para></param>
    /// <returns>The nid of the root directory. <para>根目录的 nid。</para></returns>
    /// <exception cref="InvalidOperationException">Thrown when no manager owns the image, or when a root that
    /// landed at offset 0 does not match the metadata-box configuration asserted there.
    /// <para>没有管理器拥有镜像，或落在偏移 0 的根与该处断言的元数据盒状态不符时抛出。</para></exception>
    internal static ulong FixUpMetaBlockAddress(ErofsPlanContext context, ErofsBufferHead rootHead, bool inMetabox)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rootHead);
        var manager = context.Manager
            ?? throw new InvalidOperationException("The metadata base can only be fixed while a buffer manager owns the image.");
        var blockSize = (ulong)context.BlockSize;
        var rootNidMaxOffset = ErofsLayoutConstants.MaxCompactRootNid << ErofsLayoutConstants.SlotBits;
        var metaOffset = 0L;

        manager.MapBlock(rootHead.Block);
        var offset = manager.Tell(rootHead, false);
        if (!inMetabox)
        {
            if (offset == 0)
            {
                if (context.HasMetadataBox || context.MetaBlockAddress != -1)
                {
                    throw new InvalidOperationException(
                        "A root record at offset 0 contradicts the metadata-box state asserted here.");
                }
                // NID 0 stays free, so a root at offset 0 moves the base one block before the image start.
                // NID 0 保持空闲，因此偏移 0 的根把基准挪到镜像起点前一个块。
                metaOffset = -(long)blockSize;
            }
            else if (offset > rootNidMaxOffset)
            {
                metaOffset = (long)ErofsPlannerMath.RoundUpMultiple(offset - rootNidMaxOffset, blockSize);
                context.MetaBlockAddress = unchecked((int)context.BlockNumber((ulong)metaOffset));
            }
        }
        else if (!context.Has48Bit)
        {
            context.PromoteTo48Bit();
        }

        return ((offset - (ulong)metaOffset) >> ErofsLayoutConstants.SlotBits) | MetaboxBit(inMetabox);
    }

    /// <summary>Byte position of a nid's inode slot (<c>erofs_iloc()</c> arithmetic on the metadata base).
    /// <para>nid 所在 inode 槽的字节位置（以元数据基准计算的 <c>erofs_iloc()</c>）。</para></summary>
    /// <param name="context">Planning state holding the metadata base.
    /// <para>持有元数据基准的规划状态。</para></param>
    /// <param name="nid">Nid to locate; the metadata-box bit is masked off.
    /// <para>待定位的 nid；元数据盒位被屏蔽掉。</para></param>
    /// <returns>The absolute byte position of the record.
    /// <para>该记录的绝对字节位置。</para></returns>
    internal static ulong GetSlotPosition(ErofsPlanContext context, ulong nid)
    {
        ArgumentNullException.ThrowIfNull(context);
        var metaBase = unchecked((ulong)(long)context.MetaBlockAddress);
        return context.Position(metaBase)
            + ((nid & ErofsLayoutConstants.NidMask) << ErofsLayoutConstants.SlotBits);
    }

    /// <summary>Builds the nid value that carries the metadata-box flag.
    /// <para>构造携带元数据盒标志的 nid 值。</para></summary>
    /// <param name="inMetabox">Whether the record lives in the metadata box.
    /// <para>记录是否位于元数据盒。</para></param>
    /// <returns>The flag value, either <c>0</c> or <c>1 &lt;&lt; 63</c>.
    /// <para>标志值，为 <c>0</c> 或 <c>1 &lt;&lt; 63</c>。</para></returns>
    private static ulong MetaboxBit(bool inMetabox)
        => inMetabox ? 1UL << ErofsLayoutConstants.NidMetaboxBit : 0UL;
}