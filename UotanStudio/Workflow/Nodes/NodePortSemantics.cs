namespace UotanStudio.Workflow.Nodes;

/// <summary>Resolves the wire contract independently of the editor used to display the value.
/// <para>独立于编辑控件解析端口的连线契约。</para></summary>
internal static class NodePortSemantics
{
    internal static NodePortType Resolve(NodeConnectorViewModel port)
        => DataPortSemantics.Resolve(port)
            ?? FirmwarePortSemantics.Resolve(port)
            ?? PatchPortSemantics.Resolve(port)
            ?? ControlPortSemantics.Resolve(port)
            ?? (port is { PortType: NodePortType.Path, IsDirectoryPath: true }
                ? NodePortType.DirectoryPath : port.PortType);

    internal static NodePortType PresentationType(NodePortType type) => type switch
    {
        NodePortType.FilePath or NodePortType.DirectoryPath or NodePortType.ImagePath => NodePortType.Path,
        NodePortType.FileList or NodePortType.DirectoryList or NodePortType.ImageList
            or NodePortType.TextList or NodePortType.NumberList => NodePortType.List,
        NodePortType.ByteValue => NodePortType.Data,
        _ => type
    };
}