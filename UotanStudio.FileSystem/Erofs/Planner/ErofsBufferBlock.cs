namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One buffer block: a run of contiguous blocks holding buffers of a single placement kind. Blocks are
/// linked in allocation order through <see cref="Links"/> and bucketed by occupied tail length through
/// <see cref="Sibling"/>; <see cref="BlockAddress"/> stays
/// <see cref="ErofsLayoutConstants.NullAddress"/> until <see cref="ErofsBufferManager.MapBlock"/> pins the block
/// to the image.
/// <para>一个缓冲块：一段连续块，存放同一放置种类的缓冲。块经
/// <see cref="Links"/> 按分配顺序串联，并经 <see cref="Sibling"/> 按已占用尾部长度分桶；
/// <see cref="BlockAddress"/> 在 <see cref="ErofsBufferManager.MapBlock"/> 把块钉到镜像之前保持
/// <see cref="ErofsLayoutConstants.NullAddress"/>。</para>
/// </summary>
internal sealed class ErofsBufferBlock
{
    /// <summary>Creates an unmapped block of one placement kind: zero length, null address, empty
    /// content list and a self-linked sibling entry.
    /// <para>创建一个尚未映射的块：
    /// 长度为零、地址为空、内容链表为空、兄弟节点自指。</para>
    /// </summary>
    /// <param name="type">Placement kind the block holds, <see cref="ErofsBufferType.Data"/> or
    /// <see cref="ErofsBufferType.Meta"/>. <para>块所持有的放置种类，<see cref="ErofsBufferType.Data"/> 或
    /// <see cref="ErofsBufferType.Meta"/>。</para></param>
    /// <param name="manager">Manager that owns the block; stored in <see cref="ErofsBufferHead.FsPrivate"/> of
    /// the block's own header.
    /// <para>拥有该块的管理器；存进块自身头的 <see cref="ErofsBufferHead.FsPrivate"/>。</para></param>
    internal ErofsBufferBlock(ErofsBufferType type, ErofsBufferManager manager)
    {
        Type = type;
        Links.Container = this;
        Sibling.Container = this;
        Buffers.FsPrivate = manager;
    }

    /// <summary>Node in the manager's allocation-order list of blocks.
    /// <para>管理器按分配顺序排列的块链表中的节点。</para></summary>
    internal ErofsListNode Links { get; } = new();

    /// <summary>Node in the watermeter bucket of its occupied tail length
    /// self-linked while the block is not bucketed.
    /// <para>按已占用尾部长度所在水位桶中的节点；未分桶时自指。</para></summary>
    internal ErofsListNode Sibling { get; } = new();

    /// <summary>First block address of the run, or <see cref="ErofsLayoutConstants.NullAddress"/> while the
    /// block is still unmapped.
    /// <para>该段的首个块地址；块尚未映射时为 <see cref="ErofsLayoutConstants.NullAddress"/>。</para></summary>
    internal ulong BlockAddress { get; set; } = ErofsLayoutConstants.NullAddress;

    /// <summary>Placement kind the block holds, already collapsed to
    /// <see cref="ErofsBufferType.Data"/> or <see cref="ErofsBufferType.Meta"/> by the alignment rule.
    /// <para>块所持有的放置种类，已由对齐规则归并为
    /// <see cref="ErofsBufferType.Data"/> 或 <see cref="ErofsBufferType.Meta"/>。</para></summary>
    internal ErofsBufferType Type { get; }

    /// <summary>Sentinel header holding the block's occupied length, size in blocks and content list.
    /// <para>保存块已占用长度、块数与内容链表的哨兵头。</para></summary>
    internal ErofsBufferHead Buffers { get; } = new();
}