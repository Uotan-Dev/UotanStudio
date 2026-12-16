namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One buffer block: a run of contiguous blocks holding buffers of a single placement kind
/// (<c>struct erofs_buffer_block</c>). Blocks are linked in allocation order through <see cref="Links"/> and
/// bucketed by occupied tail length through <see cref="Sibling"/>; <see cref="BlockAddress"/> stays
/// <see cref="ErofsLayoutConstants.NullAddress"/> until <see cref="ErofsBufferManager.MapBlock"/> pins the block
/// to the image.
/// <para>一个缓冲块：一段连续块，存放同一放置种类的缓冲（<c>struct erofs_buffer_block</c>）。块经
/// <see cref="Links"/> 按分配顺序串联，并经 <see cref="Sibling"/> 按已占用尾部长度分桶；
/// <see cref="BlockAddress"/> 在 <see cref="ErofsBufferManager.MapBlock"/> 把块钉到镜像之前保持
/// <see cref="ErofsLayoutConstants.NullAddress"/>。</para>
/// </summary>
internal sealed class ErofsBufferBlock
{
    /// <summary>Creates an unmapped block of one placement kind, mirroring the initialisation
    /// <c>erofs_balloc()</c> performs on a fresh <c>erofs_buffer_block</c>: zero length, null address, empty
    /// content list and a self-linked sibling entry.
    /// <para>创建一个尚未映射的块，对应 <c>erofs_balloc()</c> 对新建 <c>erofs_buffer_block</c> 的初始化：
    /// 长度为零、地址为空、内容链表为空、兄弟节点自指。</para>
    /// </summary>
    /// <param name="type">Placement kind the block holds, <see cref="ErofsBufferType.Data"/> or
    /// <see cref="ErofsBufferType.Meta"/>. <para>块所持有的放置种类，<see cref="ErofsBufferType.Data"/> 或
    /// <see cref="ErofsBufferType.Meta"/>。</para></param>
    /// <param name="manager">Manager that owns the block; stored in <see cref="ErofsBufferHead.FsPrivate"/> of
    /// the block's own header (<c>bb-&gt;buffers.fsprivate</c>).
    /// <para>拥有该块的管理器；存进块自身头的 <see cref="ErofsBufferHead.FsPrivate"/>
    /// （<c>bb-&gt;buffers.fsprivate</c>）。</para></param>
    internal ErofsBufferBlock(ErofsBufferType type, ErofsBufferManager manager)
    {
        Type = type;
        Links.Container = this;
        Sibling.Container = this;
        Buffers.FsPrivate = manager;
    }

    /// <summary>Node in the manager's allocation-order list of blocks (<c>erofs_buffer_block.list</c>).
    /// <para>管理器按分配顺序排列的块链表中的节点（<c>erofs_buffer_block.list</c>）。</para></summary>
    internal ErofsListNode Links { get; } = new();

    /// <summary>Node in the watermeter bucket of its occupied tail length
    /// (<c>erofs_buffer_block.sibling</c>); self-linked while the block is not bucketed.
    /// <para>按已占用尾部长度所在水位桶中的节点（<c>erofs_buffer_block.sibling</c>）；未分桶时自指。</para></summary>
    internal ErofsListNode Sibling { get; } = new();

    /// <summary>First block address of the run, or <see cref="ErofsLayoutConstants.NullAddress"/> while the
    /// block is still unmapped (<c>erofs_buffer_block.blkaddr</c>).
    /// <para>该段的首个块地址；块尚未映射时为 <see cref="ErofsLayoutConstants.NullAddress"/>
    /// （<c>erofs_buffer_block.blkaddr</c>）。</para></summary>
    internal ulong BlockAddress { get; set; } = ErofsLayoutConstants.NullAddress;

    /// <summary>Placement kind the block holds (<c>erofs_buffer_block.type</c>), already collapsed to
    /// <see cref="ErofsBufferType.Data"/> or <see cref="ErofsBufferType.Meta"/> by the alignment rule.
    /// <para>块所持有的放置种类（<c>erofs_buffer_block.type</c>），已由对齐规则归并为
    /// <see cref="ErofsBufferType.Data"/> 或 <see cref="ErofsBufferType.Meta"/>。</para></summary>
    internal ErofsBufferType Type { get; }

    /// <summary>Sentinel header holding the block's occupied length, size in blocks and content list
    /// (<c>erofs_buffer_block.buffers</c>). <para>保存块已占用长度、块数与内容链表的哨兵头
    /// （<c>erofs_buffer_block.buffers</c>）。</para></summary>
    internal ErofsBufferHead Buffers { get; } = new();
}