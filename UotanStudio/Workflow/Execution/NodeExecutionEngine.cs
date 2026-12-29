using UotanStudio.Pipeline.Projects;
using UotanStudio.Scripting;
using UotanStudio.Services;
using UotanStudio.Services.Interactions;
using UotanStudio.Services.Logging;
using UotanStudio.Services.Patching;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui.Workspace;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Execution;

/// <summary>
/// Node workflow execution engine. Schedules nodes via topological sort (Kahn's algorithm); supports async execution, cancellation, and a state machine.
/// <para>节点工作流执行引擎。基于拓扑排序（Kahn 算法）调度节点，支持异步执行、取消、状态机。</para>
/// </summary>
public sealed partial class NodeExecutionEngine
{
    /// <summary>
    /// Maximum iterations per Loop node execution, guarding misconfigured looping workflows from running forever.
    /// <para>循环节点单次执行的最大迭代数上限，防止错误配置的死循环工作流无限执行。</para>
    /// </summary>
    public const int MaxLoopIterations = 10_000;

    private readonly IUnifiedLog _log;
    private CancellationTokenSource? _cts;
    private volatile bool _isRunning;
    private PatchRun? _patches;
    private VisualPluginPackage? _package;
    private IWorkflowInteractionService _interactions = UnsupportedWorkflowInteractionService.Instance;
    private IWorkflowDocuments? _documents;
    private IScriptHost? _scriptHost;
    private readonly System.Collections.Concurrent.ConcurrentStack<IAsyncDisposable> _resources = new();

    /// <summary>
    /// Creates the execution engine.
    /// <para>创建执行引擎。</para>
    /// </summary>
    /// <param name="log">
    /// Unified log service.
    /// <para>统一日志服务。</para>
    /// </param>
    /// <param name="scope">
    /// Correlation scope stamped on every entry written by this run and its nodes; blank means no scope.
    /// <para>附在本次运行及其节点写入的每条条目上的关联作用域；空白表示不附加。</para>
    /// </param>
    public NodeExecutionEngine(IUnifiedLog log, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = string.IsNullOrWhiteSpace(scope) ? log : new ScopedUnifiedLog(log, scope);
    }

    /// <summary>
    /// Whether execution is in progress.
    /// <para>当前是否正在执行。</para>
    /// </summary>
    /// <value><c>true</c> while a workflow run is in progress.<para>工作流运行期间为 <c>true</c>。</para></value>
    public bool IsRunning => _isRunning;

    /// <summary>
    /// Progress change event carrying the fraction of the run completed.
    /// <para>执行进度变更事件，携带整次运行已完成的占比。</para>
    /// </summary>
    public event EventHandler<double>? ProgressChanged;

    /// <summary>
    /// Node status change event.
    /// <para>节点状态变更事件。</para>
    /// </summary>
    public event EventHandler<NodeStatusChangedEventArgs>? NodeStatusChanged;

    /// <summary>
    /// Execution completed event (success or failure).
    /// <para>执行完成事件（成功或失败）。</para>
    /// </summary>
    public event EventHandler<ExecutionCompletedEventArgs>? ExecutionCompleted;

    /// <summary>Asynchronously executes the workflow formed by the given nodes and connections in topological order.
    /// <para>按拓扑顺序异步执行给定节点和连接构成的工作流。</para>
    /// <para>Reaching any end node finishes the run normally and skips the remaining nodes; patch artifacts are published once at the end of the run.</para>
    /// <para>到达任意结束节点即正常结束本次运行并跳过剩余节点；补丁产物在运行结束时统一发布。</para></summary>
    /// <param name="nodes">The nodes of the workflow.<para>工作流包含的节点。</para></param>
    /// <param name="connections">List of connections (source → target), determining execution order and data flow.
    /// <para>连接列表（源→目标），用于确定执行顺序与数据流。</para></param>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <param name="options">Shared staging, resource scope and interaction options for the run.
    /// <para>本次运行的共享暂存、资源作用域与交互选项。</para></param>
    /// <returns>Execution result.<para>执行结果。</para></returns>
    public async Task<ExecutionResult> ExecuteAsync(
        IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnection> connections,
        CancellationToken cancellationToken = default,
        NodeExecutionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        options ??= new NodeExecutionOptions();
        if (_isRunning)
        {
            throw new InvalidOperationException("The workflow engine is already running.");
        }
        var ownsPatches = options.SharedPatches is null;
        _patches = options.SharedPatches ?? new PatchRun(options.Preview);
        _package = options.Package;
        _interactions = options.Interactions;
        _documents = options.Documents;
        _scriptHost = options.ScriptHost;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;
        _isRunning = true;

        try
        {
            ResetRuntimeState(nodes);
            var result = await RunSingleGraphAsync(nodes, connections, options, ownsPatches, token).ConfigureAwait(false);
            _log.Write(result.Status == ExecutionStatus.Succeeded ? LogLevel.Info : LogLevel.Warn,
                "Engine", $"Execution completed: {result.Status}");
            ExecutionCompleted?.Invoke(this, new ExecutionCompletedEventArgs(result));
            return result;
        }
        finally
        {
            while (_resources.TryPop(out var resource))
            {
                try
                {
                    await resource.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    _log.Write(LogLevel.Error, "Engine", $"Runtime resource cleanup failed: {error.Message}");
                }
            }
            if (ownsPatches && _patches is not null)
            {
                try { await _patches.DisposeAsync().ConfigureAwait(false); }
                catch (IOException error) { _log.Write(LogLevel.Warn, "Engine", error.Message); }
                catch (UnauthorizedAccessException error) { _log.Write(LogLevel.Warn, "Engine", error.Message); }
            }
            _patches = null;
            _package = null;
            _documents = null;
            _scriptHost = null;
            _isRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private static void ResetRuntimeState(IReadOnlyList<FlowNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            node.ExecutionStatus = NodeExecutionStatus.Idle;
            node.ExecutionError = string.Empty;
            foreach (var input in node.Input)
            {
                input.HasRuntimeSource = false;
                input.IsRuntimeSensitive = false;
                input.Data = input.InitialValue;
            }
            foreach (var output in node.Output)
            {
                output.IsRuntimeSensitive = false;
                output.Data = null;
            }
        }
    }

    private async Task<ExecutionResult> RunSingleGraphAsync(
        IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnection>? connections,
        NodeExecutionOptions options,
        bool ownsPatches,
        CancellationToken token)
    {
        ExecutionResult result;
        try
        {
            token.ThrowIfCancellationRequested();
            result = await ExecuteGraphAsync(nodes, connections, options, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Write(LogLevel.Warn, "Engine", "Execution cancelled");
            RecordUnreachedComposites(nodes, CompositeSkipReason.NotReached);
            result = ExecutionResult.Cancelled();
        }
        return await CompletePatchesAsync(result, ownsPatches, token).ConfigureAwait(false);
    }

    private async Task<ExecutionResult> ExecuteGraphAsync(
        IReadOnlyList<FlowNodeViewModel> nodes,
        IReadOnlyList<NodeConnection>? connections,
        NodeExecutionOptions options,
        CancellationToken token)
    {
        if (options.ValidatePackage is not null)
        {
            var errors = options.ValidatePackage();
            if (errors.Count > 0)
            {
                return RejectPreflight(nodes, string.Join(Environment.NewLine, errors));
            }
        }
        var graphIssues = WorkflowGraphValidation.ValidateRuntime(nodes, connections ?? [], _patches!.Preview,
            options.SharedPatches is null ? null : options.EntryActivation?.Keys);
        if (graphIssues.Count > 0)
        {
            RecordUnreachedComposites(nodes, CompositeSkipReason.PreflightRejected);
            foreach (var node in nodes)
            {
                node.ExecutionError = string.Join(Environment.NewLine,
                    graphIssues.Where(issue => ReferenceEquals(issue.Node, node)).Select(issue => issue.Message));
                node.ExecutionStatus = node.ExecutionError.Length > 0 ? NodeExecutionStatus.Failed : NodeExecutionStatus.Skipped;
                NodeStatusChanged?.Invoke(this, new(node));
            }
            return RejectPreflight(nodes, string.Join(Environment.NewLine, graphIssues.Select(issue => issue.DisplayText)));
        }
        token.ThrowIfCancellationRequested();
        var interactionError = WorkflowInteractionPreflight.Validate(nodes, _interactions, _documents is not null);
        if (interactionError is not null)
        {
            return RejectPreflight(nodes, interactionError);
        }
        _log.Write(LogLevel.Info, "Engine", $"Starting execution with {nodes.Count} nodes, {connections?.Count ?? 0} connections");

        var order = TopologicalSort(nodes, connections);
        if (order == null)
        {
            _log.Write(LogLevel.Error, "Engine", "Cycle detected in workflow, cannot execute");
            return RejectPreflight(nodes, "Cycle detected in workflow");
        }

        _log.Write(LogLevel.Debug, "Engine", $"Topological order computed: {order.Count} nodes");

        var flowOut = BuildFlowEdges(nodes, connections);
        var gateError = PatchGatePolicy.Validate(nodes, connections, flowOut);
        if (gateError is not null)
        {
            return RejectPreflight(nodes, gateError);
        }

        Scope root;
        try
        {
            root = Plan(order, connections ?? [], token);
        }
        catch (InvalidDataException error)
        {
            return RejectPreflight(nodes, error.Message);
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var dispatch = new Dispatch(this, options, GetInactiveEntryNodes(options.EntryActivation, connections),
            Budgets.GetValue(_patches!, static _ => new ExecutionBudget()), stop);
        try
        {
            var signal = await dispatch.RunAsync(root).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (signal == Signal.End)
            {
                SkipPending(order, CompositeSkipReason.NotReached);
            }
            return dispatch.Result(signal);
        }
        catch (WorkflowTerminatedException termination)
        {
            _log.Write(LogLevel.Warn, "Engine", $"Execution terminated: {termination.Message}");
            return ExecutionResult.Terminated(termination.Reason);
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                RecordUnreachedComposites(nodes, CompositeSkipReason.NotReached);
            }
        }
    }

    private async Task<ExecutionResult> CompletePatchesAsync(ExecutionResult result, bool ownsPatches, CancellationToken token)
    {
        if (_patches is null)
        {
            return result;
        }
        if (ownsPatches)
        {
            try
            {
                await _patches.CompleteAsync(result.Status == ExecutionStatus.Succeeded, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = ExecutionResult.Cancelled();
            }
            catch (Exception error)
            {
                result = ExecutionResult.Failed(error.Message, result.FailedNodes);
                _log.Write(LogLevel.Error, "Engine", error.Message);
            }
        }
        result.PatchChanges = _patches.Changes;
        result.PatchOutcome = _patches.Outcome;
        result.CompositeExecutions = _patches.CompositeExecutions;
        result.CompositeReportTruncated = _patches.CompositeReportTruncated;
        return result;
    }

    private async Task DisposePatchRunAsync()
    {
        if (_patches is null)
        {
            return;
        }
        try
        {
            await _patches.DisposeAsync().ConfigureAwait(false);
        }
        catch (IOException error)
        {
            _log.Write(LogLevel.Warn, "Engine", error.Message);
        }
        catch (UnauthorizedAccessException error)
        {
            _log.Write(LogLevel.Warn, "Engine", error.Message);
        }
    }

    private static ExecutionResult AggregateResults(IReadOnlyList<ExecutionResult> results)
    {
        if (results.Count == 0)
        {
            return ExecutionResult.Succeeded(0);
        }
        var status = ExecutionStatus.Succeeded;
        foreach (var result in results)
        {
            if (result.Status is ExecutionStatus.Cancelled or ExecutionStatus.Terminated)
            {
                status = result.Status;
                break;
            }
        }
        if (status == ExecutionStatus.Succeeded)
        {
            status = results.Any(result => result.Status == ExecutionStatus.Failed)
                ? ExecutionStatus.Failed
                : results.Any(result => result.Status == ExecutionStatus.PartiallySucceeded)
                    ? ExecutionStatus.PartiallySucceeded
                    : ExecutionStatus.Succeeded;
        }
        return new ExecutionResult
        {
            Status = status,
            ExecutedCount = results.Sum(result => result.ExecutedCount),
            FailedNodes = [.. results.SelectMany(result => result.FailedNodes)],
            ErrorMessage = results.Select(result => result.ErrorMessage).FirstOrDefault(message => !string.IsNullOrEmpty(message)),
            PatchChanges = [.. results.SelectMany(result => result.PatchChanges)],
            PatchOutcome = CombinePatchOutcome(results),
            CompositeExecutions = [.. results.SelectMany(result => result.CompositeExecutions)],
            CompositeReportTruncated = results.Any(result => result.CompositeReportTruncated)
        };
    }

    private static PatchRunOutcome CombinePatchOutcome(IReadOnlyList<ExecutionResult> results)
    {
        var outcomes = results.Select(result => result.PatchOutcome)
            .Where(outcome => outcome != PatchRunOutcome.None).ToArray();
        if (outcomes.Length == 0)
        {
            return PatchRunOutcome.None;
        }
        PatchRunOutcome[] priority =
        [
            PatchRunOutcome.RecoveryRequired,
            PatchRunOutcome.Conflict,
            PatchRunOutcome.RolledBack,
            PatchRunOutcome.Discarded,
            PatchRunOutcome.Applied,
            PatchRunOutcome.AlreadyApplied,
            PatchRunOutcome.Previewed,
            PatchRunOutcome.Staged,
            PatchRunOutcome.NotApplicable,
            PatchRunOutcome.NoChanges
        ];
        foreach (var candidate in priority)
        {
            if (outcomes.Contains(candidate))
            {
                return candidate;
            }
        }
        return outcomes[^1];
    }

    /// <summary>
    /// Extracts the control-flow edges whose source connector port type is flow, mapping a node instance ID to its
    /// output connector titles and target nodes.
    /// <para>提取源连接器端口类型为控制流的边，把节点实例 ID 映射到输出端口标题与目标节点。</para>
    /// </summary>
    /// <param name="nodes">Nodes used to resolve the endpoints of each connection.<para>用于解析每条连接两端的节点。</para></param>
    /// <param name="connections">Connections to filter for flow ports.<para>需要按控制流端口筛选的连接。</para></param>
    /// <returns>A mapping from source instance ID to its flow edges.<para>源实例 ID 到其控制流边的映射。</para></returns>
    private static Dictionary<string, List<(string Connector, FlowNodeViewModel Target)>> BuildFlowEdges(
        IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnection>? connections)
    {
        Dictionary<string, List<(string, FlowNodeViewModel)>> map = [];
        if (connections == null || connections.Count == 0) return map;

        var byId = nodes.ToDictionary(n => n.InstanceId);
        foreach (var conn in connections)
        {
            if (conn.SourceInstanceId == null || conn.TargetInstanceId == null) continue;
            if (!byId.TryGetValue(conn.SourceInstanceId, out var sourceNode)) continue;
            if (!byId.TryGetValue(conn.TargetInstanceId, out var targetNode)) continue;
            var sourceConnector = WorkflowGraphValidation.ResolvePort(sourceNode.Output, conn.SourcePortId, conn.SourceConnector);
            if (sourceConnector is not { PortType: NodePortType.Flow }) continue;

            if (!map.TryGetValue(sourceNode.InstanceId, out var list))
            {
                list = [];
                map[sourceNode.InstanceId] = list;
            }
            list.Add((sourceConnector.Title, targetNode));
        }
        return map;
    }

    private async Task<bool> ExecuteSingleNodeAsync(Step step, CancellationToken token, Action<double> progress,
        Func<INodeExecutionContext, Task> dispatch, ExecutionBudget budget)
    {
        var node = step.Node;
        node.ExecutionStatus = NodeExecutionStatus.Running;
        NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));

        int? compositeInvocation = null;
        string? compositeError = null;

        try
        {
            if (node is CompositeNodeViewModel composite && _patches is not null)
            {
                compositeInvocation = _patches.BeginComposite(composite);
            }
            token.ThrowIfCancellationRequested();
            budget.Charge();
            FlowInputs(step);
            var effect = WorkflowEffects.Classify(node, true);
            if (node is not CompositeNodeViewModel && effect != WorkflowEffects.Classify(node))
            {
                throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Graph_StaticSetting"));
            }
            if (_patches!.Preview && node is not CompositeNodeViewModel && !effect.CanPreview())
            {
                throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Patch_UnsupportedGraph"));
            }
            foreach (var input in node.Input)
            {
                ValidateRuntimeValue(input);
                if (input.IsRequired && input.PortType != NodePortType.Flow
                    && input.IsVisibleWhen?.Invoke(node) != false
                    && (input.Data is null || input.Data is string value && string.IsNullOrWhiteSpace(value)))
                {
                    throw new InvalidDataException(LanguageService.Instance.GetString("Node_Graph_Required", input.LocalizedTitle));
                }
            }

            var context = new ExecutionContextImpl(_log, token, progress, _patches, _package, _interactions,
                waiting =>
                {
                    node.ExecutionStatus = waiting ? NodeExecutionStatus.WaitingForInput : NodeExecutionStatus.Running;
                    NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));
                }, _resources.Push, _documents, _scriptHost);
            _log.Write(LogLevel.Info, "Engine", $"Executing node '{node.Title}' (id={node.InstanceId})");
            await node.ExecuteAsync(context).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            foreach (var output in node.Output)
            {
                ValidateRuntimeValue(output);
            }

            await dispatch(context).ConfigureAwait(false);
            node.ExecutionStatus = NodeExecutionStatus.Succeeded;
            NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));
            _log.Write(LogLevel.Debug, "Engine", $"Node '{node.InstanceId}' completed");
            return true;
        }
        catch (OperationCanceledException)
        {
            node.ExecutionStatus = NodeExecutionStatus.Cancelled;
            NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));
            throw;
        }
        catch (WorkflowTerminatedException)
        {
            compositeError = null;
            node.ExecutionStatus = NodeExecutionStatus.Succeeded;
            NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));
            throw;
        }
        catch (Exception ex)
        {
            compositeError = ex.Message;
            node.ExecutionError = ex.Message;
            _patches?.RecordFailure(ex);
            node.ExecutionStatus = NodeExecutionStatus.Failed;
            NodeStatusChanged?.Invoke(this, new NodeStatusChangedEventArgs(node));
            _log.Write(LogLevel.Error, "Engine", $"Node '{node.InstanceId}' failed: {ex.Message}");
            return false;
        }
        finally
        {
            if (compositeInvocation is { } invocation)
            {
                _patches!.EndComposite(invocation, node.ExecutionStatus, compositeError);
            }
        }
    }

    private static void ValidateRuntimeValue(NodeConnectorViewModel port)
    {
        if (port.Data is not { } value)
        {
            return;
        }

        var type = port.SemanticType;
        if (type == NodePortType.ByteValue && value is not byte[])
        {
            if (port.IsInput && !port.HasRuntimeSource && !port.IsRequired && value is string { Length: 0 })
            {
                return;
            }
            throw new InvalidDataException(LanguageService.Instance.GetString("Node_Connection_Incompatible"));
        }
    }

    private static HashSet<string> GetInactiveEntryNodes(IReadOnlyDictionary<string, bool>? entries,
        IReadOnlyList<NodeConnection>? connections)
    {
        if (entries is null || entries.Count == 0)
        {
            return [];
        }
        var outgoing = (connections ?? []).GroupBy(edge => edge.SourceInstanceId)
            .ToDictionary(group => group.Key, group => group.Select(edge => edge.TargetInstanceId).ToArray());
        HashSet<string> Reach(bool active)
        {
            HashSet<string> result = [];
            var pending = new Queue<string>(entries.Where(entry => entry.Value == active).Select(entry => entry.Key));
            while (pending.TryDequeue(out var current))
            {
                if (!result.Add(current))
                {
                    continue;
                }
                if (outgoing.TryGetValue(current, out var targets))
                {
                    foreach (var target in targets)
                    {
                        pending.Enqueue(target);
                    }
                }
            }
            return result;
        }
        var skipped = Reach(false);
        skipped.ExceptWith(Reach(true));
        return skipped;
    }

    private void RecordSkippedComposite(FlowNodeViewModel node, CompositeSkipReason reason)
    {
        if (node is CompositeNodeViewModel composite)
        {
            _patches?.RecordSkippedComposite(composite, reason);
        }
    }

    private void RecordUnreachedComposites(IReadOnlyList<FlowNodeViewModel> nodes, CompositeSkipReason reason)
    {
        foreach (var node in nodes)
        {
            if (node is CompositeNodeViewModel && node.ExecutionStatus is NodeExecutionStatus.Idle or NodeExecutionStatus.Pending)
            {
                RecordSkippedComposite(node, reason);
            }
        }
    }

    private ExecutionResult RejectPreflight(IReadOnlyList<FlowNodeViewModel> nodes, string error)
    {
        RecordUnreachedComposites(nodes, CompositeSkipReason.PreflightRejected);
        var result = ExecutionResult.Failed(error, [.. nodes.Where(node => node.ExecutionStatus == NodeExecutionStatus.Failed)
            .Select(node => node.InstanceId)]);
        result.CompositeExecutions = _patches!.CompositeExecutions;
        result.CompositeReportTruncated = _patches.CompositeReportTruncated;
        return result;
    }

    /// <summary>
    /// Finds the flow output carrying the given role, or <see langword="null"/> when the node declares none.
    /// <para>按角色查找流输出端口；节点未声明该角色时为 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="node">Node whose outputs are inspected.<para>要检查输出的节点。</para></param>
    /// <param name="role">Requested role.<para>请求的角色。</para></param>
    /// <returns>The matching output port.<para>匹配的输出端口。</para></returns>
    private static NodeConnectorViewModel? FlowOutput(FlowNodeViewModel node, NodeFlowRole role)
        => node.Output.FirstOrDefault(port => port.PortType == NodePortType.Flow && port.FlowRole == role);

    /// <summary>
    /// Requests execution stop.
    /// <para>请求停止执行。</para>
    /// </summary>
    public void Stop()
    {
        _log.Write(LogLevel.Warn, "Engine", "Stop requested");
        _cts?.Cancel();
    }

    private static void FlowInputs(Step step)
    {
        foreach (var edge in step.Inputs)
        {
            var input = edge.Input;
            var output = edge.Output;
            if (!NodeDataUtil.CanConnect(output, input))
            {
                throw new InvalidDataException(LanguageService.Instance.GetString("Node_Connection_Incompatible"));
            }
            input.IsRuntimeSensitive |= output.IsSensitive || output.IsRuntimeSensitive;
            if (input.PortType == NodePortType.Flow)
            {
                input.Data = input.HasRuntimeSource && input.Data is true || Dispatch.Enabled(edge);
            }
            else
            {
                input.Data = edge.Source.Node.ExecutionStatus == NodeExecutionStatus.Failed ? null : output.Data;
            }
            input.HasRuntimeSource = true;
        }
    }

    /// <summary>
    /// Converts the node-reported local progress into overall progress and safely raises <see cref="ProgressChanged"/>.
    /// <para>把节点上报的局部进度换算为整体进度并安全触发 <see cref="ProgressChanged"/>。</para>
    /// </summary>
    /// <param name="completedBefore">Nodes already finished before the current one.<para>当前节点之前已完成的节点数。</para></param>
    /// <param name="total">Total nodes in the run.<para>本次运行的节点总数。</para></param>
    /// <param name="localProgress">Fraction of the current node completed.<para>当前节点已完成的占比。</para></param>
    private void SafeReportProgress(int completedBefore, int total, double localProgress)
    {
        var clamped = Math.Clamp(localProgress, 0.0, 1.0);
        var overall = (completedBefore + clamped) / Math.Max(1, total);
        ProgressChanged?.Invoke(this, Math.Clamp(overall, 0.0, 1.0));
    }

    /// <summary>
    /// Kahn's topological sort of the workflow graph.
    /// <para>对工作流图做 Kahn 拓扑排序。</para>
    /// </summary>
    /// <param name="nodes">The nodes to order.<para>需要排序的节点。</para></param>
    /// <param name="connections">Edges contributing to each node's in-degree.<para>计入各节点入度的连接。</para></param>
    /// <returns>The execution order, or <c>null</c> when the graph contains a cycle.<para>执行顺序；图中存在环时为 <c>null</c>。</para></returns>
    private static List<FlowNodeViewModel>? TopologicalSort(IReadOnlyList<FlowNodeViewModel> nodes, IReadOnlyList<NodeConnection>? connections)
    {
        var inDegree = nodes.ToDictionary(n => n.InstanceId, _ => 0);
        var adj = nodes.ToDictionary(n => n.InstanceId, _ => new List<FlowNodeViewModel>());
        var byId = nodes.ToDictionary(n => n.InstanceId);

        if (connections != null)
        {
            foreach (var conn in connections)
            {
                if (conn.SourceInstanceId == null || conn.TargetInstanceId == null) continue;
                if (!byId.ContainsKey(conn.SourceInstanceId) || !byId.ContainsKey(conn.TargetInstanceId)) continue;

                adj[conn.SourceInstanceId].Add(byId[conn.TargetInstanceId]);
                inDegree[conn.TargetInstanceId]++;
            }
        }

        var queue = new Queue<FlowNodeViewModel>();
        foreach (var n in nodes)
        {
            if (inDegree[n.InstanceId] == 0) queue.Enqueue(n);
        }

        var result = new List<FlowNodeViewModel>(nodes.Count);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            result.Add(cur);
            foreach (var next in adj[cur.InstanceId])
            {
                inDegree[next.InstanceId]--;
                if (inDegree[next.InstanceId] == 0) queue.Enqueue(next);
            }
        }

        return result.Count == nodes.Count ? result : null;
    }
}

/// <summary>
/// Node connection representation (source instance+port → target instance+port).
/// <para>节点连接表示（源实例+端口 → 目标实例+端口）。</para>
/// </summary>
public sealed class NodeConnection
{
    /// <summary>
    /// Source node instance ID.
    /// <para>源节点实例 ID。</para>
    /// </summary>
    /// <value>The instance ID of the connecting source node.<para>发起连接的源节点实例 ID。</para></value>
    public required string SourceInstanceId { get; init; }

    /// <summary>
    /// Source connector title.
    /// <para>源连接器标题。</para>
    /// </summary>
    /// <value>The title of the source connector.<para>源连接器的标题。</para></value>
    public required string SourceConnector { get; init; }

    /// <summary>
    /// Stable source port identity; title resolution applies only when it is absent.
    /// <para>稳定的源端口标识；缺失时才按标题解析。</para>
    /// </summary>
    /// <value>The source port identity, or <c>null</c> when only a title is known.<para>源端口标识；仅知道标题时为 <c>null</c>。</para></value>
    public string? SourcePortId { get; init; }

    /// <summary>
    /// Target node instance ID.
    /// <para>目标节点实例 ID。</para>
    /// </summary>
    /// <value>The instance ID of the connecting target node.<para>被连接的目标节点实例 ID。</para></value>
    public required string TargetInstanceId { get; init; }

    /// <summary>
    /// Target connector title.
    /// <para>目标连接器标题。</para>
    /// </summary>
    /// <value>The title of the target connector.<para>目标连接器的标题。</para></value>
    public required string TargetConnector { get; init; }

    /// <summary>
    /// Stable target port identity; title resolution applies only when it is absent.
    /// <para>稳定的目标端口标识；缺失时才按标题解析。</para>
    /// </summary>
    /// <value>The target port identity, or <c>null</c> when only a title is known.<para>目标端口标识；仅知道标题时为 <c>null</c>。</para></value>
    public string? TargetPortId { get; init; }
}

/// <summary>
/// Execution result.
/// <para>执行结果。</para>
/// </summary>
public sealed class ExecutionResult
{
    /// <summary>
    /// Composite invocation evidence; recorded success does not imply file publication.
    /// <para>组合节点调用记录；其中记录的成功并不表示文件已经发布。</para>
    /// </summary>
    /// <value>One entry per composite invocation of the run.<para>本次运行中每次组合节点调用的一条记录。</para></value>
    public IReadOnlyList<PatchCompositeExecution> CompositeExecutions { get; internal set; } = [];

    /// <summary>
    /// Whether skipped composite rows were left out because of the report capacity.
    /// <para>是否因报告容量上限而省略了被跳过的组合记录行。</para>
    /// </summary>
    /// <value><c>true</c> when composite rows were left out.<para>存在被省略的组合记录行时为 <c>true</c>。</para></value>
    public bool CompositeReportTruncated { get; internal set; }

    /// <summary>
    /// Patch-owned file effects, including previewed or discarded changes.
    /// <para>由补丁持有的文件影响，包含仅预览或已丢弃的改动。</para>
    /// </summary>
    /// <value>The file effects attributed to the patch run.<para>归属本次补丁运行的文件影响。</para></value>
    public IReadOnlyList<PatchChange> PatchChanges { get; internal set; } = [];

    /// <summary>
    /// Publication outcome, independent of the effects made outside the patch run.
    /// <para>发布结果，与补丁运行之外的影响相互独立。</para>
    /// </summary>
    /// <value>The outcome of the publication step.<para>发布步骤的结果。</para></value>
    public PatchRunOutcome PatchOutcome { get; internal set; }
    /// <summary>
    /// Execution status.
    /// <para>执行状态。</para>
    /// </summary>
    /// <value>The terminal status of the run.<para>整次运行的最终状态。</para></value>
    public ExecutionStatus Status { get; init; }

    /// <summary>
    /// Number of executed nodes.
    /// <para>执行节点数。</para>
    /// </summary>
    /// <value>How many nodes were executed.<para>已执行的节点数量。</para></value>
    public int ExecutedCount { get; init; }

    /// <summary>
    /// List of failed node instance IDs.
    /// <para>失败节点实例 ID 列表。</para>
    /// </summary>
    /// <value>The instance IDs of the nodes that failed.<para>执行失败节点的实例 ID。</para></value>
    public IReadOnlyList<string> FailedNodes { get; init; } = [];

    /// <summary>
    /// Error message.
    /// <para>错误信息。</para>
    /// </summary>
    /// <value>The failure reason, or <c>null</c> when the run did not fail.<para>失败原因；运行未失败时为 <c>null</c>。</para></value>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Creates a succeeded result.
    /// <para>创建成功结果。</para>
    /// </summary>
    /// <param name="count">Number of nodes that were executed.<para>已执行的节点数量。</para></param>
    /// <returns>A result carrying the succeeded status and the executed count.<para>带有成功状态与已执行数量的结果。</para></returns>
    public static ExecutionResult Succeeded(int count) => new() { Status = ExecutionStatus.Succeeded, ExecutedCount = count };

    /// <summary>
    /// Creates a failed result.
    /// <para>创建失败结果。</para>
    /// </summary>
    /// <param name="error">The failure reason.<para>失败原因。</para></param>
    /// <param name="failed">Instance IDs of the nodes that failed.<para>执行失败节点的实例 ID。</para></param>
    /// <returns>A result carrying the failed status and the supplied details.<para>带有失败状态与所给详情的结果。</para></returns>
    public static ExecutionResult Failed(string error, IReadOnlyList<string>? failed = null) => new()
    {
        Status = ExecutionStatus.Failed,
        ErrorMessage = error,
        FailedNodes = failed ?? []
    };

    /// <summary>
    /// Creates a partially-succeeded result.
    /// <para>创建部分成功结果。</para>
    /// </summary>
    /// <param name="failed">Instance IDs of the nodes that failed.<para>执行失败节点的实例 ID。</para></param>
    /// <returns>A result carrying the partially-succeeded status.<para>带有部分成功状态的结果。</para></returns>
    public static ExecutionResult PartiallySucceeded(IReadOnlyList<string> failed) => new() { Status = ExecutionStatus.PartiallySucceeded, FailedNodes = failed };

    /// <summary>
    /// Creates a cancelled result.
    /// <para>创建取消结果。</para>
    /// </summary>
    /// <returns>A result carrying the cancelled status.<para>带有取消状态的结果。</para></returns>
    public static ExecutionResult Cancelled() => new() { Status = ExecutionStatus.Cancelled };

    /// <summary>
    /// Creates a terminated result.
    /// <para>创建终止结果。</para>
    /// </summary>
    /// <param name="reason">The reason reported by the Terminate node.<para>终止节点上报的原因。</para></param>
    /// <returns>A result carrying the terminated status and the reason.<para>带有终止状态与原因的结果。</para></returns>
    public static ExecutionResult Terminated(string? reason) => new()
    {
        Status = ExecutionStatus.Terminated,
        ErrorMessage = reason
    };
}

/// <summary>
/// Execution status enum.
/// <para>执行状态枚举。</para>
/// </summary>
public enum ExecutionStatus
{
    /// <summary>Not executed. <para>未执行。</para></summary>
    Idle,

    /// <summary>Succeeded. <para>成功。</para></summary>
    Succeeded,

    /// <summary>Partially succeeded. <para>部分成功。</para></summary>
    PartiallySucceeded,

    /// <summary>Failed. <para>失败。</para></summary>
    Failed,

    /// <summary>The workflow stopped because a Terminate node requested it, which is distinct from user cancellation. <para>工作流因终止节点请求而停止，与用户取消相区分。</para></summary>
    Terminated,

    /// <summary>Cancelled by the caller. <para>被调用方取消。</para></summary>
    Cancelled
}

/// <summary>
/// Node status change event args.
/// <para>节点状态变更事件参数。</para>
/// </summary>
public sealed class NodeStatusChangedEventArgs : EventArgs
{
    /// <summary>
    /// Node whose status changed.
    /// <para>状态变更的节点。</para>
    /// </summary>
    /// <value>The node the status change refers to.<para>状态变化所指的节点。</para></value>
    public FlowNodeViewModel Node { get; }

    public NodeStatusChangedEventArgs(FlowNodeViewModel node) => Node = node;
}

/// <summary>
/// Execution completed event args.
/// <para>执行完成事件参数。</para>
/// </summary>
public sealed class ExecutionCompletedEventArgs : EventArgs
{
    /// <summary>
    /// Execution result.
    /// <para>执行结果。</para>
    /// </summary>
    /// <value>The result of the completed run.<para>已完成运行的结果。</para></value>
    public ExecutionResult Result { get; }

    public ExecutionCompletedEventArgs(ExecutionResult result) => Result = result;
}

internal sealed class ExecutionContextImpl : INodeExecutionContext
{
    private readonly Action<IAsyncDisposable>? _registerResource;
    private readonly Action<bool>? _userWait;
    private readonly IUnifiedLog _log;
    private readonly CancellationToken _token;
    private readonly Action<double> _progress;

    public ExecutionContextImpl(IUnifiedLog log, CancellationToken token, Action<double> progress, PatchRun? patches = null,
        VisualPluginPackage? package = null, IWorkflowInteractionService? interactions = null, Action<bool>? userWait = null,
        Action<IAsyncDisposable>? registerResource = null,
        IWorkflowDocuments? documents = null,
        IScriptHost? scriptHost = null)
    {
        _log = log;
        _token = token;
        _progress = progress;
        Patches = patches;
        Package = package;
        Interactions = interactions ?? UnsupportedWorkflowInteractionService.Instance;
        _userWait = userWait;
        _registerResource = registerResource;
        Documents = documents;
        ScriptHost = scriptHost;
    }

    public IUnifiedLog Log => _log;
    public IWorkflowDocuments? Documents { get; }
    public IScriptHost? ScriptHost { get; }
    public CancellationToken CancellationToken => _token;
    public PatchRun? Patches { get; }
    public VisualPluginPackage? Package { get; }
    public IWorkflowInteractionService Interactions { get; }

    public void RegisterResource(IAsyncDisposable resource)
    {
        ArgumentNullException.ThrowIfNull(resource);
        if (_registerResource is null)
        {
            throw new NotSupportedException("The execution context does not own runtime resources.");
        }
        _registerResource(resource);
    }

    public IDisposable BeginUserInteractionWait()
    {
        _userWait?.Invoke(true);
        return new InteractionWaitScope(() => _userWait?.Invoke(false));
    }

    public void ReportProgress(double progress)
    {
        if (progress < 0) progress = 0;
        else if (progress > 1) progress = 1;
        _progress?.Invoke(progress);
    }
}