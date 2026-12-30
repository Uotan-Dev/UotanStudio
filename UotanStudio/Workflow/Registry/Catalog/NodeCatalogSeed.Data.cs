using UotanStudio.Workflow.Nodes;
using static UotanStudio.Workflow.Registry.NodeCapability;

namespace UotanStudio.Workflow.Registry;

internal static partial class NodeCatalogSeed
{
    private static NodeDescriptor[] Files() =>
    [
        Node("File.Artifact.Open", "Files", () => new ArtifactNodeViewModel()),
        Patch("File.Text.Read", "Files"),
        Node("File.Binary.Read", "Files", DataNodeViewModel.CreateFileReadNode),
        Patch("File.Text.Publish", "Files", PatchOperation | StagedWrite | ProducesArtifact | PublishesFile),
        Node("File.Bytes.Write", "Files", FileBytesNodeViewModel.CreateWriteNode, ProducesArtifact | PublishesFile),
        Node("File.Artifact.Publish", "Files", OutputNodeViewModel.CreateSaveNode, ProducesArtifact | PublishesFile)
    ];

    private static NodeDescriptor[] Data() =>
    [
        Node("Script.JavaScript", "Scripting", JavaScriptNodeViewModel.Create, PatchSafe, ordered: true),
        Node("Data.Value.Encode", "Bytes", DataNodeViewModel.CreateEncodeNode, PatchSafe),
        Node("Data.Value.Convert", "Bytes", DataNodeViewModel.CreateConvertNode, PatchSafe),
        Node("Data.Value.Compare", "Data", DataNodeViewModel.CreateCompareNode, PatchSafe),
        Node("Data.Record.Collect", "Data", RecordCollectNodeViewModel.CreateCollectNode),

        Node("Data.List.FromText", "Lists", DataListNodeViewModel.CreateFromTextNode, PatchSafe),
        Node("Data.List.ElementAt", "Lists", DataListNodeViewModel.CreateElementAtNode, PatchSafe),
        Node("Data.List.Count", "Lists", DataListNodeViewModel.CreateCountNode, PatchSafe),

        Patch("Binary.Search", "Bytes", PatchOperation | StagedWrite),
        Node("Data.Bytes.Concat", "Bytes", ExtendedDataNodeViewModel.CreateConcatNode),
        Node("Data.Bytes.Slice", "Bytes", ExtendedDataNodeViewModel.CreateSliceNode),
        Node("Data.Bytes.Swap", "Bytes", ExtendedDataNodeViewModel.CreateByteSwapNode),
        Node("Data.Cipher.Encrypt", "Cipher", ExtendedDataNodeViewModel.CreateEncryptNode),
        Node("Data.Cipher.Decrypt", "Cipher", DecryptNodeViewModel.CreateDecryptNode),
        Node("Data.Compression.Compress", "Compression", ExtendedDataNodeViewModel.CreateCompressNode),
        Node("Data.Compression.Decompress", "Compression", DecompressNodeViewModel.CreateDecompressNode),

        Node(DataListOpNodeViewModel.ListOpTypeKey, "Lists", DataListOpNodeViewModel.CreateListOpNode, visible: false),
        Node(DataBytesTransformNodeViewModel.BytesTransformTypeKey, "Bytes", DataBytesTransformNodeViewModel.CreateBytesTransformNode, visible: false),
        Node(DataCipherNodeViewModel.CipherTypeKey, "Cipher", DataCipherNodeViewModel.CreateCipherNode, visible: false),
        Node(DataCodecNodeViewModel.CodecTypeKey, "Compression", DataCodecNodeViewModel.CreateCodecNode, visible: false)
    ];
}