using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

internal sealed record InteractionNodeDescriptor(
    string TypeKey,
    Action<InteractionNodeViewModel> DeclarePorts,
    Func<InteractionNodeViewModel, INodeExecutionContext, Task> Execute,
    Func<InteractionNodeViewModel, string?>? Validate = null);

internal static class InteractionNodeRegistry
{
    private static readonly InteractionNodeDescriptor[] Ordered =
    [
        .. InteractionPanels.Descriptors,
        .. InteractionDialogs.Descriptors,
        .. InteractionProgressNodes.Descriptors
    ];

    private static readonly Dictionary<string, InteractionNodeDescriptor> Descriptors =
        Ordered.ToDictionary(descriptor => descriptor.TypeKey, StringComparer.Ordinal);

    internal static IReadOnlyList<string> TypeKeys { get; } = [.. Ordered.Select(descriptor => descriptor.TypeKey)];

    internal static bool TryGet(string typeKey, out InteractionNodeDescriptor descriptor)
        => Descriptors.TryGetValue(typeKey, out descriptor!);

    internal static string? GetGraphError(InteractionNodeViewModel node)
        => Descriptors.TryGetValue(node.TypeKey, out var descriptor)
            ? descriptor.Validate?.Invoke(node)
            : "Unknown interaction node.";
}