namespace UotanStudio.FileSystem.Erofs.Planner;

internal interface IErofsDirectoryQueueNode
{
    /// <summary>Next directory to process (<c>inode-&gt;next_dirwrite</c>), or <see langword="null"/> at the end
    /// of the chain. <para>下一个待处理的目录（<c>inode-&gt;next_dirwrite</c>）；链尾为 <see langword="null"/>。</para></summary>
    IErofsDirectoryQueueNode? NextDirectory { get; set; }
}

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
    /// new chain head.
    /// <para>把本轮子目录拼到已在等待的目录之前，并返回新的链头。</para></summary>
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