using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class StructuredFlowTests : IDisposable
{
    private readonly HashSet<string> _previousKeys = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _trace = [];
    private string? _conditionKey;

    public void Dispose()
    {
        if (_conditionKey is not null)
        {
            NodeFactoryRegistrar.UnregisterVisualPlugin(_conditionKey);
        }
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_previousKeys.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    [Fact]
    public async Task ExecuteAsync_LoopIndexDrivesIf_RecomputesConditionAndJoinsOncePerIteration()
    {
        var loop = CountedLoop(3);
        var compare = LessThan(1);
        var branch = FlowControlNodeViewModel.CreateBranchNode();
        var yes = Record("yes");
        var no = Record("no");
        var join = Record("join");
        var done = Record("done");

        var result = await RunAsync([loop, compare, branch, yes, no, join, done],
            [Link(loop, "Index", compare, "Left"), Link(compare, "Result", branch, "Condition"),
             Link(loop, "Body", branch), Link(branch, "True", yes), Link(branch, "False", no),
             Link(yes, "Flow", join), Link(no, "Flow", join), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(["yes", "join", "no", "join", "no", "join", "done"], _trace);
    }

    [Fact]
    public async Task ExecuteAsync_ForEachSwitch_RoutesEachItemToOneCaseOrDefaultInListOrder()
    {
        var loop = LoopNodes.CreateForEachNode();
        Set(loop, "List", new[] { "red", "Blue", "blue", "red" });
        var select = SwitchNodeViewModel.CreateSwitchNode();
        Set(select, "Cases", "red\nblue");
        var red = Record("red");
        var blue = Record("blue");
        var fallback = Record("default");
        var done = Record("done");

        var result = await RunAsync([loop, select, red, blue, fallback, done],
            [Link(loop, "Body", select), Link(loop, "Item", select, "Value"),
             Link(select, "Case: red", red), Link(select, "Case: blue", blue),
             Link(select, "Default", fallback), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(["red", "default", "blue", "red", "done"], _trace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_EmptyLoop_OnlyRunsCompleted(bool forEach)
    {
        var loop = forEach ? LoopNodes.CreateForEachNode() : CountedLoop(0);
        if (forEach)
        {
            Set(loop, "List", Array.Empty<string>());
        }
        var body = Record("body");
        var done = Record("done");

        var result = await RunAsync([loop, body, done], [Link(loop, "Body", body), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(["done"], _trace);
    }

    [Theory]
    [InlineData(true, "x:0:0 inner y:1:0 inner done")]
    [InlineData(false, "x:0:0 x:0:1 inner y:1:0 y:1:1 inner done")]
    public async Task ExecuteAsync_NestedJump_SkipsRemainingBodyAndOnlyControlsInnermostLoop(bool stop, string expected)
    {
        var outer = LoopNodes.CreateForEachNode();
        Set(outer, "List", new[] { "x", "y" });
        var inner = CountedLoop(2);
        var visit = new Probe(node => _trace.Add($"{node.ReadInput("Item")}:{node.ReadInput("Outer")}:{node.ReadInput("Index")}"));
        var jump = stop ? LoopNodes.CreateBreakNode() : LoopNodes.CreateContinueNode();
        var tail = Record("tail");
        var innerDone = Record("inner");
        var done = Record("done");

        var result = await RunAsync([outer, inner, visit, jump, tail, innerDone, done],
            [Link(outer, "Body", inner), Link(outer, "Index", visit, "Outer"), Link(outer, "Item", visit, "Item"),
             Link(inner, "Body", visit), Link(inner, "Index", visit, "Index"),
             Link(visit, "Flow", jump), Link(visit, "Flow", tail),
             Link(inner, "Completed", innerDone), Link(outer, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(expected.Split(' '), _trace);
    }

    [Theory]
    [InlineData(false, 0, "done")]
    [InlineData(false, 1, "0 done")]
    [InlineData(true, 0, "0 done")]
    [InlineData(true, 1, "0 done")]
    [InlineData(false, 2, "0 1 done")]
    [InlineData(true, 2, "0 1 done")]
    public async Task ExecuteAsync_ConditionalLoop_ChecksNextIndexAndAllowsExitAtLimit(bool postTest, int threshold, string expected)
    {
        var loop = ConditionalLoop(postTest, threshold, 2);
        var body = new Probe(node => _trace.Add($"{node.ReadInput("Index")}"));
        var done = Record("done");

        var result = await RunAsync([loop, body, done],
            [Link(loop, "Body", body), Link(loop, "Index", body, "Index"), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(expected.Split(' '), _trace);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_ConditionStillTrueAtLimit_FailsWithoutRunningCompleted(bool postTest)
    {
        var loop = ConditionalLoop(postTest, 3, 2);
        var body = Record("body");
        var done = Record("done");

        var result = await RunAsync([loop, body, done], [Link(loop, "Body", body), Link(loop, "Completed", done)]);

        Assert.Contains(loop.InstanceId, result.FailedNodes);
        Assert.Equal(NodeExecutionStatus.Failed, loop.ExecutionStatus);
        Assert.Equal(LanguageService.Instance.GetString("Node_Graph_LoopLimit"), loop.ExecutionError);
        Assert.Equal(["body", "body"], _trace);
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(0.5)]
    [InlineData(10001d)]
    public async Task ExecuteAsync_InvalidCount_RejectsBeforeAnyIteration(double count)
    {
        var loop = CountedLoop(count);
        var body = Record("body");
        var done = Record("done");

        var result = await RunAsync([loop, body, done], [Link(loop, "Body", body), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Contains(LanguageService.Instance.GetString("Node_Graph_InvalidLoopCount"), loop.ExecutionError);
        Assert.Empty(_trace);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(1.5d)]
    [InlineData(10001d)]
    public async Task ExecuteAsync_InvalidDoWhileLimit_RejectsBeforeFirstBody(double limit)
    {
        var loop = ConditionalLoop(true, 1, limit);
        var body = Record("body");

        var result = await RunAsync([loop, body], [Link(loop, "Body", body)]);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Contains(LanguageService.Instance.GetString("Node_Graph_InvalidLoopLimit"), loop.ExecutionError);
        Assert.Empty(_trace);
    }

    [Fact]
    public async Task ExecuteAsync_MissingDoWhileCondition_RejectsBeforeFirstBody()
    {
        var loop = LoopNodes.CreateDoWhileNode();
        var body = Record("body");

        var result = await RunAsync([loop, body], [Link(loop, "Body", body)]);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal(NodeExecutionStatus.Failed, loop.ExecutionStatus);
        Assert.Empty(_trace);
    }

    [Theory]
    [InlineData(64, ExecutionStatus.Succeeded)]
    [InlineData(65, ExecutionStatus.Failed)]
    public async Task ExecuteAsync_DeepNesting_EnforcesLoopDepthBeforeRunningBody(int depth, ExecutionStatus expected)
    {
        var loops = Enumerable.Range(0, depth).Select(_ => CountedLoop(1)).ToArray();
        var body = Record("body");
        List<NodeConnection> connections = [];
        for (var i = 1; i < depth; i++)
        {
            connections.Add(Link(loops[i - 1], "Body", loops[i]));
        }
        connections.Add(Link(loops[^1], "Body", body));

        var result = await RunAsync([.. loops, body], connections);

        Assert.Equal(expected, result.Status);
        if (expected == ExecutionStatus.Failed)
        {
            Assert.Contains(LanguageService.Instance.GetString("Node_Graph_ExecutionLimit"), result.ErrorMessage);
            Assert.Empty(_trace);
        }
        else
        {
            Assert.Equal(["body"], _trace);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_JumpOutsideLoop_RejectsGraph(bool stop)
    {
        var jump = stop ? LoopNodes.CreateBreakNode() : LoopNodes.CreateContinueNode();

        var result = await RunAsync([jump], []);

        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Contains(LanguageService.Instance.GetString("Node_Graph_OutsideLoop"), jump.ExecutionError);
    }

    [Fact]
    public async Task ExecuteAsync_CancelDuringBody_StopsBeforeNextIterationOrCompleted()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var loop = CountedLoop(3);
        var body = new Probe(_ =>
        {
            _trace.Add("body");
            cancellation.Cancel();
        });
        var done = Record("done");
        var engine = new NodeExecutionEngine(new SilentLog());

        var start = StartNodeViewModel.CreateStartNode();
        var end = EndNodeViewModel.CreateEndNode();
        var result = await engine.ExecuteAsync([start, loop, body, done, end],
            [Link(start, "Completed", loop), Link(loop, "Body", body), Link(loop, "Completed", done),
                Link(done, "Flow", end)], cancellation.Token);

        Assert.Equal(ExecutionStatus.Cancelled, result.Status);
        Assert.Equal(["body"], _trace);
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public async Task ExecuteAsync_BodyError_BlocksDependentsAndCompletionButNotIndependentWork()
    {
        var loop = CountedLoop(3);
        var body = new Probe(_ => throw new InvalidOperationException("body failed"));
        var tail = Record("tail");
        var done = Record("done");
        var independent = Record("independent");

        var result = await RunAsync([loop, body, tail, done, independent],
            [Link(loop, "Body", body), Link(body, "Flow", tail), Link(loop, "Completed", done)]);

        Assert.Equal(ExecutionStatus.PartiallySucceeded, result.Status);
        Assert.Contains(body.InstanceId, result.FailedNodes);
        Assert.Equal("body failed", body.ExecutionError);
        Assert.Equal(["independent"], _trace);
    }

    [Fact]
    public async Task ExecuteAsync_DeniedDoWhileCondition_DoesNotEnterBody()
    {
        var loop = ConditionalLoop(true, 2, 4, () => ["denied"]);
        var body = Record("unexpected");
        var result = await RunAsync([loop, body], [Link(loop, "Body", body)]);
        Assert.Contains(loop.InstanceId, result.FailedNodes);
        Assert.Contains("denied", loop.ExecutionError);
        Assert.Empty(_trace);
    }

    private FlowNodeViewModel ConditionalLoop(bool postTest, int threshold, double limit,
        Func<IReadOnlyList<string>>? validate = null)
    {
        NodeFactoryRegistrar.RegisterAll();
        var compare = LessThan(threshold);
        compare.Input.Single(port => port.Title == "Left").ExposeOnComposite = true;
        compare.Output.Single(port => port.Title == "Result").ExposeOnComposite = true;
        var package = VisualPluginPackageBuilder.Create("Index condition", $"test.flow.{Guid.NewGuid():N}",
            VisualPluginKind.CompositeNode, [compare], []);
        _conditionKey = package.NodeTypeKey;
        NodeFactoryRegistrar.RegisterVisualPlugin(package, validate);
        var loop = postTest ? LoopNodes.CreateDoWhileNode() : LoopNodes.CreateWhileNode();
        Set(loop, "Condition", package.NodeTypeKey);
        Set(loop, "Limit", limit);
        return loop;
    }

    private static FlowNodeViewModel LessThan(double threshold)
    {
        var compare = ConditionNodes.CreateCompareNode();
        Set(compare, "Operator", "Less");
        Set(compare, "Right", threshold);
        return compare;
    }

    private static FlowNodeViewModel CountedLoop(double count)
    {
        var loop = FlowControlNodeViewModel.CreateLoopNode();
        Set(loop, "Count", count);
        return loop;
    }

    private Probe Record(string entry) => new(_ => _trace.Add(entry));

    private static void Set(FlowNodeViewModel node, string title, object value)
        => node.Input.Single(port => port.Title == title).InitialValue = value;

    private static NodeConnection Link(FlowNodeViewModel source, string output, FlowNodeViewModel target, string input = "Flow")
        => new()
        {
            SourceInstanceId = source.InstanceId,
            SourceConnector = output,
            SourcePortId = source.Output.Single(port => port.Title == output).StableId,
            TargetInstanceId = target.InstanceId,
            TargetConnector = input,
            TargetPortId = target.Input.Single(port => port.Title == input).StableId
        };

    private static Task<ExecutionResult> RunAsync(IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnection> connections)
    {
        var start = StartNodeViewModel.CreateStartNode();
        var end = EndNodeViewModel.CreateEndNode();
        var edges = connections.ToList();
        foreach (var node in nodes.Where(n => n.Input.Any(p => p.Title == "Flow")
                     && n.FlowKind is not (NodeFlowKind.Break or NodeFlowKind.Continue)
                     && !connections.Any(c => c.TargetInstanceId == n.InstanceId && c.TargetConnector == "Flow")))
        {
            edges.Add(Link(start, "Completed", node));
        }
        var last = nodes.FirstOrDefault(n => n.Output.Any(p => p.Title == "Completed"));
        if (last is not null)
        {
            edges.Add(Link(last, "Completed", end));
        }
        return new NodeExecutionEngine(new SilentLog()).ExecuteAsync([start, .. nodes, end], edges, TestContext.Current.CancellationToken);
    }

    private sealed class Probe : FlowNodeViewModel
    {
        private readonly Action<Probe> _visit;

        public Probe(Action<Probe> visit) : base("Probe", NodeCategory.Flow)
        {
            _visit = visit;
            TypeKey = "Test.Flow.Probe";
            Input.Add(new() { Title = "Flow", PortType = NodePortType.Flow });
            Input.Add(new() { Title = "Index", PortType = NodePortType.Number });
            Input.Add(new() { Title = "Outer", PortType = NodePortType.Number });
            Input.Add(new() { Title = "Item", PortType = NodePortType.Any });
            Output.Add(new() { Title = "Flow", PortType = NodePortType.Flow });
        }

        public override Task ExecuteAsync(INodeExecutionContext context)
        {
            _visit(this);
            WriteOutput("Flow", true);
            return Task.CompletedTask;
        }
    }

    private sealed class SilentLog : IUnifiedLog
    {
        public bool IsEnabled(LogLevel level) => false;
        public void SetMinimumLevel(LogLevel level) { }
        public void Write(LogLevel level, string source, string message) { }
        public void Write(LogLevel level, string source, string format, params object[] args) { }
    }
}