using System.Diagnostics;
using UotanStudio.Services;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Declarative port table for the patch node family: each TypeKey's port set, defaults and panel rules are defined
/// exactly once here.
/// <para>Patch 节点家族的声明式端口表：每个 TypeKey 的端口集合、默认值与面板规则在此唯一定义。</para>
/// </summary>
internal static partial class PatchNodePorts
{
    private static readonly NodeInputDeclaration CheckOldValue =
        new("Check Old Value", NodePortType.Boolean, false);

    private static readonly NodeInputDeclaration ExpectedOldValue =
        new("Expected Old Value", NodePortType.Text, string.Empty) { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedUid =
        new("Expected UID", NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedGid =
        new("Expected GID", NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedMode =
        new("Expected Mode", NodePortType.Text, "0644") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private const string UidTitle = "UID";

    private const string GidTitle = "GID";

    private const string ModeTitle = "Mode";

    private static readonly NodeInputDeclaration TextEncoding =
        new("Encoding", NodePortType.Text, "utf8") { Choices = PatchCommonPorts.TextEncodings };

    private static readonly NodeInputDeclaration ExpectedMatches =
        new("Expected Matches", NodePortType.Number, 1d);

    private static readonly NodeOutputDeclaration ExistsOutput = new("Exists", NodePortType.Boolean);

    private static readonly NodeOutputDeclaration TextOutput = new("Text", NodePortType.Text);
    private static readonly NodeOutputDeclaration EncodingOutput = new("Encoding", NodePortType.Text);
    private static readonly NodeOutputDeclaration HashOutput = new("Hash", NodePortType.Text);
    private static readonly NodeOutputDeclaration DataOutput = new("Data", NodePortType.Data);
    private static readonly NodeOutputDeclaration ChangedOutput = new("Changed", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration ResultCount = new("Count", NodePortType.Number);

    private static readonly NodeOutputDeclaration UidOutput = new("UID", NodePortType.Text);
    private static readonly NodeOutputDeclaration GidOutput = new("GID", NodePortType.Text);
    private static readonly NodeOutputDeclaration ModeOutput = new("Mode", NodePortType.Text);
    private static readonly NodeOutputDeclaration QueryValueOutput = new("Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration QueryValuesOutput = new("Values", NodePortType.Any);

    private static readonly NodeOutputDeclaration JsonValueOutput = new("JSON Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration ContextOutput = new("Context", NodePortType.Text);

    private static NodeOutputDeclaration[] ResultOutputs() => [TextOutput, ResultCount, ChangedOutput];
    private static NodeOutputDeclaration[] QueryOutputs() => [QueryValueOutput, QueryValuesOutput, ResultCount];

    private static NodeInputDeclaration RequiredPath(string? hint = null) => PatchCommonPorts.Path(hint);

    private static NodeInputDeclaration MultilineText(string? hint = null) => PatchCommonPorts.MultilineText(hint);

    private static NodeInputDeclaration UidInput() => new(UidTitle, NodePortType.Text, "0");

    private static NodeInputDeclaration GidInput() => new(GidTitle, NodePortType.Text, "0");

    private static NodeInputDeclaration ModeInput() => new(ModeTitle, NodePortType.Text, "0644");

    private static readonly IReadOnlyDictionary<string, NodePortSet> Sets;

    static PatchNodePorts()
    {
        var sets = new Dictionary<string, NodePortSet>(StringComparer.Ordinal);
        AddImagePorts(sets);
        AddWorkspacePorts(sets);
        sets.Add("Flow.Applicability.Gate", Applicability(gate: true));
        Sets = sets;
    }

    internal static bool TryGetSet(string typeKey, out NodePortSet set) => Sets.TryGetValue(typeKey, out set!);

    /// <summary>
    /// Attaches the declared panel flags (required, advanced, configuration semantics, visibility) to the node ports.
    /// Flags are applied only at the registrar Prepare boundary; directly constructed nodes stay bare.
    /// <para>把声明表中的面板旗标（必填、高级、配置语义、可见性）附加到节点端口。旗标只由注册表 Prepare 边界应用，直接构造的节点保持裸端口。</para>
    /// </summary>
    internal static void ApplyPanelFlags(FlowNodeViewModel node)
    {
        if (!Sets.TryGetValue(node.TypeKey, out var set))
        {
            return;
        }
        foreach (var declaration in set.Inputs)
        {
            if (node.Input.FirstOrDefault(port => port.Title == declaration.Title) is not { } port)
            {
                Debug.Fail($"Declared port '{declaration.Title}' is missing on '{node.TypeKey}'.");
                LogService.Instance.Write(LogLevel.Warn, "NodeSchema",
                    $"Declared port '{declaration.Title}' is missing on '{node.TypeKey}'.");
                continue;
            }
            port.IsRequired = declaration.Required;
            port.IsConfiguration = declaration.IsConfiguration;
            port.IsVisibleWhen = declaration.VisibleWhen;
        }
    }

    private static NodePortSet Set(IReadOnlyList<NodeInputDeclaration> inputs, IReadOnlyList<NodeOutputDeclaration> outputs) => new(inputs, outputs);

    private static NodePortSet Applicability(bool gate)
    {
        List<NodeInputDeclaration> inputs = [
            new NodeInputDeclaration("Compatible", NodePortType.Boolean, false)
            {
                HintResourceKey = gate ? "Node_Patch_ApplyGateHint" : "Node_Patch_ApplicabilityHint"
            },
            new NodeInputDeclaration("Original State Matches", NodePortType.Boolean, false),
            new NodeInputDeclaration("Desired State Matches", NodePortType.Boolean, false)
        ];
        List<NodeOutputDeclaration> outputs = [
            new NodeOutputDeclaration("Applicability", NodePortType.Text) { ValueResourcePrefix = "Node_Applicability_" },
            new NodeOutputDeclaration("Should Apply", NodePortType.Boolean)
        ];
        if (gate)
        {
            outputs.Add(new NodeOutputDeclaration("Apply", NodePortType.Flow, FlowRole: NodeFlowRole.True));
            outputs.Add(new NodeOutputDeclaration("Skip", NodePortType.Flow, FlowRole: NodeFlowRole.False));
        }
        return new NodePortSet(inputs, outputs) { CompletesFlow = !gate };
    }
}