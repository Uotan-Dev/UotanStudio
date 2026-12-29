using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Execution;

[Flags]
internal enum WorkflowEffect
{
    Pure = 0, ReadsFile = 1, StagedWrite = 4, WritesFile = 8,
    Interaction = 16, Unknown = 32
}

internal static class WorkflowEffects
{
    private const WorkflowEffect Allowed = WorkflowEffect.ReadsFile | WorkflowEffect.StagedWrite;

    internal static bool CanPreview(this WorkflowEffect effect) => (effect & ~Allowed) == 0;

    internal static bool NeedsControl(this WorkflowEffect effect) =>
        (effect & ~WorkflowEffect.ReadsFile) != 0;

    internal static string Describe(this WorkflowEffect effect)
    {
        var language = LanguageService.Instance;
        return string.Join(" · ", Enum.GetValues<WorkflowEffect>()
            .Where(flag => flag == WorkflowEffect.Pure ? effect == flag : effect.HasFlag(flag))
            .Select(flag => language.GetString("Node_Effect_" + flag)));
    }

    internal static string DescribeNode(FlowNodeViewModel node)
    {
        var language = LanguageService.Instance;
        if (node is CompositeNodeViewModel)
        {
            return language.GetString("Node_Safety_Composite");
        }
        var effect = Classify(node);
        var text = effect.CanPreview()
            ? effect.Describe() + " · " + language.GetString("Node_Safety_Allowed")
            : language.GetString("Node_Safety_Preview", effect.Describe());
        if (effect.NeedsControl())
        {
            text += " " + language.GetString("Node_Safety_Control");
        }
        return text;
    }

    internal static bool IsSelector(NodeConnectorViewModel port) => (port.OwnerNode?.TypeKey, port.Title) is
        ("Binary.Search" or "Workspace.File"
            or "Image.Text" or "Image.File.Attributes" or "Image.Xattr", "Operation");

    internal static WorkflowEffect Classify(FlowNodeViewModel node, bool runtime = false)
    {
        var selector = node.Input.FirstOrDefault(IsSelector);
        var operation = (runtime ? selector?.Data ?? selector?.InitialValue : selector?.InitialValue) as string;
        if (selector is not null && (selector.HasConnectedSource || selector.HasRuntimeSource
            || !selector.Choices.Any(choice => choice.Value == operation)))
        {
            return WorkflowEffect.Unknown;
        }
        return node.TypeKey switch
        {
            "Container.Open" or "Container.Close" or "Validation.VBMeta.Sign"
                or "File.Artifact.Publish" or "File.Bytes.Write" or "Workspace.Document.ReplaceText" => WorkflowEffect.WritesFile,
            "UI.Dialog" or "UI.Notification.Show" or "UI.Progress" => WorkflowEffect.Interaction,
            "Binary.Search" when operation is "Search" or "Find" => WorkflowEffect.ReadsFile,
            "Workspace.File" when operation is "Open" or "Exists" or "Find" => WorkflowEffect.ReadsFile,
            "Image.Text" or "Image.File.Attributes" or "Image.Xattr" when operation == "Read" => WorkflowEffect.ReadsFile,
            "Binary.Search" or "Workspace.File" or "Image.Text" or "Image.File.Attributes" or "Image.Xattr"
                or "Workspace.Text.Stage" or "Workspace.Asset.Stage" or "File.Text.Publish" or "Image.Edit.Apply"
                => WorkflowEffect.StagedWrite | WorkflowEffect.ReadsFile,
            "Input.File" or "Container.Inspect" or "File.Artifact.Open" or "File.Text.Read" or "File.Binary.Read"
                or "Resource.Project.Image" or "Resource.Asset" or "Data.List.FromDirectory" or "Workspace.Directory.Open"
                or "Workspace.Partition.Resolve" or "Workspace.Document.Resolve" or "Workspace.Document.ReadText"
                or "Validation.Data.Hash" or "Data.Value.Compare" or "Data.List.Map" => WorkflowEffect.ReadsFile,
            "Image.Edit.CollectText" or "Validation.Signature.Verify" or "Data.Record.Collect" or "Feedback.Progress.Report" or "Script.JavaScript" => WorkflowEffect.Pure,
            "Data.List.Op" or "Data.Bytes.Transform" or "Data.Codec" or "Data.Cipher" or "Data.Bytes.Concat"
                or "Data.Bytes.Slice" or "Data.Bytes.Swap" or "Data.Cipher.Encrypt" or "Data.Cipher.Decrypt"
                or "Data.Compression.Compress" or "Data.Compression.Decompress" => WorkflowEffect.ReadsFile,
            _ when CompositeOperation.IsReadOnlyNode(node.TypeKey) => WorkflowEffect.Pure,
            _ when NodeFactoryRegistrar.BuiltInTypeKeys.Contains(node.TypeKey)
                && (node.TypeKey.StartsWith("Flow.", StringComparison.Ordinal) || node is InteractionNodeViewModel)
                => WorkflowEffect.Pure,
            _ => WorkflowEffect.Unknown
        };
    }

    internal static void RequireNonPreview(INodeExecutionContext context)
    {
        if (context.Patches?.Preview == true)
        {
            throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Patch_UnsupportedGraph"));
        }
    }
}