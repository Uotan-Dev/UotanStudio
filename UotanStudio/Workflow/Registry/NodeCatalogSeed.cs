using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Registry;

/// <summary>Seed catalog of built-in workflow nodes and the composite-plugin descriptor factory.<para>内置工作流节点与组合插件描述符工厂的种子目录。</para></summary>
internal static class NodeCatalogSeed
{
    /// <summary>Creates the built-in node descriptors in registration order.<para>按注册顺序创建内置节点描述符。</para></summary>
    /// <returns>The ordered list of built-in workflow node descriptors.<para>按顺序排列的内置工作流节点描述符列表。</para></returns>
    internal static IReadOnlyList<NodeDescriptor> CreateDescriptors() =>
    [
        D("Workspace.Document.Resolve", "Node_Workspace_Document_Resolve", "Workspace", () => WorkspaceDocumentNodeViewModel.Create("Workspace.Document.Resolve")),
        D("Workspace.Document.ReadText", "Node_Workspace_Document_ReadText", "Workspace", () => WorkspaceDocumentNodeViewModel.Create("Workspace.Document.ReadText")),
        D("Workspace.Document.ReplaceText", "Node_Workspace_Document_ReplaceText", "Workspace", () => WorkspaceDocumentNodeViewModel.Create("Workspace.Document.ReplaceText")),
        P("Image.Text", "Node_Image_Text", "Configuration", () => PatchNodeViewModel.Create("Image.Text")),
        P("Image.Edit.CollectText", "Node_Image_Edit_CollectText", "Configuration", () => PatchNodeViewModel.Create("Image.Edit.CollectText")),
        P("Image.Edit.Apply", "Node_Image_Edit_Apply", "Configuration", () => PatchNodeViewModel.Create("Image.Edit.Apply")),
        P("Image.File.Attributes", "Node_Image_File_Attributes", "Configuration", () => PatchNodeViewModel.Create("Image.File.Attributes")),
        P("Image.Xattr", "Node_Image_Xattr_Edit", "Configuration", () => PatchNodeViewModel.Create("Image.Xattr")),
        P("Config.Edit", "Node_Config_Edit", "Configuration", () => PatchNodeViewModel.Create("Config.Edit")),
        P("Binary.Search", "Node_Binary_Search", "Data", () => PatchNodeViewModel.Create("Binary.Search")),
        P("Workspace.Partition.Resolve", "Node_Workspace_Partition_Resolve", "Firmware", () => PatchNodeViewModel.Create("Workspace.Partition.Resolve")),
        P("Flow.Applicability.Gate", "Node_Flow_Applicability_Gate", "Flow", () => PatchNodeViewModel.Create("Flow.Applicability.Gate")),
        P("Resource.Asset", "Node_Resource_Asset", "Inputs", () => PatchNodeViewModel.Create("Resource.Asset")),
        P("Config.FileContexts.Edit", "Node_Config_FileContexts_Edit", "Configuration", () => PatchNodeViewModel.Create("Config.FileContexts.Edit")),
        P("Config.FsConfig.Edit", "Node_Config_FsConfig_Edit", "Configuration", () => PatchNodeViewModel.Create("Config.FsConfig.Edit")),
        P("Workspace.File", "Node_Workspace_File", "Workspace", () => PatchNodeViewModel.Create("Workspace.File")),
        P("Workspace.Text.Stage", "Node_Workspace_Text_Stage", "Workspace", () => PatchNodeViewModel.Create("Workspace.Text.Stage")),
        P("Workspace.Asset.Stage", "Node_Workspace_Asset_Stage", "Workspace", () => PatchNodeViewModel.Create("Workspace.Asset.Stage")),
        P("Workspace.Directory.Open", "Node_Workspace_Directory_Open", "Workspace", () => PatchNodeViewModel.Create("Workspace.Directory.Open")),
        P("File.Text.Read", "Node_File_Text_Read", "Data", () => PatchNodeViewModel.Create("File.Text.Read")),
        P("File.Text.Publish", "Node_File_Text_Publish", "Data", () => PatchNodeViewModel.Create("File.Text.Publish")),
        D(ContainerOpenNodeViewModel.OpenTypeKey, "Node_Container_Open", "Firmware", ContainerOpenNodeViewModel.CreateOpenNode),
        D(ContainerCloseNodeViewModel.CloseTypeKey, "Node_Container_Close", "Firmware", ContainerCloseNodeViewModel.CreateCloseNode),
        D(ContainerInspectNodeViewModel.InspectTypeKey, "Node_Container_Inspect", "Firmware", ContainerInspectNodeViewModel.CreateInspectNode),
        D("Validation.Signature.Verify", "Node_Validation_Signature_Verify", "Validation", FirmwareNodeViewModel.CreateVerifyNode),
        D("Validation.VBMeta.Sign", "Node_Validation_VBMeta_Sign", "Validation", VBMetaSignNodeViewModel.CreateSignNode),
        D("Boot.CommandLine.Edit", "Node_Boot_CommandLine_Edit", "Composite", FirmwareNodeViewModel.CreateCmdlineEditNode),
        D(StartNodeViewModel.StartTypeKey, "Node_Flow_Start", "Flow", StartNodeViewModel.CreateStartNode),
        D(EndNodeViewModel.EndTypeKey, "Node_Flow_End", "Flow", EndNodeViewModel.CreateEndNode),
        .. DeviceProtocolNodeSpecs.CreateDescriptors().Select(PrepareDescriptor),
        .. MtkHdcNodeSpecs.CreateDescriptors().Select(PrepareDescriptor),
        D("File.Binary.Read", "Node_File_Binary_Read", "Data", DataNodeViewModel.CreateFileReadNode),
        D("File.Bytes.Write", "Node_File_Bytes_Write", "Data", FileBytesNodeViewModel.CreateWriteNode),
        D("File.Artifact.Open", "Node_File_Artifact_Open", "Data", () => new ArtifactNodeViewModel()),
        D(FileObjectNodeViewModel.FileObjectTypeKey, "Node_Input_File", "Inputs",
            FileObjectNodeViewModel.CreateFileObjectNode),
        D("Resource.Project.Image", "Node_Resource_Project_Image", "Inputs", ProjectImageNodeViewModel.CreateProjectImageNode),
        D(DataCodecNodeViewModel.CodecTypeKey, "Node_Data_Codec", "Data", DataCodecNodeViewModel.CreateCodecNode),
        D(DataCipherNodeViewModel.CipherTypeKey, "Node_Data_Cipher", "Data", DataCipherNodeViewModel.CreateCipherNode),
        D(DataBytesTransformNodeViewModel.BytesTransformTypeKey, "Node_Data_Bytes_Transform", "Data",
            DataBytesTransformNodeViewModel.CreateBytesTransformNode),
        D(DataListOpNodeViewModel.ListOpTypeKey, "Node_Data_List_Op", "Data", DataListOpNodeViewModel.CreateListOpNode),
        D("Data.Value.Convert", "Node_Data_Value_Convert", "Data", DataNodeViewModel.CreateConvertNode),
        D("Validation.Data.Hash", "Node_Validation_Data_Hash", "Data", DataNodeViewModel.CreateChecksumNode),
        D("Data.Value.Compare", "Node_Data_Value_Compare", "Data", DataNodeViewModel.CreateCompareNode),
        D("Data.Record.Collect", "Node_Data_Record_Collect", "Data", RecordCollectNodeViewModel.CreateCollectNode),
        D("Network.File.Download", "Node_Network_File_Download", "Inputs", () => NetworkNodeViewModel.CreateDownloadNode()),
        D("Flow.Condition.Branch", "Node_Flow_Condition_Branch", "Flow", FlowControlNodeViewModel.CreateBranchNode),
        D("Flow.Collection.Loop", "Node_Flow_Collection_Loop", "Flow", FlowControlNodeViewModel.CreateLoopNode),
        D("Flow.Execution", "Node_Flow_Execution", "Flow", FlowControlNodeViewModel.CreateExecutionNode),
        D("Flow.Execution.Parallel", "Node_Flow_Execution_Parallel", "Flow", FlowControlNodeViewModel.CreateParallelNode),

        D("Flow.Execution.Retry", "Node_Flow_Execution_Retry", "Flow", RetryNodeViewModel.CreateRetryNode),
        D("Feedback.Progress.Report", "Node_Feedback_Progress_Report", "Interaction", OutputNodeViewModel.CreateProgressNode),
        D("File.Artifact.Publish", "Node_File_Artifact_Publish", "Data", OutputNodeViewModel.CreateSaveNode),
        .. InteractionNodeViewModel.TypeKeys.Select(typeKey => D(typeKey, "Node_" + typeKey.Replace('.', '_'), "Interaction",
            () => InteractionNodeViewModel.Create(typeKey)))
    ];

    /// <summary>Builds the toolbox descriptor for one composite-node package.<para>为单个组合节点软件包构建工具箱描述符。</para></summary>
    /// <param name="package">Composite package supplying the graph and manifest.<para>提供图与清单的组合软件包。</para></param>
    /// <param name="validateExecution">Hook that returns validation errors before execution.<para>在执行前返回校验错误的回调。</para></param>
    /// <returns>The descriptor naming the node type and its factory.<para>指明节点类型与其工厂的描述符。</para></returns>
    internal static NodeDescriptor CreateCompositePluginDescriptor(VisualPluginPackage package,
        Func<IReadOnlyList<string>>? validateExecution) =>
        CreatePluginDescriptor(package, "Composite",
            () => new CompositeNodeViewModel(package, validateExecution));

    /// <summary>
    /// Builds a plugin descriptor with the same policy surface as a built-in node: a manifest declaring
    /// <see cref="NodeCapability.MutatesDevice"/> requires the run-time confirmation that built-in mutating nodes
    /// require, and the manifest name doubles as a stable search term so plugins are discoverable in the toolbox.
    /// <para>构建与内置节点具有相同策略面的插件描述符：清单声明 <see cref="NodeCapability.MutatesDevice"/> 时，
    /// 像内置变更节点一样要求运行期确认；清单名称同时作为稳定检索词，使插件在工具箱中可被检索。</para>
    /// </summary>
    /// <param name="package">Plugin package supplying the manifest.<para>提供清单的插件软件包。</para></param>
    /// <param name="category">Presentation category for the toolbox.<para>工具箱呈现分类。</para></param>
    /// <param name="factory">Factory building the node instance.<para>构建节点实例的工厂。</para></param>
    /// <returns>The plugin descriptor.<para>插件描述符。</para></returns>
    private static NodeDescriptor CreatePluginDescriptor(VisualPluginPackage package, string category,
        Func<FlowNodeViewModel> factory)
    {
        var capabilities = ParseCapabilities(package.Manifest.Capabilities);
        return new NodeDescriptor(package.NodeTypeKey,
            string.Empty,
            factory,
            Capabilities: capabilities,
            DisplayName: package.Manifest.Name)
        {
            CategoryPath = category,
            RequiresConfirmation = capabilities.HasFlag(NodeCapability.MutatesDevice),
            RequiredDeviceState = capabilities.HasFlag(NodeCapability.RequiresDevice)
                ? DeviceRequiredState.AnyDevice
                : DeviceRequiredState.None
        };
    }

    private static NodeCapability ParseCapabilities(IEnumerable<string> capabilities)
    {
        var result = NodeCapability.None;
        foreach (var capability in capabilities)
        {
            if (Enum.TryParse<NodeCapability>(capability, true, out var parsed)) result |= parsed;
        }
        return result;
    }

    private static NodeDescriptor D(string typeKey, string resourceKey, string category,
        Func<FlowNodeViewModel> factory, bool requiresConfirmation = false)
    {
        var capabilities = NodeCapability.None;
        if (typeKey.StartsWith("Flow.", StringComparison.Ordinal))
        {
            capabilities |= NodeCapability.ControlFlow | NodeCapability.PatchSafe;
        }
        if (typeKey.StartsWith("Device.", StringComparison.Ordinal))
        {
            capabilities |= NodeCapability.RequiresDevice;
        }
        if (typeKey.StartsWith("Network.", StringComparison.Ordinal))
        {
            capabilities |= NodeCapability.RequiresNetwork | NodeCapability.ProducesArtifact;
        }
        if (typeKey.StartsWith("Build.", StringComparison.Ordinal)
            || typeKey.StartsWith("Firmware.", StringComparison.Ordinal)
            || typeKey.StartsWith("Container.", StringComparison.Ordinal))
        {
            capabilities |= NodeCapability.ProducesArtifact;
        }
        if (requiresConfirmation)
        {
            capabilities |= NodeCapability.MutatesDevice;
        }
        if (typeKey is "Device.Target.Select" or "Device.Property.Read" or "Device.Table.Read" or "Device.Partition.Read"
            or "Device.Slot.Query")
        {
            capabilities |= NodeCapability.ReadsDevice | NodeCapability.PatchSafe;
        }
        if (typeKey is "File.Text.Publish" or "File.Artifact.Publish" or "File.Bytes.Write" or "Validation.VBMeta.Sign")
        {
            capabilities |= NodeCapability.ProducesArtifact | NodeCapability.PublishesFile;
        }
        if (typeKey is "Resource.Project.Image" or "Resource.Asset" or "Feedback.Progress.Report"
            or "Validation.Data.Hash" or "Data.Value.Compare" or "Data.Value.Convert")
        {
            capabilities |= NodeCapability.PatchSafe;
        }
        if (typeKey.StartsWith("UI.", StringComparison.Ordinal))
        {
            capabilities |= NodeCapability.PatchSafe;
            if (typeKey == "UI.Dialog"
                || typeKey == "UI.Notification.Show"
                || typeKey.StartsWith("UI.Progress", StringComparison.Ordinal))
            {
                capabilities |= NodeCapability.RequiresInteraction;
            }
        }
        return new(typeKey, resourceKey, () => Prepare(factory(), capabilities), capabilities)
        {
            CategoryPath = category,
            RequiresConfirmation = requiresConfirmation,
            RequiredDeviceState = DeviceRequiredStateFor(typeKey),
            DeclaredFamily = typeKey == "Config.Edit" ? "Config" : null
        };
    }

    /// <summary>
    /// Wraps a protocol descriptor factory with the shared runtime preparation: stable port ids, flow ports for
    /// effectful nodes and the parameter schema.
    /// <para>用共享运行期准备包装协议描述符工厂：稳定端口 ID、有效操作节点的流端口与参数架构。</para>
    /// </summary>
    /// <param name="descriptor">The protocol descriptor to prepare.<para>待准备的协议描述符。</para></param>
    /// <returns>The descriptor whose factory prepares each created node.<para>工厂会准备每个已创建节点的描述符。</para></returns>
    private static NodeDescriptor PrepareDescriptor(NodeDescriptor descriptor) =>
        descriptor with
        {
            Factory = () => Prepare(descriptor.Factory(), descriptor.Capabilities)
        };

    private static DeviceRequiredState DeviceRequiredStateFor(string typeKey) => typeKey switch
    {
        "Device.Target.Select" => DeviceRequiredState.AnyDevice,
        "Device.Property.Read" => DeviceRequiredState.Adb | DeviceRequiredState.Fastboot,
        "Device.Power.Reboot" => DeviceRequiredState.Adb | DeviceRequiredState.Fastboot,
        "Device.Partition.Flash" => DeviceRequiredState.Fastboot,
        "Device.Table.Read" => DeviceRequiredState.Fastboot,
        "Device.Partition.Read" => DeviceRequiredState.Fastboot,
        "Device.Partition.Erase" => DeviceRequiredState.Fastboot,
        "Device.Slot.Query" => DeviceRequiredState.Fastboot,
        "Device.Slot.Switch" => DeviceRequiredState.Fastboot,
        _ => DeviceRequiredState.None
    };

    private static NodeDescriptor P(string typeKey, string resourceKey, string category, Func<FlowNodeViewModel> factory)
    {
        var descriptor = D(typeKey, resourceKey, category, factory);
        var capabilities = descriptor.Capabilities | NodeCapability.PatchOperation | NodeCapability.PatchSafe;
        if (typeKey.StartsWith("Config.", StringComparison.Ordinal)
            || typeKey is "Flow.Applicability.Gate" or "File.Text.Read"
            or "Resource.Asset" or "Workspace.Directory.Open")
        {
            capabilities &= ~NodeCapability.PatchOperation;
        }
        if (typeKey is "File.Text.Publish" or "Workspace.File" or "Config.Edit"
            or "Workspace.Asset.Stage" or "Binary.Search"
            or "Image.Edit.Apply"
            or "Image.Xattr" or "Image.Text" or "Image.File.Attributes")
        {
            capabilities |= NodeCapability.StagedWrite;
        }
        return descriptor with { Capabilities = capabilities };
    }

    private static FlowNodeViewModel Prepare(FlowNodeViewModel node, NodeCapability capabilities)
    {
        if ((capabilities.HasFlag(NodeCapability.MutatesDevice)
            || capabilities.HasFlag(NodeCapability.ProducesArtifact)
            || capabilities.HasFlag(NodeCapability.PublishesFile)
            || node.TypeKey is "Device.Property.Read" or "Device.Table.Read" or "Feedback.Progress.Report")
            && node.Input.All(port => port.PortType != NodePortType.Flow))
        {
            node.Input.Add(new NodeConnectorViewModel
            {
                Title = "Flow",
                PortType = NodePortType.Flow,
                PortId = "flow",
                MaxConnections = 1
            });
            node.Output.Add(new NodeConnectorViewModel
            {
                Title = "Completed",
                PortType = NodePortType.Flow,
                PortId = "completed"
            });
            node.Output.Add(new NodeConnectorViewModel
            {
                Title = "Failed",
                PortType = NodePortType.Flow,
                PortId = "failed",
                FlowRole = NodeFlowRole.Failed
            });
        }
        foreach (var port in node.Input.Concat(node.Output))
        {
            if (string.IsNullOrWhiteSpace(port.PortId))
            {
                port.PortId = NodeConnectorViewModel.CreateStableId(port.Title);
            }
        }
        NodeParameterSchema.Apply(node);
        return node;
    }
}