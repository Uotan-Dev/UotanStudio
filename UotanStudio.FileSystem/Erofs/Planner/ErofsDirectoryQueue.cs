namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// A directory the mkfs tree walk still has to process, linked through the single <c>next_dirwrite</c> field
/// of <c>struct erofs_inode</c>. The inode module implements this interface on its own inode
/// type; the planner only needs the link to reproduce the walk order.
/// <para>mkfs 目录树遍历仍需处理的目录，经 <c>struct erofs_inode</c> 上唯一的 <c>next_dirwrite</c> 字段串联。
/// inode 模块在自己的 inode 类型上实现该接口；规划器只需要这条链来复现遍历顺序。</para>
/// </summary>
internal interface IErofsDirectoryQueueNode
{
    /// <summary>Next directory to process (<c>inode-&gt;next_dirwrite</c>), or <see langword="null"/> at the end
    /// of the chain. <para>下一个待处理的目录（<c>inode-&gt;next_dirwrite</c>）；链尾为 <see langword="null"/>。</para></summary>
    IErofsDirectoryQueueNode? NextDirectory { get; set; }
}

/// <summary>
/// The directory chain advance of <c>erofs_mkfs_dump_tree()</c> (<c>lib/inode.c</c>, the <c>head</c>/<c>last</c>
/// splice). Each round takes the chain head, walks its children, and re-splices the chain so that the
/// subdirectories found in this round precede the directories that were already waiting; the directory's own
/// data job is submitted last.
/// <para><c>erofs_mkfs_dump_tree()</c> 的目录链推进（<c>lib/inode.c</c> 的 <c>head</c>/<c>last</c> 拼接）。每轮取下
/// 链头、遍历其子项，并重新拼接链表使本轮发现的子目录排到已在等待的目录之前；该目录自身的数据作业最后提交。</para>
/// </summary>
/// <remarks>
/// <para>The queue splices <c>*last = dumpdir; dumpdir = head;</c> after collecting the subdirectories of the
/// current directory, so the next directory visited is the first subdirectory, not the next queued sibling.
/// That exact order is observable in the image because it fixes which directory's record is reserved
/// next.</para>
/// <para>队列在收集完当前目录的子目录后执行 <c>*last = dumpdir; dumpdir = head;</c>，因此下一个被访问的目录是
/// 第一个子目录，而不是队列中的下一个同级目录。该顺序会体现在镜像中，因为正是它决定了下一个预留的是哪个
/// 目录的记录。</para>
/// </remarks>
internal static class ErofsDirectoryQueue
{
    /// <summary>Returns the directory that follows a chain head (<c>dumpdir = dir-&gt;next_dirwrite</c>).
    /// <para>返回链头之后的目录（<c>dumpdir = dir-&gt;next_dirwrite</c>）。</para></summary>
    /// <param name="directory">Directory whose successor is wanted. <para>需要其后继的目录。</para></param>
    /// <returns>The next directory to process, or <see langword="null"/> at the end of the chain.
    /// <para>下一个待处理的目录；链尾为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="directory"/> is
    /// <see langword="null"/>. <para><paramref name="directory"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal static IErofsDirectoryQueueNode? Next(IErofsDirectoryQueueNode directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        return directory.NextDirectory;
    }

    /// <summary>Splices this round's subdirectories in front of the directories already waiting and returns the
    /// new chain head (the <c>last</c>-pointer splice ending <c>erofs_mkfs_dump_tree()</c>'s loop body).
    /// <para>把本轮子目录拼到已在等待的目录之前，并返回新的链头（<c>erofs_mkfs_dump_tree()</c> 循环体末尾的
    /// <c>last</c> 指针拼接）。</para></summary>
    /// <param name="directory">Directory just processed; its successor is re-spliced behind the batch.
    /// <para>刚处理完的目录；其后继被拼到批次之后。</para></param>
    /// <param name="subdirectories">Subdirectories found in this round, in the order they were handled.
    /// <para>本轮发现并处理的子目录，按处理顺序。</para></param>
    /// <returns>The next directory to process, or <see langword="null"/> when the chain ends.
    /// <para>下一个待处理的目录；链为空时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is <see langword="null"/>.
    /// <para>参数为 <see langword="null"/> 时抛出。</para></exception>
    internal static IErofsDirectoryQueueNode? Splice(IErofsDirectoryQueueNode directory,
        IEnumerable<IErofsDirectoryQueueNode> subdirectories)
    {
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(subdirectories);
        var remainder = directory.NextDirectory;
        IErofsDirectoryQueueNode? head = null;
        IErofsDirectoryQueueNode? last = null;
        foreach (var subdirectory in subdirectories)
        {
            ArgumentNullException.ThrowIfNull(subdirectory);
            if (head is null)
            {
                head = subdirectory;
            }
            else
            {
                last!.NextDirectory = subdirectory;
            }
            last = subdirectory;
        }

        if (head is null)
        {
            return remainder;
        }

        last!.NextDirectory = remainder;
        return head;
    }
}