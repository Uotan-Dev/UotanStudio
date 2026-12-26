using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Registry;

/// <summary>Built-in catalog in toolbox order. Each category appears at its first registration.<para>按工具箱顺序声明内置目录，分类按首次注册顺序排列。</para></summary>
internal static partial class NodeCatalogSeed
{
    internal static IReadOnlyList<NodeDescriptor> CreateDescriptors() =>
    [
        .. Inputs(),
        .. Workspace(),
        .. Firmware(),
        .. ImageEdits(),
        .. Files(),
        .. Data(),
        .. Validation(),
        .. Flow(),
        .. Interaction()
    ];

    private static NodeDescriptor Node(string typeKey, string category, Func<FlowNodeViewModel> factory,
        NodeCapability capabilities = NodeCapability.None, string? nameKey = null, bool visible = true, bool ordered = false) =>
        new(typeKey, nameKey ?? "Node_" + typeKey.Replace('.', '_'), () => Prepare(factory(), capabilities, ordered), capabilities)
        {
            CategoryPath = category,
            IsToolboxVisible = visible,
            DeclaredFamily = null
        };

    private static NodeDescriptor Patch(string typeKey, string category, NodeCapability capabilities = NodeCapability.None,
        string? nameKey = null) =>
        Node(typeKey, category, () => PatchNodeViewModel.Create(typeKey), capabilities | NodeCapability.PatchSafe, nameKey);

    private static FlowNodeViewModel Prepare(FlowNodeViewModel node, NodeCapability capabilities, bool ordered)
    {
        const NodeCapability effects = NodeCapability.ProducesArtifact | NodeCapability.PublishesFile | NodeCapability.StagedWrite;
        if ((ordered || (capabilities & effects) != 0) && node.Input.All(port => port.PortType != NodePortType.Flow))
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
                PortId = "completed",
                FlowRole = NodeFlowRole.Completed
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