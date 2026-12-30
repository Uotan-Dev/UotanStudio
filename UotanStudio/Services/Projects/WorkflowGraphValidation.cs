using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Services.Projects;

internal static class WorkflowGraphValidation
{
    internal static string? ValidateConnection(IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnectionViewModel> connections, NodeConnectorViewModel? source, NodeConnectorViewModel? target)
    {
        if (source is null || target is null)
        {
            return Text("Node_Graph_MissingEndpoint");
        }
        var sourceNode = nodes.FirstOrDefault(node => node.Output.Contains(source));
        var targetNode = nodes.FirstOrDefault(node => node.Input.Contains(target));
        if (sourceNode is null || targetNode is null)
        {
            return Text("Node_Graph_MissingEndpoint");
        }
        if (ReferenceEquals(sourceNode, targetNode))
        {
            return Text("Node_Connection_SameNode");
        }
        if (NodeEndpointPolicy.IsStaticSetting(target))
        {
            return Text("Node_Graph_StaticSetting");
        }
        if (!NodeDataUtil.CanConnect(source, target))
        {
            return Text("Node_Connection_Incompatible");
        }
        if (connections.Any(edge => ReferenceEquals(edge.Source, source) && ReferenceEquals(edge.Target, target)))
        {
            return Text("Node_Connection_Duplicate");
        }
        if (source.MaxConnections > 0 && connections.Count(edge => ReferenceEquals(edge.Source, source)) >= source.MaxConnections
            || target.MaxConnections > 0 && connections.Count(edge => ReferenceEquals(edge.Target, target)) >= target.MaxConnections)
        {
            return Text("Node_Connection_MaxReached");
        }
        return null;
    }

    internal static IReadOnlyList<WorkflowGraphIssue> Validate(IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnectionViewModel> connections, bool forExecution = false,
        bool deferConditionalRequirements = false, bool requireEntryExit = false,
        bool skipEntryExitPresence = false)
    {
        List<WorkflowGraphIssue> issues = [];
        var identities = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<NodeConnectorViewModel, FlowNodeViewModel> owners = [];
        HashSet<NodeConnectorViewModel> inputs = [];
        HashSet<NodeConnectorViewModel> outputs = [];
        foreach (var node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node.InstanceId) || !identities.Add(node.InstanceId)
                || !double.IsFinite(node.Location.X) || !double.IsFinite(node.Location.Y))
            {
                issues.Add(new(node, Text("Node_Graph_InvalidIdentity")));
            }
            foreach (var ports in new[] { node.Input, node.Output })
            {
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var port in ports)
                {
                    (ReferenceEquals(ports, node.Input) ? inputs : outputs).Add(port);
                    if (!ids.Add(port.StableId) || !owners.TryAdd(port, node) || port.MaxConnections < 0)
                    {
                        issues.Add(new(node, Text("Node_Graph_InvalidPort")));
                    }
                }
            }
            if (forExecution && node.IsUnavailable)
            {
                issues.Add(new(node, Text("Node_Graph_Unavailable")));
            }
        }
        List<NodeConnectionViewModel> accepted = [];
        HashSet<NodeConnectorViewModel> connected = [];
        HashSet<(NodeConnectorViewModel, NodeConnectorViewModel)> pairs = [];
        Dictionary<NodeConnectorViewModel, int> counts = [];
        foreach (var edge in connections)
        {
            string? error = null;
            if (edge.Source is not { } source || !outputs.Contains(source)
                || edge.Target is not { } target || !inputs.Contains(target))
            {
                error = Text("Node_Graph_MissingEndpoint");
            }
            else
            {
                if (ReferenceEquals(owners[source], owners[target]))
                {
                    error = Text("Node_Connection_SameNode");
                }
                else if (NodeEndpointPolicy.IsStaticSetting(target))
                {
                    error = Text("Node_Graph_StaticSetting");
                }
                else if (!NodeDataUtil.CanConnect(source, target))
                {
                    error = Text("Node_Connection_Incompatible");
                }
                else if (!pairs.Add((source, target)))
                {
                    error = Text("Node_Connection_Duplicate");
                }
                else if (source.MaxConnections > 0 && counts.GetValueOrDefault(source) >= source.MaxConnections
                    || target.MaxConnections > 0 && counts.GetValueOrDefault(target) >= target.MaxConnections)
                {
                    error = Text("Node_Connection_MaxReached");
                }
                else
                {
                    accepted.Add(edge);
                    connected.Add(target);
                    counts[source] = counts.GetValueOrDefault(source) + 1;
                    counts[target] = counts.GetValueOrDefault(target) + 1;
                }
            }
            if (error is not null)
            {
                issues.Add(new(edge.Target is not null ? owners.GetValueOrDefault(edge.Target) : null, error));
            }
        }
        if (issues.Count == 0)
        {
            var incoming = nodes.ToDictionary(node => node, _ => 0);
            var outgoing = nodes.ToDictionary(node => node, _ => new List<FlowNodeViewModel>());
            foreach (var edge in accepted)
            {
                var target = owners[edge.Target!];
                incoming[target]++;
                outgoing[owners[edge.Source!]].Add(target);
            }
            var ready = new Queue<FlowNodeViewModel>(nodes.Where(node => incoming[node] == 0));
            while (ready.TryDequeue(out var node))
            {
                foreach (var target in outgoing[node])
                {
                    if (--incoming[target] == 0)
                    {
                        ready.Enqueue(target);
                    }
                }
            }
            foreach (var node in nodes.Where(node => incoming[node] > 0))
            {
                issues.Add(new(node, Text("Node_Graph_Cycle")));
            }
        }
        ValidateEntryExit(nodes, connections, accepted, owners, requireEntryExit, skipEntryExitPresence, issues);
        if (forExecution || requireEntryExit)
        {
            foreach (var node in nodes.OfType<InteractionNodeViewModel>())
            {
                if (InteractionNodeViewModel.GetGraphError(node) is { } error)
                {
                    issues.Add(new(node, error));
                }
            }
        }
        if (forExecution)
        {
            ValidateControlFlow(nodes, accepted, owners, connected, issues);
            if (issues.Count == 0)
            {
                WorkflowSafety.Validate(nodes, accepted, issues);
            }
            var deferred = deferConditionalRequirements
                ? ConditionalFlowDescendants(nodes, accepted, owners)
                : [];
            foreach (var node in nodes)
            {
                if (deferred.Contains(node))
                {
                    continue;
                }
                foreach (var input in node.Input)
                {
                    if (input.IsRequired && input.PortType != NodePortType.Flow && !connected.Contains(input)
                        && input.IsVisibleWhen?.Invoke(node) != false
                        && (input.InitialValue is null || input.InitialValue is string value && string.IsNullOrWhiteSpace(value)))
                    {
                        issues.Add(new(node, LanguageService.Instance.GetString("Node_Graph_Required", input.LocalizedTitle)));
                    }
                }
            }
        }
        return issues;
    }

    private static void ValidateControlFlow(IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnectionViewModel> edges, IReadOnlyDictionary<NodeConnectorViewModel, FlowNodeViewModel> owners,
        HashSet<NodeConnectorViewModel> connected, List<WorkflowGraphIssue> issues)
    {
        foreach (var node in nodes)
        {
            var error = node.TypeKey switch
            {
                "Flow.Condition.Switch" => SwitchNodeViewModel.GetError(node),
                "Flow.Condition.Compare" or "Flow.Condition.Boolean" => ConditionNodes.GetError(node),
                "Flow.Loop.While" or "Flow.Loop.DoWhile" => LoopNodes.GetError(node),
                _ => null
            };
            if (error is not null)
            {
                issues.Add(new(node, error));
            }
            if (node.FlowKind == NodeFlowKind.Loop)
            {
                var port = node.Input.FirstOrDefault(input => input.Title == "Count");
                if (port is null || connected.Contains(port) || port.InitialValue is null)
                {
                    continue;
                }
                var value = NodeDataUtil.ToDouble(port.InitialValue, double.NaN);
                if (!double.IsFinite(value) || value != Math.Truncate(value) || value < 0
                    || value > NodeExecutionEngine.MaxLoopIterations)
                {
                    issues.Add(new(node, Text("Node_Graph_InvalidLoopCount")));
                }
            }
            if (node.FlowKind is NodeFlowKind.While or NodeFlowKind.DoWhile)
            {
                var port = node.Input.FirstOrDefault(input => input.Title == "Limit");
                if (port is not null && !connected.Contains(port))
                {
                    var value = NodeDataUtil.ToDouble(port.InitialValue, double.NaN);
                    if (!double.IsFinite(value) || value != Math.Truncate(value) || value < 1
                        || value > NodeExecutionEngine.MaxLoopIterations)
                    {
                        issues.Add(new(node, Text("Node_Graph_InvalidLoopLimit")));
                    }
                }
            }
        }

        if (!nodes.Any(node => node.FlowKind is NodeFlowKind.Break or NodeFlowKind.Continue))
        {
            return;
        }
        var incoming = edges.Where(edge => edge.Source!.PortType == NodePortType.Flow)
            .ToLookup(edge => owners[edge.Target!], edge => edge.Source!);
        foreach (var jump in nodes.Where(node => node.FlowKind is NodeFlowKind.Break or NodeFlowKind.Continue))
        {
            HashSet<FlowNodeViewModel> scopes = [];
            HashSet<FlowNodeViewModel> visited = [jump];
            Queue<FlowNodeViewModel> pending = new();
            pending.Enqueue(jump);
            var outside = false;
            while (pending.TryDequeue(out var current))
            {
                outside |= !incoming.Contains(current);
                foreach (var origin in incoming[current])
                {
                    var parent = owners[origin];
                    if (origin.FlowRole == NodeFlowRole.Body && parent.FlowKind is NodeFlowKind.Loop
                        or NodeFlowKind.ForEach or NodeFlowKind.While or NodeFlowKind.DoWhile)
                    {
                        scopes.Add(parent);
                    }
                    else if (visited.Add(parent))
                    {
                        pending.Enqueue(parent);
                    }
                }
            }
            if (outside || scopes.Count != 1)
            {
                issues.Add(new(jump, Text(scopes.Count == 0 ? "Node_Graph_OutsideLoop" : "Node_Graph_AmbiguousLoop")));
            }
        }
    }

    private static void ValidateEntryExit(IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnectionViewModel> connections, IReadOnlyList<NodeConnectionViewModel> accepted,
        IReadOnlyDictionary<NodeConnectorViewModel, FlowNodeViewModel> owners, bool requireEntryExit,
        bool skipEntryExitPresence, List<WorkflowGraphIssue> issues)
    {
        List<FlowNodeViewModel> starts = [.. nodes.Where(node => node is StartNodeViewModel)];
        List<FlowNodeViewModel> ends = [.. nodes.Where(node => node is EndNodeViewModel)];
        if (!skipEntryExitPresence)
        {
            if (!requireEntryExit && starts.Count == 0 && ends.Count == 0)
            {
                return;
            }
            if (starts.Count != 1)
            {
                issues.Add(new(starts.Skip(1).FirstOrDefault(), Text("Node_Graph_StartRequired")));
            }
            if (ends.Count == 0)
            {
                issues.Add(new(null, Text("Node_Graph_EndRequired")));
            }
        }
        foreach (var edge in connections)
        {
            if (edge.Target is { } target && owners.TryGetValue(target, out var targetNode) && targetNode is StartNodeViewModel)
            {
                issues.Add(new(targetNode, Text("Node_Graph_StartIncoming")));
            }
            if (edge.Source is { } source && owners.TryGetValue(source, out var sourceNode) && sourceNode is EndNodeViewModel)
            {
                issues.Add(new(sourceNode, Text("Node_Graph_EndOutgoing")));
            }
        }
    }

    private static HashSet<FlowNodeViewModel> ConditionalFlowDescendants(
        IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnectionViewModel> edges,
        IReadOnlyDictionary<NodeConnectorViewModel, FlowNodeViewModel> owners)
    {
        var flow = edges.Where(edge => edge.Source?.PortType == NodePortType.Flow
                && edge.Target?.PortType == NodePortType.Flow)
            .GroupBy(edge => owners[edge.Source!])
            .ToDictionary(group => group.Key, group => group.Select(edge => owners[edge.Target!]).ToArray());
        HashSet<FlowNodeViewModel> deferred = [];
        var pending = new Queue<FlowNodeViewModel>(nodes
            .Where(node => node.FlowKind is NodeFlowKind.Branch or NodeFlowKind.Switch)
            .SelectMany(node => flow.GetValueOrDefault(node) ?? []));
        while (pending.TryDequeue(out var node))
        {
            if (!deferred.Add(node))
            {
                continue;
            }
            foreach (var next in flow.GetValueOrDefault(node) ?? [])
            {
                pending.Enqueue(next);
            }
        }
        return deferred;
    }

    internal static IReadOnlyList<WorkflowGraphIssue> ValidateRuntime(IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnection> connections)
    {
        List<WorkflowGraphIssue> issues = [];
        var byId = nodes.GroupBy(node => node.InstanceId).ToDictionary(group => group.Key, group => group.First());
        List<NodeConnectionViewModel> edges = [];
        foreach (var edge in connections)
        {
            byId.TryGetValue(edge.SourceInstanceId, out var source);
            byId.TryGetValue(edge.TargetInstanceId, out var target);
            var output = ResolvePort(source?.Output, edge.SourcePortId, edge.SourceConnector);
            var input = ResolvePort(target?.Input, edge.TargetPortId, edge.TargetConnector);
            if (output is null || input is null)
            {
                issues.Add(new(target, Text("Node_Graph_MissingEndpoint")));
            }
            else
            {
                edges.Add(new(output, input));
            }
        }
        issues.AddRange(Validate(nodes, edges, forExecution: true, deferConditionalRequirements: true));
        return issues;
    }

    internal static NodeConnectorViewModel? ResolvePort(IEnumerable<NodeConnectorViewModel>? ports, string? id, string title)
    {
        if (ports is null)
        {
            return null;
        }
        var matches = ports.Where(port => !string.IsNullOrWhiteSpace(id)
            ? string.Equals(port.StableId, id, StringComparison.Ordinal)
            : string.Equals(port.Title, title, StringComparison.Ordinal)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static string Text(string key) => LanguageService.Instance.GetString(key);
}

internal sealed record WorkflowGraphIssue(FlowNodeViewModel? Node, string Message)
{
    public string DisplayText => Node is null ? Message : $"{Node.DisplayHeader}: {Message}";
}