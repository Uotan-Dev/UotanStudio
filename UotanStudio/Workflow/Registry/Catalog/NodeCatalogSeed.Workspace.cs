using UotanStudio.Workflow.Nodes;
using static UotanStudio.Workflow.Registry.NodeCapability;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    private static NodeDescriptor[] Inputs() =>
    [
        Node(FileObjectNodeViewModel.FileObjectTypeKey, "Inputs", FileObjectNodeViewModel.CreateFileObjectNode, ordered: true),
        Node("Resource.Project.Image", "Inputs", ProjectImageNodeViewModel.CreateProjectImageNode, PatchSafe),
        Patch("Resource.Asset", "Inputs"),
        Node("Data.List.FromDirectory", "Inputs", DirectoryListNodeViewModel.CreateDirectoryListNode)
    ];

    private static NodeDescriptor[] Workspace() =>
    [
        Document("Workspace.Document.Resolve"),
        Document("Workspace.Document.ReadText"),
        Document("Workspace.Document.ReplaceText"),
        Patch("Workspace.Partition.Resolve", "Workspace", PatchOperation),
        Patch("Workspace.Directory.Open", "Workspace"),
        Patch("Workspace.File", "Workspace", PatchOperation | StagedWrite),
        Patch("Workspace.Text.Stage", "Workspace", PatchOperation),
        Patch("Workspace.Asset.Stage", "Workspace", PatchOperation | StagedWrite)
    ];

    private static NodeDescriptor Document(string typeKey) =>
        Node(typeKey, "Workspace", () => WorkspaceDocumentNodeViewModel.Create(typeKey));
}