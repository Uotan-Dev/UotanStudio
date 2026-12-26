using System.Globalization;
using Avalonia;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

public partial class OutputNodeViewModel
{
    /// <summary>
    /// Creates a default result save node.
    /// <para>创建默认的结果保存节点。</para>
    /// </summary>
    public static OutputNodeViewModel CreateSaveNode()
    {
        var node = new OutputNodeViewModel("Save Result")
        {
            Location = new Point(100, 100),
            TypeKey = "File.Artifact.Publish"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Data", PortType = NodePortType.Data });
        node.Input.Add(new NodeConnectorViewModel { Title = "Artifact", PortType = NodePortType.Artifact });
        node.Input.Add(new NodeConnectorViewModel { Title = "Path", PortType = NodePortType.Path });
        node.Output.Add(new NodeConnectorViewModel { Title = "Path", PortType = NodePortType.Path });
        node.Output.Add(new NodeConnectorViewModel { Title = "Artifact", PortType = NodePortType.Artifact });
        return node;
    }

    private async Task ExecuteSaveAsync(INodeExecutionContext context)
    {
        var path = Convert.ToString(ReadInput("Path"), CultureInfo.InvariantCulture);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var data = ReadInput("Data");
        var artifact = ReadInput("Artifact");
        if ((data is null) == (artifact is null))
        {
            throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Publish_ChooseSource"));
        }
        var length = await NodeArtifactPublisher.PublishAsync(artifact ?? data, path, context.CancellationToken).ConfigureAwait(false);
        var fullPath = Path.GetFullPath(path);
        NodeArtifactRegistry.Record(fullPath);
        WriteOutput("Path", fullPath);
        WriteOutput("Artifact", new FileStreamArtifact(fullPath));
        context.Log.Write(LogLevel.Info, Title, $"Saved {length} bytes to '{path}'.");
    }
}