using System.Diagnostics;
using System.Globalization;
using UotanStudio.Firmware.Shared.Patching;
using UotanStudio.Services;
using UotanStudio.Services.Patching;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Declarative port table for the patch node family: each TypeKey's port set, defaults and panel rules are defined
/// exactly once here, replacing the old Create switch and the dual parameter-schema configuration.
/// <para>Patch 节点家族的声明式端口表：每个 TypeKey 的端口集合、默认值与面板规则在此唯一定义，取代旧的 Create switch 与参数 Schema 双轨配置。</para>
/// </summary>
internal static partial class PatchNodePorts
{
    private static readonly NodeInputDeclaration CheckOldValue =
        new("Check Old Value", NodePortType.Boolean, false) { };

    private static readonly NodeInputDeclaration ExpectedOldValue =
        new("Expected Old Value", NodePortType.Text, string.Empty) { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedUid =
        new("Expected UID", NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedGid =
        new("Expected GID", NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration ExpectedMode =
        new("Expected Mode", NodePortType.Text, "0644") { VisibleWhen = NodePortVisibility.IsOn(CheckOldValue) };

    private static readonly NodeInputDeclaration EditDeleteOperation =
        PatchCommonPorts.Operation("Set", ["Query", "Set", "Delete"]);

    private const string FileSystemChoiceTitle = "File System";

    private const string ImagePathTitle = "Image Path";

    private const string UidTitle = "UID";

    private const string GidTitle = "GID";

    private const string ModeTitle = "Mode";

    private static readonly NodeInputDeclaration TextEncoding =
        new("Encoding", NodePortType.Text, "utf8") { Choices = PatchCommonPorts.TextEncodings };

    private static readonly NodeInputDeclaration ExpectedHash =
        new("Expected Hash", NodePortType.Text, string.Empty) { };

    private static readonly NodeInputDeclaration ImageCapacity =
        new("Image Capacity", NodePortType.Text, string.Empty) { HintResourceKey = "Node_Patch_ImageCapacityHint" };

    private static readonly NodeInputDeclaration ExtractionBudget =
        new("Extraction Budget", NodePortType.Text, PatchCommonPorts.DefaultExtractionBudget) { };

    private static readonly NodeInputDeclaration ImageEditsInput =
        new("Image Edits", NodePortType.ImageEdits) { HintResourceKey = "Node_Patch_ImageBatchHint" };

    private static readonly NodeInputDeclaration PartitionPathInput = new("Partition Path", NodePortType.Text, "/etc/build.prop") { Required = true };

    private static readonly NodeInputDeclaration AssetInput =
        new("Asset", NodePortType.PatchAsset) { HintResourceKey = "Node_Patch_AssetHint", Required = true };

    private static readonly NodeInputDeclaration XattrOperation =
        PatchCommonPorts.Operation("Read", ["Read", "Set", "Delete"]);

    private static readonly NodeInputDeclaration XattrAttributeName =
        new("Attribute Name", NodePortType.Text, "security.selinux");

    private static readonly NodeInputDeclaration XattrHexValue =
        new("Hex Value", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(XattrOperation, "Set")
        };

    private static readonly NodeInputDeclaration XattrCheckOldValue =
        new("Check Old Value", NodePortType.Boolean, false) { VisibleWhen = NodePortVisibility.MayEqualAny(XattrOperation, "Set", "Delete") };

    private static readonly NodeInputDeclaration XattrExpectedExists =
        new("Expected Exists", NodePortType.Boolean, true) { VisibleWhen = NodePortVisibility.NotEquals(XattrOperation, "Read") };

    private static readonly NodeInputDeclaration XattrExpectedHexValue =
        new("Expected Hex Value", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => NodePortVisibility.MayEqualAny(XattrOperation, "Set")(node)
                && NodePortVisibility.IsOnAll(XattrCheckOldValue, XattrExpectedExists)(node)
        };

    private static readonly NodeInputDeclaration XattrImageCapacity =
        new("Image Capacity", NodePortType.Text, string.Empty)
        {
            HintResourceKey = "Node_Patch_ImageCapacityHint",
            VisibleWhen = NodePortVisibility.NotEquals(XattrOperation, "Read")
        };

    private static readonly NodeInputDeclaration XattrExtractionBudget =
        new("Extraction Budget", NodePortType.Text, PatchCommonPorts.DefaultExtractionBudget)
        {
            VisibleWhen = NodePortVisibility.NotEquals(XattrOperation, "Read")
        };

    private static readonly NodeInputDeclaration Selector = new("Selector", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration Directive = new("Directive", NodePortType.Text, string.Empty);

    private static readonly NodeInputDeclaration SectionKind =
        new("Section Kind", NodePortType.Text, "Service") { Choices = Enum.GetNames<InitRcSection>() };

    private static readonly NodeInputDeclaration AddCommandSectionKind =
        new("Section Kind", NodePortType.Text, "Service") { Choices = ["Service", "Action"] };

    private static readonly NodeInputDeclaration ExternalServices =
        new("External Services", NodePortType.Text, string.Empty) { Multiline = true };

    private static readonly NodeInputDeclaration ExpectedSections =
        new("Expected Sections", NodePortType.Number, 1d) { };

    private static readonly NodeInputDeclaration ExpectedMatches =
        new("Expected Matches", NodePortType.Number, 1d) { };

    private static readonly NodeInputDeclaration IdentityArguments =
        new("Identity Arguments", NodePortType.Number, 0d) { };

    private static readonly NodeInputDeclaration Namespaces =
        new("Namespaces", NodePortType.Text, string.Empty) { Multiline = true };

    private static readonly NodeInputDeclaration XPathInput = new("XPath", NodePortType.Text, string.Empty);
    private static readonly NodeInputDeclaration MountPoint = new("Mount Point", NodePortType.Text, "/system");

    private static readonly NodeInputDeclaration FileSystemFilter =
        new("File System Filter", NodePortType.Text, string.Empty) { };

    private static readonly NodeInputDeclaration FstabField =
        new("Field", NodePortType.Text, "FsMgrFlags") { Choices = Enum.GetNames<FstabField>() };

    private static readonly NodeInputDeclaration FstabEditOperation =
        PatchCommonPorts.Operation("SetValue", Enum.GetNames<FstabOperation>());

    private static readonly NodeInputDeclaration FstabOperationDeclaration =
        PatchCommonPorts.Operation("SetValue", ["Query", "Add", .. Enum.GetNames<FstabOperation>()]);

    private static readonly NodeInputDeclaration FileContextsOperation =
        PatchCommonPorts.Operation("Edit", ["Query", "Add", "Delete", "Edit"]);

    private static readonly NodeInputDeclaration FsConfigOperation =
        PatchCommonPorts.Operation("Edit", ["Query", "Add", "Delete", "Edit"]);

    private static readonly NodeInputDeclaration InitRcEditCommandOperation =
        PatchCommonPorts.Operation("Replace", Enum.GetNames<InitRcOperation>());

    private const string InitRcOperationTitle = "Operation";

    private const string InitRcEditOperationTitle = "Edit Operation";

    private const string InitRcBodyEditOperation = "EditCommand";

    private const string InitRcDeleteOperation = "Delete";

    private static readonly NodeInputDeclaration InitRcEditOperation =
        PatchCommonPorts.Operation(
            "Query",
            ["Query", "FindReferences", "EditCommand", "EditArgument", "EditHeader", "AddSection", "AddCommand"]);

    /// <summary>
    /// Selects replace or delete for the body-statement edit operation. It keeps the legacy title of the former
    /// <c>Config.InitRc.EditCommand</c> node but cannot reuse plain "Operation", because port titles are stable identities
    /// and a second "Operation" input would duplicate the dispatch selector's identity on the same node.
    /// <para>为正文语句编辑选择替换或删除。沿用旧 <c>Config.InitRc.EditCommand</c> 节点的语义，但不能复用纯 "Operation"：
    /// 端口标题就是稳定标识，同一节点上第二个 "Operation" 输入会与分派选择器重复标识。</para>
    /// </summary>
    private static readonly NodeInputDeclaration InitRcEditCommandMode =
        new(InitRcEditOperationTitle, NodePortType.Text, "Replace")
        {
            Choices = Enum.GetNames<InitRcOperation>(),
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, InitRcBodyEditOperation)
        };

    private static readonly NodeInputDeclaration InitRcSection =
        new("Section Kind", NodePortType.Text, "Service")
        {
            Choices = ["Service", "Action", "Import"],
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "Query", "EditCommand", "EditArgument", "EditHeader")
        };

    private static readonly NodeInputDeclaration InitRcSelector =
        new("Selector", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "Query", "EditCommand", "EditArgument", "EditHeader", "AddCommand")
        };

    private static readonly NodeInputDeclaration InitRcDirective =
        new("Directive", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "Query", "EditCommand", "EditArgument")
        };

    private static readonly NodeInputDeclaration InitRcReplacement =
        new("Replacement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => NodePortVisibility.MayEqualAny(InitRcEditOperation, "EditHeader")(node)
                || NodePortVisibility.MayEqualAny(InitRcEditOperation, InitRcBodyEditOperation)(node)
                && PatchCommonPorts.TextValue(node, InitRcEditCommandMode.Title) != InitRcDeleteOperation
        };

    private static readonly NodeInputDeclaration InitRcArgumentIndex =
        new("Argument Index", NodePortType.Number, 0d)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "EditArgument")
        };

    private static readonly NodeInputDeclaration InitRcArgumentValue =
        new("Value", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "EditArgument")
        };

    private static readonly NodeInputDeclaration InitRcSectionText =
        new("Section Text", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "AddSection")
        };

    private static readonly NodeInputDeclaration InitRcStatement =
        new("Statement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "AddCommand")
        };

    private static readonly NodeInputDeclaration InitRcIdentityArguments =
        new("Identity Arguments", NodePortType.Number, 0d)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "AddCommand")
        };

    private static readonly NodeInputDeclaration InitRcEditPlacement =
        new("Placement", NodePortType.Text, "End")
        {
            Choices = ["End", "BeforeAnchor", "AfterAnchor"],
            HintResourceKey = "Node_Patch_InitRcPlacementHint",
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "AddCommand")
        };

    private static readonly NodeInputDeclaration InitRcAnchorStatement =
        new("Anchor Statement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => NodePortVisibility.MayEqualAny(InitRcEditOperation, "AddCommand")(node)
                && NodePortVisibility.NotEquals(InitRcEditPlacement, "End")(node)
        };

    private static readonly NodeInputDeclaration InitRcExternalServiceNames =
        new("External Services", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "FindReferences")
        };

    private static readonly NodeInputDeclaration InitRcSectionCount =
        new("Expected Sections", NodePortType.Number, 1d)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "Query", "EditCommand", "EditArgument", "AddCommand")
        };

    private static readonly NodeInputDeclaration InitRcMatchCount =
        new("Expected Matches", NodePortType.Number, 1d)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "Query", "EditCommand", "EditArgument")
        };

    private static readonly NodeInputDeclaration InitRcOldValueCheck =
        new("Check Old Value", NodePortType.Boolean, false)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(InitRcEditOperation, "EditCommand", "EditArgument", "EditHeader")
        };

    private static readonly NodeInputDeclaration InitRcOldValue =
        new("Expected Old Value", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => NodePortVisibility.MayEqualAny(InitRcEditOperation, "EditCommand", "EditArgument", "EditHeader")(node)
                && NodePortVisibility.IsOn(InitRcOldValueCheck)(node)
        };

    private static readonly NodeOutputDeclaration InitRcTextOutput = new("Text", NodePortType.Text);
    private static readonly NodeOutputDeclaration InitRcCountOutput = new("Count", NodePortType.Number);
    private static readonly NodeOutputDeclaration InitRcChangedOutput = new("Changed", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration InitRcValueOutput = new("Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration InitRcValuesOutput = new("Values", NodePortType.Any);
    private static readonly NodeOutputDeclaration InitRcReferencesValidOutput = new("References Valid", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration InitRcServicesOutput = new("Services", NodePortType.Any);
    private static readonly NodeOutputDeclaration InitRcMissingServicesOutput = new("Missing Services", NodePortType.Any);
    private static readonly NodeOutputDeclaration InitRcDynamicReferencesOutput = new("Dynamic References", NodePortType.Any);
    private static readonly NodeOutputDeclaration InitRcInvalidReferencesOutput = new("Invalid References", NodePortType.Any);
    private static readonly NodeOutputDeclaration InitRcAmbiguousServicesOutput = new("Ambiguous Services", NodePortType.Any);

    private static readonly string[] PatchFileModes = Enum.GetNames<PatchFileMode>();

    /// <summary>
    /// Formats the unified configuration editor understands; <c>auto</c> detects the format from the supplied text.
    /// <para>统一配置编辑器支持的格式；<c>auto</c> 从给定文本探测格式。</para>
    /// </summary>
    private static readonly string[] ConfigFormats = ["auto", "initrc", "fstab", "xml", "json", "prop", "ini", "text"];

    /// <summary>
    /// Union of the operations the absorbed per-format editors exposed; each format accepts the subset it implements.
    /// <para>被吸收的各格式编辑器所暴露操作的并集；每种格式只接受它自己实现的那部分。</para>
    /// </summary>
    private static readonly string[] ConfigOperations =
    [
        "Query", "Set", "Add", "Delete", "Replace", "InsertBefore", "InsertAfter",
        "SetAttribute", "AppendElement", "SetFlag", "DeleteFlag", "DeleteEntry",
        "EditArgument", "EditHeader", "AddSection", "AddCommand", "FindReferences"
    ];

    private static readonly NodeOutputDeclaration WorkspaceOutput = new("Workspace", NodePortType.PatchWorkspace);
    private static readonly NodeOutputDeclaration PathOutput = new("Path", NodePortType.Path);
    private static readonly NodeOutputDeclaration RelativePathOutput = new("Relative Path", NodePortType.Text);
    private static readonly NodeOutputDeclaration ExistsOutput = new("Exists", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration FilesOutput = new("Files", NodePortType.Any);
    private static readonly NodeOutputDeclaration RelativePathsOutput = new("Relative Paths", NodePortType.Any);
    private static readonly NodeOutputDeclaration TextOutput = new("Text", NodePortType.Text);
    private static readonly NodeOutputDeclaration EncodingOutput = new("Encoding", NodePortType.Text);
    private static readonly NodeOutputDeclaration HashOutput = new("Hash", NodePortType.Text);
    private static readonly NodeOutputDeclaration DataOutput = new("Data", NodePortType.Data);
    private static readonly NodeOutputDeclaration ChangedOutput = new("Changed", NodePortType.Boolean);
    private static readonly NodeOutputDeclaration ResultCount = new("Count", NodePortType.Number);
    private static readonly NodeOutputDeclaration NameOutput = new("Name", NodePortType.Text);
    private static readonly NodeOutputDeclaration LengthOutput = new("Length", NodePortType.Number);
    private static readonly NodeOutputDeclaration UidOutput = new("UID", NodePortType.Text);
    private static readonly NodeOutputDeclaration GidOutput = new("GID", NodePortType.Text);
    private static readonly NodeOutputDeclaration ModeOutput = new("Mode", NodePortType.Text);
    private static readonly NodeOutputDeclaration QueryValueOutput = new("Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration QueryValuesOutput = new("Values", NodePortType.Any);
    private static readonly NodeOutputDeclaration QueryCountOutput = new("Count", NodePortType.Number);
    private static readonly NodeOutputDeclaration JsonValueOutput = new("JSON Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration ContextOutput = new("Context", NodePortType.Text);
    private static readonly NodeOutputDeclaration AssetOutput = new("Asset", NodePortType.PatchAsset);
    private static readonly NodeOutputDeclaration ImageEditsOutput = new("Image Edits", NodePortType.ImageEdits);

    private static NodeOutputDeclaration[] ResultOutputs() => [TextOutput, ResultCount, ChangedOutput];
    private static NodeOutputDeclaration[] QueryOutputs() => [QueryValueOutput, QueryValuesOutput, QueryCountOutput];

    private static NodeInputDeclaration RequiredPath(string? hint = null) => PatchCommonPorts.Path(hint);

    private static NodeInputDeclaration MultilineText(string? hint = null) => PatchCommonPorts.MultilineText(hint);

    private static NodeInputDeclaration FileSystemChoice(string initialValue)
        => new(FileSystemChoiceTitle, NodePortType.Text, initialValue) { Choices = PatchCommonPorts.ImageFileSystems };

    private static NodeInputDeclaration ImagePath(string initialValue)
        => new(ImagePathTitle, NodePortType.Text, initialValue);

    private static NodeInputDeclaration UidInput() => new(UidTitle, NodePortType.Text, "0");

    private static NodeInputDeclaration GidInput() => new(GidTitle, NodePortType.Text, "0");

    private static NodeInputDeclaration ModeInput() => new(ModeTitle, NodePortType.Text, "0644");

    private static readonly IReadOnlyDictionary<string, NodePortSet> Sets = new Dictionary<string, NodePortSet>(StringComparer.Ordinal)
    {
        ["Image.Text"] = ImageText(),
        ["Image.Edit.CollectText"] = Set(
            [ImageEditsInput, ImagePath("/build.prop"),
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding, ExpectedHash],
            [ImageEditsOutput, ResultCount]),
        ["Image.Edit.Apply"] = Set(
            [ImageEditsInput, RequiredPath(), FileSystemChoice("EXT4"), ImageCapacity, ExtractionBudget],
            [ChangedOutput]),
        ["Image.File.ReadAttributes"] = Set(
            [RequiredPath("Node_Patch_ImageAttributesHint"), FileSystemChoice("EXT4"), ImagePath("/build.prop")],
            [UidOutput, GidOutput, ModeOutput]),
        ["Image.File.SetAttributes"] = Set(
            [RequiredPath("Node_Patch_ImageAttributesHint"), FileSystemChoice("EXT4"), ImagePath("/build.prop"),
                UidInput(), GidInput(), ModeInput(), CheckOldValue, ExpectedUid, ExpectedGid, ExpectedMode,
                ImageCapacity, ExtractionBudget],
            [ChangedOutput]),
        ["Image.File.Attributes"] = ImageFileAttributes(),
        ["Image.Xattr"] = ImageXattr(),
        ["Config.Edit"] = ConfigEdit(),
        ["Config.FileContexts.Edit"] = FileContexts(),
        ["Config.FsConfig.Edit"] = FsConfig(),
        ["Config.InitRc.FindReferences"] = InitRc(typeKey: "Config.InitRc.FindReferences"),
        ["Config.InitRc.EditArgument"] = InitRc(typeKey: "Config.InitRc.EditArgument"),
        ["Config.InitRc.EditHeader"] = InitRc(typeKey: "Config.InitRc.EditHeader"),
        ["Config.InitRc.AddSection"] = InitRc(typeKey: "Config.InitRc.AddSection"),
        ["Config.InitRc.AddCommand"] = InitRc(typeKey: "Config.InitRc.AddCommand"),
        ["Config.InitRc.Query"] = InitRc(typeKey: "Config.InitRc.Query"),
        ["Config.InitRc.EditCommand"] = InitRc(typeKey: "Config.InitRc.EditCommand"),
        ["Config.InitRc.Edit"] = InitRcEdit(),
        ["Config.Fstab.Edit"] = Fstab(),
        ["Binary.Search"] = BinarySearch(),
        ["Workspace.Partition.Resolve"] = Set(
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
            [WorkspaceOutput, PathOutput, RelativePathOutput, ExistsOutput]),
        ["Flow.Applicability.Gate"] = Applicability(gate: true),
        ["Resource.Asset.Open"] = Set(
            [new NodeInputDeclaration("Asset ID", NodePortType.Text, string.Empty) { HintResourceKey = "Node_Patch_AssetHint" }],
            [AssetOutput, NameOutput, LengthOutput, HashOutput]),
        ["Resource.Asset.ReadText"] = Set(
            [AssetInput],
            [TextOutput, EncodingOutput, HashOutput]),
        ["Resource.Asset"] = AssetNode(),
        ["Workspace.Asset.Stage"] = Set(
            [AssetInput, PatchCommonPorts.Workspace(), PatchCommonPorts.RelativePath(), PatchCommonPorts.Operation("Add", PatchFileModes)],
            [WorkspaceOutput]),
        ["Workspace.File"] = WorkspaceFile(),
        ["Config.Json.Edit"] = Structured(isJson: true),
        ["Config.Ini.Edit"] = Structured(isJson: false),
        ["Workspace.Directory.Open"] = Set(
            [new NodeInputDeclaration("Root", NodePortType.Path) { Directory = true, Required = true }],
            [WorkspaceOutput]),
        ["Workspace.Text.Stage"] = Set(
            [PatchCommonPorts.Workspace(), PatchCommonPorts.RelativePath(),
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding,
                PatchCommonPorts.Operation("Replace", PatchFileModes)],
            [WorkspaceOutput]),
        ["File.Text.Read"] = Set(
            [RequiredPath()],
            [TextOutput, EncodingOutput, HashOutput]),
        ["Config.Text.Edit"] = Set(
            [PatchCommonPorts.Text("Text", multiline: true),
                PatchCommonPorts.Text("Find", multiline: true),
                PatchCommonPorts.Text("Replacement", multiline: true),
                PatchCommonPorts.Operation("Replace", Enum.GetNames<TextPatchOperation>()),
                new NodeInputDeclaration("Regex", NodePortType.Boolean, false),
                ExpectedMatches],
            ResultOutputs()),
        ["Config.AndroidProperty.Edit"] = Set(
            [PatchCommonPorts.Text("Text", multiline: true),
                new NodeInputDeclaration("Key", NodePortType.Text, string.Empty),
                new NodeInputDeclaration("Value", NodePortType.Text, string.Empty) { VisibleWhen = NodePortVisibility.NotEquals(EditDeleteOperation, "Delete") },
                EditDeleteOperation,
                new NodeInputDeclaration("Allow Create", NodePortType.Boolean, false) { VisibleWhen = NodePortVisibility.NotEquals(EditDeleteOperation, "Delete") },
                CheckOldValue, ExpectedOldValue],
            [QueryValueOutput, ExistsOutput, TextOutput, ResultCount, ChangedOutput]),
        ["Config.Xml.Edit"] = Set(
            [MultilineText(), XPathInput, Namespaces, ExpectedMatches,
                PatchCommonPorts.Operation("SetValue", ["Query", .. Enum.GetNames<XmlPatchOperation>()]),
                new NodeInputDeclaration("Value", NodePortType.Text, string.Empty) { Multiline = true },
                new NodeInputDeclaration("Attribute Name", NodePortType.Text, string.Empty),
                CheckOldValue, ExpectedOldValue],
            [QueryValueOutput, QueryValuesOutput, QueryCountOutput, TextOutput, ChangedOutput]),
        ["File.Text.Publish"] = Set(
            [new NodeInputDeclaration("Output Path", NodePortType.Path) { Required = true },
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding],
            [new NodeOutputDeclaration("Path", NodePortType.Path)])
    };

    internal static bool TryGetSet(string typeKey, out NodePortSet set) => Sets.TryGetValue(typeKey, out set!);

    /// <summary>
    /// Attaches the declared panel flags (required, advanced, configuration semantics, visibility) to the node ports.
    /// Matching the old behavior, flags are applied only at the registrar Prepare boundary; directly constructed nodes stay bare.
    /// <para>把声明表中的面板旗标（必填、高级、配置语义、可见性）附加到节点端口。与旧行为一致，旗标只由注册表 Prepare 边界应用，直接构造的节点保持裸端口。</para>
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

    private static NodePortSet ImageFileAttributes()
    {
        var operation = PatchCommonPorts.Operation("Read", ["Read", "Set"]);
        var guard = PatchCommonPorts.OperationCheckOldValue(operation, "Set");
        var capacity = PatchCommonPorts.OperationImageCapacity(operation, "Set");
        var budget = PatchCommonPorts.OperationExtractionBudget(operation, "Set");
        return Set(
            [RequiredPath("Node_Patch_ImageAttributesHint"), operation, FileSystemChoice("EXT4"), ImagePath("/build.prop"),
                new NodeInputDeclaration(UidTitle, NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Set") },
                new NodeInputDeclaration(GidTitle, NodePortType.Text, "0") { VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Set") },
                new NodeInputDeclaration(ModeTitle, NodePortType.Text, "0644") { VisibleWhen = NodePortVisibility.MayEqualAny(operation, "Set") },
                guard,
                PatchCommonPorts.GuardedExpectedField("Expected UID", "0", operation, guard, "Set"),
                PatchCommonPorts.GuardedExpectedField("Expected GID", "0", operation, guard, "Set"),
                PatchCommonPorts.GuardedExpectedField("Expected Mode", "0644", operation, guard, "Set"),
                capacity, budget],
            [UidOutput, GidOutput, ModeOutput, ChangedOutput]);
    }

    /// <summary>
    /// One image text node covering the whole-file read, edit and stage decisions through <c>Operation</c>. Only the
    /// write-only fields (text, encoding, hash guard, capacity and extraction budget) stay hidden while the node reads.
    /// <para>一个镜像文本节点通过 <c>Operation</c> 覆盖整文件读取、编辑与暂存三种决策。读取时隐藏仅写入相关的字段
    /// （文本、编码、哈希校验、镜像容量与解压预算）。</para>
    /// </summary>
    private static NodePortSet ImageText()
    {
        var operation = PatchCommonPorts.Operation("Read", ["Read", "Write"]);
        return Set(
            [RequiredPath("Node_Patch_ImageWriteTextHint"), operation, FileSystemChoice("EXT4"), ImagePath("/build.prop"),
                PatchCommonPorts.OperationText(operation, "Write"),
                PatchCommonPorts.OperationEncoding(operation, "Write"),
                PatchCommonPorts.OperationExpectedHash(operation, "Write"),
                PatchCommonPorts.OperationImageCapacity(operation, "Write"),
                PatchCommonPorts.OperationExtractionBudget(operation, "Write")],
            [TextOutput, EncodingOutput, HashOutput, ChangedOutput]);
    }

    /// <summary>
    /// One extended-attribute node covering read, set and delete through <c>Operation</c>. The write-only fields follow
    /// the operation, and the expected presence/value guard is only offered when the old-value check can consume it.
    /// <para>一个扩展属性节点通过 <c>Operation</c> 覆盖读取、设置与删除。仅写入相关字段跟随操作显示，
    /// 预期存在/预期值守卫只有在旧值校验能消费它时才提供。</para>
    /// </summary>
    private static NodePortSet ImageXattr()
    {
        return Set(
            [RequiredPath("Node_Patch_ImageXattrEditHint"), FileSystemChoice("EXT4"), ImagePath("/build.prop"), XattrOperation,
                XattrAttributeName, XattrHexValue, XattrCheckOldValue, XattrExpectedExists, XattrExpectedHexValue,
                XattrImageCapacity, XattrExtractionBudget],
            [DataOutput, ExistsOutput, ChangedOutput]);
    }

    private static NodePortSet FileContexts()
    {
        return Set(
            [MultilineText("Node_Patch_FileContextHint"),
                new NodeInputDeclaration("Path Expression", NodePortType.Text, string.Empty),
                new NodeInputDeclaration("File Kind", NodePortType.Text, "Any")
                {
                    Choices = ["Any", "Regular", "Directory", "Symlink", "Block", "Character", "Pipe", "Socket"]
                },
                FileContextsOperation,
                new NodeInputDeclaration("Context", NodePortType.Text, "u:object_r:vendor_file:s0"),
                CheckOldValue, ExpectedOldValue],
            [ContextOutput, TextOutput, ResultCount, ChangedOutput]);
    }

    private static NodePortSet FsConfig()
    {
        return Set(
            [MultilineText("Node_Patch_FsConfigHint"),
                new NodeInputDeclaration("Image Path", NodePortType.Text, string.Empty),
                FsConfigOperation,
                UidInput(), GidInput(), ModeInput(), CheckOldValue, ExpectedUid, ExpectedGid, ExpectedMode],
            [UidOutput, GidOutput, ModeOutput, TextOutput, ResultCount, ChangedOutput]);
    }

    private static NodePortSet InitRc(string typeKey)
    {
        if (typeKey == "Config.InitRc.FindReferences")
        {
            return Set(
                [MultilineText("Node_Patch_InitRcReferencesHint"), ExternalServices],
                [new NodeOutputDeclaration("References Valid", NodePortType.Boolean), new NodeOutputDeclaration("Services", NodePortType.Any),
                    new NodeOutputDeclaration("Missing Services", NodePortType.Any), new NodeOutputDeclaration("Dynamic References", NodePortType.Any),
                    new NodeOutputDeclaration("Invalid References", NodePortType.Any), new NodeOutputDeclaration("Ambiguous Services", NodePortType.Any),
                    ResultCount]);
        }
        if (typeKey == "Config.InitRc.AddSection")
        {
            return Set(
                [MultilineText("Node_Patch_InitRcAddSectionHint"), new NodeInputDeclaration("Section Text", NodePortType.Text, string.Empty) { Multiline = true }],
                ResultOutputs());
        }
        var hint = typeKey switch
        {
            "Config.InitRc.AddCommand" => "Node_Patch_InitRcAddHint",
            "Config.InitRc.EditHeader" => "Node_Patch_InitRcHeaderHint",
            "Config.InitRc.EditArgument" => "Node_Patch_InitRcArgumentHint",
            _ => "Node_Patch_InitRcHint"
        };
        List<NodeInputDeclaration> inputs = [
            MultilineText(hint),
            typeKey == "Config.InitRc.AddCommand" ? AddCommandSectionKind : SectionKind,
            Selector
        ];
        if (typeKey == "Config.InitRc.EditHeader")
        {
            inputs.Add(PatchCommonPorts.Text("Replacement", multiline: true));
            inputs.Add(CheckOldValue);
            inputs.Add(ExpectedOldValue);
            return Set(inputs, ResultOutputs());
        }
        if (typeKey == "Config.InitRc.AddCommand")
        {
            var placement = new NodeInputDeclaration("Placement", NodePortType.Text, "End")
            {
                Choices = Enum.GetNames<InitRcInsertion>(),
                HintResourceKey = "Node_Patch_InitRcPlacementHint"
            };
            inputs.Add(new NodeInputDeclaration("Statement", NodePortType.Text, string.Empty) { Multiline = true });
            inputs.Add(IdentityArguments);
            inputs.Add(ExpectedSections);
            inputs.Add(placement);
            inputs.Add(new NodeInputDeclaration("Anchor Statement", NodePortType.Text, string.Empty)
            {
                Multiline = true,
                VisibleWhen = NodePortVisibility.NotEquals(placement, "End")
            });
            return Set(inputs, ResultOutputs());
        }
        inputs.Add(Directive);
        inputs.Add(ExpectedSections);
        inputs.Add(ExpectedMatches);
        if (typeKey == "Config.InitRc.EditArgument")
        {
            inputs.Add(new NodeInputDeclaration("Argument Index", NodePortType.Number, 0d));
            inputs.Add(new NodeInputDeclaration("Value", NodePortType.Text, string.Empty) { Multiline = true });
            inputs.Add(CheckOldValue);
            inputs.Add(ExpectedOldValue);
            return Set(inputs, ResultOutputs());
        }
        if (typeKey == "Config.InitRc.EditCommand")
        {
            inputs.Add(InitRcEditCommandOperation);
            inputs.Add(new NodeInputDeclaration("Replacement", NodePortType.Text, string.Empty)
            {
                Multiline = true,
                VisibleWhen = NodePortVisibility.NotEquals(InitRcEditCommandOperation, "Delete")
            });
            inputs.Add(CheckOldValue);
            inputs.Add(ExpectedOldValue);
            return Set(inputs, ResultOutputs());
        }
        return Set(inputs, QueryOutputs());
    }

    private static NodePortSet InitRcEdit()
    {
        return Set(
            [MultilineText("Node_Patch_InitRcEditHint"),
                InitRcEditOperation, InitRcSection, InitRcSelector, InitRcDirective, InitRcReplacement,
                InitRcArgumentIndex, InitRcArgumentValue, InitRcSectionText, InitRcStatement,
                InitRcIdentityArguments, InitRcEditPlacement, InitRcAnchorStatement,
                InitRcExternalServiceNames, InitRcSectionCount, InitRcMatchCount,
                InitRcOldValueCheck, InitRcOldValue,
                InitRcEditCommandMode],
            [InitRcTextOutput, InitRcCountOutput, InitRcChangedOutput, InitRcValueOutput, InitRcValuesOutput,
                InitRcReferencesValidOutput, InitRcServicesOutput, InitRcMissingServicesOutput,
                InitRcDynamicReferencesOutput, InitRcInvalidReferencesOutput, InitRcAmbiguousServicesOutput]);
    }

    private static string TextValue(FlowNodeViewModel node, string title)
        => PatchCommonPorts.TextValue(node, title);

    private static NodePortSet Fstab()
    {
        return Set(
            [MultilineText("Node_Patch_FstabHint"), MountPoint,
                new NodeInputDeclaration("Block Device", NodePortType.Text, "system"),
                new NodeInputDeclaration("File System", NodePortType.Text, "ext4"),                new NodeInputDeclaration("Mount Options", NodePortType.Text, "ro"),
                new NodeInputDeclaration("Fs Mgr Flags", NodePortType.Text, "wait,logical"),
                FileSystemFilter, FstabField, ExpectedMatches, FstabOperationDeclaration,
                new NodeInputDeclaration("Value", NodePortType.Text, string.Empty)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(FstabOperationDeclaration, "SetValue", "SetFlag")
                },
                new NodeInputDeclaration("Flag Name", NodePortType.Text, string.Empty)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(FstabOperationDeclaration, "SetFlag", "DeleteFlag")
                },
                CheckOldValue, ExpectedOldValue],
            [QueryValueOutput, QueryValuesOutput, QueryCountOutput, TextOutput, ChangedOutput]);
    }


    /// <summary>
    /// One binary node covering pattern lookup and pattern replacement through <c>Operation</c>. <c>Search</c> and
    /// <c>Find</c> are the same read-only lookup under both historical names; only <c>Replace</c> adds the replacement
    /// fields and stages the rewritten content.
    /// <para>一个二进制节点通过 <c>Operation</c> 覆盖模式查找与模式替换。<c>Search</c> 与 <c>Find</c> 是同一只读查找的两个
    /// 历史名称；只有 <c>Replace</c> 才追加替换字段并暂存改写后的内容。</para>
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
                new NodeInputDeclaration("Find Mask", NodePortType.Text, string.Empty) {},
                replacement, replaceMask,
                new NodeInputDeclaration("Start Offset", NodePortType.Text, "0") {},
                new NodeInputDeclaration("Search Length", NodePortType.Text, "-1") {},
                new NodeInputDeclaration("Alignment", NodePortType.Text, "1") {},
                new NodeInputDeclaration("Skip Matches", NodePortType.Text, "0") {},
                ExpectedMatches],
            [new NodeOutputDeclaration("Offsets", NodePortType.Any), ResultCount]);
    }

    private static NodePortSet Structured(bool isJson)
    {
        List<NodeInputDeclaration> inputs = [
            MultilineText(isJson ? "Node_Patch_JsonHint" : "Node_Patch_IniHint")
        ];
        if (isJson)
        {
            inputs.Add(new NodeInputDeclaration("JSON Pointer", NodePortType.Text, string.Empty));
        }
        else
        {
            inputs.Add(new NodeInputDeclaration("Section", NodePortType.Text, string.Empty));
            inputs.Add(new NodeInputDeclaration("Key", NodePortType.Text, string.Empty));
        }
        inputs.Add(EditDeleteOperation);
        inputs.Add(new NodeInputDeclaration(isJson ? "JSON Value" : "Value", NodePortType.Text, isJson ? "null" : string.Empty)
        {
            Multiline = isJson,
            VisibleWhen = NodePortVisibility.NotEquals(EditDeleteOperation, "Delete")
        });
        inputs.Add(new NodeInputDeclaration("Allow Create", NodePortType.Boolean, false)
        {
            VisibleWhen = NodePortVisibility.NotEquals(EditDeleteOperation, "Delete")
        });
        inputs.Add(CheckOldValue);
        inputs.Add(new NodeInputDeclaration(isJson ? "Expected Old JSON" : "Expected Old Value", NodePortType.Text, isJson ? "null" : string.Empty)
        {
            Multiline = isJson,
            VisibleWhen = NodePortVisibility.IsOn(CheckOldValue)
        });
        return Set(inputs, isJson
            ? [JsonValueOutput, ExistsOutput, TextOutput, ResultCount, ChangedOutput]
            : [QueryValueOutput, ExistsOutput, TextOutput, ResultCount, ChangedOutput]);
    }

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

    /// <summary>
    /// Unified configuration editor: one node addresses every supported configuration format through the
    /// <c>Format</c> selector and performs the requested operation through <c>Operation</c>. <c>auto</c> detects the
    /// format from the text and demands an explicit format when nothing is recognised; the addressing ports of each
    /// format stay hidden until that format is selected or detected, so the panel shows only the fields it understands.
    /// <para>统一配置编辑器：一个节点通过 <c>Format</c> 选择器覆盖全部受支持的配置格式，并通过 <c>Operation</c> 执行所需操作。
    /// <c>auto</c> 从文本探测格式，无法识别时要求显式指定格式；各格式的寻址端口在选中或探测到该格式前保持隐藏，
    /// 面板只展示该格式能理解的字段。</para>
    /// </summary>
    private static NodePortSet ConfigEdit()
    {
        var format = new NodeInputDeclaration("Format", NodePortType.Text, PatchConfigFormat.Auto)
        {
            Choices = ConfigFormats,
            HintResourceKey = "Node_Patch_ConfigFormatHint"
        };
        var operation = PatchCommonPorts.Operation("Query", ConfigOperations);
        var text = PatchCommonPorts.Text("Text", multiline: true);
        var memo = new PatchConfigFormat.DetectionMemo();

        static string TextOf(FlowNodeViewModel node, NodeInputDeclaration port)
            => Convert.ToString(node.Input.First(input => input.Title == port.Title).Data
                ?? node.Input.First(input => input.Title == port.Title).InitialValue, CultureInfo.InvariantCulture) ?? string.Empty;

        string EffectiveFormat(FlowNodeViewModel node)
        {
            var configured = PatchConfigFormat.Normalize(TextOf(node, format));
            return configured == PatchConfigFormat.Auto
                ? memo.Resolve(node, TextOf(node, text)) ?? string.Empty
                : configured;
        }

        bool ForFormat(FlowNodeViewModel node, params ReadOnlySpan<string> formats)
        {
            var current = EffectiveFormat(node);
            if (current.Length == 0)
            {
                return false;
            }
            foreach (var candidate in formats)
            {
                if (string.Equals(current, candidate, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        bool ForOperation(FlowNodeViewModel node, params ReadOnlySpan<string> operations)
            => NodePortVisibility.MayEqualAny(operation, operations.ToArray())(node);

        var target = new NodeInputDeclaration("Target", NodePortType.Text, string.Empty)
        {
            HintResourceKey = "Node_Patch_ConfigTargetHint",
            VisibleWhen = node => ForFormat(node, "json")
        };
        var xpath = new NodeInputDeclaration("XPath", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "xml")
        };
        var namespaces = new NodeInputDeclaration("Namespaces", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "xml")
        };
        var attributeName = new NodeInputDeclaration("Attribute Name", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "xml") && ForOperation(node, "SetAttribute")
        };
        var section = new NodeInputDeclaration("Section", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "ini")
        };
        var key = new NodeInputDeclaration("Key", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "ini", "prop")
        };
        var mountPoint = new NodeInputDeclaration("Mount Point", NodePortType.Text, "/system")
        {
            VisibleWhen = node => ForFormat(node, "fstab")
        };
        var blockDevice = new NodeInputDeclaration("Block Device", NodePortType.Text, "system")
        {
            VisibleWhen = node => ForFormat(node, "fstab") && ForOperation(node, "Add")
        };
        var fileSystem = new NodeInputDeclaration("File System Type", NodePortType.Text, "ext4")
        {
            VisibleWhen = node => ForFormat(node, "fstab")
        };
        var mountOptions = new NodeInputDeclaration("Mount Options", NodePortType.Text, "ro")
        {
            VisibleWhen = node => ForFormat(node, "fstab") && ForOperation(node, "Add")
        };
        var fsMgrFlags = new NodeInputDeclaration("Fs Mgr Flags", NodePortType.Text, "wait,logical")
        {
            VisibleWhen = node => ForFormat(node, "fstab") && ForOperation(node, "Add")
        };
        var field = new NodeInputDeclaration("Field", NodePortType.Text, "FsMgrFlags")
        {
            Choices = Enum.GetNames<FstabField>(),
            VisibleWhen = node => ForFormat(node, "fstab")
        };
        var flagName = new NodeInputDeclaration("Flag Name", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "fstab") && ForOperation(node, "SetFlag", "DeleteFlag")
        };
        var sectionKind = new NodeInputDeclaration("Section Kind", NodePortType.Text, "Service")
        {
            Choices = Enum.GetNames<InitRcSection>(),
            VisibleWhen = node => ForFormat(node, "initrc")
        };
        var selector = new NodeInputDeclaration("Selector", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "initrc")
        };
        var directive = new NodeInputDeclaration("Directive", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "Query", "Replace", "Delete")
        };
        var externalServices = new NodeInputDeclaration("External Services", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "FindReferences")
        };
        var sectionText = new NodeInputDeclaration("Section Text", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "AddSection")
        };
        var statement = new NodeInputDeclaration("Statement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "AddCommand")
        };
        var identityArguments = new NodeInputDeclaration("Identity Arguments", NodePortType.Number, 0d)
        {
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "AddCommand")
        };
        var placement = new NodeInputDeclaration("Placement", NodePortType.Text, "End")
        {
            Choices = Enum.GetNames<InitRcInsertion>(),
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "AddCommand")
        };
        var anchor = new NodeInputDeclaration("Anchor Statement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "AddCommand")
                && !string.Equals(TextOf(node, placement), "End", StringComparison.Ordinal)
        };
        var argumentIndex = new NodeInputDeclaration("Argument Index", NodePortType.Number, 0d)
        {
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "EditArgument")
        };
        var value = new NodeInputDeclaration("Value", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "json", "ini", "prop", "xml", "fstab", "initrc")
                && ForOperation(node, "Set", "SetAttribute", "AppendElement", "SetFlag", "EditHeader", "EditArgument", "Replace")
        };
        var find = new NodeInputDeclaration("Find", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "text") && ForOperation(node, "Replace", "InsertBefore", "InsertAfter", "Delete")
        };
        var replacement = new NodeInputDeclaration("Replacement", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = node => ForFormat(node, "text") && ForOperation(node, "Replace", "InsertBefore", "InsertAfter")
        };
        var regex = new NodeInputDeclaration("Regex", NodePortType.Boolean, false)
        {
            VisibleWhen = node => ForFormat(node, "text") && ForOperation(node, "Replace", "InsertBefore", "InsertAfter", "Delete")
        };

        bool ChecksOldValue(FlowNodeViewModel node)
            => ForFormat(node, "json", "ini", "prop", "xml", "fstab", "initrc")
                && ForOperation(node, "Set", "Delete", "Replace", "SetAttribute", "AppendElement", "SetFlag", "DeleteFlag", "DeleteEntry", "EditHeader", "EditArgument");

        var allowCreate = new NodeInputDeclaration("Allow Create", NodePortType.Boolean, false)
        {
            VisibleWhen = node => ForFormat(node, "json", "ini", "prop") && ForOperation(node, "Set")
        };
        var checkOldValue = new NodeInputDeclaration("Check Old Value", NodePortType.Boolean, false)
        {
            VisibleWhen = ChecksOldValue
        };
        var expectedOldValue = new NodeInputDeclaration("Expected Old Value", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => NodePortVisibility.IsOn(checkOldValue)(node) && ChecksOldValue(node)
        };
        var expectedMatches = new NodeInputDeclaration("Expected Matches", NodePortType.Number, 1d)
        {
            VisibleWhen = node => ForFormat(node, "text", "xml", "initrc", "fstab")
        };
        var expectedSections = new NodeInputDeclaration("Expected Sections", NodePortType.Number, 1d)
        {
            VisibleWhen = node => ForFormat(node, "initrc") && ForOperation(node, "Query", "Replace", "Delete", "AddCommand", "EditArgument", "EditHeader")
        };

        return Set(
            [format, operation, text, target, xpath, namespaces, attributeName, section, key, mountPoint, blockDevice,
                fileSystem, mountOptions, fsMgrFlags, field, flagName, sectionKind, selector, directive, externalServices,
                sectionText, statement, identityArguments, placement, anchor, argumentIndex, value, find, replacement,
                regex, allowCreate, checkOldValue, expectedOldValue, expectedMatches, expectedSections],
            [TextOutput, ResultCount, ChangedOutput, QueryValueOutput, QueryValuesOutput, ExistsOutput,
                InitRcReferencesValidOutput, InitRcServicesOutput, InitRcMissingServicesOutput,
                InitRcDynamicReferencesOutput, InitRcInvalidReferencesOutput, InitRcAmbiguousServicesOutput]);
    }
}