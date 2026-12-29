namespace UotanStudio.FileSystem.Erofs.Planner;

internal sealed class ErofsBufferHead
{
    /// <summary>Creates an unattached head whose list node links to itself.
    /// <para>创建未附着的头，其链表节点自指。</para>
    /// </summary>
    internal ErofsBufferHead()
    {
        Links.Container = this;
    }

    internal ErofsListNode Links { get; } = new();

    internal ErofsBufferBlock? Block { get; set; }

    internal ErofsBufferOps? Operations { get; set; }

    internal ulong Offset { get; set; }

    internal ulong Nblocks { get; set; }

    internal object? FsPrivate { get; set; }
}