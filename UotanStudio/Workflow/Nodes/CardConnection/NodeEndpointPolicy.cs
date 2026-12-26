namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Decides which input endpoints a node card exposes on the canvas. Flow ports always stay visible, configuration
/// ports stay hidden, resource-shaped and interaction component ports stay visible, and scalar (text, number, boolean) ports
/// stay hidden as property fields unless the node declares them as genuine upstream data inputs.
/// <para>决定节点卡片在画布上暴露哪些输入端点。流程端口始终显示，配置端口保持隐藏，资源形态与交互组件端口保持显示，
/// 文本、数值、布尔标量端口默认作为属性字段隐藏，只有节点声明为真实上游数据输入时才保留。</para>
/// </summary>
internal static class NodeEndpointPolicy
{
    /// <summary>
    /// Scalar ports that carry upstream data rather than node configuration. Each entry is keyed by the stable node type
    /// key and lists the input titles that stay on the canvas; the table is data-driven so the hidden defaults cannot
    /// drift per node. Operation, mode, target, protocol, encoding, algorithm, switch and path-selector scalars are
    /// deliberately absent and remain editable from the properties panel and readable by execution.
    /// <para>承载上游数据而非节点配置的标量端口。每项以稳定节点类型键为键，列出保留在画布上的输入标题；该表是数据驱动的，
    /// 因此隐藏规则不会按节点发生漂移。操作、模式、目标、协议、编码、算法、开关与路径选择符类标量刻意不列入白名单，
    /// 它们仍在属性面板可编辑，并由执行逻辑照常读取。</para>
    /// </summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ScalarDataInputs =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Flow.Condition.Branch"] = Titles("Condition"),
            ["Flow.Condition.Compare"] = Titles("Left", "Right"),
            ["Flow.Condition.Boolean"] = Titles("Left", "Right"),
            ["Flow.Condition.Switch"] = Titles("Value"),
            ["Flow.Collection.Loop"] = Titles("Count"),
            ["Data.Value.Encode"] = Titles("Text"),
            ["Flow.Applicability.Gate"] = Titles("Compatible", "Original State Matches", "Desired State Matches"),
            ["File.Text.Publish"] = Titles("Text"),
            ["Image.Edit.CollectText"] = Titles("Text"),
            ["Image.Text"] = Titles("Text"),
            ["Validation.Data.Hash"] = Titles("Text"),
            ["Workspace.Document.ReplaceText"] = Titles("Text"),
            ["Workspace.Text.Stage"] = Titles("Text"),
            ["Feedback.Progress.Report"] = Titles("Progress", "Status"),
        };

    /// <summary>
    /// Determines whether an input port is eligible for canvas presentation. The caller still applies the port's
    /// <see cref="NodeConnectorViewModel.IsVisibleWhen"/> predicate. A port declared as configuration stays hidden even
    /// when connected; every other port the policy hides by default becomes visible again once a connection feeds it,
    /// so existing graphs keep their wires attached. The input collection itself is never modified.
    /// <para>判断输入端口是否适合在画布上呈现。调用方仍会施加端口的
    /// <see cref="NodeConnectorViewModel.IsVisibleWhen"/> 谓词。声明为配置的端口即使已连接也保持隐藏；其他被策略默认隐藏的端口
    /// 在已有连接输入后重新显示，使既有工作流图仍能看到连接线。输入集合本身从不被修改。</para>
    /// </summary>
    /// <param name="node">The node that owns the port.<para>拥有该端口的节点。</para></param>
    /// <param name="port">The input port under evaluation.<para>参与判定的输入端口。</para></param>
    /// <returns><see langword="true"/> when the port may be shown on the canvas.<para>端口可以显示在画布上时为 <see langword="true"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> or <paramref name="port"/> is <see langword="null"/>.
    /// <para><paramref name="node"/> 或 <paramref name="port"/> 为 <see langword="null"/>。</para></exception>
    internal static bool IsVisibleOnCanvas(FlowNodeViewModel node, NodeConnectorViewModel port)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(port);

        if (port.PortType == NodePortType.Flow)
        {
            return true;
        }

        if (port.IsConfiguration)
        {
            return false;
        }

        if (port.HasConnectedSource)
        {
            return true;
        }

        if (port.PortType is NodePortType.Text or NodePortType.Number or NodePortType.Boolean)
        {
            return ScalarDataInputs.TryGetValue(node.TypeKey, out var titles) && titles.Contains(port.Title);
        }

        return true;
    }

    internal static bool IsStaticSetting(NodeConnectorViewModel port)
        => UotanStudio.Workflow.Execution.WorkflowEffects.IsSelector(port) || (port.OwnerNode?.TypeKey, port.Title) is
            ("Flow.Condition.Switch", "Cases")
            or ("Flow.Condition.Compare" or "Flow.Condition.Boolean", "Operator")
            or ("Flow.Loop.While" or "Flow.Loop.DoWhile", "Condition")
            or ("Data.List.Map", "Operation");

    private static IReadOnlySet<string> Titles(params string[] titles)
        => new HashSet<string>(titles, StringComparer.Ordinal);
}