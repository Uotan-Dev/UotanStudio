using System.Globalization;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Composable on-screen workflow surfaces: display panels with custom buttons, modal dialogs, alerts and progress displays.
/// <para>可组合的工作流屏幕界面：带自定义按钮的显示面板、模态对话框、警告与进度显示。</para>
/// </summary>
public sealed class InteractionNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Type keys of all interaction nodes, ordered like the interaction node registry.
    /// <para>全部交互节点的类型键，顺序与交互节点注册表一致。</para>
    /// </summary>
    /// <value>The read-only ordered type keys. <para>只读有序类型键列表。</para></value>
    public static IReadOnlyList<string> TypeKeys => InteractionNodeRegistry.TypeKeys;

    private InteractionNodeViewModel(string typeKey) : base(typeKey, NodeCategory.Output)
    {
        TypeKey = typeKey;
    }

    /// <summary>
    /// Creates an interaction node by type key; the port layout comes from the node descriptor.
    /// <para>按类型键创建交互节点，端口布局来自节点描述符。</para>
    /// </summary>
    /// <param name="typeKey">The interaction node type key. <para>交互节点类型键。</para></param>
    /// <returns>The interaction node with its ports configured. <para>配置好端口的交互节点。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the type key is not a registered interaction node.
    /// <para>类型键不是已注册的交互节点时抛出。</para></exception>
    public static InteractionNodeViewModel Create(string typeKey)
    {
        if (!InteractionNodeRegistry.TryGet(typeKey, out var descriptor))
        {
            throw new ArgumentOutOfRangeException(nameof(typeKey));
        }
        var node = new InteractionNodeViewModel(typeKey);
        descriptor.DeclarePorts(node);
        return node;
    }

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        foreach (var output in Output)
        {
            output.Data = output.PortType == NodePortType.Flow ? false : null;
        }
        if (!InteractionNodeRegistry.TryGet(TypeKey, out var descriptor))
        {
            throw new InvalidDataException("Unknown interaction node.");
        }
        await descriptor.Execute(this, context).ConfigureAwait(false);
        if (Output.FirstOrDefault(port => port.PortType == NodePortType.Flow && port.Title == "Completed") is { } completed)
        {
            completed.Data = true;
        }
    }

    internal string Text(string title) => Convert.ToString(ReadInput(title), CultureInfo.InvariantCulture) ?? string.Empty;

    internal bool Bool(string title, bool fallback = false) => NodeDataUtil.ToBool(ReadInput(title), fallback);

    internal T Require<T>(string title, string message) where T : class =>
        ReadInput(title) as T ?? throw new InvalidDataException(message);

    internal void In(NodeInputDeclaration declaration)
    {
        Input.Add(new NodeConnectorViewModel
        {
            Title = declaration.Title,
            PortId = "input." + declaration.Title.Replace(' ', '-').ToLowerInvariant(),
            PortType = declaration.PortType,
            IsInput = true,
            IsRequired = declaration.Required,
            InitialValue = declaration.InitialValue,
            MaxConnections = 1,
            IsMultiline = declaration.Multiline,
            IsConfiguration = declaration.IsConfiguration,
            Choices = declaration.Choices?.Select(item => new NodePortChoice(item)).ToArray() ?? [],
            HintResourceKey = declaration.HintResourceKey,
            IsVisibleWhen = declaration.VisibleWhen ?? (declaration.Rule is { } rule ? rule.IsSatisfiedBy : null)
        });
    }

    internal void Out(string title, NodePortType type, NodeFlowRole role = NodeFlowRole.None)
    {
        Output.Add(new NodeConnectorViewModel
        {
            Title = title,
            PortId = "output." + title.ToLowerInvariant(),
            PortType = type,
            FlowRole = role
        });
    }

    internal static string? GetGraphError(InteractionNodeViewModel node) => InteractionNodeRegistry.GetGraphError(node);
}