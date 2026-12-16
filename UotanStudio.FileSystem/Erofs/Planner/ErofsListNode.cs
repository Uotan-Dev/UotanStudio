namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One node of the circular doubly-linked list the buffer manager uses (<c>struct list_head</c>).
/// A freshly constructed node links to itself: the node then acts either as a list head or as a
/// single-element list.
/// <para>缓冲管理器使用的环形双向链表节点（<c>struct list_head</c>）。新构造的节点自指：节点因此既可用作
/// 链表头，也可作为单元素链表。</para>
/// </summary>
internal sealed class ErofsListNode
{
    /// <summary>Creates a self-linked node, which acts as an empty list head.
    /// <para>创建自指节点，用作空链表头。</para></summary>
    internal ErofsListNode() => Next = Prev = this;

    /// <summary>Next node in the ring, or the list head when this node is the last entry
    /// (<c>list_head.next</c>). <para>环中的下一节点；本节点为末项时为链表头（<c>list_head.next</c>）。</para></summary>
    internal ErofsListNode Next { get; set; }

    /// <summary>Previous node in the ring, or the list head when this node is the first entry
    /// (<c>list_head.prev</c>). <para>环中的上一节点；本节点为首项时为链表头（<c>list_head.prev</c>）。</para></summary>
    internal ErofsListNode Prev { get; set; }

    /// <summary>The object embedding this node, standing in for the C <c>container_of()</c> arithmetic so a list
    /// entry can be mapped back to its <see cref="ErofsBufferHead"/> or <see cref="ErofsBufferBlock"/>.
    /// <para>内嵌本节点的对象，用于取代 C 的 <c>container_of()</c> 指针运算，使表项能映射回其
    /// <see cref="ErofsBufferHead"/> 或 <see cref="ErofsBufferBlock"/>。</para></summary>
    internal object? Container { get; set; }
}