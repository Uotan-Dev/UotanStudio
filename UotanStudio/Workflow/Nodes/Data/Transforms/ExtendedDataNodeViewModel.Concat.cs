using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class ExtendedDataNodeViewModel
{
    /// <summary>
    /// Creates a default concat node that joins two data streams.
    /// <para>创建默认的数据拼接节点。</para>
    /// </summary>
    public static ExtendedDataNodeViewModel CreateConcatNode()
    {
        var node = new ExtendedDataNodeViewModel("Concat")
        {
            Location = new Point(100, 100),
            TypeKey = "Data.Bytes.Concat"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data A", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Data B", PortType = NodePortType.Data });
        node.Output.Add(new NodeConnectorViewModel { Title = "Combined", PortType = NodePortType.Data });
        return node;
    }

    private void ExecuteConcat(INodeExecutionContext context)
    {
        var sourceA = ReadInput("Data A");
        var sourceB = ReadInput("Data B");
        if (StreamOutputPump.ShouldStream(sourceA) || StreamOutputPump.ShouldStream(sourceB))
        {
            if (sourceA is null || sourceB is null)
            {
                throw new InvalidOperationException("Missing Data A or Data B input.");
            }

            var streamed = StreamOutputPump.Publish(context, "concat", (target, token) =>
            {
                StreamOutputPump.CopyPayload(sourceA, target, "Missing Data A or Data B input.", token);
                StreamOutputPump.CopyPayload(sourceB, target, "Missing Data A or Data B input.", token);
            });
            WriteOutput("Combined", streamed);
            context.Log.Write(LogLevel.Info, Title,
                $"Concatenated streamed inputs into {streamed.Length} bytes.  已流式拼接。");
            return;
        }

        var a = NodeDataUtil.ToBytes(sourceA);
        var b = NodeDataUtil.ToBytes(sourceB);
        if (a == null || b == null)
        {
            throw new InvalidOperationException("Missing Data A or Data B input.");
        }
        var combined = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, combined, 0, a.Length);
        Buffer.BlockCopy(b, 0, combined, a.Length, b.Length);
        WriteOutput("Combined", combined);
        context.Log.Write(LogLevel.Info, Title, $"Concatenated {a.Length}+{b.Length} bytes.  已拼接。");
    }
}