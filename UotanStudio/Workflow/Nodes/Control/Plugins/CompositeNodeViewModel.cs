using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Projects;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Node that executes a portable visual-plugin graph.<para>执行可携带可视化插件图的节点。</para></summary>
public sealed class CompositeNodeViewModel : FlowNodeViewModel
{
    private static readonly AsyncLocal<IReadOnlyList<string>?> InvocationChain = new();
    private readonly VisualPluginPackage _package;
    private readonly Func<IReadOnlyList<string>>? _validateExecution;

    internal VisualPluginPackage Package => _package;

    internal bool IsReadOnlyOperation { get; set; }

    internal string? GetExecutionError() => _validateExecution?.Invoke() is { Count: > 0 } errors
        ? string.Join(Environment.NewLine, errors) : null;

    /// <summary>Creates the public node surface declared by the package.<para>按软件包声明创建对外节点表面。</para></summary>
    /// <param name="package">Package declaring the node name, ports and identity.<para>声明节点名称、端口与身份的软件包。</para></param>
    /// <param name="validateExecution">Optional hook that returns validation errors before execution.<para>可选回调，在执行前返回校验错误。</para></param>
    public CompositeNodeViewModel(VisualPluginPackage package, Func<IReadOnlyList<string>>? validateExecution = null)
        : base(package.Manifest.Name, NodeCategory.Plugin)
    {
        _package = package ?? throw new ArgumentNullException(nameof(package));
        _validateExecution = validateExecution;
        TypeKey = package.NodeTypeKey;
        AddPorts(Input, package.Inputs, true);
        AddPorts(Output, package.Outputs, false);
    }

    /// <summary>Installed package identity.<para>已安装软件包标识。</para></summary>
    /// <value>The id from the installed package manifest.<para>来自已安装软件包清单的标识。</para></value>
    public string PluginId => _package.Manifest.Id;

    /// <summary>Installed package version.<para>已安装软件包版本。</para></summary>
    /// <value>The version from the installed package manifest.<para>来自已安装软件包清单的版本。</para></value>
    public string PluginVersion => _package.Manifest.Version;

    /// <summary>Executes the wrapped graph after rejecting recursive or excessively nested invocation.<para>拒绝递归或过深嵌套调用后执行所封装的图。</para></summary>
    /// <param name="context">Context supplying logging, cancellation, patches and interactions.<para>提供日志、取消、补丁与交互的上下文。</para></param>
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        foreach (var output in Output)
        {
            output.Data = output.PortType == NodePortType.Flow ? false : null;
        }
        var ancestors = InvocationChain.Value ?? [];
        if (ancestors.Contains(PluginId, StringComparer.OrdinalIgnoreCase) || ancestors.Count >= 32)
        {
            throw new InvalidOperationException($"Recursive or excessively nested composite invocation: {PluginId}.");
        }
        InvocationChain.Value = [.. ancestors, PluginId];
        try
        {
            await ExecuteCoreAsync(context).ConfigureAwait(false);
        }
        finally
        {
            InvocationChain.Value = ancestors;
        }
    }

    private async Task ExecuteCoreAsync(INodeExecutionContext context)
    {
        if (_package.Assets.Count > 0 && _package.BundlePath is null)
        {
            if (!NodeFactoryRegistrar.TryGetVisualPluginPackage(TypeKey, out var installed)
                || installed.Manifest.Version != PluginVersion || installed.BundlePath is null
                || _package.Assets.Count != installed.Assets.Count
                || _package.Assets.Any(asset => !installed.Assets.Any(candidate => candidate.Id == asset.Id
                    && candidate.Length == asset.Length && candidate.Sha256.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))))
            {
                throw new InvalidOperationException($"Composite '{PluginId}' requires its exact installed resource bundle version {PluginVersion}.");
            }

            _package.BundlePath = installed.BundlePath;
            _package.BundleRoot = installed.BundleRoot;
        }
        if (GetExecutionError() is { } error)
        {
            throw new InvalidOperationException(error);
        }
        context.CancellationToken.ThrowIfCancellationRequested();
        var runtime = WorkflowRuntimeBuilder.Build(_package.Graph);
        if (runtime.Errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, runtime.Errors));
        }

        var entries = ApplyPublicInputs(runtime.NodesBySerializedId);
        var outputs = BindPublicOutputs(runtime.NodesBySerializedId);
        var engine = new NodeExecutionEngine(context.Log);
        using var userWait = new ChildInteractionWait(engine, context);
        if (IsReadOnlyOperation)
        {
            foreach (var node in runtime.Nodes)
            {
                if (node is CompositeNodeViewModel nested)
                {
                    nested.IsReadOnlyOperation = true;
                }
                else if (!CompositeOperation.IsReadOnlyNode(node.TypeKey))
                {
                    throw new InvalidOperationException($"Unsupported node in a read-only operation: {node.TypeKey}.");
                }
            }
        }
        else
        {
            engine.ProgressChanged += (_, progress) => context.ReportProgress(progress);
        }
        var result = await engine.ExecuteAsync(runtime.Nodes, runtime.Connections,
            context.CancellationToken, new NodeExecutionOptions
            {
                SharedPatches = context.Patches,
                Documents = context.Documents,
                Package = _package,
                Interactions = context.Interactions,
                EntryActivation = entries
            }).ConfigureAwait(false);
        if (result.Status == Workflow.Execution.ExecutionStatus.Cancelled)
        {
            throw new OperationCanceledException(context.CancellationToken);
        }
        if (result.Status != Workflow.Execution.ExecutionStatus.Succeeded)
        {
            throw new InvalidOperationException(result.ErrorMessage ?? $"Composite workflow ended with {result.Status}.");
        }
        foreach (var output in outputs)
        {
            output.Publish();
        }
    }

    private Dictionary<string, bool> ApplyPublicInputs(IReadOnlyDictionary<string, FlowNodeViewModel> nodes)
    {
        Dictionary<string, bool> entries = new(StringComparer.Ordinal);
        Dictionary<NodeConnectorViewModel, (NodeConnectorViewModel Source, string NodeId, object? Value)> bindings = [];
        foreach (var definition in _package.Inputs)
        {
            var source = Input.Single(port => port.StableId == definition.Id);
            var value = source.HasRuntimeSource ? source.Data : source.Data ?? source.InitialValue;
            if (definition.Required && (value is null || value is string text && string.IsNullOrWhiteSpace(text)))
            {
                throw new InvalidOperationException($"Composite input '{definition.Name}' is required.");
            }
            foreach (var binding in definition.GetBindings())
            {
                if (!nodes.TryGetValue(binding.NodeInstanceId, out var node)
                    || node.Input.FirstOrDefault(port => port.StableId == binding.PortId) is not { } target
                    || NodeEndpointPolicy.IsStaticSetting(target)
                    || !bindings.TryAdd(target, (source, binding.NodeInstanceId, value)))
                {
                    throw new InvalidOperationException($"Composite input '{definition.Id}' has a missing, static or duplicate internal binding.");
                }
            }
        }

        foreach (var (target, input) in bindings.OrderByDescending(pair => pair.Key.IsConfiguration))
        {
            var (source, id, value) = input;
            if (source.SemanticType != target.SemanticType)
            {
                throw new InvalidOperationException($"Composite input '{source.StableId}' has an incompatible internal binding.");
            }
            if (source.PortType == NodePortType.Flow)
            {
                target.InitialValue = value is true;
                entries[id] = value is true || entries.GetValueOrDefault(id);
                continue;
            }
            target.InitialValue = value;
            target.IsSensitive |= source.IsSensitive || source.IsRuntimeSensitive;
        }
        return entries;
    }

    /// <summary>One parent wait spans all concurrently waiting children in this invocation.<para>单次父级等待覆盖本次调用中所有并发等待的子节点。</para></summary>
    private sealed class ChildInteractionWait : IDisposable
    {
        private readonly NodeExecutionEngine _engine;
        private readonly INodeExecutionContext _context;
        private readonly Lock _gate = new();
        private readonly HashSet<FlowNodeViewModel> _waiting = [];
        private IDisposable? _scope;
        private bool _disposed;

        public ChildInteractionWait(NodeExecutionEngine engine, INodeExecutionContext context)
        {
            _engine = engine;
            _context = context;
            engine.NodeStatusChanged += OnStatusChanged;
        }

        private void OnStatusChanged(object? sender, NodeStatusChangedEventArgs args)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                if (args.Node.ExecutionStatus == NodeExecutionStatus.WaitingForInput)
                {
                    if (_waiting.Add(args.Node) && _waiting.Count == 1)
                    {
                        _scope = _context.BeginUserInteractionWait();
                    }
                }
                else if (_waiting.Remove(args.Node) && _waiting.Count == 0)
                {
                    var scope = _scope;
                    _scope = null;
                    scope?.Dispose();
                }
            }
        }

        public void Dispose()
        {
            _engine.NodeStatusChanged -= OnStatusChanged;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                _waiting.Clear();
                var scope = _scope;
                _scope = null;
                scope?.Dispose();
            }
        }
    }

    private List<OutputBinding> BindPublicOutputs(IReadOnlyDictionary<string, FlowNodeViewModel> nodes)
    {
        List<OutputBinding> outputs = [];
        foreach (var definition in _package.Outputs)
        {
            var target = Output.Single(port => port.StableId == definition.Id);
            if (!nodes.TryGetValue(definition.NodeInstanceId, out var node)
                || node.Output.FirstOrDefault(port => port.StableId == definition.PortId) is not { } source
                || source.SemanticType != target.SemanticType)
            {
                throw new InvalidOperationException($"Composite output '{definition.Id}' has a missing or incompatible internal binding.");
            }
            outputs.Add(new OutputBinding(node, source, target));
        }
        return outputs;
    }

    private readonly record struct OutputBinding(FlowNodeViewModel Node, NodeConnectorViewModel Source, NodeConnectorViewModel Target)
    {
        internal void Publish()
        {
            if (Node.ExecutionStatus != NodeExecutionStatus.Succeeded)
            {
                return;
            }
            Target.IsRuntimeSensitive |= Source.IsSensitive || Source.IsRuntimeSensitive;
            Target.Data = Source.PortType == NodePortType.Flow ? Source.Data ?? true : Source.Data;
        }
    }

    private static void AddPorts(ICollection<NodeConnectorViewModel> destination,
        IEnumerable<VisualPluginPortDefinition> definitions, bool input)
    {
        foreach (var definition in definitions)
        {
            if (!Enum.TryParse<NodePortType>(definition.PortType, true, out var type) || !Enum.IsDefined(type))
            {
                throw new InvalidDataException($"Unknown composite port type '{definition.PortType}'.");
            }
            var presentation = NodePortSemantics.PresentationType(type);
            destination.Add(new NodeConnectorViewModel
            {
                PortId = definition.Id,
                Title = definition.Id,
                DisplayName = definition.Name,
                IsInput = input,
                PortType = presentation,
                SemanticTypeOverride = type,
                IsDirectoryPath = type == NodePortType.DirectoryPath,
                IsRequired = definition.Required,
                IsSensitive = definition.IsSensitive,
                MaxConnections = input ? 1 : 0,
                InitialValue = input && type != NodePortType.Flow && definition.DefaultValue is not null
                    ? WorkflowReconstruction.ConvertInputValue(presentation, definition.DefaultValue)
                    : null
            });
        }
    }
}