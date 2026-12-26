using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    /// <summary>Builds the toolbox descriptor for one composite-node package.<para>为单个组合节点软件包构建工具箱描述符。</para></summary>
    /// <param name="package">Composite package supplying the graph and manifest.<para>提供图与清单的组合软件包。</para></param>
    /// <param name="validateExecution">Hook that returns validation errors before execution.<para>在执行前返回校验错误的回调。</para></param>
    /// <returns>The descriptor naming the node type and its factory.<para>指明节点类型与其工厂的描述符。</para></returns>
    internal static NodeDescriptor CreateCompositePluginDescriptor(VisualPluginPackage package,
        Func<IReadOnlyList<string>>? validateExecution) =>
        CreatePluginDescriptor(package, "Composite",
            () => new CompositeNodeViewModel(package, validateExecution));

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
            CategoryPath = category
        };
    }

    private static NodeCapability ParseCapabilities(IEnumerable<string> capabilities)
    {
        var result = NodeCapability.None;
        foreach (var capability in capabilities)
        {
            if (Enum.TryParse<NodeCapability>(capability, true, out var parsed))
            {
                result |= parsed;
            }
        }
        return result;
    }
}