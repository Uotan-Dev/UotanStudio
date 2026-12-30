using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Execution;

internal static class WorkflowSafety
{
    internal static void Validate(IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnectionViewModel> edges,
        List<WorkflowGraphIssue> issues)
    {
        var incoming = edges.Where(w => w.Source?.PortType == NodePortType.Flow && w.Target?.PortType == NodePortType.Flow)
            .ToLookup(w => w.Target!.OwnerNode!, w => w.Source!.OwnerNode!);
        var roots = nodes.OfType<StartNodeViewModel>().Cast<FlowNodeViewModel>().ToHashSet();
        if (roots.Count != 1)
        {
            roots.Clear();
        }
        foreach (var node in nodes)
        {
            if (VisualPluginValidation.IsNonLocalNode(node.TypeKey))
            {
                issues.Add(new(node, LanguageService.Instance.GetString("Node_LocalOnly")));
                continue;
            }
            var effect = WorkflowEffects.Classify(node);
            if (effect == WorkflowEffect.Unknown && node.Input.Any(WorkflowEffects.IsSelector))
            {
                issues.Add(new(node, LanguageService.Instance.GetString("Node_Graph_StaticSetting")));
            }
            if (effect.NeedsControl() && !Controlled(node))
            {
                issues.Add(new(node, LanguageService.Instance.GetString("Node_Safety_NoEntry", node.LocalizedTitle)));
            }
        }
        return;

        bool Controlled(FlowNodeViewModel target)
        {
            var pending = new Stack<FlowNodeViewModel>();
            HashSet<FlowNodeViewModel> seen = [];
            pending.Push(target);
            var reached = false;
            while (pending.TryPop(out var node))
            {
                if (!seen.Add(node))
                {
                    continue;
                }
                if (roots.Contains(node))
                {
                    reached = true;
                }
                else if (!incoming.Contains(node))
                {
                    return false;
                }
                foreach (var parent in incoming[node])
                {
                    pending.Push(parent);
                }
            }
            return reached;
        }
    }
}