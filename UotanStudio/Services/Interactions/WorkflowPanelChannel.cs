using UotanStudio.Pipeline.Projects.Interactions;

namespace UotanStudio.Services.Interactions;

internal sealed class WorkflowPanelChannel
{
    private readonly Lock _gate = new();
    private readonly Queue<string> _buttons = new();
    private readonly List<Waiter> _waiters = [];
    private bool _closed;

    internal bool IsClosed
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    internal int QueuedButtonCount
    {
        get
        {
            lock (_gate)
            {
                return _buttons.Count;
            }
        }
    }

    internal bool PublishButton(string buttonId)
    {
        if (string.IsNullOrWhiteSpace(buttonId) || buttonId.Length > WorkflowInteractionLimits.MaxIdLength
            || buttonId.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            throw new InvalidDataException("Invalid panel button ID.");
        }
        lock (_gate)
        {
            if (_closed)
            {
                return false;
            }
            if (_waiters.Count > 0)
            {
                var waiter = _waiters[0];
                _waiters.RemoveAt(0);
                waiter.Complete(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = buttonId });
                return true;
            }
            if (_buttons.Count >= WorkflowInteractionLimits.MaxPanelEvents)
            {
                return false;
            }
            _buttons.Enqueue(buttonId);
            return true;
        }
    }

    internal void Close()
    {
        List<Waiter> waiting;
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }
            _closed = true;
            _buttons.Clear();
            waiting = [.. _waiters];
            _waiters.Clear();
        }
        foreach (var waiter in waiting)
        {
            waiter.Complete(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed });
        }
    }

    internal async Task<WorkflowPanelEvent> WaitAsync(TimeSpan? timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WorkflowInteractionLimits.ValidateTimeout(timeout);
        lock (_gate)
        {
            if (_closed)
            {
                return new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed };
            }
            if (_buttons.Count > 0)
            {
                return new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = _buttons.Dequeue() };
            }
        }
        using var delayCts = timeout is null ? null : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (delayCts is not null)
        {
            delayCts.CancelAfter(timeout!.Value);
        }
        var waiter = new Waiter();
        lock (_gate)
        {
            if (_closed)
            {
                return new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed };
            }
            if (_buttons.Count > 0)
            {
                return new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = _buttons.Dequeue() };
            }
            _waiters.Add(waiter);
        }
        using var registration = cancellationToken.Register(() => waiter.Cancel(cancellationToken));
        using var timeoutRegistration = delayCts?.Token.Register(() => waiter.TimeOut()) ?? default;
        try
        {
            return await waiter.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _waiters.Remove(waiter);
            }
        }
    }

    private sealed class Waiter
    {
        private readonly TaskCompletionSource<WorkflowPanelEvent> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<WorkflowPanelEvent> Task => _completion.Task;

        internal void Complete(WorkflowPanelEvent value) => _completion.TrySetResult(value);

        internal void Cancel(CancellationToken token) => _completion.TrySetCanceled(token);

        internal void TimeOut() => _completion.TrySetResult(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.TimedOut });
    }
}