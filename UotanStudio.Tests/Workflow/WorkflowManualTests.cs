using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class WorkflowManualTests
{
    private readonly List<FlowNodeViewModel> _nodes = [];
    private readonly List<NodeConnectionViewModel> _edges = [];

    [Fact]
    public async Task Run_FileObjectAndChecksum_HashesBytesNotPath()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, "abc"u8.ToArray(), TestContext.Current.CancellationToken);
            var start = Add("Flow.Start");
            var file = Add("Input.File");
            var hash = Add("Validation.Data.Hash");
            var end = Add("Flow.End");
            file.Input.Single(p => p.Title == "Path").InitialValue = path;
            Wire(start, "Completed", file);
            Wire(file, "Completed", hash);
            Wire(file, "Artifact", hash, "Data");
            Wire(hash, "Completed", end);

            await ExecuteAsync();

            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                hash.Output.Single(p => p.Title == "Hash").Data);
            Assert.Equal(NodeExecutionStatus.Succeeded, end.ExecutionStatus);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Run_ThreeIterations_RoutesByIndexAndEndsOnce()
    {
        var start = Add("Flow.Start");
        var loop = Add("Flow.Collection.Loop");
        var compare = Add("Flow.Condition.Compare");
        var branch = Add("Flow.Condition.Branch");
        var yes = Add("Feedback.Progress.Report");
        var no = Add("Feedback.Progress.Report");
        var end = Add("Flow.End");
        loop.Input.Single(p => p.Title == "Count").InitialValue = 3d;
        Wire(start, "Completed", loop);
        Wire(loop, "Body", branch);
        Wire(loop, "Index", compare, "Left");
        Wire(compare, "Result", branch, "Condition");
        Wire(branch, "True", yes);
        Wire(branch, "False", no);
        Wire(loop, "Completed", end);
        List<string> trace = [];
        foreach (var (node, label) in new[] { (yes, "yes"), (no, "no"), (end, "end") })
        {
            node.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(node.ExecutionStatus) && node.ExecutionStatus == NodeExecutionStatus.Succeeded)
                {
                    trace.Add(label);
                }
            };
        }

        await ExecuteAsync();
        Assert.Equal(["yes", "yes", "no", "end"], trace);
    }

    private FlowNodeViewModel Add(string key)
    {
        var node = NodeFactoryRegistrar.Descriptors.Single(d => d.TypeKey == key).Factory();
        _nodes.Add(node);
        return node;
    }

    private void Wire(FlowNodeViewModel from, string output, FlowNodeViewModel to, string input = "Flow")
    {
        var port = to.Input.Single(p => p.Title == input);
        Assert.True(NodeEndpointPolicy.IsVisibleOnCanvas(to, port));
        _edges.Add(new NodeConnectionViewModel(from.Output.Single(p => p.Title == output), port));
    }

    private async Task ExecuteAsync()
    {
        Assert.Empty(WorkflowGraphValidation.Validate(_nodes, _edges, forExecution: true, requireEntryExit: true));
        var connections = WorkflowPersistenceService.BuildConnectionDtos(_nodes, _edges);
        var engine = new NodeExecutionEngine(LogService.Instance);
        var result = await engine.ExecuteAsync(_nodes, connections.Select(c => new NodeConnection
        {
            SourceInstanceId = c.SourceInstanceId!,
            SourceConnector = c.SourceConnectorTitle,
            SourcePortId = c.SourcePortId,
            TargetInstanceId = c.TargetInstanceId!,
            TargetConnector = c.TargetConnectorTitle,
            TargetPortId = c.TargetPortId
        }).ToList(), TestContext.Current.CancellationToken);
        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
    }
}