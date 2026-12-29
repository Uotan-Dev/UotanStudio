using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

internal static class DataNodePorts
{
    internal const string OperationTitle = "Operation";

    internal const string DirectionTitle = "Direction";

    internal const string CompressDirection = "Compress";

    internal const string DecompressDirection = "Decompress";

    internal const string EncryptDirection = "Encrypt";

    internal const string DecryptDirection = "Decrypt";

    internal const string ConcatOperation = "Concat";

    internal const string SliceOperation = "Slice";

    internal const string SwapOperation = "Swap";

    internal const string FromTextOperation = "FromText";

    internal const string ElementAtOperation = "ElementAt";

    internal const string CountOperation = "Count";

    internal const string MapOperation = "Map";

    internal const string FromDirectoryOperation = "FromDirectory";

    internal static readonly string[] ByteTransformOperations =
        [ConcatOperation, SliceOperation, SwapOperation];

    internal static readonly string[] ListOperations =
        [FromTextOperation, ElementAtOperation, CountOperation, MapOperation, FromDirectoryOperation];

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
                new NodeInputDeclaration("Directory", NodePortType.Path, Directory: true)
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
                IsRequired = declaration.Required,
                IsConfiguration = declaration.IsConfiguration,
                IsVisibleWhen = declaration.VisibleWhen,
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
        return node;
    }
}