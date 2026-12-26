using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static partial class PatchNodePorts
{
    private const string FileSystemChoiceTitle = "File System";

    private const string ImagePathTitle = "Image Path";

    private static readonly NodeInputDeclaration ExpectedHash =
        new("Expected Hash", NodePortType.Text, string.Empty);

    private static readonly NodeInputDeclaration ImageCapacity =
        new("Image Capacity", NodePortType.Text, string.Empty) { HintResourceKey = "Node_Patch_ImageCapacityHint" };

    private static readonly NodeInputDeclaration ExtractionBudget =
        new("Extraction Budget", NodePortType.Text, PatchCommonPorts.DefaultExtractionBudget);

    private static readonly NodeInputDeclaration ImageEditsInput =
        new("Image Edits", NodePortType.ImageEdits) { HintResourceKey = "Node_Patch_ImageBatchHint" };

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
            VisibleWhen = node => NodePortVisibility.MayEqualAny(XattrOperation, "Set", "Delete")(node)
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

    private static readonly NodeOutputDeclaration ImageEditsOutput = new("Image Edits", NodePortType.ImageEdits);

    private static NodeInputDeclaration FileSystemChoice(string initialValue)
        => new(FileSystemChoiceTitle, NodePortType.Text, initialValue) { Choices = PatchCommonPorts.ImageFileSystems };

    private static NodeInputDeclaration ImagePath(string initialValue)
        => new(ImagePathTitle, NodePortType.Text, initialValue);

    private static void AddImagePorts(Dictionary<string, NodePortSet> sets)
    {
        sets.Add("Image.Text", ImageText());
        sets.Add("Image.Edit.CollectText", Set(
            [ImageEditsInput, ImagePath("/build.prop"),
                PatchCommonPorts.Text("Text", multiline: true),
                TextEncoding, ExpectedHash],
            [ImageEditsOutput, ResultCount]));
        sets.Add("Image.Edit.Apply", Set(
            [ImageEditsInput with { Required = true }, RequiredPath(), FileSystemChoice("EXT4"), ImageCapacity, ExtractionBudget],
            [ChangedOutput]));
        sets.Add("Image.File.ReadAttributes", Set(
            [RequiredPath("Node_Patch_ImageAttributesHint"), FileSystemChoice("EXT4"), ImagePath("/build.prop")],
            [UidOutput, GidOutput, ModeOutput]));
        sets.Add("Image.File.SetAttributes", Set(
            [RequiredPath("Node_Patch_ImageAttributesHint"), FileSystemChoice("EXT4"), ImagePath("/build.prop"),
                UidInput(), GidInput(), ModeInput(), CheckOldValue, ExpectedUid, ExpectedGid, ExpectedMode,
                ImageCapacity, ExtractionBudget],
            [ChangedOutput]));
        sets.Add("Image.File.Attributes", ImageFileAttributes());
        sets.Add("Image.Xattr", ImageXattr());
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
}