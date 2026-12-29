namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsListNode
{
    /// <summary>Creates a self-linked node, which acts as an empty list head.
    /// <para>创建自指节点，用作空链表头。</para></summary>
    internal ErofsListNode() => Next = Prev = this;

    internal ErofsListNode Next { get; set; }

    internal ErofsListNode Prev { get; set; }

    internal object? Container { get; set; }
}