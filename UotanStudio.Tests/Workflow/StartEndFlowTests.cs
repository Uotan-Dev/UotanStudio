using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using Xunit;

namespace UotanStudio.Tests.Workflow;

public sealed class StartEndFlowTests
{
    [Fact]
    public async Task DirectStartEnd_ExecutesBothAndSucceeds()
    {
        var start = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var engine = new NodeExecutionEngine(LogService.Instance);

        var result = await engine.ExecuteAsync([start, end], [Edge(start, "Completed", end, "Flow")], TestContext.Current.CancellationToken);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Succeeded, start.ExecutionStatus);
        Assert.Equal(NodeExecutionStatus.Succeeded, end.ExecutionStatus);
    }

    [Fact]
    public async Task ReachingEnd_StopsRunAndSkipsRemainingNodes()
    {
        var start = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var after = new FlowNodeViewModel("After", NodeCategory.Flow) { TypeKey = "Test.After" };
        after.Input.Add(new NodeConnectorViewModel { Title = "Flow", PortType = NodePortType.Flow, PortId = "flow", MaxConnections = 1 });
        var engine = new NodeExecutionEngine(LogService.Instance);

        var result = await engine.ExecuteAsync(
            [start, end, after],
            [Edge(start, "Completed", end, "Flow"), Edge(start, "Completed", after, "Flow")],
            TestContext.Current.CancellationToken);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Succeeded, end.ExecutionStatus);
        Assert.Equal(NodeExecutionStatus.Skipped, after.ExecutionStatus);
    }

    [Fact]
    public void TopLevelGraph_RequiresOneStartAndAtLeastOneEnd()
    {
        var node = new FlowNodeViewModel("Only", NodeCategory.Flow) { TypeKey = "Test.Only" };
        var issues = WorkflowGraphValidation.Validate([node], [], requireEntryExit: true);

        Assert.NotEmpty(issues);
    }

    [Fact]
    public void ValidStartEndGraph_PassesTopLevelValidation()
    {
        var start = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var issues = WorkflowGraphValidation.Validate([start, end], [new NodeConnectionViewModel(start.Output[0], end.Input[0])], requireEntryExit: true);

        Assert.Empty(issues);
    }

    [Fact]
    public void TwoStarts_AreRejected()
    {
        var first = new StartNodeViewModel();
        var second = new StartNodeViewModel();
        var end = new EndNodeViewModel();
        var issues = WorkflowGraphValidation.Validate([first, second, end], [new NodeConnectionViewModel(first.Output[0], end.Input[0])], requireEntryExit: true);

        Assert.NotEmpty(issues);
    }

    private static NodeConnection Edge(FlowNodeViewModel source, string sourceConnector, FlowNodeViewModel target, string targetConnector) => new()
    {
        SourceInstanceId = source.InstanceId,
        SourceConnector = sourceConnector,
        TargetInstanceId = target.InstanceId,
        TargetConnector = targetConnector
    };
}