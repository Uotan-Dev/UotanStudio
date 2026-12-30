namespace UotanStudio.Workflow.Nodes;

internal static class NodeEndpointPolicy
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> ScalarDataInputs =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            ["Flow.Condition.Branch"] = Titles("Condition"),
            ["Flow.Condition.Compare"] = Titles("Left", "Right"),
            ["Flow.Condition.Boolean"] = Titles("Left", "Right"),
            ["Flow.Condition.Switch"] = Titles("Value"),
            ["Flow.Collection.Loop"] = Titles("Count"),
            ["Flow.Loop.While"] = Titles("Value"),
            ["Flow.Loop.DoWhile"] = Titles("Value"),
            ["Data.Value.Encode"] = Titles("Text"),
            ["Flow.Applicability.Gate"] = Titles("Compatible", "Original State Matches", "Desired State Matches"),
            ["File.Text.Publish"] = Titles("Text"),
            ["Image.Edit.CollectText"] = Titles("Text"),
            ["Image.Text"] = Titles("Text"),
            ["Validation.Data.Hash"] = Titles("Text"),
            ["Workspace.Document.ReplaceText"] = Titles("Text"),
            ["Workspace.Text.Stage"] = Titles("Text"),
            ["UI.Panel.Text"] = Titles("Value"),
            ["UI.Panel.Progress"] = Titles("Message", "Progress"),
            ["UI.Panel.Button"] = Titles("Enabled"),
            ["UI.Panel.Show"] = Titles("Timeout Seconds"),
            ["UI.Dialog"] = Titles("Message", "Timeout Seconds"),
            ["UI.Alert"] = Titles("Message"),
            ["UI.Progress.Open"] = Titles("Message", "Progress"),
            ["UI.Progress.Update"] = Titles("Message", "Progress"),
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
        => UotanStudio.Workflow.Execution.WorkflowEffects.IsSelector(port)
            || port.IsConfiguration && port.OwnerNode is InteractionNodeViewModel
            || (port.OwnerNode?.TypeKey, port.Title) is
                ("Flow.Condition.Switch", "Cases")
                or ("Flow.Condition.Compare" or "Flow.Condition.Boolean", "Operator")
                or ("Flow.Loop.While" or "Flow.Loop.DoWhile", "Condition");

    private static IReadOnlySet<string> Titles(params string[] titles)
        => new HashSet<string>(titles, StringComparer.Ordinal);
}