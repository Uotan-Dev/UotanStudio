using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class CompositeMapTests : IDisposable
{
    private readonly HashSet<string> _previousKeys = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _installed = [];

    public CompositeMapTests()
    {
        NodeFactoryRegistrar.RegisterAll();
    }

    public void Dispose()
    {
        foreach (var key in _installed)
        {
            NodeFactoryRegistrar.UnregisterVisualPlugin(key);
        }
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_previousKeys.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    [Fact]
    public async Task ExecuteAsync_RestoredMap_UsesStableKeyAndPreservesOrderAndDuplicates()
    {
        var key = InstallEncoder();
        var source = DataListNodeViewModel.CreateFromTextNode();
        Input(source, "Text").InitialValue = "z,b,z,a";
        Input(source, "Separator").InitialValue = ",";
        var map = ListMapNodeViewModel.CreateMapNode();
        Select(map, "Operation", key);
        var edge = new NodeConnectionViewModel(Output(source, "List"), Input(map, "List"));
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "map.json");
            Assert.True(await WorkflowPersistenceService.SaveAsync(path, [source, map], [edge], token));
            var snapshot = await WorkflowPersistenceService.LoadAsync(path, token);
            Assert.NotNull(snapshot);
            var runtime = WorkflowRuntimeBuilder.Build(snapshot);
            Assert.Empty(runtime.Errors);
            var restored = Assert.Single(runtime.Nodes, node => node.TypeKey == "Data.List.Map");
            Assert.Equal(key, Input(restored, "Operation").SelectedChoice?.Value);

            var result = await new NodeExecutionEngine(LogService.Instance).ExecuteAsync(runtime.Nodes, runtime.Connections, token);

            Assert.Equal(ExecutionStatus.Succeeded, result.Status);
            Assert.Equal(4d, Output(restored, "Count").Data);
            var values = Assert.IsAssignableFrom<IReadOnlyList<object?>>(Output(restored, "Results").Data);
            Assert.Equal("zbza"u8.ToArray(), values.Select(value => Assert.Single(Assert.IsType<byte[]>(value))));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EvaluateAsync_InstalledComparison_UsesCurrentLoopIndex(bool postTest)
    {
        var compare = ConditionNodes.CreateCompareNode();
        Input(compare, "Left").ExposeOnComposite = true;
        Input(compare, "Right").InitialValue = 2d;
        Input(compare, "Operator").InitialValue = "Less";
        Output(compare, "Result").ExposeOnComposite = true;
        var key = Install("less", compare);
        var loop = postTest ? LoopNodes.CreateDoWhileNode() : LoopNodes.CreateWhileNode();
        Select(loop, "Condition", key);
        var context = new Context(TestContext.Current.CancellationToken);

        Assert.True(await LoopNodes.EvaluateAsync(loop, 1, context));
        Assert.False(await LoopNodes.EvaluateAsync(loop, 2, context));
    }

    [Fact]
    public async Task ExecuteAsync_MultipleDataInputs_RejectsForcedSelectionEvenForEmptyList()
    {
        var compare = ConditionNodes.CreateCompareNode();
        Input(compare, "Left").ExposeOnComposite = true;
        Input(compare, "Right").ExposeOnComposite = true;
        Output(compare, "Result").ExposeOnComposite = true;
        var key = Install("pair", compare);
        var map = ListMapNodeViewModel.CreateMapNode();
        var selector = Input(map, "Operation");
        Assert.DoesNotContain(selector.Choices, choice => choice.Value == key);
        selector.InitialValue = key;
        Input(map, "List").Data = Array.Empty<object?>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => map.ExecuteAsync(new Context(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task EvaluateAsync_BooleanInput_IsMappableButNotAnIndexCondition()
    {
        var boolean = ConditionNodes.CreateBooleanNode();
        Input(boolean, "Left").ExposeOnComposite = true;
        Output(boolean, "Result").ExposeOnComposite = true;
        var key = Install("boolean", boolean);
        Select(ListMapNodeViewModel.CreateMapNode(), "Operation", key);
        var loop = LoopNodes.CreateWhileNode();
        var selector = Input(loop, "Condition");
        Assert.DoesNotContain(selector.Choices, choice => choice.Value == key);
        selector.InitialValue = key;

        await Assert.ThrowsAsync<InvalidOperationException>(() => LoopNodes.EvaluateAsync(loop, 0, new Context(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task ExecuteAsync_DirectoryEnumeration_RejectsSingleInputSingleOutputPackage()
    {
        var directory = DirectoryListNodeViewModel.CreateDirectoryListNode();
        Output(directory, "List").ExposeOnComposite = true;
        var key = Install("directory", directory);
        var map = ListMapNodeViewModel.CreateMapNode();
        var selector = Input(map, "Operation");
        Assert.DoesNotContain(selector.Choices, choice => choice.Value == key);
        selector.InitialValue = key;
        Input(map, "List").Data = Array.Empty<object?>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => map.ExecuteAsync(new Context(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task ExecuteAsync_ExternalFileArtifact_CanBeHashedMoreThanOnce()
    {
        var hash = DataNodeViewModel.CreateChecksumNode();
        Input(hash, "Data").ExposeOnComposite = true;
        Output(hash, "Hash").ExposeOnComposite = true;
        var key = Install("hash", hash);
        var token = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "abc.bin");
            await File.WriteAllBytesAsync(path, "abc"u8.ToArray(), token);
            await using var artifact = new FileStreamArtifact(path);
            var map = CreateMap(key, [artifact, artifact]);

            await map.ExecuteAsync(new Context(token));

            const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            var values = Assert.IsAssignableFrom<IReadOnlyList<object?>>(Output(map, "Results").Data);
            Assert.Equal(new object?[] { expected, expected }, values);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_OperationUninstalled_RefreshesExistingSelectorAndRejectsStaleKey()
    {
        var map = ListMapNodeViewModel.CreateMapNode();
        var key = InstallEncoder();
        Select(map, "Operation", key);
        Input(map, "List").Data = new[] { "one" };

        NodeFactoryRegistrar.UnregisterVisualPlugin(key);

        var selector = Input(map, "Operation");
        Assert.DoesNotContain(selector.Choices, choice => choice.Value == key);
        Assert.Null(selector.SelectedChoice);
        await Assert.ThrowsAsync<InvalidOperationException>(() => map.ExecuteAsync(new Context(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task ExecuteAsync_OverLimit_RejectsBeforeCallingComposite()
    {
        var map = CreateMap(InstallEncoder(() => ["Unexpected invocation"]), new object?[ListMapNodeViewModel.MaxElements + 1]);

        await Assert.ThrowsAsync<InvalidDataException>(() => map.ExecuteAsync(new Context(TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task ExecuteAsync_EmptyList_PublishesEmptyResultsAndZeroCount()
    {
        var map = CreateMap(InstallEncoder(), []);

        await map.ExecuteAsync(new Context(TestContext.Current.CancellationToken));

        Assert.Empty(Assert.IsAssignableFrom<IReadOnlyList<object?>>(Output(map, "Results").Data));
        Assert.Equal(0d, Output(map, "Count").Data);
    }

    [Fact]
    public async Task ExecuteAsync_OperationDeniedOnSecondItem_StopsWithoutPublishingPartialResults()
    {
        var calls = 0;
        var key = InstallEncoder(() => ++calls == 2 ? ["Denied by package"] : []);
        var map = CreateMap(key, ["one", "two", "three"]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => map.ExecuteAsync(new Context(TestContext.Current.CancellationToken)));

        Assert.Equal(2, calls);
        Assert.Null(Output(map, "Results").Data);
    }

    [Fact]
    public async Task ExecuteAsync_CancelledDuringComposite_StopsBeforeNextItem()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var calls = 0;
        var key = InstallEncoder(() =>
        {
            calls++;
            cancellation.Cancel();
            return [];
        });
        var map = CreateMap(key, ["one", "two"]);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => map.ExecuteAsync(new Context(cancellation.Token)));

        Assert.Equal(1, calls);
        Assert.Null(Output(map, "Results").Data);
    }

    [Fact]
    public async Task Encapsulate_ExportAndRegister_PreservesSelectedConditionInterface()
    {
        var compare = ConditionNodes.CreateCompareNode();
        Input(compare, "Right").InitialValue = 3d;
        var analysis = CompositeBoundaryAnalyzer.Analyze([compare], []);
        var left = Assert.Single(analysis.InputCandidates, port => port.PortId == Input(compare, "Left").StableId);
        var result = Assert.Single(analysis.OutputCandidates);
        var boundary = analysis with { Inputs = [left], Outputs = [result] };
        var plan = CompositeGraphService.CreateEncapsulation("Less", "local-less", [compare], [], [compare], boundary);
        var published = VisualPluginPackageBuilder.Create("Condition", "test.exported.condition",
            VisualPluginKind.CompositeNode, plan.Nodes, plan.Connections);
        Assert.Equal("Number", Assert.Single(published.Inputs).PortType);
        Assert.Equal("Boolean", Assert.Single(published.Outputs).PortType);
        NodeFactoryRegistrar.RegisterVisualPlugin(published);
        _installed.Add(published.NodeTypeKey);
        var loop = LoopNodes.CreateWhileNode();
        Select(loop, "Condition", published.NodeTypeKey);
        var context = new Context(TestContext.Current.CancellationToken);
        Assert.True(await LoopNodes.EvaluateAsync(loop, 2, context));
        Assert.False(await LoopNodes.EvaluateAsync(loop, 3, context));
        var template = VisualPluginPackageBuilder.Create("Loop", "test.loop.template", VisualPluginKind.WorkflowTemplate, [loop], []);
        Assert.Contains(published.NodeTypeKey, template.Manifest.RequiredNodeTypes);
    }

    [Fact]
    public void ToBoundedList_LazyInput_StopsAtFirstExcessItem()
    {
        var requested = 0;
        IEnumerable<int> Values()
        {
            while (requested < 8)
            {
                yield return ++requested;
            }
        }

        Assert.Throws<InvalidDataException>(() => NodeDataUtil.ToBoundedList(Values(), 3, TestContext.Current.CancellationToken));
        Assert.Equal(4, requested);
    }

    private string InstallEncoder(Func<IReadOnlyList<string>>? validate = null)
    {
        var encoder = DataNodeViewModel.CreateEncodeNode();
        Output(encoder, "Data").ExposeOnComposite = true;
        return Install("encode", encoder, validate);
    }

    private string Install(string id, FlowNodeViewModel node, Func<IReadOnlyList<string>>? validate = null)
    {
        var package = VisualPluginPackageBuilder.Create(id, $"test.map.{id}", VisualPluginKind.CompositeNode, [node], []);
        Assert.False(NodeTypeRegistry.Contains(package.NodeTypeKey));
        NodeFactoryRegistrar.RegisterVisualPlugin(package, validate);
        _installed.Add(package.NodeTypeKey);
        return package.NodeTypeKey;
    }

    private static FlowNodeViewModel CreateMap(string key, object?[] items)
    {
        var map = ListMapNodeViewModel.CreateMapNode();
        Select(map, "Operation", key);
        Input(map, "List").Data = items;
        return map;
    }

    private static void Select(FlowNodeViewModel node, string title, string key)
    {
        var selector = Input(node, title);
        selector.SelectedChoice = Assert.Single(selector.Choices, choice => choice.Value == key);
        Assert.Equal(key, selector.InitialValue);
    }

    private static NodeConnectorViewModel Input(FlowNodeViewModel node, string title) =>
        Assert.Single(node.Input, port => port.Title == title);

    private static NodeConnectorViewModel Output(FlowNodeViewModel node, string title) =>
        Assert.Single(node.Output, port => port.Title == title);

    private sealed class Context(CancellationToken token) : INodeExecutionContext
    {
        public IUnifiedLog Log => LogService.Instance;
        public CancellationToken CancellationToken => token;
        public void ReportProgress(double progress) { }
    }
}