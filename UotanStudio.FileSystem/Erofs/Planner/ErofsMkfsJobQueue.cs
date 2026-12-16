namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// The ordered job queue the mkfs tree walk feeds (<c>erofs_mkfs_go()</c>, <c>erofs_mkfs_flushjobs()</c>,
/// <c>erofs_mkfs_push_pending_job()</c> and <c>erofs_mkfs_flush_pending_jobs()</c>). It exists so the order in
/// which inode records and data blocks are requested is a property of the walk, not of the allocator: a
/// synchronous queue executes each job at the call site, an asynchronous one hands it to a FIFO that must be
/// drained before any caller may read the counters the jobs advance.
/// <para>mkfs 目录树遍历送入的有序作业队列（<c>erofs_mkfs_go()</c>、<c>erofs_mkfs_flushjobs()</c>、
/// <c>erofs_mkfs_push_pending_job()</c> 与 <c>erofs_mkfs_flush_pending_jobs()</c>）。它存在的原因是：
/// inode 记录与数据块的申请顺序属于遍历的性质，而不是分配器的性质：同步队列在调用点直接执行作业，
/// 异步队列把作业交给 FIFO，任何调用方在读取作业所推进的计数器之前都必须先排空该 FIFO。</para>
/// </summary>
/// <remarks>
/// <para>The multi-threaded build pops the same FIFO with a single worker, so the execution order and
/// therefore every allocation stays identical to the synchronous build; only the producer may run ahead.
/// <see cref="Asynchronous"/> therefore affects when a job runs, never in which order.</para>
/// <para>多线程构建由单个工作者弹出同一个 FIFO，因此执行顺序、从而每次分配都与同步构建相同，只有生产者可能
/// 领先。<see cref="Asynchronous"/> 因此只影响作业何时执行，从不影响顺序。</para>
/// </remarks>
internal sealed class ErofsMkfsJobQueue
{
    private readonly Func<ErofsMkfsJob, int> _execute;
    private readonly Queue<ErofsMkfsJob> _queue = new();
    private readonly List<ErofsMkfsJob> _pending = [];

    /// <summary>Creates a queue that runs jobs through a callback.
    /// <para>创建经回调执行作业的队列。</para></summary>
    /// <param name="execute">Callback performing one job and returning <see cref="ErofsPlannerStatus.Success"/>
    /// or a status; a non-zero status stops the drain, matching the worker loop.
    /// <para>执行单个作业并返回 <see cref="ErofsPlannerStatus.Success"/> 或状态的回调；非零状态会停止排空，
    /// 与工作者的循环一致。</para></param>
    /// <param name="asynchronous"><see langword="true"/> to defer jobs to the FIFO until it is drained.
    /// <para><see langword="true"/> 表示把作业延后到 FIFO，直到被排空。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="execute"/> is
    /// <see langword="null"/>. <para><paramref name="execute"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal ErofsMkfsJobQueue(Func<ErofsMkfsJob, int> execute, bool asynchronous)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        Asynchronous = asynchronous;
    }

    /// <summary>Whether jobs wait in the FIFO instead of running at the call site.
    /// <para>作业是否在 FIFO 中等待而不是在调用点执行。</para></summary>
    internal bool Asynchronous { get; }

    /// <summary>Number of jobs still waiting in the FIFO. <para>仍在 FIFO 中等待的作业数。</para></summary>
    internal int QueuedCount => _queue.Count;

    /// <summary>Number of jobs waiting in the grouped-directory-data list.
    /// <para>在分组目录数据列表中等待的作业数。</para></summary>
    internal int PendingCount => _pending.Count;

    /// <summary>Submits one job (<c>erofs_mkfs_go()</c>). <para>提交一个作业（<c>erofs_mkfs_go()</c>）。</para></summary>
    /// <param name="job">Job to run or enqueue. <para>待执行或入队的作业。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> when the job was enqueued, otherwise the status the
    /// callback returned. <para>作业已入队时为 <see cref="ErofsPlannerStatus.Success"/>，否则为回调返回的状态。</para></returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="job"/> is
    /// <see langword="null"/>. <para><paramref name="job"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal int Go(ErofsMkfsJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!Asynchronous)
        {
            return _execute(job);
        }

        _queue.Enqueue(job);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>Runs every queued job in submission order.
    /// <para>按提交顺序执行所有已入队作业。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first failing status; the remaining jobs are
    /// discarded because the drain stops on a non-zero result.
    /// <para><see cref="ErofsPlannerStatus.Success"/> 或首个失败状态；其余作业被丢弃，因为非零结果会使刷出停止。</para></returns>
    internal int Drain()
    {
        var status = ErofsPlannerStatus.Success;
        while (_queue.Count != 0)
        {
            var job = _queue.Dequeue();
            var jobStatus = _execute(job);
            if (jobStatus != ErofsPlannerStatus.Success)
            {
                _queue.Clear();
                return status == ErofsPlannerStatus.Success ? jobStatus : status;
            }
        }

        return status;
    }

    /// <summary>Defers one job into the grouped-directory-data list (<c>erofs_mkfs_push_pending_job()</c>).
    /// <para>把作业延后到分组目录数据列表（<c>erofs_mkfs_push_pending_job()</c>）。</para></summary>
    /// <param name="job">Job to defer. <para>待延后的作业。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="job"/> is
    /// <see langword="null"/>. <para><paramref name="job"/> 为 <see langword="null"/> 时抛出。</para></exception>
    internal void PushPending(ErofsMkfsJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        _pending.Add(job);
    }

    /// <summary>Submits the grouped-directory-data list in push order.
    /// <para>按入列顺序提交分组目录数据列表。</para></summary>
    /// <returns><see cref="ErofsPlannerStatus.Success"/> or the first failing status, while every job is still
    /// attempted. <para><see cref="ErofsPlannerStatus.Success"/> 或首个失败状态；每个作业仍会被尝试。</para></returns>
    internal int FlushPending()
    {
        var status = ErofsPlannerStatus.Success;
        foreach (var job in _pending)
        {
            var jobStatus = Go(job);
            if (status == ErofsPlannerStatus.Success)
            {
                status = jobStatus;
            }
        }

        _pending.Clear();
        return status;
    }
}