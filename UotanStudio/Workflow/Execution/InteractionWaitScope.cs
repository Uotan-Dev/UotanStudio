namespace UotanStudio.Workflow.Execution;

internal sealed class InteractionWaitScope(Action? onEnd) : IDisposable
{
    private Action? _onEnd = onEnd;

    public void Dispose()
    {
        Interlocked.Exchange(ref _onEnd, null)?.Invoke();
    }
}