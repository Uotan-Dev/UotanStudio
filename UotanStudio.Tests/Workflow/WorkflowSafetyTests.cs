using UotanStudio.Pipeline.Projects;
using UotanStudio.Pipeline.Projects.Schemes;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using Xunit;

namespace UotanStudio.Tests.Workflow;

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class WorkflowSafetyTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    private readonly HashSet<string> _registered = NodeTypeRegistry.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public WorkflowSafetyTests() => NodeFactoryRegistrar.RegisterAll();

    public void Dispose()
    {
        _directory.Delete(recursive: true);
        foreach (var key in NodeTypeRegistry.Keys.Where(key => !_registered.Contains(key)))
        {
            NodeTypeRegistry.Unregister(key);
        }
    }

    private static FlowNodeViewModel Create(string key) => NodeFactoryRegistrar.Descriptors.Single(d => d.TypeKey == key).Factory();
    private static void Set(FlowNodeViewModel node, string name, object value) =>
        node.Input.Single(port => port.Title == name).InitialValue = value;

    private static NodeConnectionViewModel Flow(FlowNodeViewModel source, FlowNodeViewModel target) =>
        new(source.Output.First(port => port.Title == "Completed"), target.Input.First(port => port.PortType == NodePortType.Flow));

    [Theory]
    [InlineData("Workspace.File", "Operation", "Find", "ReadsFile")]
    [InlineData("Workspace.File", "Operation", "Unknown", "Unknown")]
    [InlineData("Workspace.File", "Operation", "Delete", "StagedWrite, ReadsFile")]
    public void Classify_Operation_UsesActualEffect(string key, string selector, string operation, string expected)
    {
        var node = Create(key);
        Set(node, selector, operation);
        Assert.Equal(Enum.Parse<WorkflowEffect>(expected), WorkflowEffects.Classify(node));
        var port = node.Input.Single(p => p.Title == selector);
        port.HasRuntimeSource = true;
        Assert.Equal(WorkflowEffect.Unknown, WorkflowEffects.Classify(node));
        Assert.False(NodeDataUtil.CanConnect(new NodeConnectorViewModel { PortType = NodePortType.Text }, port));
    }

    [Fact]
    public async Task Run_DisconnectedWrite_RejectsBeforeSourceRuns()
    {
        var start = Create("Flow.Start");
        var end = Create("Flow.End");
        var write = Create("File.Bytes.Write");
        var path = Path.Combine(_directory.FullName, "unexpected.bin");
        Set(write, "Path", path);
        Set(write, "Data", new byte[] { 42 });
        var result = await new NodeExecutionEngine(LogService.Instance).ExecuteAsync([start, write, end],
            [new NodeConnection { SourceInstanceId = start.InstanceId, SourceConnector = "Completed",
                TargetInstanceId = end.InstanceId, TargetConnector = "Flow" }], Token);
        Assert.Equal(ExecutionStatus.Failed, result.Status);
        Assert.Equal(NodeExecutionStatus.Failed, write.ExecutionStatus);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Validate_BypassAlongsideValidFlow_RejectsEffect()
    {
        var start = Create("Flow.Start");
        var bypass = Create("Validation.Data.Hash");
        var write = Create("File.Bytes.Write");
        List<WorkflowGraphIssue> issues = [];
        WorkflowSafety.Validate([start, bypass, write], [Flow(start, write), Flow(bypass, write)], issues);
        Assert.Same(write, Assert.Single(issues).Node);
    }

    [Theory]
    [InlineData("Device.Hdc.Session")]
    [InlineData("Device.Write")]
    [InlineData("device.source")]
    [InlineData("Network.File.Download")]
    public async Task LocalOnly_RetiredNode_CannotLoadOrReplaceExistingDocument(string key)
    {
        Assert.DoesNotContain(NodeFactoryRegistrar.BuiltInTypeKeys, type => VisualPluginValidation.IsNonLocalNode(type));
        Assert.Null(NodeTypeRegistry.Create(key));
        Assert.Throws<ArgumentException>(() => NodeTypeRegistry.Register(key, StartNodeViewModel.CreateStartNode));
        var start = Create("Flow.Start");
        var end = Create("Flow.End");
        var snapshot = VisualPluginPackageBuilder.Create("Snapshot", "test.snapshot", VisualPluginKind.WorkflowTemplate,
            [start, end], [Flow(start, end)]).Graph;
        snapshot.Nodes.Add(new NodeDto { TypeKey = key, InstanceId = "removed" });
        var runtime = WorkflowRuntimeBuilder.Build(snapshot);
        Assert.Contains(runtime.Errors, error => error.Contains(key, StringComparison.Ordinal));
        using var editor = new NodeEditorViewModel();
        var original = Create("Input.File");
        editor.AddNode(original);
        await Assert.ThrowsAsync<InvalidDataException>(() => editor.LoadFromAsync(snapshot));
        Assert.Same(original, Assert.Single(editor.Nodes));
    }

    [Theory]
    [InlineData("Device.Read")]
    [InlineData("Network.File.Download")]
    public void LocalOnly_NonLocalOperation_IsRejectedByValidation(string key)
    {
        var package = VisualPluginPackageBuilder.Create("Package", "local.operation", VisualPluginKind.WorkflowTemplate,
            [Create("Data.Value.Encode")], []);
        Assert.Empty(VisualPluginValidation.Validate(package));
        package.Graph.Nodes[0].TypeKey = key;
        package.Manifest.RequiredNodeTypes = [key];
        Assert.Contains(VisualPluginValidation.Validate(package),
            error => error.Contains("Only local workflow nodes", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Network")]
    [InlineData("DeviceControl")]
    [InlineData("PackageInstall")]
    public void LocalOnly_NonLocalPermission_IsRejectedByValidation(string permission)
    {
        var package = VisualPluginPackageBuilder.Create("Local", "local.permission", VisualPluginKind.WorkflowTemplate,
            [Create("Data.Value.Encode")], []);
        package.Manifest.Permissions = ["FileWrite"];
        Assert.Empty(VisualPluginValidation.Validate(package));
        package.Manifest.Permissions = [permission];
        Assert.Contains(VisualPluginValidation.Validate(package),
            error => error.Contains("Only local workflow nodes", StringComparison.Ordinal));
    }

    [Fact]
    public void Scheme_RetiredStageKind_IsNotReassignedToVerification()
    {
        var stage = new SchemeStage { Id = "stage", Kind = (SchemeStageKind)2, ProjectWorkflowName = "local" };
        var package = new SchemePackage { Id = "sample", Name = "Sample", Stages = [stage] };
        Assert.NotEmpty(package.Validate());
        Assert.Equal(3, (int)SchemeStageKind.Verify);
        stage.Kind = SchemeStageKind.Verify;
        Assert.Empty(package.Validate());
    }

}