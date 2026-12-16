namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Intrusive ring primitives over <see cref="ErofsListNode"/>: append a node at the tail, insert one ahead of a
/// position, unlink one, test a head for emptiness, and step to the node that embeds the next or previous
/// link; the entry accessors recover the embedding object through <see cref="ErofsListNode.Container"/>.
/// <para>基于 <see cref="ErofsListNode"/> 的侵入式环原语：把节点追加到表尾、插到某位置之前、摘除节点、
/// 判断表头是否为空，以及步进到内嵌下一/上一链接的对象；表项访问器经 <see cref="ErofsListNode.Container"/>
/// 取回内嵌对象。</para>
/// </summary>
internal static class ErofsBufferList
{
    /// <summary>Reports whether a list head has no entries (<c>list_empty()</c>).
    /// <para>判断链表头是否没有表项（<c>list_empty()</c>）。</para></summary>
    /// <param name="head">List head to test. <para>待测的链表头。</para></param>
    /// <returns><see langword="true"/> when the head points at itself.
    /// <para>链表头自指时为 <see langword="true"/>。</para></returns>
    internal static bool IsEmpty(ErofsListNode head) => ReferenceEquals(head.Next, head);

    /// <summary>Appends a node at the end of a list (<c>list_add_tail()</c>).
    /// <para>把节点追加到链表末尾（<c>list_add_tail()</c>）。</para></summary>
    /// <param name="node">Node to append. <para>待追加的节点。</para></param>
    /// <param name="head">List head receiving it. <para>接收它的链表头。</para></param>
    internal static void AddTail(ErofsListNode node, ErofsListNode head)
    {
        node.Prev = head.Prev;
        node.Next = head;
        head.Prev.Next = node;
        head.Prev = node;
    }

    /// <summary>Inserts a node directly after a position, keeping its place in the ring (<c>list_add()</c>).
    /// <para>把节点插到某位置之后并保持环序（<c>list_add()</c>）。</para></summary>
    /// <param name="node">Node to insert. <para>待插入的节点。</para></param>
    /// <param name="position">Node the new one follows. <para>新节点紧随其后的节点。</para></param>
    internal static void AddAfter(ErofsListNode node, ErofsListNode position)
    {
        node.Next = position.Next;
        node.Prev = position;
        position.Next.Prev = node;
        position.Next = node;
    }

    /// <summary>Unlinks a node and leaves it self-linked (<c>list_del()</c> plus a fresh
    /// <c>init_list_head()</c>, so the node can be re-added safely).
    /// <para>摘除节点并使其自指（<c>list_del()</c> 加一次新的 <c>init_list_head()</c>，使节点可安全再次加入）。</para></summary>
    /// <param name="node">Node to unlink. <para>待摘除的节点。</para></param>
    internal static void Delete(ErofsListNode node)
    {
        node.Prev.Next = node.Next;
        node.Next.Prev = node.Prev;
        node.Next = node.Prev = node;
    }

    /// <summary>Returns the node after a given one (<c>list_next_entry()</c> without the entry cast).
    /// <para>返回给定节点之后的节点（不含表项转换的 <c>list_next_entry()</c>）。</para></summary>
    /// <param name="node">Reference node. <para>参照节点。</para></param>
    /// <returns>The following node, or the list head at the end of the ring.
    /// <para>后继节点；到环末尾时为链表头。</para></returns>
    internal static ErofsListNode Next(ErofsListNode node) => node.Next;

    /// <summary>Returns the node before a given one (<c>list_prev_entry()</c> without the entry cast).
    /// <para>返回给定节点之前的节点（不含表项转换的 <c>list_prev_entry()</c>）。</para></summary>
    /// <param name="node">Reference node. <para>参照节点。</para></param>
    /// <returns>The preceding node, or the list head at the start of the ring.
    /// <para>前驱节点；到环起始时为链表头。</para></returns>
    internal static ErofsListNode Previous(ErofsListNode node) => node.Prev;

    /// <summary>Recovers the buffer block that embeds a list node (<c>list_entry(node, erofs_buffer_block, ...)</c>).
    /// <para>取回内嵌该链表节点的缓冲块（<c>list_entry(node, erofs_buffer_block, ...)</c>）。</para></summary>
    /// <param name="node">Node belonging to a block. <para>属于某个块的节点。</para></param>
    /// <returns>The embedding block. <para>内嵌该节点的块。</para></returns>
    internal static ErofsBufferBlock BlockOf(ErofsListNode node) => (ErofsBufferBlock)node.Container!;

    /// <summary>Recovers the buffer head that embeds a list node (<c>list_entry(node, erofs_buffer_head, list)</c>).
    /// <para>取回内嵌该链表节点的缓冲头（<c>list_entry(node, erofs_buffer_head, list)</c>）。</para></summary>
    /// <param name="node">Node belonging to a head. <para>属于某个缓冲头的节点。</para></param>
    /// <returns>The embedding head. <para>内嵌该节点的缓冲头。</para></returns>
    internal static ErofsBufferHead HeadOf(ErofsListNode node) => (ErofsBufferHead)node.Container!;
}