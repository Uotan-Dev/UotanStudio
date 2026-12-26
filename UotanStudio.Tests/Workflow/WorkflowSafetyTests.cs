using UotanStudio.Pipeline.Projects;
using UotanStudio.Pipeline.Projects.Schemes;
using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.Services.Projects;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using UotanStudio.Workflow.Templates;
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
    [InlineData("Workspace.File", "Operation", "Find", true)]
    [InlineData("Workspace.File", "Operation", "Unknown", false)]
    [InlineData("Workspace.File", "Operation", "Delete", true)]
    public void Classify_Operation_UsesActualEffect(string key, string selector, string operation, bool allowed)
    {
        var node = Create(key);
        Set(node, selector, operation);
        Assert.Equal(allowed, WorkflowEffects.Classify(node).CanPreview());
        var port = node.Input.Single(p => p.Title == selector);
        port.HasRuntimeSource = true;
        Assert.False(WorkflowEffects.Classify(node, true).CanPreview());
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
        var bypass = Create("Feedback.Progress.Report");
        var write = Create("File.Bytes.Write");
        List<WorkflowGraphIssue> issues = [];
        WorkflowSafety.Validate([start, bypass, write], [Flow(start, write), Flow(bypass, write)], issues, false);
        Assert.Same(write, Assert.Single(issues).Node);
    }

    [Fact]
    public void Preview_CompositeWithForgedSafeCapability_InspectsInnerFileWrite()
    {
        var start = Create("Flow.Start");
        var write = Create("File.Bytes.Write");
        var package = VisualPluginPackageBuilder.Create("test", "test.preview", VisualPluginKind.CompositeNode, [write], []);
        package.Manifest.Capabilities = ["PatchSafe"];
        var composite = new CompositeNodeViewModel(package);
        List<WorkflowGraphIssue> issues = [];
        WorkflowSafety.Validate([start, composite], [Flow(start, composite)], issues, true);
        Assert.Contains(issues, issue => issue.Node == composite && issue.Message.Contains(WorkflowEffect.WritesFile.Describe(), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("File.Bytes.Write")]
    [InlineData("Container.Open")]
    public async Task ExecuteAsync_DirectPreview_RejectsBeforeIo(string type)
    {
        var node = Create(type);
        await using var patches = new PatchRun(preview: true);
        var context = new ExecutionContextImpl(LogService.Instance, Token, _ => { }, patches);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => node.ExecuteAsync(context));
        Assert.Equal(LanguageService.Instance.GetString("Node_Patch_UnsupportedGraph"), error.Message);
        Assert.Empty(_directory.EnumerateFileSystemInfos());
    }

    [Fact]
    public void Composite_InnerWriteWithoutPublicControl_RejectsEvenWithAnOuterConnection()
    {
        var write = Create("File.Bytes.Write");
        var report = Create("Feedback.Progress.Report");
        var package = VisualPluginPackageBuilder.Create("nested", "test.nested", VisualPluginKind.CompositeNode, [write, report], []);
        package.Inputs.RemoveAll(p => p.NodeInstanceId == write.InstanceId && p.PortType == "Flow");
        var composite = new CompositeNodeViewModel(package);
        var start = Create("Flow.Start");
        List<WorkflowGraphIssue> issues = [];
        WorkflowSafety.Validate([start, composite], [Flow(start, composite)], issues, false);
        Assert.Contains(issues, issue => issue.Node == composite);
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
        var snapshot = WorkflowTemplateCatalog.CreatePackage("image-repack").Graph;
        snapshot.Nodes.Add(new NodeDto { TypeKey = key, InstanceId = "removed" });
        var runtime = WorkflowRuntimeBuilder.Build(snapshot);
        Assert.Contains(runtime.Errors, error => error.Contains(key, StringComparison.Ordinal));
        using var editor = new NodeEditorViewModel(showVisualPluginWorkspace: false);
        var original = Create("Input.File");
        editor.AddNode(original);
        await Assert.ThrowsAsync<InvalidDataException>(() => editor.LoadFromAsync(snapshot));
        Assert.Same(original, Assert.Single(editor.Nodes));
    }

    [Theory]
    [InlineData("Device.Read")]
    [InlineData("Network.File.Download")]
    public void LocalOnly_EmbeddedNonLocalOperation_RejectsEntirePackage(string key)
    {
        var inner = VisualPluginPackageBuilder.Create("Inner", "local.inner", VisualPluginKind.CompositeNode,
            [Create("Data.Value.Encode")], []);
        var outer = VisualPluginPackageBuilder.Create("Outer", "local.outer", VisualPluginKind.CompositeNode,
            [new CompositeNodeViewModel(inner)], []);
        Assert.Empty(VisualPluginValidation.Validate(outer));
        inner.Graph.Nodes[0].TypeKey = key;
        inner.Manifest.RequiredNodeTypes = [key];
        Assert.NotEmpty(VisualPluginValidation.Validate(outer));
        Assert.Throws<InvalidDataException>(() => NodeFactoryRegistrar.RegisterVisualPlugin(outer));
        Assert.False(NodeTypeRegistry.Contains(outer.NodeTypeKey));
    }

    [Theory]
    [InlineData("safe-flash")]
    [InlineData("partition-backup")]
    [InlineData("ota-extract")]
    public void LocalOnly_RemovedTemplates_CannotBeCreated(string key)
    {
        Assert.False(WorkflowTemplates.TryGet(key, out _));
        Assert.False(WorkflowTemplateCatalog.TryCreatePackage(key, out var package, out _));
        Assert.Null(package);
    }

    [Theory]
    [InlineData("Network")]
    [InlineData("DeviceControl")]
    [InlineData("PackageInstall")]
    public void LocalOnly_NonLocalPermission_IsRejectedBeforeRegistration(string permission)
    {
        var package = VisualPluginPackageBuilder.Create("Local", "local.permission", VisualPluginKind.CompositeNode,
            [Create("Data.Value.Encode")], []);
        package.Manifest.Permissions = ["FileWrite"];
        Assert.Empty(VisualPluginValidation.Validate(package));
        package.Manifest.Permissions = [permission];
        Assert.Throws<InvalidDataException>(() => NodeFactoryRegistrar.RegisterVisualPlugin(package));
        Assert.DoesNotContain(NodeFactoryRegistrar.Descriptors, descriptor => descriptor.TypeKey == package.NodeTypeKey);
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

    [Fact]
    public void Templates_AllLocalSideEffectsHaveControlledEntry()
    {
        foreach (var key in WorkflowTemplateCatalog.Keys)
        {
            var runtime = WorkflowRuntimeBuilder.Build(WorkflowTemplateCatalog.CreatePackage(key).Graph);
            Assert.Empty(runtime.Errors);
            foreach (var node in runtime.Nodes.Where(n => WorkflowEffects.Classify(n).NeedsControl()))
            {
                Assert.Contains(runtime.ViewConnections, e => e.Target?.OwnerNode == node && e.Source?.PortType == NodePortType.Flow);
            }
        }
    }
}