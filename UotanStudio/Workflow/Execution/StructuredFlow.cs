using System.Runtime.CompilerServices;
using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Execution;

public sealed partial class NodeExecutionEngine
{
    private static readonly ConditionalWeakTable<PatchRun, ExecutionBudget> Budgets = new();

    private sealed class ExecutionBudget
    {
        private int _remaining = 100_000;
        private int _remainingResets = 1_000_000;

        internal bool Exhausted => Volatile.Read(ref _remaining) < 0 || Volatile.Read(ref _remainingResets) < 0;

        internal void ChargeReset(int count)
        {
            if (Interlocked.Add(ref _remainingResets, -count) < 0)
            {
                throw LimitError();
            }
        }

        internal void Charge()
        {
            if (Interlocked.Decrement(ref _remaining) < 0)
            {
                throw LimitError();
            }
        }
    }

    private static InvalidDataException LimitError() =>
        new(LanguageService.Instance.GetString("Node_Graph_ExecutionLimit"));

    private sealed class Scope(Step? owner = null)
    {
        internal Step? Owner { get; } = owner;
        internal int Depth { get; } = owner is null ? 0 : owner.Scope.Depth + 1;
        internal bool Blocked { get; set; }
        internal List<Step> Steps { get; } = [];
        internal List<FlowNodeViewModel> Members { get; } = [];
    }

    private sealed class Step(FlowNodeViewModel node)
    {
        internal FlowNodeViewModel Node { get; } = node;
        internal Scope Scope { get; set; } = null!;
        internal Dictionary<NodeConnectorViewModel, Scope> Branches { get; } = [];
        internal List<Edge> Inputs { get; } = [];
        internal List<Step> Next { get; } = [];
        internal int Pending { get; set; }
        internal bool HasFailureRoute { get; set; }
        internal bool Serial { get; set; }
        internal bool Blocked { get; set; }
        internal bool IsLoop => Node.FlowKind is NodeFlowKind.Loop or NodeFlowKind.ForEach
            or NodeFlowKind.While or NodeFlowKind.DoWhile;

        internal Scope OutputScope(NodeConnectorViewModel port)
        {
            if (IsLoop && port.PortType != NodePortType.Flow && port.Title is "Index" or "Item")
            {
                return Branches.Values.FirstOrDefault() ?? Scope;
            }
            return Branches.GetValueOrDefault(port) ?? Scope;
        }
    }

    private sealed record Edge(Step Source, NodeConnectorViewModel Output, NodeConnectorViewModel Input);

    private static Scope CommonScope(Scope left, Scope right)
    {
        while (left != right)
        {
            if (left.Depth >= right.Depth)
            {
                left = left.Owner!.Scope;
            }
            else
            {
                right = right.Owner!.Scope;
            }
        }
        return left;
    }

    private static Scope Locate(Step step, Scope root)
    {
        Scope? flow = null;
        var data = root;
        foreach (var edge in step.Inputs)
        {
            var source = edge.Source.OutputScope(edge.Output);
            if (edge.Output.PortType == NodePortType.Flow)
            {
                flow = flow is null ? source : CommonScope(flow, source);
            }
            else
            {
                var common = CommonScope(source, data);
                data = common == data ? source : common == source ? data : common;
            }
        }
        return flow ?? data;
    }

    private static Scope Plan(IReadOnlyList<FlowNodeViewModel> order, IReadOnlyList<NodeConnection> connections,
        CancellationToken token)
    {
        var steps = order.ToDictionary(node => node.InstanceId, node => new Step(node));
        foreach (var connection in connections)
        {
            var source = steps[connection.SourceInstanceId];
            var target = steps[connection.TargetInstanceId];
            var output = WorkflowGraphValidation.ResolvePort(source.Node.Output, connection.SourcePortId, connection.SourceConnector)!;
            var input = WorkflowGraphValidation.ResolvePort(target.Node.Input, connection.TargetPortId, connection.TargetConnector)!;
            source.HasFailureRoute |= output.FlowRole == NodeFlowRole.Failed;
            target.Inputs.Add(new Edge(source, output, input));
        }

        var root = new Scope();
        List<Scope> scopes = [root];
        foreach (var node in order)
        {
            token.ThrowIfCancellationRequested();
            var step = steps[node.InstanceId];
            step.Scope = Locate(step, root);
            if (step.Scope.Depth > 64 || step.Scope.Depth == 64 && step.IsLoop)
            {
                throw LimitError();
            }
            if (node.FlowKind is NodeFlowKind.Break or NodeFlowKind.Continue)
            {
                var ancestor = step.Scope.Owner;
                while (ancestor is { IsLoop: false })
                {
                    ancestor = ancestor.Scope.Owner;
                }
                if (ancestor is null)
                {
                    throw new InvalidDataException(LanguageService.Instance.GetString("Node_Graph_OutsideLoop"));
                }
            }
            step.Scope.Steps.Add(step);
            for (var scope = step.Scope; scope.Owner is not null; scope = scope.Owner.Scope)
            {
                scope.Members.Add(node);
            }
            foreach (var port in node.Output)
            {
                if (port.PortType == NodePortType.Flow && (node.FlowKind == NodeFlowKind.Parallel
                    || step.IsLoop && port.FlowRole == NodeFlowRole.Body))
                {
                    var child = new Scope(step);
                    step.Branches.Add(port, child);
                    scopes.Add(child);
                }
            }
        }

        foreach (var step in steps.Values)
        {
            foreach (var edge in step.Inputs)
            {
                var source = edge.Source;
                var target = step;
                while (source.Scope != target.Scope)
                {
                    if (source.Scope.Owner is { } fork && fork == target.Scope.Owner)
                    {
                        fork.Serial = true;
                        break;
                    }
                    if (source.Scope.Depth >= target.Scope.Depth)
                    {
                        source = source.Scope.Owner!;
                    }
                    else
                    {
                        target = target.Scope.Owner!;
                    }
                }
                if (source != target)
                {
                    source.Next.Add(target);
                    target.Pending++;
                }
            }
        }
        foreach (var scope in scopes)
        {
            if (scope.Owner is { Serial: true } owner)
            {
                if (scope != owner.Branches.Values.First())
                {
                    continue;
                }
                scope.Steps.Clear();
                scope.Steps.AddRange(order.Select(node => steps[node.InstanceId]).Where(step => step.Scope.Owner == owner));
            }
            var ready = new Queue<Step>(scope.Steps.Where(step => step.Pending == 0));
            var count = scope.Steps.Count;
            scope.Steps.Clear();
            while (ready.TryDequeue(out var current))
            {
                scope.Steps.Add(current);
                foreach (var next in current.Next)
                {
                    if (--next.Pending == 0)
                    {
                        ready.Enqueue(next);
                    }
                }
            }
            if (scope.Steps.Count != count)
            {
                throw new InvalidDataException(LanguageService.Instance.GetString("Node_Graph_Cycle"));
            }
        }
        return root;
    }

    private enum Signal { Next, Continue, Break, End, Abort }

    private sealed class Dispatch(NodeExecutionEngine engine, NodeExecutionOptions options,
        HashSet<string> inactive, ExecutionBudget budget, CancellationTokenSource stop)
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _failed = new();
        private int _executed;

        internal ExecutionResult Result(Signal signal)
        {
            if (budget.Exhausted)
            {
                return ExecutionResult.Failed(LimitError().Message, [.. _failed]);
            }
            if (signal == Signal.Abort)
            {
                return ExecutionResult.Failed("Execution stopped after a node failure", [.. _failed]);
            }
            if (_failed.IsEmpty)
            {
                return ExecutionResult.Succeeded(_executed);
            }
            return _executed > 0 ? ExecutionResult.PartiallySucceeded([.. _failed])
                : ExecutionResult.Failed("No nodes completed successfully", [.. _failed]);
        }

        internal async Task<Signal> RunAsync(Scope scope)
        {
            var token = stop.Token;
            if (scope.Depth > 0 && scope.Depth % 16 == 0)
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            }
            scope.Blocked = false;
            for (var i = 0; i < scope.Steps.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var step = scope.Steps[i];
                var node = step.Node;
                step.Blocked = step.Inputs.Any(edge => edge.Source.Blocked);
                scope.Blocked |= step.Blocked;
                if (step.Blocked || inactive.Contains(node.InstanceId) || !IsActive(step))
                {
                    var reason = step.Blocked ? CompositeSkipReason.UpstreamFailure : CompositeSkipReason.Condition;
                    engine.Skip(node, reason);
                    SkipChildren(step, reason);
                    continue;
                }

                var index = i;
                var signal = Signal.Next;
                var succeeded = await engine.ExecuteSingleNodeAsync(step, token,
                    progress => engine.SafeReportProgress(index, scope.Steps.Count, progress),
                    async context =>
                    {
                        signal = await DispatchAsync(step, context).ConfigureAwait(false);
                    }, budget).ConfigureAwait(false);
                if (succeeded)
                {
                    Interlocked.Increment(ref _executed);
                }
                else
                {
                    _failed.Enqueue(node.InstanceId);
                    SkipChildren(step, CompositeSkipReason.UpstreamFailure);
                    if (budget.Exhausted || !step.HasFailureRoute && options.FailurePolicy == ExecutionFailurePolicy.FailFast)
                    {
                        return Signal.Abort;
                    }
                    step.Blocked = !step.HasFailureRoute && options.FailurePolicy == ExecutionFailurePolicy.SkipDependents;
                }
                scope.Blocked |= step.Blocked;
                if (signal != Signal.Next)
                {
                    return signal;
                }
                if (scope.Owner is null)
                {
                    engine.SafeReportProgress(index, scope.Steps.Count, 1);
                }
            }
            return Signal.Next;
        }

        private static bool IsActive(Step step)
        {
            var hasFlow = false;
            foreach (var edge in step.Inputs)
            {
                if (edge.Output.PortType == NodePortType.Flow)
                {
                    hasFlow = true;
                    if (Enabled(edge))
                    {
                        return true;
                    }
                }
            }
            return !hasFlow && (step.Inputs.Count == 0 || step.Inputs.Any(edge =>
                edge.Source.Node.ExecutionStatus != NodeExecutionStatus.Skipped));
        }

        internal static bool Enabled(Edge edge)
        {
            var source = edge.Source.Node;
            if (source.ExecutionStatus == NodeExecutionStatus.Failed)
            {
                return edge.Output.FlowRole == NodeFlowRole.Failed || !edge.Source.HasFailureRoute && !edge.Source.Blocked;
            }
            if (source.ExecutionStatus is not (NodeExecutionStatus.Running or NodeExecutionStatus.Succeeded)
                || edge.Output.FlowRole == NodeFlowRole.Failed)
            {
                return false;
            }
            if (source.FlowKind == NodeFlowKind.Branch)
            {
                var condition = NodeDataUtil.ToBool(FlowOutput(source, NodeFlowRole.True)?.Data);
                return edge.Output.FlowRole == (condition ? NodeFlowRole.True : NodeFlowRole.False);
            }
            return source.FlowKind == NodeFlowKind.Switch ? edge.Output.Data is true : edge.Output.Data is not false;
        }

        private void SkipChildren(Step step, CompositeSkipReason reason)
        {
            foreach (var child in step.Branches.Values)
            {
                engine.SkipPending(child.Members, reason);
            }
        }

        private async Task<Signal> DispatchAsync(Step step, INodeExecutionContext context)
        {
            if (step.Node is EndNodeViewModel)
            {
                return Signal.End;
            }
            if (step.IsLoop)
            {
                return await LoopAsync(step, context).ConfigureAwait(false);
            }
            if (step.Node.FlowKind == NodeFlowKind.Parallel)
            {
                return await ParallelAsync(step).ConfigureAwait(false);
            }
            return step.Node.FlowKind switch
            {
                NodeFlowKind.Break => Signal.Break,
                NodeFlowKind.Continue => Signal.Continue,
                _ => Signal.Next
            };
        }

        private async Task<Signal> ParallelAsync(Step step)
        {
            if (step.Branches.Count == 0)
            {
                return Signal.Next;
            }
            if (step.Serial)
            {
                var combined = step.Branches.Values.First();
                var signal = await RunAsync(combined).ConfigureAwait(false);
                step.Blocked = combined.Blocked;
                return signal;
            }

            async Task<Signal> BranchAsync(Scope branch)
            {
                try
                {
                    var signal = await RunAsync(branch).ConfigureAwait(false);
                    if (signal is Signal.End or Signal.Abort)
                    {
                        await stop.CancelAsync().ConfigureAwait(false);
                    }
                    return signal;
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return Signal.Next;
                }
                catch
                {
                    await stop.CancelAsync().ConfigureAwait(false);
                    throw;
                }
            }

            var signals = await Task.WhenAll(step.Branches.Values.Select(branch => Task.Run(() => BranchAsync(branch))))
                .ConfigureAwait(false);
            step.Blocked = step.Branches.Values.Any(branch => branch.Blocked);
            return signals.Max();
        }

        private async Task<Signal> LoopAsync(Step step, INodeExecutionContext context)
        {
            var node = step.Node;
            var token = context.CancellationToken;
            var conditional = node.FlowKind is NodeFlowKind.While or NodeFlowKind.DoWhile;
            var items = node.FlowKind == NodeFlowKind.ForEach
                ? NodeDataUtil.ToBoundedList(node.ReadInput("List"), MaxLoopIterations, token) : null;
            var count = items?.Count ?? ReadCount(node, conditional);
            var delay = Math.Max(0, NodeDataUtil.ToInt(node.ReadInput("DelayMs")));
            var body = step.Branches.Values.FirstOrDefault();
            var bodyOutput = FlowOutput(node, NodeFlowRole.Body);
            var completed = FlowOutput(node, NodeFlowRole.Completed);
            if (bodyOutput is not null)
            {
                bodyOutput.Data = false;
            }
            if (completed is not null)
            {
                completed.Data = false;
            }
            if (items is not null)
            {
                var list = node.Input.First(port => port.Title == "List");
                var item = node.Output.First(port => port.Title == "Item");
                item.IsRuntimeSensitive = list.IsSensitive || list.IsRuntimeSensitive;
            }

            for (var index = 0; ; index++)
            {
                token.ThrowIfCancellationRequested();
                if (conditional && (index != 0 || node.FlowKind == NodeFlowKind.While)
                    && !await LoopNodes.EvaluateAsync(node, index, context).ConfigureAwait(false))
                {
                    break;
                }
                if (index == count)
                {
                    if (conditional)
                    {
                        throw new InvalidDataException(LanguageService.Instance.GetString("Node_Graph_LoopLimit"));
                    }
                    break;
                }
                budget.Charge();
                if (delay > 0)
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                }
                node.WriteOutput("Index", index);
                if (items is not null)
                {
                    node.WriteOutput("Item", items[index]);
                    ValidateRuntimeValue(node.Output.First(port => port.Title == "Item"));
                }
                if (body is null || bodyOutput is null)
                {
                    continue;
                }
                bodyOutput.Data = true;
                budget.ChargeReset(body.Members.Count);
                ResetRuntimeState(body.Members);
                var signal = await RunAsync(body).ConfigureAwait(false);
                if (signal is Signal.End or Signal.Abort)
                {
                    return signal;
                }
                step.Blocked = body.Blocked;
                if (step.Blocked || signal == Signal.Break)
                {
                    break;
                }
            }

            SkipChildren(step, CompositeSkipReason.Condition);
            if (completed is not null)
            {
                completed.Data = !step.Blocked;
            }
            return Signal.Next;
        }

        private static int ReadCount(FlowNodeViewModel node, bool conditional)
        {
            var value = node.ReadInput(conditional ? "Limit" : "Count");
            var count = NodeDataUtil.ToDouble(value, value is null && !conditional ? 0 : double.NaN);
            if (!double.IsFinite(count) || count != Math.Truncate(count) || count < (conditional ? 1 : 0)
                || count > MaxLoopIterations)
            {
                throw new InvalidDataException(LanguageService.Instance.GetString(conditional
                    ? "Node_Graph_InvalidLoopLimit" : "Node_Graph_InvalidLoopCount"));
            }
            return (int)count;
        }
    }

    private void SkipPending(IEnumerable<FlowNodeViewModel> nodes, CompositeSkipReason reason)
    {
        foreach (var node in nodes)
        {
            if (node.ExecutionStatus is NodeExecutionStatus.Idle or NodeExecutionStatus.Pending)
            {
                Skip(node, reason);
            }
        }
    }

    private void Skip(FlowNodeViewModel node, CompositeSkipReason reason)
    {
        RecordSkippedComposite(node, reason);
        node.ExecutionStatus = NodeExecutionStatus.Skipped;
        NodeStatusChanged?.Invoke(this, new(node));
    }
}