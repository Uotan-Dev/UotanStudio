using System.Text;
using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class DataNodeViewModel
{
    /// <summary>
    /// Creates a default format conversion node.
    /// <para>创建默认的格式转换节点。</para>
    /// </summary>
    public static DataNodeViewModel CreateConvertNode()
    {
        var node = new DataNodeViewModel("Format Convert")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Value.Convert"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Input", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel
        {
            Title = "Format",
            PortType = NodePortType.Text,
            InitialValue = "utf8",
            Choices = [.. new[] { "hex", "base64", "utf8", "text", "string" }.Select(value => new NodePortChoice(value))]
        });
        node.Output.Add(new NodeConnectorViewModel { Title = "Output", PortType = NodePortType.Text });
        return node;
    }

    private void ExecuteConvert(INodeExecutionContext context)
    {
        var data = NodeDataUtil.ToBytes(ReadInput("Input"), context.CancellationToken);
        if (data == null)
        {
            throw new InvalidDataException("No Input data was provided.");
        }

        var format = (Convert.ToString(ReadInput("Format"), System.Globalization.CultureInfo.InvariantCulture) ?? "text").Trim().ToLowerInvariant();
        switch (format)
        {
            case "hex":
                WriteOutput("Output", Convert.ToHexStringLower(data));
                context.Log.Write(LogLevel.Info, Title, $"Converted {data.Length} bytes to hex.  已转换为十六进制。");
                break;
            case "base64":
                WriteOutput("Output", Convert.ToBase64String(data));
                context.Log.Write(LogLevel.Info, Title, $"Converted {data.Length} bytes to base64.  已转换为 Base64。");
                break;
            case "utf8":
            case "text":
            case "string":
                WriteOutput("Output", Encoding.UTF8.GetString(data));
                context.Log.Write(LogLevel.Info, Title, $"Decoded {data.Length} bytes to UTF-8 text.  已解码为文本。");
                break;
            default:
                throw new InvalidDataException($"Unsupported conversion format '{format}'.");
        }
    }
}