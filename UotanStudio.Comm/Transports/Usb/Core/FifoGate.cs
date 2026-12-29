namespace UotanStudio.Comm.Transports.Usb.Core;

internal sealed class FifoGate
{
    private readonly Lock _sync = new();
    private TaskCompletionSource _tail = Completed();
    private int _pending;

    internal int PendingCount
    {
        get
        {
            lock (_sync)
            {
                return _pending;
            }
        }
    }

    /// <summary>Blocks until every earlier entrant has finished and returns the scope that releases the gate.
    /// <para>阻塞到所有更早的进入者完成后，返回释放闸门的作用域。</para>
    /// </summary>
    /// <returns>The scope to dispose when the serialized work is finished.
    /// <para>串行工作完成时要释放的作用域。</para></returns>
    public Scope Enter()
    {
        Task previous;
        TaskCompletionSource mine;
        lock (_sync)
        {
            previous = _tail.Task;
            mine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _tail = mine;
            _pending++;
        }

        if (!previous.IsCompleted)
        {
            previous.Wait();
        }

        return new Scope(mine, this);
    }

    private static TaskCompletionSource Completed()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }

    /// <summary>
    /// The gate held by one entrant; disposing it hands the gate to the next ticket.
    /// <para>由一个进入者持有的闸门；释放它即把闸门交给下一个排队者。</para>
    /// </summary>
    public readonly struct Scope(TaskCompletionSource completion, FifoGate gate) : IDisposable
    {
        public void Dispose()
        {
            if (!completion.TrySetResult())
            {
                return;
            }

            lock (gate._sync)
            {
                gate._pending--;
            }
        }
    }
}