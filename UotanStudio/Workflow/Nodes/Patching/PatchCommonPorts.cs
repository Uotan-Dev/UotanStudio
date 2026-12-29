using System.Globalization;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class PatchCommonPorts
{
    internal static readonly string[] FileKinds =
        ["Any", "Regular", "Directory", "Symlink", "Block", "Character", "Pipe", "Socket"];

    internal static readonly string[] TextEncodings = ["utf8", "utf8-bom", "utf16-le", "utf16-be"];

    internal static readonly string[] ImageFileSystems = ["EXT4", "EROFS"];

    internal const string DefaultExtractionBudget = "68719476736";

    internal const string OperationTitle = "Operation";

    internal const string ReplaceOperation = "Replace";

    /// <summary>
    /// Gets a required image path input.
    /// <para>获取必填的镜像内路径输入。</para>
    /// </summary>
    /// <param name="hint">Optional localized hint resource key. <para>可选的本地化提示资源键。</para></param>
    /// <returns>A fresh declaration, because the hint varies per node. <para>新的声明，因为提示按节点变化。</para></returns>
    internal static NodeInputDeclaration Path(string? hint = null)
        => new("Path", NodePortType.Path) { Required = true, HintResourceKey = hint };

    /// <summary>
    /// Gets a multiline text input.
    /// <para>获取多行文本输入。</para>
    /// </summary>
    /// <param name="hint">Optional localized hint resource key. <para>可选的本地化提示资源键。</para></param>
    /// <returns>A fresh declaration, because the hint varies per node. <para>新的声明，因为提示按节点变化。</para></returns>
    internal static NodeInputDeclaration MultilineText(string? hint = null)
        => new("Text", NodePortType.Text, string.Empty) { Multiline = true, HintResourceKey = hint };

    /// <summary>
    /// Gets a text input with the given title, ordinary or multiline, and an optional hint.
    /// <para>获取具有给定标题的文本输入，单行或多行，并可带提示。</para>
    /// </summary>
    /// <param name="title">Port title. <para>端口标题。</para></param>
    /// <param name="multiline">Whether the editor accepts line breaks. <para>编辑器是否接受换行。</para></param>
    /// <param name="hint">Optional localized hint resource key. <para>可选的本地化提示资源键。</para></param>
    /// <returns>The declaration. <para>声明。</para></returns>
    internal static NodeInputDeclaration Text(string title, bool multiline = false, string? hint = null)
        => new(title, NodePortType.Text, string.Empty) { Multiline = multiline, HintResourceKey = hint };

    /// <summary>
    /// Gets an operation selector over the given choices.
    /// <para>获取在给定选项上取值的操作选择器。</para>
    /// </summary>
    /// <param name="initialValue">Initial selection. <para>初始选中项。</para></param>
    /// <param name="choices">Stable choice list. <para>稳定选项列表。</para></param>
    /// <returns>A fresh declaration, because the operation vocabulary differs per node. <para>新的声明，因为各节点的操作词表不同。</para></returns>
    internal static NodeInputDeclaration Operation(string initialValue, IReadOnlyList<string> choices)
        => new(OperationTitle, NodePortType.Text, initialValue) { Choices = choices };

    /// <summary>
    /// Gets a required workspace input.
    /// <para>获取必填的工作区输入。</para>
    /// </summary>
    /// <returns>The declaration. <para>声明。</para></returns>
    internal static NodeInputDeclaration Workspace()
        => new("Workspace", NodePortType.PatchWorkspace) { Required = true };

    /// <summary>
    /// Gets a required relative path input.
    /// <para>获取必填的相对路径输入。</para>
    /// </summary>
    /// <returns>The declaration. <para>声明。</para></returns>
    internal static NodeInputDeclaration RelativePath()
        => new("Relative Path", NodePortType.Text, string.Empty) { Required = true };

    /// <summary>
    /// Gets the text input available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的文本输入。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationText(NodeInputDeclaration operation, params string[] values)
        => new("Text", NodePortType.Text, string.Empty)
        {
            Multiline = true,
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the text encoding selector available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的文本编码选择器。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationEncoding(NodeInputDeclaration operation, params string[] values)
        => new("Encoding", NodePortType.Text, "utf8")
        {
            Choices = TextEncodings,
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the expected hash input available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的期望哈希输入。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationExpectedHash(NodeInputDeclaration operation, params string[] values)
        => new("Expected Hash", NodePortType.Text, string.Empty)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the image capacity input available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的镜像容量输入。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationImageCapacity(NodeInputDeclaration operation, params string[] values)
        => new("Image Capacity", NodePortType.Text, string.Empty)
        {
            HintResourceKey = "Node_Patch_ImageCapacityHint",
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the extraction budget input available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的解压预算输入。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationExtractionBudget(NodeInputDeclaration operation, params string[] values)
        => new("Extraction Budget", NodePortType.Text, DefaultExtractionBudget)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the "allow create" switch available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的"允许创建"开关。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationAllowCreate(NodeInputDeclaration operation, params string[] values)
        => new("Allow Create", NodePortType.Boolean, false)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the "check old value" guard available while the node's operation may equal any of the given values.
    /// <para>获取在该节点操作可能等于任一给定值时可用的"检查旧值"守卫。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads <paramref name="operation"/>. <para>规则读取 <paramref name="operation"/> 的声明。</para></returns>
    internal static NodeInputDeclaration OperationCheckOldValue(NodeInputDeclaration operation, params string[] values)
        => new("Check Old Value", NodePortType.Boolean, false)
        {
            VisibleWhen = NodePortVisibility.MayEqualAny(operation, values)
        };

    /// <summary>
    /// Gets the expected old value input, visible while the given guard is on and the node's operation may equal any
    /// of the given values.
    /// <para>获取期望旧值输入，在给定守卫开启且该节点操作可能等于任一给定值时可见。</para>
    /// </summary>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="guard">The check-old-value declaration on the same node. <para>同一节点上的检查旧值声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads both controlling declarations. <para>规则读取两个控制声明的声明。</para></returns>
    internal static NodeInputDeclaration GuardedExpectedOldValue(
        NodeInputDeclaration operation,
        NodeInputDeclaration guard,
        params string[] values)
        => new("Expected Old Value", NodePortType.Text, string.Empty)
        {
            VisibleWhen = node => NodePortVisibility.IsOn(guard)(node)
                && NodePortVisibility.MayEqualAny(operation, values)(node)
        };

    /// <summary>
    /// Gets one of the expected ownership/metadata inputs (UID, GID or mode), visible while the given guard is on and
    /// the node's operation may equal any of the given values.
    /// <para>获取期望归属/元数据输入之一（UID、GID 或 Mode），在给定守卫开启且该节点操作可能等于任一给定值时可见。</para>
    /// </summary>
    /// <param name="title">Port title of the expected field. <para>期望字段的端口标题。</para></param>
    /// <param name="initialValue">Default expected value. <para>默认期望值。</para></param>
    /// <param name="operation">The operation declaration on the node that owns the port. <para>拥有该端口的节点上的操作声明。</para></param>
    /// <param name="guard">The check-old-value declaration on the same node. <para>同一节点上的检查旧值声明。</para></param>
    /// <param name="values">The operations that keep the port visible. <para>保持端口可见的操作。</para></param>
    /// <returns>A declaration whose rule reads both controlling declarations. <para>规则读取两个控制声明的声明。</para></returns>
    internal static NodeInputDeclaration GuardedExpectedField(
        string title,
        string initialValue,
        NodeInputDeclaration operation,
        NodeInputDeclaration guard,
        params string[] values)
        => new(title, NodePortType.Text, initialValue)
        {
            VisibleWhen = node => NodePortVisibility.IsOn(guard)(node)
                && NodePortVisibility.MayEqualAny(operation, values)(node)
        };

    /// <summary>
    /// Reads the constant text currently declared for the port with the given title.
    /// <para>读取给定标题端口上当前声明的常量文本。</para>
    /// </summary>
    /// <param name="node">The node whose inputs are read. <para>被读取输入的节点。</para></param>
    /// <param name="title">Port title to read. <para>要读取的端口标题。</para></param>
    /// <returns>The declared text, or an empty string when no constant is declared. <para>声明的文本；未声明常量时为空字符串。</para></returns>
    internal static string TextValue(FlowNodeViewModel node, string title)
        => Convert.ToString(node.Input.First(input => input.Title == title).InitialValue, CultureInfo.InvariantCulture)
            ?? string.Empty;
}