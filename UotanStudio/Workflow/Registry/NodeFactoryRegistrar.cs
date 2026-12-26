using System.Diagnostics.CodeAnalysis;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Plugins;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Registry;

/// <summary>Single source of truth for workflow node identity, toolbox metadata and factories.<para>工作流节点身份、工具箱元数据与工厂的唯一事实来源。</para></summary>
public static class NodeFactoryRegistrar
{
    /// <summary>Built-in and enabled visual-plugin descriptors.<para>内置及已启用的可视化插件描述符。</para></summary>
    /// <value>The current descriptor list.<para>当前的描述符列表。</para></value>
    public static IReadOnlyList<NodeDescriptor> Descriptors => PluginRegistry.Shared.Descriptors;

    /// <summary>Stable type keys of the built-in node types.<para>内置节点类型的稳定类型键。</para></summary>
    /// <value>The read-only set of built-in type keys.<para>内置类型键的只读集合。</para></value>
    public static IReadOnlySet<string> BuiltInTypeKeys => PluginRegistry.Shared.BuiltInTypeKeys;

    /// <summary>Raised whenever the set of dynamically registered toolbox nodes changes.<para>动态注册的工具箱节点集合发生变化时触发。</para></summary>
    public static event EventHandler? DescriptorsChanged
    {
        add => PluginRegistry.Shared.DescriptorsChanged += value;
        remove => PluginRegistry.Shared.DescriptorsChanged -= value;
    }

    public static void RegisterAll() => PluginRegistry.Shared.RegisterAll();

    /// <summary>Registers or replaces one composite-node package in the toolbox.<para>在工具箱中注册或替换一个组合节点软件包。</para></summary>
    /// <param name="package">The composite package to register.<para>要注册的组合软件包。</para></param>
    /// <param name="validateExecution">Optional hook that returns validation errors before execution.<para>可选回调，在执行前返回校验错误。</para></param>
    public static void RegisterVisualPlugin(VisualPluginPackage package, Func<IReadOnlyList<string>>? validateExecution = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        var descriptor = package.Kind switch
        {
            VisualPluginKind.CompositeNode => NodeCatalogSeed.CreateCompositePluginDescriptor(package, validateExecution),
            _ => throw new ArgumentException(
                "Only composite-node packages can be registered in the toolbox.", nameof(package))
        };
        PluginRegistry.Shared.RegisterNode(descriptor, package);
    }

    /// <summary>Unregisters one visual-plugin node type.<para>注销一个可视化插件节点类型。</para></summary>
    /// <param name="typeKey">Type key of the node to unregister.<para>待注销节点的类型键。</para></param>
    public static void UnregisterVisualPlugin(string typeKey) => PluginRegistry.Shared.UnregisterNode(typeKey);

    internal static bool TryGetVisualPluginPackage(string typeKey, [NotNullWhen(true)] out VisualPluginPackage? package) =>
        PluginRegistry.Shared.TryGetPackage(typeKey, out package);
}

public sealed record NodeDescriptor(
    string TypeKey,
    string NameResourceKey,
    Func<FlowNodeViewModel> Factory,
    NodeCapability Capabilities = NodeCapability.None,
    string? DisplayName = null)
{
    /// <summary>Whether users may create new instances from the toolbox; hidden types remain loadable.<para>用户是否可从工具箱创建新实例；隐藏类型仍可加载。</para></summary>
    /// <value>True when new instances may be created from the toolbox.<para>可从工具箱创建新实例时为 True。</para></value>
    public bool IsToolboxVisible { get; init; } = true;

    /// <summary>Stable presentation category declared per registration; independent of execution capabilities.<para>按注册声明的稳定呈现分类，与执行能力无关。</para></summary>
    /// <value>The presentation category path.<para>呈现用的分类路径。</para></value>
    public required string CategoryPath { get; init; }

    private NodeRiskLevel? _explicitRiskLevel;

    /// <summary>Resource key of the short description displayed beneath the node name in the toolbox.<para>工具箱中节点名称下方显示的简短说明所对应的资源键。</para></summary>
    /// <value>The description resource key, or null when no description is declared.<para>说明文本的资源键；未声明时为 null。</para></value>
    public string? DescriptionResourceKey { get; init; }

    public NodeRiskLevel RiskLevel
    {
        get => _explicitRiskLevel ?? ComputeRiskLevel(Capabilities);
        init => _explicitRiskLevel = value;
    }

    private static NodeRiskLevel ComputeRiskLevel(NodeCapability capabilities)
    {
        const NodeCapability riskyCapabilities = NodeCapability.ProducesArtifact | NodeCapability.PublishesFile
            | NodeCapability.StagedWrite;
        return (capabilities & riskyCapabilities) != 0 ? NodeRiskLevel.Caution : NodeRiskLevel.None;
    }

    /// <summary>
    /// Declared object family for the second toolbox level. Two-segment keys whose second segment names the
    /// operation rather than the object, must declare the object explicitly.
    /// <para>声明的二级工具箱对象族。第二段是动作而非对象名的两段式键必须显式声明对象。</para>
    /// </summary>
    /// <value>The declared family, or null to derive it from the type key.<para>声明的对象族名；为 null 时由类型键推导。</para></value>
    public string? DeclaredFamily { get; init; }

    /// <summary>Object family naming the second toolbox level.<para>为工具箱第二层级命名的对象族。</para></summary>
    /// <value>The family segment derived from the type key.<para>由类型键推导出的族名段。</para></value>
    public string Family => DeclaredFamily ?? (TypeKey.Split('.') is [_, var family, ..] ? family : TypeKey);

    /// <summary>Stable technical search terms augment localized display labels.<para>补充本地化显示标签的稳定技术检索词。</para></summary>
    /// <value>The technical search terms for this node.<para>该节点的技术检索词条。</para></value>
    public IReadOnlyList<string> SearchKeywords => TypeKey switch
    {
        "Binary.Search" => [TypeKey, CategoryPath, Family, "hexpatch", "hex", "binary"],
        _ => [TypeKey, CategoryPath, Family]
    };
}

/// <summary>Risk classification of a workflow node, used to label toolbox operations.<para>工作流节点的风险分类，用于标注工具箱中的操作。</para></summary>
public enum NodeRiskLevel
{
    /// <summary>No elevated risk is declared.<para>未声明额外风险。</para></summary>
    None,
    /// <summary>May produce artifacts, publish files or stage changes.<para>可能产生产物、发布文件或暂存修改。</para></summary>
    Caution,
}

[Flags]
public enum NodeCapability
{
    None = 0,
    ControlFlow = 1 << 0,
    ProducesArtifact = 1 << 4,
    PatchOperation = 1 << 6,
    PatchSafe = 1 << 7,
    StagedWrite = 1 << 8,
    PublishesFile = 1 << 9,
    RequiresInteraction = 1 << 10
}