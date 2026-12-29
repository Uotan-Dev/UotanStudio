namespace UotanStudio.FileSystem.Erofs.Planner;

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

    internal ErofsListNode Links { get; } = new();

    internal ErofsListNode Sibling { get; } = new();

    internal ulong BlockAddress { get; set; } = ErofsLayoutConstants.NullAddress;

    internal ErofsBufferType Type { get; }

    internal ErofsBufferHead Buffers { get; } = new();
}