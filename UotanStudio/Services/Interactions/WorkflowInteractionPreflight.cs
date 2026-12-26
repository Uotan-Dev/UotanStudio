using UotanStudio.Pipeline.Projects;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Services.Interactions;

/// <summary>Checks the complete graph before any file or interaction effect is executed.
/// <para>在执行任何文件或交互效果之前检查完整的图。</para></summary>
internal static class WorkflowInteractionPreflight
{
    internal static string? Validate(IReadOnlyList<FlowNodeViewModel> nodes, IWorkflowInteractionService host, bool supportsDocuments = false)
    {
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (node is InteractionNodeViewModel { SchemaError: { } schemaError })
            {
                return schemaError;
            }
            var error = node is CompositeNodeViewModel composite
                ? InspectPackage(composite.Package, host, visiting, 0, supportsDocuments)
                : InspectType(node.TypeKey, host, visiting, 0, supportsDocuments);
            if (error is not null)
            {
                return error;
            }
        }
        return null;
    }

    private static string? InspectPackage(VisualPluginPackage package, IWorkflowInteractionService host, HashSet<string> visiting, int depth, bool supportsDocuments)
    {
        if (depth >= 32 || !visiting.Add(package.NodeTypeKey))
        {
            return LanguageService.Instance.GetString("Node_Interaction_RecursiveGraph");
        }
        try
        {
            foreach (var node in package.Graph.Nodes)
            {
                var error = node.CompositePackage is { } embedded
                    ? InspectPackage(embedded, host, visiting, depth + 1, supportsDocuments)
                    : InspectType(node.TypeKey, host, visiting, depth + 1, supportsDocuments);
                if (error is not null)
                {
                    return error;
                }
            }
            return null;
        }
        finally
        {
            visiting.Remove(package.NodeTypeKey);
        }
    }

    private static string? InspectType(string typeKey, IWorkflowInteractionService host, HashSet<string> visiting, int depth, bool supportsDocuments)
    {
        if (!supportsDocuments && typeKey.StartsWith("Workspace.Document.", StringComparison.Ordinal))
        {
            return LanguageService.Instance.GetString("Node_Document_Unsupported");
        }
        if (NodeFactoryRegistrar.TryGetVisualPluginPackage(typeKey, out var package))
        {
            return InspectPackage(package, host, visiting, depth, supportsDocuments);
        }
        var descriptor = NodeFactoryRegistrar.Descriptors.FirstOrDefault(candidate => candidate.TypeKey == typeKey);

        if (descriptor?.Capabilities.HasFlag(NodeCapability.RequiresInteraction) == true && !host.IsSupported)
        {
            return LanguageService.Instance.GetString("Node_Interaction_UnsupportedHost");
        }
        if (typeKey.StartsWith("UI.Progress", StringComparison.Ordinal) || typeKey == "UI.Notification.Show")
        {
            if (host is not IWorkflowFeedbackService { SupportsFeedback: true })
            {
                return LanguageService.Instance.GetString("Node_Interaction_UnsupportedHost");
            }
        }
        return null;
    }
}