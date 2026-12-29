using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    internal NodeProjectDocument PrepareDocument(string name, WorkflowSnapshot snapshot)
    {
        EnsureEditable();
        var graph = BuildEditableGraph(snapshot, restoreInstanceIds: true);
        return new NodeProjectDocument(name, [.. graph.Nodes], [.. graph.ViewConnections]);
    }

    internal void RestoreDocument(NodeProjectDocument document)
    {
        OpenDocument(document);
        _log.Write(LogLevel.Info, "NodeEditor",
            $"Loaded {Nodes.Count} node(s), {Connections.Count} connection(s) from snapshot");
        FitAll();
    }
}