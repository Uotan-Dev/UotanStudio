namespace UotanStudio.FileSystem.Erofs.Planner;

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

    internal bool Asynchronous { get; }

    internal int QueuedCount => _queue.Count;

    internal int PendingCount => _pending.Count;

    /// <summary>Submits one job. <para>提交一个作业。</para></summary>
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

    /// <summary>Defers one job into the grouped-directory-data list.
    /// <para>把作业延后到分组目录数据列表。</para></summary>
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