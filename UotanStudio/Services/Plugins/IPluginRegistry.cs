using UotanStudio.Workflow.Registry;

namespace UotanStudio.Services.Plugins;

/// <summary>
/// Registration and lookup surface every node flows through, so built-in nodes and plugin-provided nodes are registered, ordered, enumerated and removed by exactly one implementation.
/// <para>所有节点共用的注册与查询面：内置节点与插件提供的节点都由同一实现完成注册、排序、枚举与移除。</para>
/// </summary>
public interface IPluginRegistry
{
    /// <summary>
    /// Gets a snapshot of built-in descriptors followed by plugin descriptors ordered by display name; the snapshot is stable for the duration of the call.
    /// <para>获取描述符快照：内置项在前，插件项按显示名排序；快照在本次读取内保持稳定。</para>
    /// </summary>
    /// <value>
    /// The ordered descriptor snapshot.
    /// <para>按序排列的描述符快照。</para>
    /// </value>
    IReadOnlyList<NodeDescriptor> Descriptors { get; }

    /// <summary>
    /// Gets the stable type keys of the built-in nodes, excluding plugin-provided nodes.
    /// <para>获取内置节点的稳定类型键，不含插件提供的节点。</para>
    /// </summary>
    /// <value>
    /// The set of built-in type keys.
    /// <para>内置类型键的集合。</para>
    /// </value>
    IReadOnlySet<string> BuiltInTypeKeys { get; }

    /// <summary>
    /// Raised whenever the set of registered descriptors changes.
    /// <para>注册描述符集合发生变化时触发。</para>
    /// </summary>
    event EventHandler? DescriptorsChanged;

    /// <summary>
    /// Registers or replaces one dynamically registered descriptor.
    /// <para>注册或替换一个动态注册的描述符。</para>
    /// </summary>
    /// <param name="descriptor">
    /// The descriptor to register.
    /// <para>要注册的描述符。</para>
    /// </param>
    void RegisterNode(NodeDescriptor descriptor);

    /// <summary>
    /// Removes one dynamically registered descriptor.
    /// <para>移除一个动态注册的描述符。</para>
    /// </summary>
    /// <param name="typeKey">
    /// The type key to remove.
    /// <para>要移除的类型键。</para>
    /// </param>
    /// <returns>
    /// <see langword="true"/> when a descriptor was removed.
    /// <para>确实移除了描述符时为 <see langword="true"/>。</para>
    /// </returns>
    bool UnregisterNode(string typeKey);

    /// <summary>
    /// Publishes every current descriptor into the node type registry.
    /// <para>把当前全部描述符发布到节点类型注册表。</para>
    /// </summary>
    void RegisterAll();
}