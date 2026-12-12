using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Declarative port table for the consolidated data-domain nodes. Each merged node publishes one dispatch selector
/// (an <c>Operation</c> or <c>Direction</c> text port) plus the union of the ports its original nodes declared, so a
/// port keeps the title, type and required flag it had before the merge. Ports whose relevance depends on the
/// selector carry a <see cref="NodeInputDeclaration.VisibleWhen"/> rule composed from
/// <see cref="NodePortVisibility"/>; ports carrying a value stay visible and are evaluated at execution time.
/// <para>收敛后的数据域节点声明式端口表。每个合并节点只发布一个分派选择器（<c>Operation</c> 或 <c>Direction</c>
/// 文本端口），以及其原始节点所声明端口的并集，使端口在合并后保留原有的标题、类型与必填标记。相关性取决于选择器的
/// 端口携带由 <see cref="NodePortVisibility"/> 组合出的 <see cref="NodeInputDeclaration.VisibleWhen"/> 规则；
/// 承载取值的端口保持可见，并在执行期求值。</para>
/// </summary>
internal static class DataNodePorts
{
    /// <summary>Title of the operation selector shared by the merged data nodes.<para>合并数据节点共用的操作选择器标题。</para></summary>
    internal const string OperationTitle = "Operation";

    /// <summary>Title of the direction selector used by the codec and cipher nodes.<para>编解码与加密节点使用的方向选择器标题。</para></summary>
    internal const string DirectionTitle = "Direction";

    /// <summary>Direction value that compresses the input bytes.<para>压缩输入字节的方向取值。</para></summary>
    internal const string CompressDirection = "Compress";

    /// <summary>Direction value that decompresses the input bytes.<para>解压输入字节的方向取值。</para></summary>
    internal const string DecompressDirection = "Decompress";

    /// <summary>Direction value that encrypts the input bytes.<para>加密输入字节的方向取值。</para></summary>
    internal const string EncryptDirection = "Encrypt";

    /// <summary>Direction value that decrypts the input bytes.<para>解密输入字节的方向取值。</para></summary>
    internal const string DecryptDirection = "Decrypt";

    /// <summary>Operation value that joins two byte sequences.<para>拼接两段字节序列的操作取值。</para></summary>
    internal const string ConcatOperation = "Concat";

    /// <summary>Operation value that extracts a byte range.<para>截取字节区间的操作取值。</para></summary>
    internal const string SliceOperation = "Slice";

    /// <summary>Operation value that reverses byte order inside each four-byte group.<para>以四字节为单位倒序排列字节的操作取值。</para></summary>
    internal const string SwapOperation = "Swap";

    /// <summary>Operation value that splits text into a list.<para>把文本切分为列表的操作取值。</para></summary>
    internal const string FromTextOperation = "FromText";

    /// <summary>Operation value that selects one list element.<para>取列表单个元素的操作取值。</para></summary>
    internal const string ElementAtOperation = "ElementAt";

    /// <summary>Operation value that counts list elements.<para>统计列表元素的操作取值。</para></summary>
    internal const string CountOperation = "Count";

    /// <summary>Operation value that runs an embedded sub-graph once per element.<para>对每个元素执行一次内嵌子图的操作取值。</para></summary>
    internal const string MapOperation = "Map";

    /// <summary>Operation value that lists files in a directory.<para>列出目录文件的操作取值。</para></summary>
    internal const string FromDirectoryOperation = "FromDirectory";

    /// <summary>All byte-transform operations in dispatch order.<para>按分派顺序排列的全部字节变换操作。</para></summary>
    internal static readonly string[] ByteTransformOperations =
        [ConcatOperation, SliceOperation, SwapOperation];

    /// <summary>All list operations in dispatch order.<para>按分派顺序排列的全部列表操作。</para></summary>
    internal static readonly string[] ListOperations =
        [FromTextOperation, ElementAtOperation, CountOperation, MapOperation, FromDirectoryOperation];

    /// <summary>Lower-case cipher algorithm names the cipher node accepts.<para>加密节点接受的小写算法名。</para></summary>
    internal static readonly string[] CipherAlgorithms = ["aes", "aes-256", "xor"];

    private static readonly NodeInputDeclaration CodecAlgorithm = new(
        "Algorithm", NodePortType.Text, CompressionFormats.GetDisplayName(CompressionFormat.Gzip))
    {
        Choices = [.. CompressionFormats.All.Select(info => info.Name)]
    };

    private static readonly NodeInputDeclaration CipherAlgorithm = new(
        "Algorithm", NodePortType.Text, "aes")
    {
        Choices = CipherAlgorithms
    };

    private static readonly NodeInputDeclaration ConcatDataA = new("Data A", NodePortType.Data) { Required = true };

    private static readonly NodeInputDeclaration ConcatDataB = new("Data B", NodePortType.Data) { Required = true };

    private static readonly NodeOutputDeclaration DataOutput = new("Data", NodePortType.Data);
    private static readonly NodeOutputDeclaration CompressedOutput = new("Compressed", NodePortType.Data);
    private static readonly NodeOutputDeclaration CipherOutput = new("Cipher", NodePortType.Data);
    private static readonly NodeOutputDeclaration CombinedOutput = new("Combined", NodePortType.Data);
    private static readonly NodeOutputDeclaration SliceOutput = new("Slice", NodePortType.Data);
    private static readonly NodeOutputDeclaration SwappedOutput = new("Swapped", NodePortType.Data);
    private static readonly NodeOutputDeclaration ListOutput = new("List", NodePortType.List);
    private static readonly NodeOutputDeclaration ResultsOutput = new("Results", NodePortType.List);
    private static readonly NodeOutputDeclaration ValueOutput = new("Value", NodePortType.Text);
    private static readonly NodeOutputDeclaration NameOutput = new("Name", NodePortType.Text);
    private static readonly NodeOutputDeclaration FieldOutput = new("Field", NodePortType.Text);
    private static readonly NodeOutputDeclaration IndexOutput = new("Index", NodePortType.Number);
    private static readonly NodeOutputDeclaration CountOutput = new("Count", NodePortType.Number);

    /// <summary>
    /// Builds the codec node port set: one data input, the compress/decompress direction selector and an algorithm
    /// selector generated from <see cref="CompressionFormats.All"/>, so a registered format can never be missing from
    /// the offered choices.
    /// <para>构建编解码节点端口集合：一个数据输入、压缩/解压方向选择器，以及由 <see cref="CompressionFormats.All"/>
    /// 生成的算法选择器，使已注册格式不会从候选项中缺失。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Codec() => new(
        [new NodeInputDeclaration("Data", NodePortType.Data) { Required = true },
            new NodeInputDeclaration(DirectionTitle, NodePortType.Text, CompressDirection)
            {
                Choices = [CompressDirection, DecompressDirection]
            },
            CodecAlgorithm],
        [CompressedOutput, DataOutput]);

    /// <summary>
    /// Builds the cipher node port set: the data and key inputs required by both directions, the encrypt/decrypt
    /// direction selector and the cipher algorithm selector.
    /// <para>构建加密节点端口集合：两个方向都需要的输入数据与密钥、加密/解密方向选择器，以及加密算法选择器。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet Cipher() => new(
        [new NodeInputDeclaration("Data", NodePortType.Data) { Required = true },
            new NodeInputDeclaration("Key", NodePortType.Data) { Required = true, IsConfiguration = true },
            new NodeInputDeclaration(DirectionTitle, NodePortType.Text, EncryptDirection)
            {
                Choices = [EncryptDirection, DecryptDirection]
            },
            CipherAlgorithm],
        [CipherOutput, DataOutput]);

    /// <summary>
    /// Builds the byte-transform node port set. The two operand inputs belong to <c>Concat</c> while the range inputs
    /// belong to <c>Slice</c>, so both groups are hidden unless the selector may name that operation.
    /// <para>构建字节变换节点端口集合。两个操作数输入属于 <c>Concat</c>，区间输入属于 <c>Slice</c>，
    /// 因此两组都只在选择器可能指向该操作时可见。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet ByteTransform()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, ConcatOperation)
        {
            Choices = ByteTransformOperations
        };
        return new NodePortSet(
            [operation,
                ConcatDataA with { VisibleWhen = NodePortVisibility.MayEqualAny(operation, ConcatOperation) },
                ConcatDataB with { VisibleWhen = NodePortVisibility.MayEqualAny(operation, ConcatOperation) },
                new NodeInputDeclaration("Data", NodePortType.Data)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, SliceOperation, SwapOperation)
                },
                new NodeInputDeclaration("Offset", NodePortType.Number, 0d)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, SliceOperation)
                },
                new NodeInputDeclaration("Length", NodePortType.Number)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, SliceOperation)
                }],
            [CombinedOutput, SliceOutput, SwappedOutput]);
    }

    /// <summary>
    /// Builds the list node port set. Every addressing input is hidden unless the selector may name the operation that
    /// reads it, so the panel shows one operation's fields at a time while the persisted values of the others survive.
    /// <para>构建列表节点端口集合。每个寻址输入都只在选择器可能指向读取它的操作时可见，使面板一次只显示一个操作的字段，
    /// 同时保留其余端口的已持久化取值。</para>
    /// </summary>
    /// <returns>The declared port set.<para>声明的端口集合。</para></returns>
    internal static NodePortSet ListOp()
    {
        var operation = new NodeInputDeclaration(OperationTitle, NodePortType.Text, FromTextOperation)
        {
            Choices = ListOperations
        };
        return new NodePortSet(
            [operation,
                new NodeInputDeclaration("Text", NodePortType.Text, string.Empty)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromTextOperation)
                },
                new NodeInputDeclaration("Separator", NodePortType.Text, "\n")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromTextOperation)
                },
                new NodeInputDeclaration("Trim", NodePortType.Boolean, true)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromTextOperation)
                },
                new NodeInputDeclaration("List", NodePortType.List)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ElementAtOperation, CountOperation, MapOperation)
                },
                new NodeInputDeclaration("Index", NodePortType.Number, 0d)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ElementAtOperation)
                },
                new NodeInputDeclaration("Value Separator", NodePortType.Text, "=")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, ElementAtOperation)
                },
                new NodeInputDeclaration("Directory", NodePortType.Path)
                {
                    Required = true,
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromDirectoryOperation)
                },
                new NodeInputDeclaration("Pattern", NodePortType.Text, "*")
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromDirectoryOperation)
                },
                new NodeInputDeclaration("Recursive", NodePortType.Boolean, false)
                {
                    VisibleWhen = NodePortVisibility.MayEqualAny(operation, FromDirectoryOperation)
                }],
            [ListOutput, ResultsOutput, ValueOutput, NameOutput, FieldOutput, IndexOutput, CountOutput]);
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
            if (node.Input.FirstOrDefault(port => port.Title == declaration.Title) is not { } port)
            {
                continue;
            }
            port.IsRequired = declaration.Required;
            port.IsConfiguration = declaration.IsConfiguration;
            port.IsVisibleWhen = declaration.VisibleWhen;
        }
    }

    /// <summary>
    /// Creates a node with the given type key, fills it from the declared port set and attaches the declared panel
    /// flags. Every merged data node is built through this single path so port construction, choices and visibility
    /// rules cannot drift between the node classes.
    /// <para>按给定类型键创建节点，用声明的端口集合填充后附加声明的面板旗标。每个合并数据节点都经这条唯一路径构建，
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