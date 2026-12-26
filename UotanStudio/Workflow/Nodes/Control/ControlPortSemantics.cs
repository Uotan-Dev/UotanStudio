namespace UotanStudio.Workflow.Nodes;

internal static class ControlPortSemantics
{
    internal static NodePortType? Resolve(NodeConnectorViewModel port)
        => (port.OwnerNode?.TypeKey, port.IsInput, port.Title) switch
        {
            (ContainerOpenNodeViewModel.OpenTypeKey or ContainerInspectNodeViewModel.InspectTypeKey, true, "Source")
                => NodePortType.FilePath,
            (ContainerOpenNodeViewModel.OpenTypeKey, _, "Output Dir") => NodePortType.DirectoryPath,
            (ContainerOpenNodeViewModel.OpenTypeKey or ContainerInspectNodeViewModel.InspectTypeKey, false, "Entries")
                => NodePortType.TextList,
            (ContainerCloseNodeViewModel.CloseTypeKey, true, "Input Dir") => NodePortType.DirectoryPath,
            (ContainerCloseNodeViewModel.CloseTypeKey, true, "File List") => NodePortType.TextList,
            (ContainerCloseNodeViewModel.CloseTypeKey, true, "Super") => NodePortType.ImagePath,
            (ContainerCloseNodeViewModel.CloseTypeKey, true, "Output Path") => NodePortType.FilePath,
            (ContainerCloseNodeViewModel.CloseTypeKey, false, "Firmware") => NodePortType.FilePath,
            ("UI.Content.Create", true, "Path") => NodePortType.ByteValue,
            ("UI.Result.Read", false, "Selection") => NodePortType.TextList,
            ("UI.Field.Create", true, "Default") => port.PortType switch
            {
                NodePortType.Path => port.IsDirectoryPath ? NodePortType.DirectoryPath : NodePortType.FilePath,
                NodePortType.List => NodePortType.TextList,
                _ => null
            },
            _ => null
        };
}