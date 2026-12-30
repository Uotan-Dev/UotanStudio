using UotanStudio.Pipeline.Projects.Interactions;

namespace UotanStudio.Services.Interactions;

/// <summary>
/// Host boundary for on-screen workflow UI surfaces: complete non-modal display panels, modal dialogs and alerts, and non-modal progress displays.
/// <para>工作流屏幕界面的宿主边界：完整非模态显示面板、模态对话框与警告，以及非模态进度显示。</para>
/// </summary>
public interface IWorkflowInteractionService
{
    /// <summary>
    /// Whether the host can present workflow surfaces.
    /// <para>宿主是否可以呈现工作流界面。</para>
    /// </summary>
    /// <value><see langword="true"/> when presentation is available.
    /// <para>可呈现界面时为 <see langword="true"/>。</para></value>
    bool IsSupported { get; }

    /// <summary>
    /// Presents a complete non-modal display panel with its rows and waits for one button click, close or timeout.
    /// <para>呈现带完整行的非模态显示面板，并等待一次按钮点击、关闭或超时。</para>
    /// </summary>
    /// <param name="request">The panel request with title, rows and optional timeout. <para>包含标题、行与可选超时的面板请求。</para></param>
    /// <param name="cancellationToken">Cancels presentation and the wait. <para>取消呈现与等待。</para></param>
    /// <returns>The event that ended the wait. <para>结束等待的事件。</para></returns>
    Task<WorkflowPanelEvent> ShowPanelAsync(WorkflowPanelRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Presents one modal dialog and waits for the user's choice, a close, or a timeout.
    /// <para>呈现一个模态对话框并等待用户选择、关闭或超时。</para>
    /// </summary>
    /// <param name="request">The dialog request. <para>对话框请求。</para></param>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns>The dialog result. <para>对话框结果。</para></returns>
    Task<WorkflowDialogResult> ShowDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Presents one modal alert and reports whether the user acknowledged it.
    /// <para>呈现一个模态警告，并报告用户是否确认。</para>
    /// </summary>
    /// <param name="request">The alert request. <para>警告请求。</para></param>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns><see langword="true"/> when acknowledged; <see langword="false"/> when dismissed.
    /// <para>确认时为 <see langword="true"/>；关闭时为 <see langword="false"/>。</para></returns>
    Task<bool> ShowAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Opens a non-modal workflow progress display.
    /// <para>打开非模态工作流进度显示。</para>
    /// </summary>
    /// <param name="request">The initial progress content. <para>初始进度内容。</para></param>
    /// <param name="cancellationToken">Cancels presentation. <para>取消呈现。</para></param>
    /// <returns>The open progress surface. <para>已打开的进度表面。</para></returns>
    Task<IWorkflowProgress> OpenProgressAsync(WorkflowProgressRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// An open non-modal workflow progress display owned by one workflow invocation.
/// <para>由单个工作流调用持有的已打开非模态工作流进度显示。</para>
/// </summary>
public interface IWorkflowProgress : IAsyncDisposable
{
    /// <summary>
    /// Replaces the message and progress value; a <see langword="null"/> progress shows an indeterminate bar.
    /// <para>替换消息与进度值；进度为 <see langword="null"/> 时显示不确定进度条。</para>
    /// </summary>
    /// <param name="message">The new status message. <para>新的状态消息。</para></param>
    /// <param name="progress">Fraction in 0 to 1, or <see langword="null"/> for indeterminate progress.
    /// <para>0 到 1 的比例；为 <see langword="null"/> 时显示不确定进度。</para></param>
    /// <param name="cancellationToken">Cancels the update. <para>取消更新。</para></param>
    Task UpdateAsync(string message, double? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Noninteractive runs fail explicitly rather than inventing user consent.
/// <para>非交互运行会明确失败，而不会伪造用户同意。</para>
/// </summary>
public sealed class UnsupportedWorkflowInteractionService : IWorkflowInteractionService
{
    /// <summary>
    /// Gets the shared unsupported host.
    /// <para>获取共享的不支持交互宿主。</para>
    /// </summary>
    /// <value>The singleton instance. <para>单例实例。</para></value>
    public static UnsupportedWorkflowInteractionService Instance { get; } = new();

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public Task<WorkflowPanelEvent> ShowPanelAsync(WorkflowPanelRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("This execution host does not support display panels.");

    /// <inheritdoc />
    public Task<WorkflowDialogResult> ShowDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("This execution host does not support user interaction.");

    /// <inheritdoc />
    public Task<bool> ShowAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("This execution host does not support user alerts.");

    /// <inheritdoc />
    public Task<IWorkflowProgress> OpenProgressAsync(WorkflowProgressRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("This execution host does not support progress displays.");
}

/// <summary>
/// Serializes modal requests and distinguishes workflow cancellation from an interaction timeout; non-modal panels and progress displays pass through.
/// <para>串行化模态请求，并区分工作流取消与交互超时；非模态面板与进度显示直接透传。</para>
/// </summary>
/// <param name="presenter">The wrapped interaction service that presents each request.
/// <para>负责呈现每个请求的被包装交互服务。</para></param>
public sealed class QueuedWorkflowInteractionService(IWorkflowInteractionService presenter) : IWorkflowInteractionService
{
    private readonly SemaphoreSlim _queue = new(1, 1);

    /// <inheritdoc />
    public bool IsSupported => presenter.IsSupported;

    /// <inheritdoc />
    public async Task<WorkflowPanelEvent> ShowPanelAsync(WorkflowPanelRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidatePanelRequest(request);
        var result = await presenter.ShowPanelAsync(request, cancellationToken).ConfigureAwait(false);
        WorkflowInteractionLimits.ValidatePanelEvent(result);
        return result;
    }

    /// <inheritdoc />
    public Task<IWorkflowProgress> OpenProgressAsync(WorkflowProgressRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateProgressRequest(request);
        return presenter.OpenProgressAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<WorkflowDialogResult> ShowDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateDialogRequest(request);
        await _queue.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (request.Timeout is { } duration)
            {
                linked.CancelAfter(duration);
            }
            try
            {
                var result = await presenter.ShowDialogAsync(request, linked.Token).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (result.Outcome == WorkflowDialogOutcome.Button)
                {
                    if (!request.Buttons.Any(button => string.Equals(button.Id, result.ButtonId, StringComparison.Ordinal)))
                    {
                        throw new InvalidDataException("The interaction host returned an unknown dialog button.");
                    }
                }
                else if (result.ButtonId.Length != 0)
                {
                    throw new InvalidDataException("The interaction host returned a button ID for a non-button outcome.");
                }
                return result;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && linked.IsCancellationRequested)
            {
                return new WorkflowDialogResult { Outcome = WorkflowDialogOutcome.TimedOut };
            }
        }
        finally
        {
            _queue.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> ShowAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateAlertRequest(request);
        await _queue.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await presenter.ShowAlertAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _queue.Release();
        }
    }
}