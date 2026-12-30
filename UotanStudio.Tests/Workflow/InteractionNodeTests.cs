using System.Text;
using Avalonia;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class InteractionNodeTests : IDisposable
{
    private readonly HashSet<string> _registered = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public InteractionNodeTests() => NodeFactoryRegistrar.RegisterAll();

    public void Dispose()
    {
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_registered.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static FlowNodeViewModel Create(string key) =>
        InteractionNodeViewModel.TypeKeys.Contains(key, StringComparer.Ordinal)
            ? InteractionNodeViewModel.Create(key)
            : NodeFactoryRegistrar.Descriptors.Single(descriptor => descriptor.TypeKey == key).Factory();

    private static void Set(FlowNodeViewModel node, string title, object? value) =>
        node.Input.Single(port => port.Title == title).InitialValue = value;

    private static object? Output(FlowNodeViewModel node, string title) =>
        node.Output.Single(port => port.Title == title).Data;

    private static string? TextOutput(FlowNodeViewModel node, string title) => Output(node, title) as string;

    private static bool BoolOutput(FlowNodeViewModel node, string title) => Assert.IsType<bool>(Output(node, title));

    [Fact]
    public async Task Run_PanelChain_AddsRowsInOrderAndShowsCompletePanel()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var convert = graph.Add("Data.Value.Convert");
        Set(convert, "Input", Encoding.UTF8.GetBytes("hello"));
        var list = graph.Add("Data.List.FromText");
        Set(list, "Text", "alpha\nbeta\ngamma");
        var create = graph.Add("UI.Panel.Create");
        Set(create, "Title", "Build log");
        var textRow = graph.Add("UI.Panel.Text");
        Set(textRow, "Row ID", "greeting");
        Set(textRow, "Label", "Greeting");
        var literalRow = graph.Add("UI.Panel.Text");
        Set(literalRow, "Label", "Literal");
        Set(literalRow, "Value", "plain");
        var itemsRow = graph.Add("UI.Panel.Value");
        Set(itemsRow, "Row ID", "items");
        Set(itemsRow, "Label", "Items");
        var countRow = graph.Add("UI.Panel.Value");
        Set(countRow, "Row ID", "count");
        Set(countRow, "Label", "Count");
        var progressRow = graph.Add("UI.Panel.Progress");
        Set(progressRow, "Row ID", "work");
        Set(progressRow, "Label", "Work");
        Set(progressRow, "Message", "half");
        Set(progressRow, "Progress", 0.5d);
        var clampedRow = graph.Add("UI.Panel.Progress");
        Set(clampedRow, "Row ID", "clamped");
        Set(clampedRow, "Label", "Clamped");
        var waitingRow = graph.Add("UI.Panel.Progress");
        Set(waitingRow, "Row ID", "waiting");
        Set(waitingRow, "Label", "Waiting");
        Set(waitingRow, "Indeterminate", true);
        var button = graph.Add("UI.Panel.Button");
        Set(button, "Button ID", "next");
        Set(button, "Label", "Next");
        Set(button, "Style", "Primary");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");

        graph.Then(start, create);
        graph.Then(create, textRow);
        graph.Then(textRow, literalRow);
        graph.Then(literalRow, itemsRow);
        graph.Then(itemsRow, countRow);
        graph.Then(countRow, progressRow);
        graph.Then(progressRow, clampedRow);
        graph.Then(clampedRow, waitingRow);
        graph.Then(waitingRow, button);
        graph.Then(button, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", textRow, "UI");
        graph.Connect(textRow, "UI", literalRow, "UI");
        graph.Connect(literalRow, "UI", itemsRow, "UI");
        graph.Connect(itemsRow, "UI", countRow, "UI");
        graph.Connect(countRow, "UI", progressRow, "UI");
        graph.Connect(progressRow, "UI", clampedRow, "UI");
        graph.Connect(clampedRow, "UI", waitingRow, "UI");
        graph.Connect(waitingRow, "UI", button, "UI");
        graph.Connect(button, "UI", show, "UI");
        graph.Connect(convert, "Output", textRow, "Value");
        graph.Connect(list, "List", itemsRow, "Value");
        graph.Connect(list, "Count", countRow, "Value");
        graph.Connect(list, "Count", clampedRow, "Progress");

        var service = new FakeWorkflowInteractionService();
        service.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = "next" });

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal("Build log", service.PanelRequest?.Title);
        Assert.Null(service.PanelRequest?.Timeout);
        var updates = service.PanelRequest!.Rows;
        Assert.Equal(8, updates.Count);
        Assert.Equal(new WorkflowPanelTextUpdate { RowId = "greeting", Label = "Greeting", Text = "hello" }, updates[0]);
        Assert.Equal(new WorkflowPanelTextUpdate { RowId = literalRow.InstanceId, Label = "Literal", Text = "plain" }, updates[1]);
        Assert.Equal(new WorkflowPanelTextUpdate { RowId = "items", Label = "Items", Text = "alpha, beta, gamma" }, updates[2]);
        Assert.Equal(new WorkflowPanelTextUpdate { RowId = "count", Label = "Count", Text = "3" }, updates[3]);
        Assert.Equal(new WorkflowPanelProgressUpdate { RowId = "work", Label = "Work", Message = "half", Progress = 0.5d }, updates[4]);
        Assert.Equal(1d, Assert.IsType<WorkflowPanelProgressUpdate>(updates[5]).Progress!.Value);
        Assert.Null(Assert.IsType<WorkflowPanelProgressUpdate>(updates[6]).Progress);
        Assert.Equal(new WorkflowPanelButtonUpdate { RowId = "next", Label = "Next", Style = WorkflowButtonStyle.Primary, Enabled = true }, updates[7]);
        Assert.Equal("next", TextOutput(show, "Button"));
        Assert.False(BoolOutput(show, "Closed"));
        Assert.False(BoolOutput(show, "TimedOut"));
        Assert.Equal(8, Assert.IsType<WorkflowPanelComposition>(Output(button, "UI")).Rows.Count);
    }

    [Fact]
    public async Task Run_PanelChain_SameRowIdUpdatesInPlaceAndKeepsEarlierSnapshots()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var first = graph.Add("UI.Panel.Text");
        Set(first, "Row ID", "shared");
        Set(first, "Value", "first");
        var second = graph.Add("UI.Panel.Text");
        Set(second, "Row ID", "shared");
        Set(second, "Value", "second");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, first);
        graph.Then(first, second);
        graph.Then(second, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", first, "UI");
        graph.Connect(first, "UI", second, "UI");
        graph.Connect(second, "UI", show, "UI");
        var service = new FakeWorkflowInteractionService();
        service.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed });

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        var row = Assert.IsType<WorkflowPanelTextUpdate>(Assert.Single(service.PanelRequest!.Rows));
        Assert.Equal("shared", row.RowId);
        Assert.Equal("second", row.Text);
        var firstSnapshot = Assert.IsType<WorkflowPanelComposition>(Output(first, "UI"));
        Assert.Equal("first", Assert.IsType<WorkflowPanelTextUpdate>(Assert.Single(firstSnapshot.Rows)).Text);
        var secondSnapshot = Assert.IsType<WorkflowPanelComposition>(Output(second, "UI"));
        Assert.Equal("second", Assert.IsType<WorkflowPanelTextUpdate>(Assert.Single(secondSnapshot.Rows)).Text);
    }

    [Fact]
    public async Task Run_PanelShowButton_RoutesThroughSwitchCase()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var button = graph.Add("UI.Panel.Button");
        Set(button, "Button ID", "go");
        Set(button, "Label", "Go");
        var show = graph.Add("UI.Panel.Show");
        var branch = graph.Add("Flow.Condition.Switch");
        Set(branch, "Cases", "go\nalt");
        var endGo = graph.Add("Flow.End");
        var endAlt = graph.Add("Flow.End");
        var endDefault = graph.Add("Flow.End");

        graph.Then(start, create);
        graph.Then(create, button);
        graph.Then(button, show);
        graph.Then(show, branch);
        graph.Connect(create, "UI", button, "UI");
        graph.Connect(button, "UI", show, "UI");
        graph.Connect(show, "Button", branch, "Value");
        graph.Then(branch, endGo, "Case: go");
        graph.Then(branch, endAlt, "Case: alt");
        graph.Then(branch, endDefault, "Default");

        var service = new FakeWorkflowInteractionService();
        service.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = "go" });

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Contains(service.PanelRequest!.Rows, item => item is WorkflowPanelButtonUpdate { RowId: "go" });
        Assert.Equal("go", TextOutput(show, "Button"));
        Assert.Equal(NodeExecutionStatus.Succeeded, endGo.ExecutionStatus);
        Assert.Equal(NodeExecutionStatus.Skipped, endAlt.ExecutionStatus);
        Assert.Equal(NodeExecutionStatus.Skipped, endDefault.ExecutionStatus);
    }

    [Theory]
    [InlineData(WorkflowDialogOutcome.Button, "no", "no", false, false)]
    [InlineData(WorkflowDialogOutcome.Closed, "", "", true, false)]
    [InlineData(WorkflowDialogOutcome.TimedOut, "", "", false, true)]
    public async Task Run_Dialog_ReportsButtonClosedAndTimeoutOutcomes(
        WorkflowDialogOutcome outcome, string buttonId, string expectedButton, bool expectedClosed, bool expectedTimedOut)
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var dialog = graph.Add("UI.Dialog");
        Set(dialog, "Title", "Confirm");
        Set(dialog, "Message", "Continue?");
        Set(dialog, "Buttons", "yes=Yes\nno=No");
        Set(dialog, "Timeout Seconds", 30d);
        var end = graph.Add("Flow.End");
        graph.Then(start, dialog);
        graph.Then(dialog, end);

        var service = new FakeWorkflowInteractionService
        {
            OnDialog = (_, _) => Task.FromResult(new WorkflowDialogResult { Outcome = outcome, ButtonId = buttonId })
        };

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        var request = Assert.IsType<WorkflowDialogRequest>(service.DialogRequest);
        Assert.Equal("Confirm", request.Title);
        Assert.Equal("Continue?", request.Message);
        Assert.Equal(TimeSpan.FromSeconds(30), request.Timeout!.Value);
        Assert.Equal(new[] { "yes", "no" }, request.Buttons.Select(button => button.Id).ToArray());
        Assert.Equal(new[] { "Yes", "No" }, request.Buttons.Select(button => button.Label).ToArray());
        Assert.Equal(expectedButton, TextOutput(dialog, "Button"));
        Assert.Equal(expectedClosed, BoolOutput(dialog, "Closed"));
        Assert.Equal(expectedTimedOut, BoolOutput(dialog, "TimedOut"));
        Assert.Equal(NodeExecutionStatus.Succeeded, end.ExecutionStatus);
    }

    [Fact]
    public async Task Run_DialogWithEmptyButtons_UsesLocalizedOkDefault()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var dialog = graph.Add("UI.Dialog");
        var end = graph.Add("Flow.End");
        graph.Then(start, dialog);
        graph.Then(dialog, end);
        var service = new FakeWorkflowInteractionService();

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        var button = Assert.Single(service.DialogRequest!.Buttons);
        Assert.Equal("ok", button.Id);
        Assert.Equal(LanguageService.Instance.GetString("Interaction_Ok"), button.Label);
        Assert.Equal(WorkflowButtonStyle.Primary, button.Style);
        Assert.Equal("ok", TextOutput(dialog, "Button"));
    }

    [Theory]
    [InlineData("Warning", WorkflowAlertSeverity.Warning, false)]
    [InlineData("Error", WorkflowAlertSeverity.Error, true)]
    public async Task Run_Alert_ReportsSeverityAndAcknowledgement(string severity, WorkflowAlertSeverity expectedSeverity, bool acknowledged)
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var alert = graph.Add("UI.Alert");
        Set(alert, "Severity", severity);
        Set(alert, "Title", "Heads up");
        Set(alert, "Message", "Careful");
        var end = graph.Add("Flow.End");
        graph.Then(start, alert);
        graph.Then(alert, end);
        var service = new FakeWorkflowInteractionService
        {
            OnAlert = (_, _) => Task.FromResult(acknowledged)
        };

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        var request = Assert.IsType<WorkflowAlertRequest>(service.AlertRequest);
        Assert.Equal(expectedSeverity, request.Severity);
        Assert.Equal("Heads up", request.Title);
        Assert.Equal("Careful", request.Message);
        Assert.Equal(acknowledged, BoolOutput(alert, "Acknowledged"));
    }

    [Fact]
    public async Task Run_ProgressChain_StreamsUpdatesThroughUIValueAndDisposes()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var list = graph.Add("Data.List.FromText");
        Set(list, "Text", "a\nb\nc");
        var open = graph.Add("UI.Progress.Open");
        Set(open, "Title", "Working");
        Set(open, "Message", "start");
        Set(open, "Indeterminate", true);
        var half = graph.Add("UI.Progress.Update");
        Set(half, "Message", "half");
        Set(half, "Progress", 0.5d);
        var external = graph.Add("UI.Progress.Update");
        Set(external, "Message", "external");
        var unknown = graph.Add("UI.Progress.Update");
        Set(unknown, "Message", "indeterminate");
        Set(unknown, "Progress", 0.25d);
        Set(unknown, "Indeterminate", true);
        var close = graph.Add("UI.Progress.Close");
        var end = graph.Add("Flow.End");

        graph.Then(start, open);
        graph.Then(open, half);
        graph.Then(half, external);
        graph.Then(external, unknown);
        graph.Then(unknown, close);
        graph.Then(close, end);
        graph.Connect(open, "UI", half, "UI");
        graph.Connect(half, "UI", external, "UI");
        graph.Connect(external, "UI", unknown, "UI");
        graph.Connect(unknown, "UI", close, "UI");
        graph.Connect(list, "Count", external, "Progress");

        var service = new FakeWorkflowInteractionService();
        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        var request = Assert.IsType<WorkflowProgressRequest>(service.ProgressRequest);
        Assert.Equal("Working", request.Title);
        Assert.Equal("start", request.Message);
        Assert.Null(request.Progress);
        Assert.Equal(3, service.Progress!.Updates.Count);
        Assert.Equal(("half", (double?)0.5d), service.Progress.Updates[0]);
        Assert.Equal(("external", (double?)1d), service.Progress.Updates[1]);
        Assert.Equal(("indeterminate", (double?)null), service.Progress.Updates[2]);
        Assert.True(service.Progress.Disposed);
        Assert.Same(Output(open, "UI"), Output(close, "UI"));
    }

    [Fact]
    public async Task Execute_ProgressUpdate_ReportsFractionToExecutionContext()
    {
        var node = Create("UI.Progress.Update");
        var progress = new FakeWorkflowProgress();
        var handle = new InteractionProgressHandle(progress);
        Set(node, "UI", handle);
        Set(node, "Message", "half");
        Set(node, "Progress", 0.5d);
        Set(node, "Indeterminate", false);
        foreach (var port in node.Input)
        {
            port.Data = port.InitialValue;
        }
        var reported = new List<double>();
        var service = new FakeWorkflowInteractionService();
        var context = new ExecutionContextImpl(new InteractionSilentLog(), Token, reported.Add, interactions: service);

        await node.ExecuteAsync(context);

        Assert.Equal(new[] { 0.5d }, reported);
        var update = Assert.Single(progress.Updates);
        Assert.Equal("half", update.Message);
        Assert.Equal(0.5d, update.Progress!.Value);
        Assert.Same(handle, Output(node, "UI"));
    }

    [Fact]
    public async Task Run_PanelShowTimeout_ReportsTimedOutAndRequestedTimeout()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        Set(show, "Timeout Seconds", 5d);
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");
        var service = new FakeWorkflowInteractionService();
        service.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.TimedOut });

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(5), service.PanelRequest!.Timeout);
        Assert.Equal(string.Empty, TextOutput(show, "Button"));
        Assert.False(BoolOutput(show, "Closed"));
        Assert.True(BoolOutput(show, "TimedOut"));
    }

    [Fact]
    public async Task Run_PanelShowClosedEvent_ReportsClosed()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");
        var service = new FakeWorkflowInteractionService();
        service.PanelEvents.Enqueue(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed });

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(string.Empty, TextOutput(show, "Button"));
        Assert.True(BoolOutput(show, "Closed"));
        Assert.False(BoolOutput(show, "TimedOut"));
    }

    [Fact]
    public async Task Run_PanelShowCancelled_ReturnsCancelledResult()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeWorkflowInteractionService
        {
            OnPanelShow = async (_, cancellationToken) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed };
            }
        };
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var run = graph.RunAsync(service, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);
        await cancellation.CancelAsync();
        var result = await run;

        Assert.Equal(ExecutionStatus.Cancelled, result.Status);
    }

    [Fact]
    public async Task Run_PanelShowEmptyButtonEventFromHost_MarksNodeFailed()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");
        var service = new FakeWorkflowInteractionService
        {
            OnPanelShow = (_, _) => Task.FromResult(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Button, ButtonId = string.Empty })
        };

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.PartiallySucceeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Failed, show.ExecutionStatus);
        Assert.Contains("button ID", show.ExecutionError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_PanelShowClosedEventWithButtonIdFromHost_MarksNodeFailed()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");
        var service = new FakeWorkflowInteractionService
        {
            OnPanelShow = (_, _) => Task.FromResult(new WorkflowPanelEvent { Kind = WorkflowPanelEventKind.Closed, ButtonId = "ghost" })
        };

        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.PartiallySucceeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Failed, show.ExecutionStatus);
        Assert.Contains("non-button", show.ExecutionError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_PanelRowWithProgressUI_FailsWithCompositionError()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var progress = graph.Add("UI.Progress.Open");
        var row = graph.Add("UI.Panel.Text");
        Set(row, "Row ID", "row");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, progress);
        graph.Then(progress, row);
        graph.Then(row, show);
        graph.Then(show, end);
        graph.Connect(progress, "UI", row, "UI");
        graph.Connect(row, "UI", show, "UI");

        var service = new FakeWorkflowInteractionService();
        var result = await graph.RunAsync(service, Token);

        Assert.Equal(ExecutionStatus.PartiallySucceeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Failed, row.ExecutionStatus);
        Assert.Equal("The UI input requires a panel composition.", row.ExecutionError);
        Assert.True(service.Progress!.Disposed);
    }

    [Theory]
    [InlineData("UI.Panel.Text")]
    [InlineData("UI.Panel.Value")]
    [InlineData("UI.Panel.Progress")]
    [InlineData("UI.Panel.Button")]
    [InlineData("UI.Panel.Divider")]
    [InlineData("UI.Panel.Show")]
    [InlineData("UI.Progress.Update")]
    [InlineData("UI.Progress.Close")]
    public void Validate_MissingUIInput_ReportsRequiredPort(string typeKey)
    {
        var node = Create(typeKey);
        var ui = node.Input.Single(port => port.Title == "UI");
        var expected = LanguageService.Instance.GetString("Node_Graph_Required", ui.LocalizedTitle);

        var issues = WorkflowGraphValidation.Validate([node], [], forExecution: true);

        Assert.Contains(issues, issue => ReferenceEquals(issue.Node, node) && issue.Message == expected);
    }

    [Fact]
    public void Validate_ButtonWithoutId_ReportsConfigError()
    {
        var create = Create("UI.Panel.Create");
        var button = Create("UI.Panel.Button");
        var connections = new[]
        {
            new NodeConnectionViewModel(create.Output.Single(port => port.Title == "Completed"), button.Input.Single(port => port.Title == "Flow")),
            new NodeConnectionViewModel(create.Output.Single(port => port.Title == "UI"), button.Input.Single(port => port.Title == "UI"))
        };

        var issues = WorkflowGraphValidation.Validate([create, button], connections, forExecution: true);

        Assert.Contains(issues, issue => ReferenceEquals(issue.Node, button)
            && issue.Message == LanguageService.Instance.GetString("Node_UI_Error_ButtonIdRequired"));
    }

    [Theory]
    [InlineData("ok=OK\nok=Duplicate", "Node_UI_Error_InvalidButtons")]
    [InlineData("=Missing", "Node_UI_Error_InvalidButtons")]
    public void Validate_DialogInvalidButtons_ReportsConfigError(string buttons, string expectedKey)
    {
        var dialog = Create("UI.Dialog");
        Set(dialog, "Buttons", buttons);

        var issues = WorkflowGraphValidation.Validate([dialog], [], forExecution: true);

        Assert.Contains(issues, issue => ReferenceEquals(issue.Node, dialog)
            && issue.Message == LanguageService.Instance.GetString(expectedKey));
    }

    [Fact]
    public void Validate_InvalidRowId_ReportsConfigError()
    {
        var row = Create("UI.Panel.Text");
        Set(row, "Row ID", "has space");

        var issues = WorkflowGraphValidation.Validate([row], [], forExecution: true);

        Assert.Contains(issues, issue => ReferenceEquals(issue.Node, row)
            && issue.Message == LanguageService.Instance.GetString("Node_UI_Error_InvalidRowId"));
    }

    [Fact]
    public void Preflight_InteractionNodeWithoutHost_ReportsUnsupported()
    {
        var show = Create("UI.Panel.Show");
        var expected = LanguageService.Instance.GetString("Node_Interaction_UnsupportedHost");

        Assert.Equal(expected, WorkflowInteractionPreflight.Validate([show], UnsupportedWorkflowInteractionService.Instance));
        Assert.Null(WorkflowInteractionPreflight.Validate([show], new FakeWorkflowInteractionService()));
    }

    [Fact]
    public async Task Run_InteractionNodeWithoutHost_FailsPreflightBeforeExecution()
    {
        var graph = new Graph();
        var start = graph.Add("Flow.Start");
        var create = graph.Add("UI.Panel.Create");
        var show = graph.Add("UI.Panel.Show");
        var end = graph.Add("Flow.End");
        graph.Then(start, create);
        graph.Then(create, show);
        graph.Then(show, end);
        graph.Connect(create, "UI", show, "UI");

        var result = await graph.RunAsync(UnsupportedWorkflowInteractionService.Instance, Token);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal(LanguageService.Instance.GetString("Node_Interaction_UnsupportedHost"), result.ErrorMessage);
        Assert.Equal(NodeExecutionStatus.Idle, create.ExecutionStatus);
        Assert.Null(Output(create, "UI"));
    }

    [Fact]
    public void Catalog_InteractionNodes_AreTemporarilyRemoved()
    {
        var descriptors = NodeFactoryRegistrar.Descriptors
            .Where(descriptor => descriptor.CategoryPath == "Interaction")
            .ToArray();

        Assert.Empty(descriptors);
        Assert.All(InteractionNodeViewModel.TypeKeys, typeKey =>
        {
            Assert.DoesNotContain(typeKey, NodeFactoryRegistrar.BuiltInTypeKeys);
            Assert.DoesNotContain(NodeFactoryRegistrar.Descriptors, descriptor => descriptor.TypeKey == typeKey);
            var node = InteractionNodeViewModel.Create(typeKey);
            Assert.Equal(typeKey, node.TypeKey);
            Assert.NotEqual("Node_" + typeKey.Replace('.', '_'), node.LocalizedTitle);
            var descriptionKey = "Node_Desc_" + typeKey.Replace('.', '_');
            Assert.NotEqual(descriptionKey, LanguageService.Instance.GetString(descriptionKey));
        });
    }

    [Fact]
    public void Catalog_InteractionPortTitlesAndHints_ResolveLocalizedText()
    {
        foreach (var key in InteractionNodeViewModel.TypeKeys)
        {
            var node = InteractionNodeViewModel.Create(key);
            Assert.All(node.Input.Concat(node.Output), port =>
            {
                var resourceKey = port.DisplayResourceKey ?? "Node_Conn_" + port.Title.Replace(" ", string.Empty);
                Assert.NotEqual(resourceKey, LanguageService.Instance.GetString(resourceKey));
                if (port.HintResourceKey is { } hintKey)
                {
                    Assert.NotEqual(hintKey, LanguageService.Instance.GetString(hintKey));
                }
            });
        }
    }

    [Fact]
    public void CanConnect_InteractionValuePorts_AcceptExternalDataAndRejectConfigWiring()
    {
        var create = Create("UI.Panel.Create");
        var textRow = Create("UI.Panel.Text");
        var valueRow = Create("UI.Panel.Value");
        var progressRow = Create("UI.Panel.Progress");
        var button = Create("UI.Panel.Button");
        var show = Create("UI.Panel.Show");
        var convert = Create("Data.Value.Convert");
        var list = Create("Data.List.FromText");

        var textValue = textRow.Input.Single(port => port.Title == "Value");
        var anyValue = valueRow.Input.Single(port => port.Title == "Value");
        var progressValue = progressRow.Input.Single(port => port.Title == "Progress");
        var buttonId = button.Input.Single(port => port.Title == "Button ID");

        Assert.True(NodeDataUtil.CanConnect(create.Output.Single(port => port.Title == "UI"), textRow.Input.Single(port => port.Title == "UI")));
        Assert.True(NodeDataUtil.CanConnect(textRow.Output.Single(port => port.Title == "UI"), valueRow.Input.Single(port => port.Title == "UI")));
        Assert.True(NodeDataUtil.CanConnect(button.Output.Single(port => port.Title == "UI"), show.Input.Single(port => port.Title == "UI")));
        Assert.False(NodeDataUtil.CanConnect(convert.Output.Single(port => port.Title == "Output"), textRow.Input.Single(port => port.Title == "UI")));
        Assert.True(NodeDataUtil.CanConnect(convert.Output.Single(port => port.Title == "Output"), textValue));
        Assert.True(NodeDataUtil.CanConnect(list.Output.Single(port => port.Title == "Count"), anyValue));
        Assert.True(NodeDataUtil.CanConnect(convert.Output.Single(port => port.Title == "Output"), anyValue));
        Assert.True(NodeDataUtil.CanConnect(list.Output.Single(port => port.Title == "Count"), progressValue));
        Assert.False(NodeDataUtil.CanConnect(convert.Output.Single(port => port.Title == "Output"), progressValue));
        Assert.True(NodeEndpointPolicy.IsStaticSetting(buttonId));
        Assert.False(NodeDataUtil.CanConnect(convert.Output.Single(port => port.Title == "Output"), buttonId));
    }

    private sealed class Graph
    {
        private readonly List<FlowNodeViewModel> _nodes = [];
        private readonly List<NodeConnection> _connections = [];

        internal FlowNodeViewModel Add(string typeKey)
        {
            var node = Create(typeKey);
            node.Location = new Point(_nodes.Count * 10, 0);
            _nodes.Add(node);
            return node;
        }

        internal void Then(FlowNodeViewModel source, FlowNodeViewModel target, string output = "Completed")
            => Connect(source, output, target, "Flow");

        internal void Connect(FlowNodeViewModel source, string output, FlowNodeViewModel target, string input)
        {
            var from = source.Output.Single(port => port.Title == output);
            var to = target.Input.Single(port => port.Title == input);
            Assert.True(NodeDataUtil.CanConnect(from, to), $"Cannot connect {source.TypeKey}.{output} to {target.TypeKey}.{input}.");
            _connections.Add(new NodeConnection
            {
                SourceInstanceId = source.InstanceId,
                SourceConnector = from.Title,
                SourcePortId = from.StableId,
                TargetInstanceId = target.InstanceId,
                TargetConnector = to.Title,
                TargetPortId = to.StableId
            });
        }

        internal async Task<ExecutionResult> RunAsync(IWorkflowInteractionService interactions, CancellationToken cancellationToken)
        {
            var engine = new NodeExecutionEngine(LogService.Instance);
            return await engine.ExecuteAsync(_nodes, _connections, cancellationToken,
                new NodeExecutionOptions { Interactions = interactions });
        }
    }
}