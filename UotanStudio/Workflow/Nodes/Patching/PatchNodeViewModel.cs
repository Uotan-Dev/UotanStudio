using System.Globalization;
using UotanStudio.Firmware.Shared.Patching;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Offline configuration patch nodes. Mutations produce text until explicitly published.
/// <para>离线配置补丁节点；变更先生成文本，直到显式发布。</para>
/// </summary>
public sealed partial class PatchNodeViewModel : FlowNodeViewModel
{
    private PatchNodeViewModel(string typeKey, bool completesFlow = true) : base(typeKey, NodeCategory.Data)
    {
        TypeKey = typeKey;
        AddInput("Flow", NodePortType.Flow);
        if (completesFlow)
        {
            AddOutput("Completed", NodePortType.Flow);
        }
    }

    /// <summary>Creates a node with stable ports shared by the canvas, persistence and composites.
    /// <para>创建带稳定端口的节点，画布、持久化与组合节点共用这些端口。</para>
    /// </summary>
    public static PatchNodeViewModel Create(string typeKey)
    {
        if (!PatchNodePorts.TryGetSet(typeKey, out var ports))
        {
            throw new ArgumentException("Unknown patch node type.", nameof(typeKey));
        }
        var node = new PatchNodeViewModel(typeKey, ports.CompletesFlow);
        foreach (var declaration in ports.Inputs)
        {
            node.AddInput(declaration);
        }
        foreach (var declaration in ports.Outputs)
        {
            node.AddOutput(declaration);
        }
        node.ApplyAssetIdChoices();
        return node;
    }

    /// <summary>
    /// Offers the asset identifier of the resource read node as a selection over the current project resources, so a
    /// mistyped identifier is caught while editing instead of at execution time. The port type and its declaration
    /// stay unchanged: an identifier outside the offered list remains typable and is validated when the node runs.
    /// <para>把资源读取节点的资源标识提供为当前项目资源的选择项，使拼错的标识在编辑时就能发现，而不是等到执行期。端口类型
    /// 与其声明保持不变：提供列表之外的标识仍可填写，并在节点运行时校验。</para>
    /// </summary>
    private void ApplyAssetIdChoices()
    {
        if (TypeKey is not ("Resource.Asset" or "Resource.Asset.Open"))
        {
            return;
        }
        var assetId = Input.FirstOrDefault(port => string.Equals(port.Title, "Asset ID", StringComparison.Ordinal));
        if (assetId is not null)
        {
            NodeResourceIdChoices.Apply(assetId);
        }
    }

    /// <inheritdoc />
    public override NodeFlowKind FlowKind => TypeKey switch
    {
        "Flow.Applicability.Gate" => NodeFlowKind.Branch,
        _ => NodeFlowKind.None
    };

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        var token = context.CancellationToken;
        token.ThrowIfCancellationRequested();
        switch (TypeKey)
        {
            case "Image.Xattr":
                await ExecuteImageXattrAsync(context).ConfigureAwait(false);
                break;
            case "Image.File.ReadAttributes":
            case "Image.File.SetAttributes":
            case "Image.File.Attributes":
                await ExecuteImageAttributesAsync(context).ConfigureAwait(false);
                break;
            case "Image.Edit.CollectText":
            case "Image.Edit.Apply":
                await ExecuteImageBatchAsync(context).ConfigureAwait(false);
                break;
            case "Image.Text":
                await ExecuteImageTextAsync(context).ConfigureAwait(false);
                break;
            case "Flow.Applicability.Gate":
                ExecuteApplicabilityNode(context);
                break;
            case "Resource.Asset":
            case "Resource.Asset.Open":
            case "Resource.Asset.ReadText":
                await ExecuteAssetNodeAsync(context).ConfigureAwait(false);
                break;
            case "Workspace.Directory.Open":
            case "Workspace.File":
            case "Workspace.Partition.Resolve":
            case "Workspace.Text.Stage":
            case "Workspace.Asset.Stage":
                await ExecuteWorkspaceAsync(context).ConfigureAwait(false);
                break;
            case "File.Text.Read":
            case "File.Text.Publish":
            case "Binary.Search":
                await ExecuteFileNodeAsync(context).ConfigureAwait(false);
                break;
            default:
                throw new InvalidOperationException($"Unsupported patch node '{TypeKey}'.");
        }
        token.ThrowIfCancellationRequested();
        WriteOutput("Completed", true);
    }

    /// <summary>
    /// Applicability evaluation behind Flow.Applicability.Gate: evaluates, records, and turns Conflict into an
    /// exception. The branch is carried by the Apply/Skip Flow outputs instead of a Completed flow edge.
    /// <para>Flow.Applicability.Gate 使用的适用性判定：求值、记录并把 Conflict 转为异常。分支由 Apply/Skip Flow 输出承载，
    /// 不依赖 Completed 流程边。</para>
    /// </summary>
    private void ExecuteApplicabilityNode(INodeExecutionContext context)
    {
        var applicability = PatchApplicabilityCheck.Evaluate(Boolean("Compatible"),
            Boolean("Original State Matches"), Boolean("Desired State Matches"));
        WriteOutput("Applicability", applicability.ToString());
        WriteOutput("Should Apply", applicability == PatchApplicability.Applicable);
        WriteOutput("Apply", applicability == PatchApplicability.Applicable);
        WriteOutput("Skip", applicability != PatchApplicability.Applicable);
        GetRun(context).RecordApplicability(applicability);
        if (applicability == PatchApplicability.Conflict)
        {
            throw new PatchApplicabilityConflictException(Services.LanguageService.Instance.GetString("Node_Patch_ApplicabilityConflict"));
        }
    }

    private string Text(string title)
    {
        var value = ReadInput(title);
        var content = title is "Text" or "Value" or "JSON Value" or "Expected Old Value" or "Expected Old JSON"
            or "Replacement" or "Find" or "Find Mask" or "Replace Mask" or "Hex Value" or "Expected Hex Value"
            or "Statement" or "Anchor Statement" or "Section Text" or "External Services" or "Namespaces";
        if (value is StreamArtifact or FileArtifact or Stream or PatchAsset || content && NodeDataUtil.RequiresStreaming(value))
        {
            throw new InvalidOperationException($"Patch input '{title}' requires a direct value, not a file or stream.");
        }
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private bool Boolean(string title) => ReadInput(title) is bool value ? value : bool.Parse(Text(title));

    private int Count()
    {
        var value = Convert.ToDouble(ReadInput("Expected Matches"), CultureInfo.InvariantCulture);
        if (!double.IsFinite(value) || value != Math.Truncate(value) || value is < 0 or > 100_000)
        {
            throw new InvalidDataException("Expected matches must be an integer between 0 and 100000.");
        }
        return (int)value;
    }

    private T Operation<T>(string title = "Operation") where T : struct, Enum
    {
        if (!Enum.TryParse<T>(Text(title), out var result) || !Enum.IsDefined(result))
        {
            throw new InvalidDataException("Invalid patch operation.");
        }
        return result;
    }

    private void AddInput(NodeInputDeclaration declaration)
    {
        AddInput(declaration.Title, declaration.PortType, declaration.InitialValue, declaration.Multiline,
            declaration.Directory, declaration.Choices?.ToArray(), declaration.HintResourceKey);
        var port = Input[^1];
        port.IsConfiguration = declaration.IsConfiguration;
        port.IsVisibleWhen = declaration.VisibleWhen
            ?? (declaration.Rule is { } rule ? rule.IsSatisfiedBy : null);
    }

    private void AddOutput(NodeOutputDeclaration declaration)
        => AddOutput(declaration.Title, declaration.PortType, declaration.ValueResourcePrefix, declaration.FlowRole);

    private void AddInput(string title, NodePortType type, object? initial = null, bool multiline = false,
        bool directory = false, string[]? choices = null, string? hint = null)
    {
        Input.Add(new NodeConnectorViewModel
        {
            Title = title,
            PortId = NodeConnectorViewModel.CreateStableId(title),
            PortType = type,
            IsInput = true,
            MaxConnections = 1,
            InitialValue = initial,
            IsMultiline = multiline,
            IsDirectoryPath = directory,
            HintResourceKey = hint,
            OutputExtension = "txt",
            SuggestedOutputName = "patched.txt",
            Choices = choices?.Select(value => new NodePortChoice(value)).ToArray() ?? []
        });
    }

    private void AddOutput(string title, NodePortType type, string? valueResourcePrefix = null,
        NodeFlowRole flowRole = NodeFlowRole.None)
    {
        Output.Add(new NodeConnectorViewModel
        {
            Title = title,
            PortId = NodeConnectorViewModel.CreateStableId(title),
            PortType = type,
            ValueResourcePrefix = valueResourcePrefix,
            FlowRole = flowRole
        });
    }
}