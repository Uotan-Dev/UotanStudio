using System.Text;
using System.Text.Json;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Scripting;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class JavaScriptNodeTests : IDisposable
{
    private readonly HashSet<string> _previousKeys = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public void Dispose()
    {
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_previousKeys.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    [Fact]
    public async Task ExecuteAsync_JsonComputation_ProducesStructuredAndTextOutput()
    {
        var node = new JavaScriptNodeViewModel();
        SetInput(node, "Source", """
            function main(input) {
                uotan.log.warn("computed");
                return { doubled: input.value * 2 };
            }
            """);
        SetInput(node, "InputJson", "{\"value\":21}");
        var context = new RecordingContext();

        await node.ExecuteAsync(context);

        Assert.Equal("{\"doubled\":42}", node.Output.Single(port => port.Title == "OutputJson").Data);
        var structured = Assert.IsType<JsonElement>(node.Output.Single(port => port.Title == "Output").Data);
        Assert.Equal(42, structured.GetProperty("doubled").GetInt32());
        var log = Assert.Single(context.LogSink.Entries);
        Assert.Equal(LogLevel.Warn, log.Level);
        Assert.Equal("computed", log.Message);
    }

    [Fact]
    public async Task ExecuteAsync_PackageScriptAsset_IsLoadedAndDescribed()
    {
        var root = Path.Combine(Path.GetTempPath(), "UotanStudio.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var projectRoot = Path.Combine(root, "project");
            Directory.CreateDirectory(projectRoot);
            var sourcePath = Path.Combine(root, "main.js");
            const string script = "function main(input) { const info = uotan.invoke('plugin.describe', {}); return { id: info.id, version: info.version, value: input.value }; }";
            await File.WriteAllTextAsync(sourcePath, script, new UTF8Encoding(false), TestContext.Current.CancellationToken);
            var asset = await VisualPluginAssetStore.CopyIntoProjectAsync("script.main", sourcePath, projectRoot,
                "test.script.node", TestContext.Current.CancellationToken);
            var package = new VisualPluginPackage
            {
                Manifest = new VisualPluginManifest { Id = "test.script.node", Name = "Script node", Version = "1.0.0" }
            };
            package.Assets.Add(asset);
            var bundlePath = Path.Combine(root, "script-node.uotanplugin");
            await VisualPluginBundle.SaveAsync(bundlePath, package, projectRoot, TestContext.Current.CancellationToken);
            var node = new JavaScriptNodeViewModel();
            SetInput(node, "ScriptAsset", "script.main");
            SetInput(node, "InputJson", "{\"value\":7}");
            var context = new RecordingContext { Package = VisualPluginBundle.Load(bundlePath) };

            await node.ExecuteAsync(context);

            using var output = JsonDocument.Parse((string)node.Output.Single(port => port.Title == "OutputJson").Data!);
            Assert.Equal("test.script.node", output.RootElement.GetProperty("id").GetString());
            Assert.Equal("1.0.0", output.RootElement.GetProperty("version").GetString());
            Assert.Equal(7, output.RootElement.GetProperty("value").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteAsync_Engine_ExecutesPureScriptNode()
    {
        var node = new JavaScriptNodeViewModel();
        SetInput(node, "Source", "function main(input) { return { value: input.value * 3 }; }");
        SetInput(node, "InputJson", "{\"value\":14}");
        var engine = new NodeExecutionEngine(new RecordingLog());

        var result = await engine.ExecuteAsync([node], [], TestContext.Current.CancellationToken);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal("{\"value\":42}", node.Output.Single(port => port.Title == "OutputJson").Data);
    }

    [Fact]
    public void Factory_IsRegisteredInBuiltInCatalog()
    {
        NodeFactoryRegistrar.RegisterAll();

        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors, item => item.TypeKey == JavaScriptNodeViewModel.ScriptTypeKey);
        Assert.NotNull(descriptor.Factory());
    }

    [Fact]
    public void Factory_CatalogNode_ExposesFlowEndpoints()
    {
        NodeFactoryRegistrar.RegisterAll();
        var descriptor = Assert.Single(NodeFactoryRegistrar.Descriptors,
            item => item.TypeKey == JavaScriptNodeViewModel.ScriptTypeKey);

        var node = descriptor.Factory();

        var flow = Assert.Single(node.Input, port => port.PortType == NodePortType.Flow);
        Assert.Equal("Flow", flow.Title);
        Assert.Equal("flow", flow.PortId);
        var completed = Assert.Single(node.Output,
            port => port.PortType == NodePortType.Flow && port.FlowRole == NodeFlowRole.Completed);
        Assert.Equal("Completed", completed.Title);
        Assert.Equal("completed", completed.PortId);
        var failed = Assert.Single(node.Output,
            port => port.PortType == NodePortType.Flow && port.FlowRole == NodeFlowRole.Failed);
        Assert.Equal("Failed", failed.Title);
        Assert.Equal("failed", failed.PortId);
    }

    [Fact]
    public async Task ExecuteAsync_FlowGraph_RoutesThroughCompletedToEnd()
    {
        NodeFactoryRegistrar.RegisterAll();
        var start = Create("Flow.Start");
        var script = Assert.IsType<JavaScriptNodeViewModel>(Create(JavaScriptNodeViewModel.ScriptTypeKey));
        var end = Create("Flow.End");
        FlowNodeViewModel[] nodes = [start, script, end];
        SetInput(script, "Source", "function main(input) { return { value: input.value * 3 }; }");
        SetInput(script, "InputJson", "{\"value\":14}");
        NodeConnectionViewModel[] connections =
        [
            new(start.Output.Single(port => port.Title == "Completed"), script.Input.Single(port => port.Title == "Flow")),
            new(script.Output.Single(port => port.Title == "Completed"), end.Input.Single(port => port.Title == "Flow"))
        ];

        Assert.Empty(WorkflowGraphValidation.Validate(nodes, connections, forExecution: true, requireEntryExit: true));
        var connectionDtos = WorkflowPersistenceService.BuildConnectionDtos(nodes, connections);
        var engine = new NodeExecutionEngine(new RecordingLog());

        var result = await engine.ExecuteAsync(nodes, connectionDtos.Select(item => new NodeConnection
        {
            SourceInstanceId = item.SourceInstanceId!,
            SourceConnector = item.SourceConnectorTitle,
            SourcePortId = item.SourcePortId,
            TargetInstanceId = item.TargetInstanceId!,
            TargetConnector = item.TargetConnectorTitle,
            TargetPortId = item.TargetPortId
        }).ToList(), TestContext.Current.CancellationToken);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(NodeExecutionStatus.Succeeded, end.ExecutionStatus);
        Assert.Equal("{\"value\":42}", script.Output.Single(port => port.Title == "OutputJson").Data);
    }

    private static FlowNodeViewModel Create(string typeKey)
        => NodeFactoryRegistrar.Descriptors.Single(descriptor => descriptor.TypeKey == typeKey).Factory();

    private static void SetInput(JavaScriptNodeViewModel node, string title, string value)
    {
        var port = node.Input.Single(item => item.Title == title);
        port.InitialValue = value;
        port.Data = value;
    }

    private sealed class RecordingContext : INodeExecutionContext
    {
        public IUnifiedLog Log => LogSink;
        public RecordingLog LogSink { get; } = new();
        public CancellationToken CancellationToken => TestContext.Current.CancellationToken;
        public VisualPluginPackage? Package { get; init; }
        public IScriptHost? ScriptHost { get; init; }
        public void ReportProgress(double progress) { }
    }

    private sealed class RecordingLog : IUnifiedLog
    {
        public List<(LogLevel Level, string Source, string Message)> Entries { get; } = [];
        public bool IsEnabled(LogLevel level) => true;
        public void SetMinimumLevel(LogLevel level) { }
        public void Write(LogLevel level, string source, string message) => Entries.Add((level, source, message));
        public void Write(LogLevel level, string source, string format, params object[] args) => Entries.Add((level, source, format));
    }
}