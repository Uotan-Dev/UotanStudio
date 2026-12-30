using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Services.Interactions;

internal static class WorkflowInteractionPreflight
{
    internal static string? Validate(IReadOnlyList<FlowNodeViewModel> nodes, IWorkflowInteractionService host, bool supportsDocuments = false)
    {
        foreach (var node in nodes)
        {
            var error = InspectType(node, host, supportsDocuments);
            if (error is not null)
            {
                return error;
            }
        }
        return null;
    }

    private static string? InspectType(FlowNodeViewModel node, IWorkflowInteractionService host, bool supportsDocuments)
    {
        var typeKey = node.TypeKey;
        if (!supportsDocuments && typeKey.StartsWith("Workspace.Document.", StringComparison.Ordinal))
        {
            return LanguageService.Instance.GetString("Node_Document_Unsupported");
        }
        var descriptor = NodeFactoryRegistrar.Descriptors.FirstOrDefault(candidate => candidate.TypeKey == typeKey);
        if ((node is InteractionNodeViewModel || descriptor?.Capabilities.HasFlag(NodeCapability.RequiresInteraction) == true)
            && !host.IsSupported)
        {
            return LanguageService.Instance.GetString("Node_Interaction_UnsupportedHost");
        }
        return null;
    }
}