using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class ContainerNodePorts
{
    internal const string OperationTitle = "Operation";

    internal const string RepackOperation = "Repack";

    internal const string SynthesizeOperation = "Synthesize";

    internal const string AutoFormat = "auto";

    internal static readonly string[] CloseOperations = [RepackOperation, SynthesizeOperation];

    private static readonly Lazy<string[]> RegisteredFormats = new(BuildFormatChoices);

    internal static IReadOnlyList<string> FormatChoices => RegisteredFormats.Value;

    private static string[] BuildFormatChoices()
    {
        FirmwareFormatRegistry.RegisterAll();
        return
        [
            AutoFormat,
            .. FormatDetector.RegisteredHandlers
                .Select(handler => handler.FormatName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
        ];
    }

    /// <summary>
    /// Builds the open node port set: one source path, the auto-first format selector, an optional entry selection,
    /// the metadata-only switch and an optional output directory.
    /// <para>构建打开节点端口集合：一个源路径、以 auto 开头的格式选择器、可选的条目选择、仅元数据开关与可选输出目录。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Open() => new(
        [
            new NodeInputDeclaration("Source", NodePortType.Path) { Required = true },
            new NodeInputDeclaration("Format", NodePortType.Text, AutoFormat) { Choices = FormatChoices },
            new NodeInputDeclaration("Partitions", NodePortType.Text, string.Empty),
            new NodeInputDeclaration("Metadata Only", NodePortType.Boolean, false),
            new NodeInputDeclaration("Output Dir", NodePortType.Path, Directory: true)
        ],
        [
            new NodeOutputDeclaration("Output Dir", NodePortType.Path),
            new NodeOutputDeclaration("Entries", NodePortType.List),
            new NodeOutputDeclaration("Format", NodePortType.Text),
            new NodeOutputDeclaration("Count", NodePortType.Number)
        ]);

    /// <summary>
    /// Builds the inspect node port set: the source path plus the auto-first format selector. The outputs are the
    /// structure summary, the entry list, the resolved format name and the source size; inspection never writes.
    /// <para>构建检查节点端口集合：源路径与以 auto 开头的格式选择器。输出为结构摘要、条目清单、解析出的格式名与
    /// 源文件大小；检查过程绝不写出内容。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Inspect() => new(
        [
            new NodeInputDeclaration("Source", NodePortType.Path) { Required = true },
            new NodeInputDeclaration("Format", NodePortType.Text, AutoFormat) { Choices = FormatChoices }
        ],
        [
            new NodeOutputDeclaration("Record", NodePortType.Record),
            new NodeOutputDeclaration("Entries", NodePortType.List),
            new NodeOutputDeclaration("Format", NodePortType.Text),
            new NodeOutputDeclaration("Size", NodePortType.Number)
        ]);

    /// <summary>
    /// Builds the close node port set: one operation selector, then the union of the repack ports (directory and
    /// file list) and the synthesize ports (partition list, geometry source and the optional geometry overrides,
    /// which are hidden unless the selector may name <see cref="SynthesizeOperation"/>).
    /// <para>构建关闭节点端口集合：一个操作选择器，随后是回打包端口（目录与文件清单）与合成端口（分区清单、
    /// 几何来源与可选的几何覆盖值，后者仅在选择器可能指向 <see cref="SynthesizeOperation"/> 时可见）的并集。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Close()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, RepackOperation)
        {
            Choices = CloseOperations
        };
        var repackOnly = NodePortVisibility.MayEqualAny(operation, RepackOperation);
        var synthesizeOnly = NodePortVisibility.MayEqualAny(operation, SynthesizeOperation);
        return new NodePortSet(
            [
                operation,
                new NodeInputDeclaration("Input Dir", NodePortType.Path, Directory: true)
                {
                    Required = true,
                    VisibleWhen = repackOnly
                },
                new NodeInputDeclaration("File List", NodePortType.List) { VisibleWhen = repackOnly },
                new NodeInputDeclaration("Partitions", NodePortType.Text, string.Empty)
                {
                    Required = true,
                    VisibleWhen = synthesizeOnly
                },
                new NodeInputDeclaration("Super", NodePortType.Path) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Output Path", NodePortType.Path) { Required = true },
                new NodeInputDeclaration("Format", NodePortType.Text, AutoFormat) { Choices = FormatChoices },
                new NodeInputDeclaration("Group Name", NodePortType.Text, "default") { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Device Size", NodePortType.Number, 0d) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Metadata Size", NodePortType.Number, 0d) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Slots", NodePortType.Number, 0d) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Block Size", NodePortType.Number, 0d) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Sparse", NodePortType.Boolean, true) { VisibleWhen = synthesizeOnly },
                new NodeInputDeclaration("Virtual AB", NodePortType.Boolean, false) { VisibleWhen = synthesizeOnly }
            ],
            [
                new NodeOutputDeclaration("Firmware", NodePortType.Path),
                new NodeOutputDeclaration("Format", NodePortType.Text)
            ]);
    }

    /// <summary>
    /// Creates a node with the given factory, fills it from the declared port set and attaches the declared panel
    /// flags. Every consolidated container node is built through this single path so port construction, choices and
    /// visibility rules cannot drift between the node classes.
    /// <para>按给定工厂创建节点，用声明的端口集合填充后附加声明的面板旗标。每个收敛容器节点都经这条唯一路径构建，
    /// 使端口构造、选项与可见性规则不会在各个节点类之间漂移。</para>
    /// </summary>
    /// <typeparam name="TNode">Concrete node type created by <paramref name="factory"/>.<para>由 <paramref name="factory"/> 创建的具体节点类型。</para></typeparam>
    /// <param name="ports">The declaration table the node is built from.<para>用于构建节点的声明表。</para></param>
    /// <param name="factory">Creates the empty node for the type key.<para>为该类型键创建空节点。</para></param>
    /// <returns>The fully built node.<para>构建完成的节点。</para></returns>
    internal static TNode Build<TNode>(NodePortSet ports, Func<TNode> factory) where TNode : FlowNodeViewModel
    {
        var node = factory();
        foreach (var declaration in ports.Inputs)
        {
            node.Input.Add(new NodeConnectorViewModel
            {
                Title = declaration.Title,
                PortType = declaration.PortType,
                InitialValue = declaration.InitialValue,
                IsMultiline = declaration.Multiline,
                IsDirectoryPath = declaration.Directory,
                IsRequired = declaration.Required,
                IsConfiguration = declaration.IsConfiguration,
                IsVisibleWhen = declaration.VisibleWhen,
                Choices = declaration.Choices?.Select(value => new NodePortChoice(value)).ToArray() ?? []
            });
        }

        foreach (var declaration in ports.Outputs)
        {
            node.Output.Add(new NodeConnectorViewModel
            {
                Title = declaration.Title,
                PortType = declaration.PortType,
                ValueResourcePrefix = declaration.ValueResourcePrefix,
                FlowRole = declaration.FlowRole
            });
        }

        return node;
    }
}