using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Execution;

internal static class WorkflowSafety
{
    internal static void Validate(IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnectionViewModel> edges,
        List<WorkflowGraphIssue> issues, bool preview, IEnumerable<string>? entries = null)
    {
        var budget = VisualPluginValidation.MaximumNodeCount;
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Inspect(nodes, edges, entries, null);

        WorkflowEffect Inspect(IReadOnlyList<FlowNodeViewModel> graph, IReadOnlyList<NodeConnectionViewModel> wires,
            IEnumerable<string>? boundEntries, FlowNodeViewModel? outer)
        {
            var incoming = wires.Where(w => w.Source?.PortType == NodePortType.Flow && w.Target?.PortType == NodePortType.Flow)
                .ToLookup(w => w.Target!.OwnerNode!, w => w.Source!.OwnerNode!);
            var roots = graph.OfType<StartNodeViewModel>().Cast<FlowNodeViewModel>().ToHashSet();
            if (roots.Count != 1)
            {
                roots.Clear();
            }
            if (boundEntries is not null)
            {
                var ids = boundEntries.ToHashSet(StringComparer.Ordinal);
                roots.UnionWith(graph.Where(n => ids.Contains(n.InstanceId)));
            }
            var effect = WorkflowEffect.Pure;
            foreach (var node in graph)
            {
                var report = outer ?? node;
                if (VisualPluginValidation.IsNonLocalNode(node.TypeKey))
                {
                    issues.Add(new(report, LanguageService.Instance.GetString("Node_LocalOnly")));
                    continue;
                }
                var current = node is CompositeNodeViewModel composite
                    ? Nested(composite, report) : WorkflowEffects.Classify(node);
                if (node is CompositeNodeViewModel && current.NeedsControl()
                    && node.Input.Any(input => input.PortType == NodePortType.Flow
                        && !wires.Any(wire => wire.Target == input) && !roots.Contains(node)))
                {
                    issues.Add(new(report, LanguageService.Instance.GetString("Node_Safety_NoEntry", node.LocalizedTitle)));
                }
                if (current == WorkflowEffect.Unknown && node.Input.Any(WorkflowEffects.IsSelector))
                {
                    issues.Add(new(report, LanguageService.Instance.GetString("Node_Graph_StaticSetting")));
                }
                effect |= current;
                if (node.TypeKey is "Data.List.Map" or "Flow.Loop.While" or "Flow.Loop.DoWhile"
                    && CompositeOperation.GetError(node, node.TypeKey != "Data.List.Map", true) is { } operationError)
                {
                    issues.Add(new(report, operationError));
                }
                if (preview && !current.CanPreview())
                {
                    issues.Add(new(report, LanguageService.Instance.GetString("Node_Safety_Preview", current.Describe())));
                }
                if (current.NeedsControl() && !Controlled(node))
                {
                    issues.Add(new(report, LanguageService.Instance.GetString("Node_Safety_NoEntry", node.LocalizedTitle)));
                }
            }
            return effect;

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

        WorkflowEffect Nested(CompositeNodeViewModel composite, FlowNodeViewModel report)
        {
            var package = composite.Package;
            if (visiting.Count >= 32 || !visiting.Add(package.NodeTypeKey) || (budget -= package.Graph.Nodes.Count) < 0)
            {
                issues.Add(new(report, LanguageService.Instance.GetString("Node_Interaction_RecursiveGraph")));
                return WorkflowEffect.Unknown;
            }
            try
            {
                if (composite.GetExecutionError() is { } denial)
                {
                    issues.Add(new(report, denial));
                    return WorkflowEffect.Unknown;
                }
                var runtime = WorkflowRuntimeBuilder.Build(package.Graph);
                if (runtime.Errors.Count != 0)
                {
                    issues.Add(new(report, runtime.Errors[0]));
                    return WorkflowEffect.Unknown;
                }
                HashSet<string> entryIds = [];
                foreach (var definition in package.Inputs)
                {
                    foreach (var binding in definition.GetBindings())
                    {
                        if (!runtime.NodesBySerializedId.TryGetValue(binding.NodeInstanceId, out var child)
                            || child.Input.FirstOrDefault(p => p.StableId == binding.PortId) is not { } target
                            || NodeEndpointPolicy.IsStaticSetting(target) || target.SemanticType.ToString() != definition.PortType)
                        {
                            issues.Add(new(report, LanguageService.Instance.GetString("Node_Graph_StaticSetting")));
                            return WorkflowEffect.Unknown;
                        }
                        if (target.PortType == NodePortType.Flow)
                        {
                            entryIds.Add(child.InstanceId);
                        }
                    }
                }

                return Inspect(runtime.Nodes, runtime.ViewConnections, entryIds, report);
            }
            finally
            {
                visiting.Remove(package.NodeTypeKey);
            }
        }
    }
}