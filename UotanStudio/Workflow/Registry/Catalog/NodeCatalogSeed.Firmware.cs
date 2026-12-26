using UotanStudio.Workflow.Nodes;
using static UotanStudio.Workflow.Registry.NodeCapability;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    private static NodeDescriptor[] Firmware() =>
    [
        Node(ContainerOpenNodeViewModel.OpenTypeKey, "Firmware", ContainerOpenNodeViewModel.CreateOpenNode, ProducesArtifact),
        Node(ContainerInspectNodeViewModel.InspectTypeKey, "Firmware", ContainerInspectNodeViewModel.CreateInspectNode, ProducesArtifact),
        Node(ContainerCloseNodeViewModel.CloseTypeKey, "Firmware", ContainerCloseNodeViewModel.CreateCloseNode, ProducesArtifact),

    ];

    private static NodeDescriptor[] ImageEdits() =>
    [
        Patch("Image.Text", "Configuration", PatchOperation | StagedWrite),
        Patch("Image.File.Attributes", "Configuration", PatchOperation | StagedWrite),
        Patch("Image.Xattr", "Configuration", PatchOperation | StagedWrite, "Node_Image_Xattr_Edit"),
        Patch("Image.Edit.CollectText", "Configuration", PatchOperation),
        Patch("Image.Edit.Apply", "Configuration", PatchOperation | StagedWrite)
    ];

    private static NodeDescriptor[] Validation() =>
    [
        Node("Validation.Data.Hash", "Validation", DataNodeViewModel.CreateChecksumNode, PatchSafe, ordered: true),
        Node("Validation.Signature.Verify", "Validation", VBMetaVerifyNodeViewModel.CreateVerifyNode, ordered: true),
        Node("Validation.VBMeta.Sign", "Validation", VBMetaSignNodeViewModel.CreateSignNode, ProducesArtifact | PublishesFile)
    ];
}