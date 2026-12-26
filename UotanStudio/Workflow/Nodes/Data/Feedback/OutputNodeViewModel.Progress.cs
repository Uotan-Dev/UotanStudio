using Avalonia;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class OutputNodeViewModel
{
    /// <summary>
    /// Creates a default progress report node.
    /// <para>创建默认的进度报告节点。</para>
    /// </summary>
    public static OutputNodeViewModel CreateProgressNode()
    {
        var node = new OutputNodeViewModel("Progress Report")
        {
            Location = new Point(100, 100),
            TypeKey = "Feedback.Progress.Report"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Progress", PortType = NodePortType.Number });
        node.Input.Add(new NodeConnectorViewModel { Title = "Status", PortType = NodePortType.Text });
        return node;
    }

    private void ExecuteProgress(INodeExecutionContext context)
    {
        var progress = NodeDataUtil.ToDouble(ReadInput("Progress"), 0);
        context.ReportProgress(Math.Clamp(progress, 0.0, 1.0));
        var status = NodeDataUtil.ToDisplay(ReadInput("Status"));
        var percent = Math.Clamp(progress, 0.0, 1.0) * 100;
        context.Log.Write(LogLevel.Info, Title,
            string.IsNullOrEmpty(status) ? $"Progress {percent:0.0}%  进度。" : $"Progress {percent:0.0}% — {status}  进度。");
    }
}