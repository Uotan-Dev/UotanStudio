namespace UotanStudio.Workflow.Nodes;

internal static class PatchPortSemantics
{
    internal static NodePortType? Resolve(NodeConnectorViewModel port)
        => (port.OwnerNode?.TypeKey, port.IsInput, port.Title) switch
        {
            ("File.Text.Read" or "Image.Text" or "Resource.Asset" or "Resource.Asset.ReadText", false, "Text") => NodePortType.Artifact,
            ("Resource.Asset", false, "Data") => NodePortType.Artifact,
            ("Image.Xattr", false, "Data") => NodePortType.ByteValue,
            ("Image.Text" or "Image.Edit.Apply" or "Image.File.Attributes" or "Image.File.ReadAttributes"
                or "Image.File.SetAttributes" or "Image.Xattr", true, "Path") => NodePortType.ImagePath,
            ("File.Text.Read" or "Binary.Search", true, "Path") => NodePortType.FilePath,
            ("File.Text.Publish", true, "Output Path") => NodePortType.FilePath,
            ("File.Text.Publish" or "Workspace.Partition.Resolve" or "Workspace.File", false, "Path") => NodePortType.FilePath,
            ("Workspace.Directory.Open", true, "Root") => NodePortType.DirectoryPath,
            ("Workspace.File", true, "Source") => NodePortType.FilePath,
            ("Workspace.File", false, "Files") => NodePortType.FileList,
            ("Workspace.File", false, "Relative Paths") => NodePortType.TextList,
            ("Binary.Search", false, "Offsets") => NodePortType.NumberList,
            _ => null
        };
}