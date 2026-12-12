using UotanStudio.Core;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Declarative port table for the consolidated container-domain nodes. Each merged node publishes one dispatch
/// selector plus the union of the ports its original nodes declared, so a port keeps the title, type and required
/// flag it had before the merge. The format selector is generated from
/// <see cref="FormatDetector.RegisteredHandlers"/>, therefore a newly registered format can never be missing from
/// the offered choices. Ports whose relevance depends on the selector carry a
/// <see cref="NodeInputDeclaration.VisibleWhen"/> rule composed from <see cref="NodePortVisibility"/>; ports
/// carrying a value stay visible and are evaluated at execution time.
/// <para>收敛后的容器域节点声明式端口表。每个合并节点只发布一个分派选择器，以及其原始节点所声明端口的并集，
/// 使端口在合并后保留原有的标题、类型与必填标记。格式选择器由 <see cref="FormatDetector.RegisteredHandlers"/>
/// 生成，因此新注册的格式不会从候选项中缺失。相关性取决于选择器的端口携带由 <see cref="NodePortVisibility"/>
/// 组合出的 <see cref="NodeInputDeclaration.VisibleWhen"/> 规则；承载取值的端口保持可见，并在执行期求值。</para>
/// </summary>
internal static class ContainerNodePorts
{
    /// <summary>Title of the operation selector used by the close node.<para>关闭节点使用的操作选择器标题。</para></summary>
    internal const string OperationTitle = "Operation";

    /// <summary>Operation value that repacks a directory into the format named by its repack metadata.
    /// <para>把目录按重打包元数据记录的格式回打包的操作取值。</para></summary>
    internal const string RepackOperation = "Repack";

    /// <summary>Operation value that synthesizes a super image from a partition list.
    /// <para>由分区清单合成 super 镜像的操作取值。</para></summary>
    internal const string SynthesizeOperation = "Synthesize";

    /// <summary>Format value that asks for automatic detection or inference.<para>请求自动探测或推断的格式取值。</para></summary>
    internal const string AutoFormat = "auto";

    /// <summary>All close operations in dispatch order.<para>按分派顺序排列的全部关闭操作。</para></summary>
    internal static readonly string[] CloseOperations = [RepackOperation, SynthesizeOperation];

    private static readonly Lazy<string[]> RegisteredFormats = new(BuildFormatChoices);

    /// <summary>
    /// Gets the format choices rendered on the format selector: <c>auto</c> followed by every registered format name.
    /// <para>获取格式选择器上呈现的候选项：<c>auto</c> 后跟全部已注册的格式名称。</para>
    /// </summary>
    /// <value>The stable, ordinal-sorted choice list; registration runs on first use.
    /// <para>稳定的、按序数排序的候选列表；首次使用时完成注册。</para></value>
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
    /// Attaches the declared required flags and visibility rules to a node's input ports.
    /// <para>把声明的必填标记与可见性规则附加到节点的输入端口。</para>
    /// </summary>
    /// <param name="node">The node whose ports receive the declared flags.<para>接收声明旗标的节点。</para></param>
    /// <param name="ports">The declaration table that owns the node's ports.<para>拥有该节点端口的声明表。</para></param>
    internal static void Apply(FlowNodeViewModel node, NodePortSet ports)
    {
        foreach (var declaration in ports.Inputs)
        {
            if (node.Input.FirstOrDefault(port => string.Equals(port.Title, declaration.Title, StringComparison.Ordinal))
                is not { } port)
            {
                continue;
            }

            port.IsRequired = declaration.Required;
            port.IsConfiguration = declaration.IsConfiguration;
            port.IsVisibleWhen = declaration.VisibleWhen;
        }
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

        Apply(node, ports);
        return node;
    }
}