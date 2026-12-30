using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class InteractionServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Channel_PublishBeforeWait_DeliversQueuedButtonsInOrder()
    {
        var channel = new WorkflowPanelChannel();

        Assert.True(channel.PublishButton("first"));
        Assert.True(channel.PublishButton("second"));
        var first = await channel.WaitAsync(null, Token);
        var second = await channel.WaitAsync(TimeSpan.FromSeconds(1), Token);

        Assert.Equal(WorkflowPanelEventKind.Button, first.Kind);
        Assert.Equal("first", first.ButtonId);
        Assert.Equal("second", second.ButtonId);
        Assert.Equal(0, channel.QueuedButtonCount);
    }

    [Fact]
    public async Task Channel_ConcurrentWaiters_ResolveInPublishOrder()
    {
        var channel = new WorkflowPanelChannel();
        var first = channel.WaitAsync(null, Token);
        var second = channel.WaitAsync(null, Token);

        Assert.True(channel.PublishButton("a"));
        Assert.True(channel.PublishButton("b"));

        Assert.Equal("a", (await first).ButtonId);
        Assert.Equal("b", (await second).ButtonId);
    }

    [Fact]
    public async Task Channel_QueueCapacity_DropsExcessUntilDrained()
    {
        var channel = new WorkflowPanelChannel();
        for (var index = 0; index < WorkflowInteractionLimits.MaxPanelEvents; index++)
        {
            Assert.True(channel.PublishButton("b" + index));
        }

        Assert.Equal(WorkflowInteractionLimits.MaxPanelEvents, channel.QueuedButtonCount);
        Assert.False(channel.PublishButton("overflow"));
        Assert.Equal("b0", (await channel.WaitAsync(null, Token)).ButtonId);
        Assert.True(channel.PublishButton("after"));
        Assert.Equal(WorkflowInteractionLimits.MaxPanelEvents, channel.QueuedButtonCount);
    }

    [Fact]
    public async Task Channel_Close_ResolvesPendingWaitToClosedAndRejectsPublishes()
    {
        var channel = new WorkflowPanelChannel();
        var pending = channel.WaitAsync(null, Token);

        channel.Close();
        var result = await pending;

        Assert.Equal(WorkflowPanelEventKind.Closed, result.Kind);
        Assert.Equal(string.Empty, result.ButtonId);
        Assert.False(channel.PublishButton("late"));
        Assert.Equal(WorkflowPanelEventKind.Closed, (await channel.WaitAsync(TimeSpan.FromSeconds(1), Token)).Kind);
    }

    [Fact]
    public async Task Channel_Timeout_ReturnsTimedOut()
    {
        var channel = new WorkflowPanelChannel();

        var result = await channel.WaitAsync(TimeSpan.FromMilliseconds(50), Token);

        Assert.Equal(WorkflowPanelEventKind.TimedOut, result.Kind);
        Assert.Equal(string.Empty, result.ButtonId);
    }

    [Fact]
    public async Task Channel_CancelledWait_ThrowsOperationCanceled()
    {
        var channel = new WorkflowPanelChannel();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var wait = channel.WaitAsync(null, cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("has space")]
    [InlineData("line\nbreak")]
    public void Channel_InvalidButtonId_ThrowsInvalidDataException(string buttonId)
    {
        var channel = new WorkflowPanelChannel();

        Assert.Throws<InvalidDataException>(() => channel.PublishButton(buttonId));
    }

    [Fact]
    public async Task Queued_ShowDialogTimeout_ReturnsTimedOut()
    {
        var presenter = new FakeWorkflowInteractionService
        {
            OnDialog = async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new WorkflowDialogResult();
            }
        };
        var service = new QueuedWorkflowInteractionService(presenter);

        var result = await service.ShowDialogAsync(DialogRequest(TimeSpan.FromMilliseconds(30)), Token);

        Assert.Equal(WorkflowDialogOutcome.TimedOut, result.Outcome);
        Assert.Equal(string.Empty, result.ButtonId);
    }

    [Fact]
    public async Task Queued_ShowDialogWorkflowCancellation_PropagatesCancellation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var presenter = new FakeWorkflowInteractionService
        {
            OnDialog = async (_, cancellationToken) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new WorkflowDialogResult();
            }
        };
        var service = new QueuedWorkflowInteractionService(presenter);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var pending = service.ShowDialogAsync(DialogRequest(), cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task Queued_ShowDialogUnknownButtonFromPresenter_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService
        {
            OnDialog = (_, _) => Task.FromResult(new WorkflowDialogResult
            {
                Outcome = WorkflowDialogOutcome.Button,
                ButtonId = "ghost"
            })
        };
        var service = new QueuedWorkflowInteractionService(presenter);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowDialogAsync(DialogRequest(), Token));
    }

    [Fact]
    public async Task Queued_DialogAndAlert_ShareSingleModalQueue()
    {
        var dialogEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDialog = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var alertEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var presenter = new FakeWorkflowInteractionService
        {
            OnDialog = async (request, cancellationToken) =>
            {
                dialogEntered.TrySetResult();
                await releaseDialog.Task.WaitAsync(cancellationToken);
                return new WorkflowDialogResult { Outcome = WorkflowDialogOutcome.Button, ButtonId = request.Buttons[0].Id };
            },
            OnAlert = (_, _) =>
            {
                alertEntered.TrySetResult();
                return Task.FromResult(true);
            }
        };
        var service = new QueuedWorkflowInteractionService(presenter);

        var dialog = service.ShowDialogAsync(DialogRequest(), Token);
        await dialogEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        var alert = service.ShowAlertAsync(new WorkflowAlertRequest { Title = "Alert" }, Token);

        Assert.False(alertEntered.Task.IsCompleted);
        releaseDialog.SetResult();
        Assert.Equal("ok", (await dialog).ButtonId);
        Assert.True(await alert);
        Assert.True(alertEntered.Task.IsCompleted);
    }

    [Fact]
    public async Task Queued_ShowDialogInvalidTimeout_ThrowsArgumentOutOfRange()
    {
        var service = new QueuedWorkflowInteractionService(new FakeWorkflowInteractionService());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.ShowDialogAsync(DialogRequest(TimeSpan.Zero), Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.ShowDialogAsync(DialogRequest(TimeSpan.FromSeconds(-1)), Token));
    }

    [Fact]
    public async Task Queued_ShowDialogWithoutButtons_ThrowsInvalidDataException()
    {
        var service = new QueuedWorkflowInteractionService(new FakeWorkflowInteractionService());
        var request = new WorkflowDialogRequest { Title = "Confirm" };

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowDialogAsync(request, Token));
    }

    [Fact]
    public async Task Queued_ShowPanel_ForwardsCompleteRequestAndReturnsEvent()
    {
        var presenter = new FakeWorkflowInteractionService();
        presenter.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.TimedOut });
        var service = new QueuedWorkflowInteractionService(presenter);
        var request = new WorkflowPanelRequest
        {
            Title = "Panel",
            Timeout = TimeSpan.FromSeconds(2),
            Rows = [new WorkflowPanelTextUpdate { RowId = "row", Label = "Label", Text = "value" }]
        };

        var result = await service.ShowPanelAsync(request, Token);

        Assert.Equal(WorkflowPanelEventKind.TimedOut, result.Kind);
        Assert.Same(request, presenter.PanelRequest);
        Assert.Single(presenter.PanelRequest!.Rows);
    }

    [Fact]
    public async Task Queued_ShowPanelDuplicateRowIds_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService();
        var service = new QueuedWorkflowInteractionService(presenter);
        var request = new WorkflowPanelRequest
        {
            Title = "Panel",
            Rows =
            [
                new WorkflowPanelTextUpdate { RowId = "row", Text = "a" },
                new WorkflowPanelDividerUpdate { RowId = "row" }
            ]
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowPanelAsync(request, Token));
        Assert.Null(presenter.PanelRequest);
    }

    [Fact]
    public async Task Queued_ShowPanelOverRowLimit_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService();
        var service = new QueuedWorkflowInteractionService(presenter);
        List<WorkflowPanelUpdate> rows = [.. Enumerable.Range(0, WorkflowInteractionLimits.MaxPanelRows + 1)
            .Select(index => (WorkflowPanelUpdate)new WorkflowPanelTextUpdate { RowId = "r" + index, Text = "v" })];
        var request = new WorkflowPanelRequest { Title = "Panel", Rows = rows };

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowPanelAsync(request, Token));
        Assert.Null(presenter.PanelRequest);
    }

    [Fact]
    public async Task Queued_ShowPanelInvalidRow_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService();
        var service = new QueuedWorkflowInteractionService(presenter);
        var request = new WorkflowPanelRequest
        {
            Title = "Panel",
            Rows = [new WorkflowPanelTextUpdate { RowId = "has space", Text = "v" }]
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowPanelAsync(request, Token));
        Assert.Null(presenter.PanelRequest);
    }

    [Fact]
    public async Task Queued_ShowPanelInvalidTimeout_ThrowsArgumentOutOfRange()
    {
        var presenter = new FakeWorkflowInteractionService();
        var service = new QueuedWorkflowInteractionService(presenter);
        var request = new WorkflowPanelRequest { Title = "Panel", Timeout = TimeSpan.Zero };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.ShowPanelAsync(request, Token));
        Assert.Null(presenter.PanelRequest);
    }

    [Fact]
    public async Task Queued_ShowPanelEmptyButtonEventFromPresenter_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService
        {
            OnPanelShow = (_, _) => Task.FromResult(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = string.Empty })
        };
        var service = new QueuedWorkflowInteractionService(presenter);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowPanelAsync(new WorkflowPanelRequest { Title = "Panel" }, Token));
    }

    [Fact]
    public async Task Queued_ShowPanelNonButtonEventWithButtonId_ThrowsInvalidDataException()
    {
        var presenter = new FakeWorkflowInteractionService
        {
            OnPanelShow = (_, _) => Task.FromResult(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed, ButtonId = "ghost" })
        };
        var service = new QueuedWorkflowInteractionService(presenter);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ShowPanelAsync(new WorkflowPanelRequest { Title = "Panel" }, Token));
    }

    [Fact]
    public async Task ProgressHandle_UpdateForwardsAndAfterCloseThrows()
    {
        var progress = new FakeWorkflowProgress();
        var handle = new InteractionProgressHandle(progress);

        await handle.UpdateAsync("half", 0.5d, Token);
        Assert.Equal(("half", (double?)0.5d), Assert.Single(progress.Updates));
        await handle.CloseAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => handle.UpdateAsync("late", 0.75d, Token));
        await handle.CloseAsync();
        await handle.DisposeAsync();
        Assert.True(progress.Disposed);
    }

    [Fact]
    public async Task ProgressHandle_UpdateRejectsOutOfRangeProgressAndOverlongMessage()
    {
        var handle = new InteractionProgressHandle(new FakeWorkflowProgress());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => handle.UpdateAsync("message", 1.5d, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => handle.UpdateAsync("message", double.NaN, Token));
        await Assert.ThrowsAsync<InvalidDataException>(() => handle.UpdateAsync(
            new string('x', WorkflowInteractionLimits.MaxMessageLength + 1), 0.5d, Token));
        await handle.DisposeAsync();
        await handle.DisposeAsync();
    }

    private static WorkflowDialogRequest DialogRequest(TimeSpan? timeout = null) => new()
    {
        Title = "Confirm",
        Message = "Continue?",
        Buttons = [new WorkflowDialogButton { Id = "ok", Label = "OK" }],
        Timeout = timeout
    };
}