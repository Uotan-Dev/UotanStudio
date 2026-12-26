using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class ExtendedDataNodeViewModel
{
    /// <summary>
    /// Creates a default byte-swap node that converts between byte orders.
    /// <para>创建默认的字节序转换节点。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateByteSwapNode()
    {
        var node = new ExtendedDataNodeViewModel("Byte Swap")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Swap"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Swapped", PortType = NodePortType.Data });
        return node;
    }

    private void ExecuteByteSwap(INodeExecutionContext context)
    {
        var source = ReadInput("Data");
        if (StreamOutputPump.ShouldStream(source))
        {
            var streamed = StreamOutputPump.Publish(context, "swap", (target, token) =>
            {
                using var input = NodeDataUtil.OpenRead(source)
                    ?? throw new InvalidDataException("No data was provided for byte swapping.");
                SwapGroups(input, target, token);
            });
            WriteOutput("Swapped", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Byte-swapped a streamed payload of {streamed.Length} bytes.  已流式字节序转换。");
            return;
        }

        var data = NodeDataUtil.ToBytes(source);
        if (data == null)
        {
            throw new InvalidDataException("No data was provided for byte swapping.");
        }

        var swapped = new byte[data.Length];
        for (var i = 0; i < data.Length; i += 4)
        {
            var n = Math.Min(4, data.Length - i);
            for (var j = 0; j < n; j++)
            {
                swapped[i + j] = data[i + n - 1 - j];
            }
        }

        WriteOutput("Swapped", swapped);
        context.Log.Write(LogLevel.Info, Title, $"Byte-swapped {data.Length} bytes.  已进行字节序转换。");
    }

    /// <summary>
    /// Reverses byte order inside each four-byte group over a forward-only stream. Every block read is either full or
    /// the final block, so groups never straddle a block boundary and only the last partial group is reversed as a
    /// shorter group, matching the in-memory result.
    /// <para>在只进流上以四字节分组倒序。每次读到的块要么是整块、要么是最后一块，因此分组不会跨块，只有末尾不完整的分组
    /// 按更短的分组倒序，与内存路径结果一致。</para>
    /// </summary>
    /// <param name="source">The readable payload stream. <para>可读载荷流。</para></param>
    /// <param name="target">The writable staging stream. <para>可写暂存流。</para></param>
    /// <param name="cancellationToken">Cancels the copy between blocks. <para>在块之间取消复制。</para></param>
    private static void SwapGroups(Stream source, Stream target, CancellationToken cancellationToken)
    {
        var buffer = new byte[NodeDataUtil.StreamingBlockBytes];
        int read;
        while ((read = NodeDataUtil.ReadBlock(source, buffer, cancellationToken)) != 0)
        {
            var full = read - (read % 4);
            for (var i = 0; i < full; i += 4)
            {
                (buffer[i], buffer[i + 3]) = (buffer[i + 3], buffer[i]);
                (buffer[i + 1], buffer[i + 2]) = (buffer[i + 2], buffer[i + 1]);
            }
            for (var j = 0; j < (read - full) / 2; j++)
            {
                (buffer[full + j], buffer[read - 1 - j]) = (buffer[read - 1 - j], buffer[full + j]);
            }
            target.Write(buffer, 0, read);
        }
    }
}