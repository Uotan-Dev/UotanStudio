using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Descriptor for one <c>UI.*</c> interaction element: port declaration and execution delegate are paired here,
/// forming the single source for both the construction and execution dispatch paths.
/// <para>单个 <c>UI.*</c> 交互元素的描述符：端口声明与执行委托在此配对，是构造与执行两条分发路径的唯一来源。</para>
/// </summary>
public sealed class InteractionElementDescriptor
{
    /// <summary>
    /// Workflow type key of the element (such as <c>UI.Field.Create</c>).
    /// <para>元素的工作流类型键（如 <c>UI.Field.Create</c>）。</para>
    /// </summary>
    public required string TypeKey { get; init; }

    /// <summary>
    /// Declares the port set on a freshly created node.
    /// <para>在新建节点上声明端口集合。</para>
    /// </summary>
    public required Action<InteractionNodeViewModel> DeclarePorts { get; init; }

    /// <summary>
    /// Execution delegate receiving the host node and the execution context.
    /// <para>执行该元素的委托，接收宿主节点与执行上下文。</para>
    /// </summary>
    public required Func<InteractionNodeViewModel, INodeExecutionContext, Task> Execute { get; init; }
}

/// <summary>
/// Registry of all <c>UI.*</c> element descriptors. Element families that differ only in one discriminator value
/// are served by a single node carrying that value on a <c>Kind</c> or <c>Mode</c> input port, so the toolbox exposes
/// one builder per element family rather than one per variant.
/// <para>全部 <c>UI.*</c> 元素描述符的注册表。仅靠单一判别取值区分的元素家族由一个节点承载，判别值写在 <c>Kind</c> 或 <c>Mode</c>
/// 输入端口上，因此工具箱按元素家族给出一个构造器，而不是按变体各给一个。</para>
/// </summary>
internal static class InteractionElements
{
    private static readonly InteractionElementDescriptor[] Ordered =
    [
        InteractionComponents.Content(),
        InteractionFields.Field(),
        InteractionComponents.Collect(),
        InteractionComponents.Items(),
        InteractionComponents.Layout(),
        InteractionFields.Condition(),
        InteractionForms.Form(),
        InteractionForms.Dialog(),
        InteractionForms.Result(),
        InteractionFeedback.Notification(),
        InteractionFeedback.Progress()
    ];

    private static readonly IReadOnlyDictionary<string, InteractionElementDescriptor> Descriptors =
        Ordered.ToDictionary(descriptor => descriptor.TypeKey, StringComparer.Ordinal);

    internal static IReadOnlyList<string> TypeKeys { get; } = [.. Ordered.Select(descriptor => descriptor.TypeKey)];

    internal static bool TryGetDescriptor(string typeKey, out InteractionElementDescriptor descriptor)
        => Descriptors.TryGetValue(typeKey, out descriptor!);

    internal static NodePortType FieldType(InteractionElementKind kind) => InteractionFields.FieldType(kind);

    /// <summary>Parses the discriminator value of a field, layout or content builder node.
    /// <para>解析字段、布局或内容构造器节点的判别取值。</para></summary>
    /// <param name="discriminator">The raw discriminator text. <para>判别端口的原始文本。</para></param>
    /// <returns>The parsed kind. <para>解析出的元素种类。</para></returns>
    /// <exception cref="InvalidDataException">Thrown when the discriminator names no interaction element kind.
    /// <para>判别值不对应任何交互元素种类时抛出。</para></exception>
    internal static InteractionElementKind ParseKind(string discriminator) =>
        Enum.TryParse<InteractionElementKind>(discriminator, ignoreCase: false, out var kind)
            ? kind
            : throw new InvalidDataException($"Unknown interaction element kind '{discriminator}'.");
}