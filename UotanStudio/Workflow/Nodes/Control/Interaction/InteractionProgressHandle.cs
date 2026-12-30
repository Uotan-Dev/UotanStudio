using UotanStudio.Services.Interactions;

namespace UotanStudio.Workflow.Nodes;

internal sealed class InteractionProgressHandle : IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly IWorkflowProgress _progress;
    private bool _closed;
    private bool _released;

    internal InteractionProgressHandle(IWorkflowProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        _progress = progress;
    }

    internal async Task UpdateAsync(string message, double? progress, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.EnsureText(message, "message", WorkflowInteractionLimits.MaxMessageLength);
        if (progress is { } value && (!double.IsFinite(value) || value is < 0 or > 1))
        {
            throw new ArgumentOutOfRangeException(nameof(progress));
        }
        lock (_gate)
        {
            if (_closed)
            {
                throw new InvalidOperationException("The progress display is closed.");
            }
        }
        await _progress.UpdateAsync(message, progress, cancellationToken).ConfigureAwait(false);
    }

    internal Task CloseAsync() => ReleaseAsync();

    public ValueTask DisposeAsync() => new(ReleaseAsync());

    private async Task ReleaseAsync()
    {
        lock (_gate)
        {
            if (_released)
            {
                return;
            }
            _released = true;
            _closed = true;
        }
        await _progress.DisposeAsync().ConfigureAwait(false);
    }

    public override string ToString() => "Progress";
}