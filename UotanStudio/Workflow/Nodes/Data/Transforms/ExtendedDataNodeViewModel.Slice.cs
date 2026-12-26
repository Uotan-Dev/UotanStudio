using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class ExtendedDataNodeViewModel
{
    /// <summary>
    /// Creates a default slice node that extracts a byte range.
    /// <para>创建默认的数据切片节点，提取字节区间。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateSliceNode()
    {
        var node = new ExtendedDataNodeViewModel("Slice")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Slice"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Offset", PortType = NodePortType.Number });
        node.Input.Add(new NodeConnectorViewModel { Title = "Length", PortType = NodePortType.Number });
        node.Output.Add(new NodeConnectorViewModel { Title = "Slice", PortType = NodePortType.Data });
        return node;
    }

    private void ExecuteSlice(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        if (StreamOutputPump.ShouldStream(source))
        {
            ExecuteSliceStream(context, source);
            return;
        }

        var data = NodeDataUtil.ToBytes(source);
        if (data == null)
        {
            throw new InvalidDataException("No data was provided for slicing.");
        }

        var offset = NodeDataUtil.ToInt(ReadInput("Offset"), 0);
        var lengthInput = ReadInput("Length");
        var length = string.IsNullOrEmpty(Convert.ToString(lengthInput, System.Globalization.CultureInfo.InvariantCulture))
            ? data.Length - offset
            : NodeDataUtil.ToInt(lengthInput, data.Length - offset);

        var start = Math.Clamp(offset, 0, data.Length);
        var end = Math.Clamp(offset + Math.Max(0, length), start, data.Length);
        var slice = data[start..end];
        WriteOutput("Slice", slice);
        context.Log.Write(LogLevel.Info, Title, $"Sliced [{start}..{end}) of {data.Length} bytes.  已切片。");
    }

    /// <summary>
    /// Streams a byte range into a staging artifact: the offset is discarded, the requested length is copied block by
    /// block, and a blank length input means the rest of the payload.
    /// <para>把字节区间流式写入暂存工件：丢弃偏移、逐块复制请求的长度，长度输入为空表示载荷剩余部分。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <param name="source">The port value carrying the payload. <para>承载载荷的端口值。</para></param>
    private void ExecuteSliceStream(INodeExecutionContext context, object? source)
    {
        var offset = Math.Max(0, NodeDataUtil.ToInt(ReadInput("Offset"), 0));
        var lengthInput = ReadInput("Length");
        var length = string.IsNullOrEmpty(Convert.ToString(lengthInput, System.Globalization.CultureInfo.InvariantCulture))
            ? (long?)null
            : Math.Max(0, NodeDataUtil.ToInt(lengthInput, 0));
        var streamed = StreamOutputPump.Publish(context, "slice", (target, token) =>
        {
            using var input = NodeDataUtil.OpenRead(source)
                ?? throw new InvalidDataException("No data was provided for slicing.");
            NodeDataUtil.CopyRange(input, target, offset, length, token);
        });
        WriteOutput("Slice", streamed);
        context.Log.Write(LogLevel.Info, Title,
            $"Sliced a stream from offset {offset} into {streamed.Length} bytes.  已流式切片。");
    }
}