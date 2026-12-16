namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One entry in a buffer block's content list and, on the header every block embeds, the block's own size state
/// (<c>struct erofs_buffer_head</c>). Both views share one payload: an attached head carries <c>block</c> and
/// <c>op</c>, while the sentinel header carried by each block carries <c>nblocks</c>. The views are kept as
/// separate fields, and each consumer may read only its own:
/// <list type="bullet">
/// <item><description>An attached head (returned by an allocation) uses <see cref="Block"/>,
/// <see cref="Operations"/>, <see cref="Offset"/> and <see cref="FsPrivate"/>.</description></item>
/// <item><description>The sentinel header a block exposes as <see cref="ErofsBufferBlock.Buffers"/> uses
/// <see cref="Offset"/>, <see cref="Nblocks"/> and <see cref="FsPrivate"/>, which then holds the owning
/// <see cref="ErofsBufferManager"/> exactly as <c>bb->buffers.fsprivate</c> does.</description></item>
/// </list>
/// <para>缓冲块内容链表中的一个表项；同时，每个块内嵌的那个头节点承载该块自身的尺寸状态
/// （<c>struct erofs_buffer_head</c>）。两种视图共用同一份载荷：已附着的头携带 <c>block</c> 与 <c>op</c>，
/// 而每个块携带的哨兵头携带 <c>nblocks</c>。本实现把两种视图保留为独立字段，并说明哪种消费者可读哪一种：
/// <list type="bullet">
/// <item><description>已附着的头（分配返回的头）使用 <see cref="Block"/>、<see cref="Operations"/>、
/// <see cref="Offset"/> 与 <see cref="FsPrivate"/>。</description></item>
/// <item><description>块经 <see cref="ErofsBufferBlock.Buffers"/> 暴露的哨兵头使用 <see cref="Offset"/>、
/// <see cref="Nblocks"/> 与 <see cref="FsPrivate"/>，此时后者保存所属的 <see cref="ErofsBufferManager"/>，
/// 与 <c>bb->buffers.fsprivate</c> 一致。</description></item>
/// </list>
/// </para>
/// </summary>
internal sealed class ErofsBufferHead
{
    /// <summary>Creates an unattached head whose list node links to itself.
    /// <para>创建未附着的头，其链表节点自指。</para>
    /// </summary>
    internal ErofsBufferHead()
    {
        Links.Container = this;
    }

    /// <summary>The head's node in its block's content list (<c>erofs_buffer_head.list</c>).
    /// <para>该头在其块内容链表中的节点（<c>erofs_buffer_head.list</c>）。</para></summary>
    internal ErofsListNode Links { get; } = new();

    /// <summary>The block this head is attached to (<c>erofs_buffer_head.block</c>), set by the attach step.
    /// <para>该头所附着的块（<c>erofs_buffer_head.block</c>），由附着步骤设置。</para></summary>
    internal ErofsBufferBlock? Block { get; set; }

    /// <summary>Handler that flushes this head (<c>erofs_buffer_head.op</c>); <see langword="null"/> until a
    /// planner module installs its writer, which the flush path treats like a direct drop only after
    /// <see cref="ErofsBufferManager.Drop"/> resets it.
    /// <para>刷出该头的处理器（<c>erofs_buffer_head.op</c>）；在规划模块安装其写入器之前为
    /// <see langword="null"/>，刷出路径只有在 <see cref="ErofsBufferManager.Drop"/> 重置它之后才把它视为直接丢弃。</para></summary>
    internal ErofsBufferOps? Operations { get; set; }

    /// <summary>Offset of this head's data inside its block (<c>erofs_buffer_head.off</c>). On a sentinel
    /// header this is the block's total occupied length, which is what <c>erofs_btell(bh, true)</c> reads from
    /// the last entry's successor. <para>该头数据在其块内的偏移（<c>erofs_buffer_head.off</c>）。在哨兵头上
    /// 它是块已占用的总长度，也正是 <c>erofs_btell(bh, true)</c> 从末项后继读到的东西。</para></summary>
    internal ulong Offset { get; set; }

    /// <summary>Length of the block in blocks (<c>erofs_buffer_head.nblocks</c>), valid on a sentinel header
    /// only; it is the field read exclusively through <c>bb->buffers.nblocks</c>.
    /// <para>块的块数长度（<c>erofs_buffer_head.nblocks</c>），仅在哨兵头上有效；该字段只经
    /// <c>bb->buffers.nblocks</c> 读取。</para></summary>
    internal ulong Nblocks { get; set; }

    /// <summary>Private pointer the planner module owning this head may use
    /// (<c>erofs_buffer_head.fsprivate</c>); on a sentinel header it holds the owning
    /// <see cref="ErofsBufferManager"/>. <para>拥有该头的规划模块可用的私有指针
    /// （<c>erofs_buffer_head.fsprivate</c>）；在哨兵头上它保存所属的 <see cref="ErofsBufferManager"/>。</para></summary>
    internal object? FsPrivate { get; set; }
}