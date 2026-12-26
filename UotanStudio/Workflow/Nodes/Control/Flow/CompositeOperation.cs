using System.Runtime.CompilerServices;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Resolves installed read-only operations for list maps and loop predicates.
/// <para>为列表映射和循环条件解析已安装的只读复合操作。</para></summary>
internal static class CompositeOperation
{
    private static readonly ConditionalWeakTable<NodeConnectorViewModel, Selector> Selectors = new();

    static CompositeOperation()
    {
        NodeFactoryRegistrar.DescriptorsChanged += (_, _) =>
        {
            IReadOnlyList<NodePortChoice>? conditions = null;
            IReadOnlyList<NodePortChoice>? maps = null;
            foreach (var (port, selector) in Selectors)
            {
                port.Choices = selector.Condition ? (conditions ??= Choices(true)) : (maps ??= Choices(false));
            }
        };
    }

    private sealed record Selector(bool Condition);

    internal static NodeConnectorViewModel CreateSelector(string title, bool condition)
    {
        var port = new NodeConnectorViewModel
        {
            Title = title,
            DisplayResourceKey = condition ? "Node_Conn_LoopCondition" : "Node_Conn_MapOperation",
            PortType = NodePortType.Text,
            IsConfiguration = true,
            IsRequired = true
        };
        Selectors.Add(port, new Selector(condition));
        port.Choices = Choices(condition);
        return port;
    }

    private static IReadOnlyList<NodePortChoice> Choices(bool condition)
    {
        List<NodePortChoice> choices = [];
        foreach (var descriptor in NodeFactoryRegistrar.Descriptors)
        {
            if (!NodeFactoryRegistrar.BuiltInTypeKeys.Contains(descriptor.TypeKey)
                && Find(descriptor.TypeKey, condition) is { } package)
            {
                choices.Add(new NodePortChoice(package.NodeTypeKey, displayLabel: package.Manifest.Name));
            }
        }
        return choices.Count == 0 ? [new NodePortChoice("NoComposite")] : choices;
    }

    internal static string? GetError(FlowNodeViewModel node, bool condition, bool validateExecution = false)
    {
        if (Selected(node, condition) is not { } package)
        {
            return Error(condition);
        }
        return validateExecution ? new Operation(package, condition).GetExecutionError() : null;
    }

    private static string Error(bool condition) =>
        LanguageService.Instance.GetString(condition ? "Node_Error_LoopCondition" : "Node_Error_MapOperation");

    internal static Operation Resolve(FlowNodeViewModel node, bool condition) =>
        new(Selected(node, condition) ?? throw new InvalidOperationException(Error(condition)), condition);

    internal static Task<object?> InvokeAsync(FlowNodeViewModel node, bool condition, object? value,
        INodeExecutionContext context) => Resolve(node, condition).InvokeAsync(node, value, context);

    private static VisualPluginPackage? Selected(FlowNodeViewModel node, bool condition)
    {
        var selector = node.Input.FirstOrDefault(port => port.Title == (condition ? "Condition" : "Operation"));
        return selector is { HasRuntimeSource: false, HasConnectedSource: false, InitialValue: string key }
            ? Find(key, condition) : null;
    }

    private static VisualPluginPackage? Find(string key, bool condition)
    {
        if (!NodeFactoryRegistrar.TryGetVisualPluginPackage(key, out var package) || package.NodeTypeKey != key
            || !NodeTypeRegistry.Contains(key) || !IsSafe(package)
            || SingleDataType(package.Inputs) is not { } input || SingleDataType(package.Outputs) is not { } output
            || condition && (input != NodePortType.Number || output != NodePortType.Boolean))
        {
            return null;
        }
        return package;
    }

    private static NodePortType? SingleDataType(IEnumerable<VisualPluginPortDefinition> ports)
    {
        NodePortType? result = null;
        foreach (var port in ports)
        {
            if (!Enum.TryParse<NodePortType>(port.PortType, true, out var type))
            {
                return null;
            }
            if (type == NodePortType.Flow)
            {
                continue;
            }
            if (result is not null || NodePortSemantics.PresentationType(type) is not (NodePortType.Any
                or NodePortType.Text or NodePortType.Number or NodePortType.Boolean or NodePortType.Data
                or NodePortType.Record or NodePortType.List or NodePortType.Path or NodePortType.Artifact))
            {
                return null;
            }
            result = type;
        }
        return result;
    }

    private static bool IsSafe(VisualPluginPackage root)
    {
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = VisualPluginValidation.MaximumNodeCount;
        return Visit(root);

        bool Visit(VisualPluginPackage package)
        {
            if (package.Kind != VisualPluginKind.CompositeNode || package.Graph.Nodes.Count == 0
                || visiting.Count >= 32 || !visiting.Add(package.NodeTypeKey)
                || package.Manifest.Capabilities.Any(name => !Enum.TryParse<NodeCapability>(name, true, out var flags)
                    || (flags & ~(NodeCapability.ControlFlow | NodeCapability.PatchSafe)) != 0))
            {
                return false;
            }
            foreach (var node in package.Graph.Nodes)
            {
                if (--remaining < 0)
                {
                    return false;
                }
                if (node.CompositePackage is { } embedded)
                {
                    if (embedded.NodeTypeKey != node.TypeKey || !Visit(embedded))
                    {
                        return false;
                    }
                }
                else if (!IsReadOnlyNode(node.TypeKey)
                    && (!NodeFactoryRegistrar.TryGetVisualPluginPackage(node.TypeKey, out var nested) || !Visit(nested)))
                {
                    return false;
                }
            }
            visiting.Remove(package.NodeTypeKey);
            return true;
        }
    }

    internal static bool IsReadOnlyNode(string key) => key is
        "Data.Value.Encode" or "Data.Value.Convert" or "Data.List.FromText" or "Data.List.ElementAt" or "Data.List.Count"
        or "Validation.Data.Hash" or "Flow.Condition.Compare" or "Flow.Condition.Boolean"
        or "Flow.Condition.Branch" or "Flow.Condition.Switch" or "Flow.Start" or "Flow.End";

    internal sealed class Operation(VisualPluginPackage package, bool condition)
    {
        internal string? GetExecutionError() => Create().GetExecutionError();

        private CompositeNodeViewModel Create()
        {
            if (NodeTypeRegistry.Create(package.NodeTypeKey) is not CompositeNodeViewModel composite
                || !ReferenceEquals(composite.Package, package))
            {
                throw new InvalidOperationException(Error(condition));
            }
            return composite;
        }

        internal async Task<object?> InvokeAsync(FlowNodeViewModel node, object? value, INodeExecutionContext context)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            if (value is IDisposable || value is IAsyncDisposable and not StreamArtifact)
            {
                throw new InvalidOperationException(Error(condition));
            }
            var composite = Create();
            composite.IsReadOnlyOperation = true;
            var input = composite.Input.Single(port => port.PortType != NodePortType.Flow);
            var output = composite.Output.Single(port => port.PortType != NodePortType.Flow);
            input.HasRuntimeSource = true;
            input.Data = value;
            input.IsRuntimeSensitive = node.Input.Any(port => port.IsSensitive || port.IsRuntimeSensitive);
            foreach (var flow in composite.Input.Where(port => port.PortType == NodePortType.Flow))
            {
                flow.Data = true;
            }

            await composite.ExecuteAsync(context).ConfigureAwait(false);
            context.CancellationToken.ThrowIfCancellationRequested();
            if (output.Data is IDisposable or IAsyncDisposable || !condition && output.Data is null)
            {
                throw new InvalidOperationException(Error(condition));
            }
            if (input.IsSensitive || input.IsRuntimeSensitive || output.IsSensitive || output.IsRuntimeSensitive)
            {
                foreach (var target in node.Output)
                {
                    target.IsRuntimeSensitive = true;
                }
            }
            return output.Data;
        }
    }
}