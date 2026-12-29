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
        Node("Script.JavaScript", "Data", JavaScriptNodeViewModel.Create, PatchSafe),
        Node("Data.Value.Encode", "Data", DataNodeViewModel.CreateEncodeNode, PatchSafe),
        Node("Data.Value.Convert", "Data", DataNodeViewModel.CreateConvertNode, PatchSafe),
        Node("Data.Value.Compare", "Data", DataNodeViewModel.CreateCompareNode, PatchSafe),
        Node("Data.Record.Collect", "Data", RecordCollectNodeViewModel.CreateCollectNode),

        Node("Data.List.FromText", "Lists", DataListNodeViewModel.CreateFromTextNode, PatchSafe),
        Node("Data.List.FromDirectory", "Lists", DirectoryListNodeViewModel.CreateDirectoryListNode),
        Node("Data.List.ElementAt", "Lists", DataListNodeViewModel.CreateElementAtNode, PatchSafe),
        Node("Data.List.Count", "Lists", DataListNodeViewModel.CreateCountNode, PatchSafe),
        Node("Data.List.Map", "Lists", ListMapNodeViewModel.CreateMapNode, PatchSafe),

        Patch("Binary.Search", "Bytes", PatchOperation | StagedWrite),
        Node("Data.Bytes.Concat", "Bytes", ExtendedDataNodeViewModel.CreateConcatNode),
        Node("Data.Bytes.Slice", "Bytes", ExtendedDataNodeViewModel.CreateSliceNode),
        Node("Data.Bytes.Swap", "Bytes", ExtendedDataNodeViewModel.CreateByteSwapNode),
        Node("Data.Cipher.Encrypt", "Bytes", ExtendedDataNodeViewModel.CreateEncryptNode),
        Node("Data.Cipher.Decrypt", "Bytes", DecryptNodeViewModel.CreateDecryptNode),
        Node("Data.Compression.Compress", "Bytes", ExtendedDataNodeViewModel.CreateCompressNode),
        Node("Data.Compression.Decompress", "Bytes", DecompressNodeViewModel.CreateDecompressNode),

        Node(DataListOpNodeViewModel.ListOpTypeKey, "Lists", DataListOpNodeViewModel.CreateListOpNode, visible: false),
        Node(DataBytesTransformNodeViewModel.BytesTransformTypeKey, "Bytes", DataBytesTransformNodeViewModel.CreateBytesTransformNode, visible: false),
        Node(DataCipherNodeViewModel.CipherTypeKey, "Bytes", DataCipherNodeViewModel.CreateCipherNode, visible: false),
        Node(DataCodecNodeViewModel.CodecTypeKey, "Bytes", DataCodecNodeViewModel.CreateCodecNode, visible: false)
    ];
}