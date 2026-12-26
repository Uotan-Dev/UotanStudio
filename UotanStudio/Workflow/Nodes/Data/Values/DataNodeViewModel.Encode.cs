using System.Buffers.Text;
using System.Text;
using Avalonia;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class DataNodeViewModel
{
    /// <summary>Creates a byte value from literal text without probing the filesystem.
    /// <para>从直接文本构造字节值，不探测文件系统。</para></summary>
    /// <returns>The configured encoder. <para>配置完成的编码节点。</para></returns>
    public static DataNodeViewModel CreateEncodeNode()
    {
        var node = new DataNodeViewModel("Encode Text")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Value.Encode"
        };
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Text",
            PortType = NodePortType.Text,
            IsRequired = true,
            IsMultiline = true
        });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Format",
            PortType = NodePortType.Text,
            InitialValue = "utf8",
            Choices = [new NodePortChoice("utf8"), new NodePortChoice("hex"), new NodePortChoice("base64")]
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        return node;
    }

    private void ExecuteEncode(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var text = ReadInput("Text") as string ?? throw new InvalidDataException("A direct text value is required.");
        var format = (ReadInput("Format") as string ?? "utf8").Trim().ToLowerInvariant();
        var length = format switch
        {
            "utf8" => Encoding.UTF8.GetByteCount(text),
            "hex" => text.Length / 2,
            "base64" => Base64.IsValid(text.AsSpan(), out var decodedLength)
                ? decodedLength : throw new FormatException("Invalid Base64 input."),
            _ => throw new InvalidDataException($"Unsupported input format '{format}'.")
        };
        if (length > NodeDataUtil.MaxInMemoryBytes)
        {
            throw new InvalidDataException("The encoded byte value exceeds the in-memory node limit.");
        }

        var bytes = format switch
        {
            "hex" => Convert.FromHexString(text),
            "base64" => Convert.FromBase64String(text),
            _ => Encoding.UTF8.GetBytes(text)
        };
        context.CancellationToken.ThrowIfCancellationRequested();
        WriteOutput("Data", bytes);
    }
}