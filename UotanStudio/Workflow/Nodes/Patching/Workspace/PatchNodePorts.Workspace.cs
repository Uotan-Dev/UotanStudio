using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static partial class PatchNodePorts
{
    private static readonly NodeInputDeclaration PartitionPathInput = new("Partition Path", NodePortType.Text, "/etc/build.prop") { Required = true };

    private static readonly NodeInputDeclaration AssetInput =
        new("Asset", NodePortType.PatchAsset) { HintResourceKey = "Node_Patch_AssetHint", Required = true };

    private static readonly string[] PatchFileModes = Enum.GetNames<PatchFileMode>();

    private static readonly NodeOutputDeclaration WorkspaceOutput = new("Workspace", NodePortType.PatchWorkspace);
    private static readonly NodeOutputDeclaration PathOutput = new("Path", NodePortType.Path);
    private static readonly NodeOutputDeclaration RelativePathOutput = new("Relative Path", NodePortType.Text);

    private static readonly NodeOutputDeclaration FilesOutput = new("Files", NodePortType.Any);
    private static readonly NodeOutputDeclaration RelativePathsOutput = new("Relative Paths", NodePortType.Any);

    private static readonly NodeOutputDeclaration NameOutput = new("Name", NodePortType.Text);
    private static readonly NodeOutputDeclaration LengthOutput = new("Length", NodePortType.Number);

    private static readonly NodeOutputDeclaration AssetOutput = new("Asset", NodePortType.PatchAsset);

    private static void AddWorkspacePorts(Dictionary<string, NodePortSet> sets)
    {
        sets.Add("Binary.Search", BinarySearch());
        sets.Add("Workspace.Partition.Resolve", Set(
            [PatchCommonPorts.Workspace(),
                new NodeInputDeclaration("Partition", NodePortType.Text, "vendor")
                {
                    Choices = ["system", "vendor", "product", "system_ext", "odm", "vendor_dlkm", "odm_dlkm", "system_dlkm"]
                },
                new NodeInputDeclaration("Layout", NodePortType.Text, "PartitionDirectories")
                {
                    Choices = ["PartitionDirectories", "PartitionRoot", "SystemAsRoot"],
                    HintResourceKey = "Node_Patch_PartitionPathHint"
                },
                PartitionPathInput],
            [WorkspaceOutput, PathOutput, RelativePathOutput, ExistsOutput]));
        sets.Add("Resource.Asset.Open", Set(
            [new NodeInputDeclaration("Asset ID", NodePortType.Text, string.Empty) { HintResourceKey = "Node_Patch_AssetHint" }],
            [AssetOutput, NameOutput, LengthOutput, HashOutput]));
        sets.Add("Resource.Asset.ReadText", Set(
            [AssetInput],
            [TextOutput, EncodingOutput, HashOutput]));
        sets.Add("Resource.Asset", AssetNode());
        sets.Add("Workspace.Asset.Stage", Set(
            [AssetInput, PatchCommonPorts.Workspace(), PatchCommonPorts.RelativePath(), PatchCommonPorts.Operation("Add", PatchFileModes)],
            [WorkspaceOutput]));
        sets.Add("Workspace.File", WorkspaceFile());
        sets.Add("Workspace.Directory.Open", Set(
            [new NodeInputDeclaration("Root", NodePortType.Path) { Directory = true, Required = true }],
            [WorkspaceOutput]));
        sets.Add("Workspace.Text.Stage", Set(
            [PatchCommonPorts.Workspace(), PatchCommonPorts.RelativePath(),
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding,
                PatchCommonPorts.Operation("Replace", PatchFileModes)],
            [WorkspaceOutput]));
        sets.Add("File.Text.Read", Set(
            [RequiredPath()],
            [TextOutput, EncodingOutput, HashOutput]));
        sets.Add("File.Text.Publish", Set(
            [new NodeInputDeclaration("Output Path", NodePortType.Path) { Required = true },
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding],
            [new NodeOutputDeclaration("Path", NodePortType.Path)]));
    }

    /// <summary>
    /// One resource asset node covering identity resolution, byte reads and text reads through <c>Operation</c>. Only
    /// <c>Open</c> addresses an asset by identifier; the read operations consume the asset handle connected to the
    /// <c>Asset</c> input, so the port that is not used by the selected operation stays hidden and unrequired.
    /// <para>一个资源资产节点通过 <c>Operation</c> 覆盖身份解析、字节读取与文本读取。只有 <c>Open</c> 按标识寻址资源；
    /// 读取操作消费 <c>Asset</c> 输入上连接的资源句柄，因此当前操作不使用的端口保持隐藏且非必填。</para>
    /// </summary>
    private static NodePortSet AssetNode()
    {
        var operation = PatchCommonPorts.Operation("Open", ["Read", "ReadText", "Open"]);
        var assetId = new NodeInputDeclaration("Asset ID", NodePortType.Text, string.Empty)
        {
            HintResourceKey = "Node_Patch_AssetHint",
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Open")
        };
        var asset = new NodeInputDeclaration("Asset", NodePortType.PatchAsset)
        {
            HintResourceKey = "Node_Patch_AssetHint",
            Required = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Read", "ReadText")
        };
        return Set(
            [operation, assetId, asset],
            [AssetOutput, NameOutput, LengthOutput, DataOutput, TextOutput, EncodingOutput, HashOutput]);
    }

    /// <summary>
    /// One binary node covering pattern lookup and pattern replacement through <c>Operation</c>. <c>Search</c> and
    /// <c>Find</c> are the same read-only lookup under two accepted names; only <c>Replace</c> adds the replacement
    /// fields and stages the rewritten content.
    /// <para>一个二进制节点通过 <c>Operation</c> 覆盖模式查找与模式替换。<c>Search</c> 与 <c>Find</c> 是同一只读查找的两个
    /// 可接受名称；只有 <c>Replace</c> 才追加替换字段并暂存改写后的内容。</para>
    /// </summary>
    private static NodePortSet BinarySearch()
    {
        var operation = PatchCommonPorts.Operation(
            "Search",
            ["Search", "Find", PatchCommonPorts.ReplaceOperation]);
        var replacement = new NodeInputDeclaration("Replacement", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, PatchCommonPorts.ReplaceOperation)
        };
        var replaceMask = new NodeInputDeclaration("Replace Mask", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, PatchCommonPorts.ReplaceOperation)
        };
        return Set(
            [RequiredPath("Node_Patch_BinaryFindHint"), operation,
                new NodeInputDeclaration("Find", NodePortType.Text, string.Empty) { HintResourceKey = "Node_Patch_BinaryFindHint" },
                new NodeInputDeclaration("Find Mask", NodePortType.Text, string.Empty),
                replacement, replaceMask,
                new NodeInputDeclaration("Start Offset", NodePortType.Text, "0"),
                new NodeInputDeclaration("Search Length", NodePortType.Text, "-1"),
                new NodeInputDeclaration("Alignment", NodePortType.Text, "1"),
                new NodeInputDeclaration("Skip Matches", NodePortType.Text, "0"),
                ExpectedMatches],
            [new NodeOutputDeclaration("Offsets", NodePortType.Any), ResultCount]);
    }

    /// <summary>
    /// One workspace file node covering path resolution, existence checks, lookup, external import and deletion through
    /// <c>Operation</c>. The workspace stays confined: the address field is required only while an operation resolves a
    /// path, and each operation's own fields (pattern, source, file mode, hash guard) appear only for that operation.
    /// <para>一个工作区文件节点通过 <c>Operation</c> 覆盖路径解析、存在性检查、查找、外部导入与删除。工作区保持受限：
    /// 地址字段仅在解析路径的操作下必填，各操作自己的字段（模式、来源、文件模式、哈希守卫）只在该操作下出现。</para>
    /// </summary>
    private static NodePortSet WorkspaceFile()
    {
        var operation = PatchCommonPorts.Operation(
            "Find",
            ["Open", "Exists", "Find", "Import", "Delete"]);
        var pattern = new NodeInputDeclaration("Pattern", NodePortType.Text, "vendor/etc/*.xml")
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Find")
        };
        var relativePath = new NodeInputDeclaration("Relative Path", NodePortType.Text, string.Empty)
        {
            Required = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Open", "Exists", "Import", "Delete")
        };
        var source = new NodeInputDeclaration("Source", NodePortType.Path, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Import")
        };
        var fileMode = new NodeInputDeclaration("File Mode", NodePortType.Text, "Add")
        {
            Choices = PatchFileModes,
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Import")
        };
        var expectedHash = new NodeInputDeclaration("Expected Hash", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Import", "Delete")
        };
        var expectedMatches = new NodeInputDeclaration("Expected Matches", NodePortType.Number, 1d)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Find")
        };
        return Set(
            [PatchCommonPorts.Workspace(), operation, pattern, relativePath, source, fileMode, expectedHash, expectedMatches],
            [WorkspaceOutput, ExistsOutput, PathOutput, RelativePathOutput, FilesOutput, RelativePathsOutput, ResultCount]);
    }
}