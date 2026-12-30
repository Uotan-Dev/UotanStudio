using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;

namespace UotanStudio.Tests.Workflow;

internal sealed class FakeWorkflowInteractionService : IWorkflowInteractionService
{
    public bool IsSupported { get; set; } = true;
    public WorkflowPanelRequest? PanelRequest { get; private set; }
    public FakeWorkflowProgress? Progress { get; private set; }
    public WorkflowProgressRequest? ProgressRequest { get; private set; }
    public WorkflowDialogRequest? DialogRequest { get; private set; }
    public WorkflowAlertRequest? AlertRequest { get; private set; }
    public Queue<WorkflowPanelEvent> PanelEvents { get; } = new();
    public Func<WorkflowPanelRequest, CancellationToken, Task<WorkflowPanelEvent>>? OnPanelShow { get; set; }
    public Func<WorkflowDialogRequest, CancellationToken, Task<WorkflowDialogResult>>? OnDialog { get; set; }
    public Func<WorkflowAlertRequest, CancellationToken, Task<bool>>? OnAlert { get; set; }

    public Task<WorkflowPanelEvent> ShowPanelAsync(WorkflowPanelRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PanelRequest = request;
        if (OnPanelShow is { } handler)
        {
            return handler(request, cancellationToken);
        }
        return Task.FromResult(PanelEvents.Count > 0
            ? PanelEvents.Dequeue()
            : new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed });
    }

    public Task<IWorkflowProgress> OpenProgressAsync(WorkflowProgressRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProgressRequest = request;
        var progress = new FakeWorkflowProgress();
        Progress = progress;
        return Task.FromResult<IWorkflowProgress>(progress);
    }

    public Task<WorkflowDialogResult> ShowDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken)
    {
        DialogRequest = request;
        return OnDialog is { } handler
            ? handler(request, cancellationToken)
            : Task.FromResult(new WorkflowDialogResult { Outcome = WorkflowDialogOutcome.Button, ButtonId = request.Buttons[0].Id });
    }

    public Task<bool> ShowAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken)
    {
        AlertRequest = request;
        return OnAlert is { } handler ? handler(request, cancellationToken) : Task.FromResult(true);
    }
}

internal sealed class FakeWorkflowProgress : IWorkflowProgress
{
    public List<(string Message, double? Progress)> Updates { get; } = [];
    public bool Disposed { get; private set; }

    public Task UpdateAsync(string message, double? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Updates.Add((message, progress));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

internal sealed class InteractionSilentLog : IUnifiedLog
{
    public bool IsEnabled(LogLevel level) => false;
    public void SetMinimumLevel(LogLevel level) { }
    public void Write(LogLevel level, string source, string message) { }
    public void Write(LogLevel level, string source, string format, params object[] args) { }
}