using Avalonia;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class DataNodeViewModel
{
    /// <summary>
    /// Creates a default file read node.
    /// <para>创建默认的文件读取节点。</para>
    /// </summary>
    public static DataNodeViewModel CreateFileReadNode()
    {
        var node = new DataNodeViewModel("Read File")
        {
            Location = new Point(100, 100),
            TypeKey = "File.Binary.Read"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Path", PortType = NodePortType.Path });
        node.Output.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Artifact });
        return node;
    }

    private void ExecuteReadFile(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var path = Convert.ToString(ReadInput("Path"), System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("File input was not found.", path);
        }

        var artifact = new FileStreamArtifact(Path.GetFullPath(path));
        WriteOutput("Data", artifact);
        context.Log.Write(LogLevel.Info, Title, $"Opened '{artifact.Path}' as a file stream artifact.");
    }
}