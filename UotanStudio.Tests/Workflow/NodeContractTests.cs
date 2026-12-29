using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;
using UotanStudio.Workflow.Templates;
using Xunit;
using static UotanStudio.Workflow.Nodes.NodePortType;

namespace UotanStudio.Tests.Workflow;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WorkflowNodeRegistryCollection
{
    public const string Name = "Workflow node registry";
}

[Collection(WorkflowNodeRegistryCollection.Name)]
public sealed class NodeContractTests : IDisposable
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
    public void RegisterAll_BuiltInFactories_CreateIndependentNodesWithStablePorts()
    {
        var keys = NodeFactoryRegistrar.BuiltInTypeKeys;
        var descriptors = NodeFactoryRegistrar.Descriptors.Where(item => keys.Contains(item.TypeKey)).ToArray();

        NodeFactoryRegistrar.RegisterAll();

        Assert.NotEmpty(keys);
        Assert.Equal(keys.Order(StringComparer.Ordinal), descriptors.Select(item => item.TypeKey).Order(StringComparer.Ordinal));
        Assert.All(descriptors, descriptor =>
        {
            var node = descriptor.Factory();
            var restored = NodeTypeRegistry.Create(descriptor.TypeKey);
            Assert.NotNull(restored);
            Assert.Equal(descriptor.TypeKey, node.TypeKey);
            Assert.Equal(node.TypeKey, restored.TypeKey);
            Assert.NotEqual(node.InstanceId, restored.InstanceId);
            Assert.NotEmpty(node.Input.Concat(node.Output));
            AssertStablePorts(node, restored, true);
            AssertStablePorts(node, restored, false);
        });
    }

    private static void AssertStablePorts(FlowNodeViewModel node, FlowNodeViewModel restored, bool isInput)
    {
        var ports = isInput ? node.Input : node.Output;
        var copies = isInput ? restored.Input : restored.Output;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        Assert.Equal(ports.Select(port => port.StableId), copies.Select(port => port.StableId));
        Assert.All(ports, (port, index) =>
        {
            var copy = copies[index];
            Assert.False(string.IsNullOrWhiteSpace(port.StableId));
            Assert.True(ids.Add(port.StableId), $"Duplicate port {node.TypeKey}.{port.StableId}");
            Assert.Same(node, port.OwnerNode);
            Assert.Same(restored, copy.OwnerNode);
            Assert.Equal(isInput, port.IsInput);
            Assert.Equal(isInput, copy.IsInput);
            Assert.Equal((port.Title, port.PortType, port.SemanticType, port.FlowRole, port.MaxConnections),
                (copy.Title, copy.PortType, copy.SemanticType, copy.FlowRole, copy.MaxConnections));
        });
    }

    [Fact]
    public void CanConnect_AllSemanticTypes_AllowOnlyDeclaredWideningsAndDataWildcards()
    {
        Dictionary<NodePortType, NodePortType[]> widenings = new()
        {
            [ImagePath] = [FilePath, NodePortType.Path],
            [FilePath] = [NodePortType.Path],
            [DirectoryPath] = [NodePortType.Path],
            [ImageList] = [FileList, List],
            [FileList] = [List],
            [DirectoryList] = [List],
            [TextList] = [List],
            [NumberList] = [List],
            [Artifact] = [Data],
            [ByteValue] = [Data]
        };
        HashSet<NodePortType> isolated =
        [
            Flow
        ];
        var types = Enum.GetValues<NodePortType>();

        Assert.All(types, source =>
        {
            var allowed = new HashSet<NodePortType>(widenings.GetValueOrDefault(source, [])) { source };
            if (source == Any)
            {
                allowed.UnionWith(types.Except(isolated));
                allowed.Remove(ByteValue);
            }
            else if (!isolated.Contains(source))
            {
                allowed.Add(Any);
            }

            Assert.All(types, target => Assert.Equal(allowed.Contains(target), NodeDataUtil.CanConnect(source, target)));
        });
    }

    [Theory]
    [InlineData("Resource.Project.Image", "Path", ImagePath, "Container.Open", "Source", FilePath, true)]
    [InlineData("Resource.Project.Image", "Path", ImagePath, "Workspace.Directory.Open", "Root", DirectoryPath, false)]
    [InlineData("Container.Open", "Output Dir", DirectoryPath, "Container.Close", "Input Dir", DirectoryPath, true)]
    [InlineData("Container.Open", "Output Dir", DirectoryPath, "File.Binary.Read", "Path", FilePath, false)]
    [InlineData("Resource.Project.Image", "Path", ImagePath, "Validation.VBMeta.Sign", "VBMeta", ImagePath, true)]
    public void ValidateConnection_PathEditors_UseBusinessTypesInsteadOfPresentation(
        string sourceKey, string output, NodePortType outputType, string targetKey, string input, NodePortType inputType, bool allowed)
    {
        var producer = Create(sourceKey);
        var consumer = Create(targetKey);
        var source = Assert.Single(producer.Output, port => port.Title == output);
        var target = Assert.Single(consumer.Input, port => port.Title == input);
        FlowNodeViewModel[] nodes = [producer, consumer];

        var error = WorkflowGraphValidation.ValidateConnection(nodes, [], source, target);
        var issues = WorkflowGraphValidation.Validate(nodes, [new NodeConnectionViewModel(source, target)]);

        Assert.Equal(NodePortType.Path, source.PortType);
        Assert.Equal(NodePortType.Path, target.PortType);
        Assert.Equal(outputType, source.SemanticType);
        Assert.Equal(inputType, target.SemanticType);
        Assert.Equal(allowed, NodeDataUtil.CanConnect(source, target));
        if (allowed)
        {
            Assert.Null(error);
            Assert.Empty(issues);
        }
        else
        {
            Assert.NotNull(error);
            Assert.Equal(error, Assert.Single(issues).Message);
        }
    }

    [Fact]
    public void CreatePackage_AllTemplates_ReconstructWithValidBusinessConnections()
    {
        var expectedEdges = new Dictionary<string, (string Producer, string Output, string Consumer, string Input)>
        {
            ["image-repack"] = ("Container.Open", "Output Dir", "Container.Close", "Input Dir"),
        };

        Assert.Equal(expectedEdges.Keys.Order(StringComparer.Ordinal), WorkflowTemplateCatalog.Keys.Order(StringComparer.Ordinal));
        Assert.All(WorkflowTemplateCatalog.Keys, key =>
        {
            var graph = WorkflowTemplateCatalog.CreatePackage(key).Graph;
            var runtime = WorkflowRuntimeBuilder.Build(graph);

            Assert.Empty(runtime.Errors);
            Assert.Equal(graph.Nodes.Count, runtime.Nodes.Count);
            Assert.Equal(graph.Connections.Count, runtime.ViewConnections.Count);
            Assert.Empty(WorkflowGraphValidation.Validate(runtime.Nodes, runtime.ViewConnections, requireEntryExit: true));
            Assert.Single(runtime.Nodes.OfType<StartNodeViewModel>());
            Assert.NotEmpty(runtime.Nodes.OfType<EndNodeViewModel>());
            var expected = expectedEdges[key];
            Assert.Contains(runtime.ViewConnections, edge =>
                edge.Source?.OwnerNode?.TypeKey == expected.Producer && edge.Source?.Title == expected.Output
                && edge.Target?.OwnerNode?.TypeKey == expected.Consumer && edge.Target?.Title == expected.Input);
        });
    }

    [Fact]
    public void NodeChoices_LocalizeKnownValuesAndPreserveDynamicLabels()
    {
        var language = LanguageService.Instance;
        var previous = language.CurrentLanguage;
        try
        {
            var operation = new NodePortChoice("Open");
            var format = new NodePortChoice("Example-Format (v2)");
            var resource = new NodePortChoice("asset-id", displayLabel: "image.bin");
            language.ApplyLanguage("zh-CN");
            Assert.Equal("打开", operation.DisplayName);
            Assert.Equal("Open", operation.Value);
            Assert.Equal("Example-Format (v2)", format.DisplayName);
            Assert.Equal("image.bin", resource.DisplayName);
            Assert.Equal("失败", new NodeConnectorViewModel { Title = "Failed" }.LocalizedTitle);
            Assert.Equal("镜像扩展属性", Create("Image.Xattr").DisplayHeader);

            language.ApplyLanguage("en-US");
            Assert.Equal("Open", operation.DisplayName);
            Assert.Equal("Example-Format (v2)", format.DisplayName);
        }
        finally
        {
            language.ApplyLanguage(previous);
        }
    }

    [Fact]
    public void CreatePackage_ImageRepack_AlignsMainFlowWithImageBelowStart()
    {
        var graph = WorkflowTemplateCatalog.CreatePackage("image-repack").Graph;
        var nodes = graph.Nodes.ToDictionary(node => node.TypeKey);
        var start = nodes[StartNodeViewModel.StartTypeKey];
        var image = nodes["Resource.Project.Image"];
        var open = nodes["Container.Open"];
        var close = nodes["Container.Close"];
        var end = nodes[EndNodeViewModel.EndTypeKey];

        Assert.Equal(5, nodes.Count);
        Assert.Equal(start.X, image.X);
        Assert.InRange(image.Y - start.Y, 120d, 180d);
        Assert.All(new[] { open, close, end }, node => Assert.Equal(start.Y, node.Y));
        Assert.Equal([240d, 320d, 240d], new[] { open.X - start.X, close.X - open.X, end.X - close.X });
    }

    [Fact]
    public void ChangeFieldKind_SameDefaultPort_UpdatesAllowedConnections()
    {
        var field = Create("UI.Field.Create");
        var kind = Assert.Single(field.Input, port => port.Title == "Kind");
        var value = Assert.Single(field.Input, port => port.Title == "Default");
        var directory = Assert.Single(Create("Container.Open").Output, port => port.Title == "Output Dir");
        var file = Assert.Single(Create("Input.File").Output, port => port.Title == "Path");

        kind.InitialValue = "DirectoryField";
        Assert.Equal(NodePortType.Path, value.PortType);
        Assert.Equal(DirectoryPath, value.SemanticType);
        Assert.True(NodeDataUtil.CanConnect(directory, value));
        Assert.False(NodeDataUtil.CanConnect(file, value));

        kind.InitialValue = "FileField";
        Assert.Equal(NodePortType.Path, value.PortType);
        Assert.Equal(FilePath, value.SemanticType);
        Assert.False(NodeDataUtil.CanConnect(directory, value));
        Assert.True(NodeDataUtil.CanConnect(file, value));

        kind.InitialValue = "MultiChoiceField";
        Assert.Equal(NodePortType.List, value.PortType);
        Assert.Equal(TextList, value.SemanticType);
        Assert.False(NodeDataUtil.CanConnect(file, value));
    }

    [Fact]
    public void CanConnect_SpecializedLists_DistinguishEntryNamesFromNumericOffsets()
    {
        var entries = Assert.Single(Create("Container.Open").Output, port => port.Title == "Entries");
        var offsets = Assert.Single(Create("Binary.Search").Output, port => port.Title == "Offsets");
        var names = Assert.Single(Create("Container.Close").Input, port => port.Title == "File List");

        Assert.Equal(TextList, entries.SemanticType);
        Assert.Equal(TextList, names.SemanticType);
        Assert.Equal(NumberList, offsets.SemanticType);
        Assert.True(NodeDataUtil.CanConnect(entries, names));
        Assert.False(NodeDataUtil.CanConnect(offsets, names));
    }

    [Theory]
    [InlineData("UI.Content.Create", "Path")]
    [InlineData("Data.Value.Convert", "Input")]
    [InlineData("Validation.Signature.Verify", "Firmware")]
    [InlineData("Validation.Signature.Verify", "Public Key")]
    [InlineData("Validation.VBMeta.Sign", "Private Key")]
    public void CanConnect_DirectByteInputs_AcceptEncodedValuesButRejectArtifactsAndPaths(string key, string title)
    {
        var target = Assert.Single(Create(key).Input, port => port.Title == title);
        var encoded = Assert.Single(Create("Data.Value.Encode").Output, port => port.Title == "Data");
        var file = Assert.Single(Create("File.Binary.Read").Output, port => port.Title == "Data");
        var image = Assert.Single(Create("Resource.Project.Image").Output, port => port.Title == "Path");

        Assert.Equal(ByteValue, target.SemanticType);
        Assert.Equal(Data, encoded.PortType);
        Assert.Equal(ByteValue, encoded.SemanticType);
        Assert.True(NodeDataUtil.CanConnect(encoded, target));
        Assert.False(NodeDataUtil.CanConnect(file, target));
        Assert.False(NodeDataUtil.CanConnect(image, target));
    }

    [Fact]
    public void CanConnect_HashInput_AcceptsBothStreamArtifactsAndDirectBytes()
    {
        var hash = Assert.Single(Create("Validation.Data.Hash").Input, port => port.Title == "Data");
        var file = Assert.Single(Create("File.Binary.Read").Output, port => port.Title == "Data");
        var encoded = Assert.Single(Create("Data.Value.Encode").Output, port => port.Title == "Data");

        Assert.Equal(Data, hash.SemanticType);
        Assert.Equal(Artifact, file.SemanticType);
        Assert.True(NodeDataUtil.CanConnect(file, hash));
        Assert.True(NodeDataUtil.CanConnect(encoded, hash));
    }

    [Fact]
    public async Task ExecuteAsync_EncodeExistingPath_UsesLiteralTextInsteadOfFileContents()
    {
        var encoder = Create("Data.Value.Encode");
        var path = System.IO.Path.GetTempFileName();
        try
        {
            Assert.Single(encoder.Input, port => port.Title == "Text").Data = path;
            var context = new ExecutionContextImpl(new SilentLog(), TestContext.Current.CancellationToken, _ => { });

            await encoder.ExecuteAsync(context);

            var output = Assert.Single(encoder.Output, port => port.Title == "Data");
            var bytes = Assert.IsType<byte[]>(output.Data);
            Assert.Equal(path, System.Text.Encoding.UTF8.GetString(bytes));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExecuteAsync_SmallBinaryFile_OpensSourceLazilyAndReopensFromStart()
    {
        var token = TestContext.Current.CancellationToken;
        var node = Create("File.Binary.Read");
        var path = System.IO.Path.GetTempFileName();
        try
        {
            Assert.Single(node.Input, port => port.Title == "Path").Data = path;
            var context = new ExecutionContextImpl(new SilentLog(), token, _ => { });
            await using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                writer.WriteByte(0x31);
                writer.WriteByte(0x32);
                await writer.FlushAsync(token);
                await node.ExecuteAsync(context);
            }

            var output = Assert.Single(node.Output, port => port.Title == "Data");
            await using var artifact = Assert.IsType<FileStreamArtifact>(output.Data);
            Assert.Equal(path, artifact.Path);
            await using (var first = artifact.OpenRead())
            {
                Assert.Equal(0x31, first.ReadByte());
            }
            await using (var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                writer.WriteByte(0x41);
            }
            await using var reopened = artifact.OpenRead();
            Assert.Equal(0x41, reopened.ReadByte());
            Assert.Equal(0x32, reopened.ReadByte());
            Assert.Equal(-1, reopened.ReadByte());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class SilentLog : IUnifiedLog
    {
        public bool IsEnabled(LogLevel level) => false;
        public void SetMinimumLevel(LogLevel level) { }
        public void Write(LogLevel level, string source, string message) { }
        public void Write(LogLevel level, string source, string format, params object[] args) { }
    }

    private static FlowNodeViewModel Create(string key) =>
        Assert.Single(NodeFactoryRegistrar.Descriptors, descriptor => descriptor.TypeKey == key).Factory();
}