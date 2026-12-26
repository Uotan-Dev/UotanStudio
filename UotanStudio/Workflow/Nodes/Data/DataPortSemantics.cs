namespace UotanStudio.Workflow.Nodes;

internal static class DataPortSemantics
{
    internal static NodePortType? Resolve(NodeConnectorViewModel port)
    {
        var owner = port.OwnerNode;
        return (owner?.TypeKey, port.IsInput, port.Title) switch
        {
            (FileObjectNodeViewModel.FileObjectTypeKey or "File.Bytes.Write" or "File.Artifact.Publish", _, "Path")
                => NodePortType.FilePath,
            ("File.Binary.Read" or "File.Artifact.Open", true, "Path") => NodePortType.FilePath,
            ("Workspace.Document.Resolve" or "Workspace.Document.ReadText" or "Workspace.Document.ReplaceText", false, "Path")
                => NodePortType.FilePath,
            ("Resource.Project.Image", false, "Path") => NodePortType.ImagePath,
            ("Data.Value.Encode", false, "Data") => NodePortType.ByteValue,
            ("Data.Value.Convert", true, "Input") => NodePortType.ByteValue,
            (DataCipherNodeViewModel.CipherTypeKey or "Data.Cipher.Encrypt" or "Data.Cipher.Decrypt", true, "Key")
                => NodePortType.ByteValue,
            ("Data.List.FromDirectory" or DataListOpNodeViewModel.ListOpTypeKey, true, "Directory")
                => NodePortType.DirectoryPath,
            ("Data.List.FromDirectory", false, "List") => NodePortType.FileList,
            ("Data.List.FromText", false, "List") => NodePortType.TextList,
            (DataListOpNodeViewModel.ListOpTypeKey, false, "List") when owner is not null
                => ResolveListOutput(owner),
            _ => null
        };
    }

    private static NodePortType? ResolveListOutput(FlowNodeViewModel owner)
    {
        var operation = owner.Input.FirstOrDefault(input => input.Title == DataNodePorts.OperationTitle);
        return operation switch
        {
            { HasConnectedSource: false, InitialValue: DataNodePorts.FromDirectoryOperation } => NodePortType.FileList,
            { HasConnectedSource: false, InitialValue: DataNodePorts.FromTextOperation } => NodePortType.TextList,
            _ => null
        };
    }
}