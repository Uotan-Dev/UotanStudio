namespace UotanStudio.Workflow.Nodes;

internal static class FirmwarePortSemantics
{
    internal static NodePortType? Resolve(NodeConnectorViewModel port) =>
        (port.OwnerNode?.TypeKey, port.IsInput, port.Title) switch
        {
            (VBMetaVerifyNodeViewModel.VerifyTypeKey, true, "Firmware" or "Public Key") => NodePortType.ByteValue,
            (VBMetaSignNodeViewModel.SignTypeKey, true, "VBMeta" or "Output Path") => NodePortType.ImagePath,
            (VBMetaSignNodeViewModel.SignTypeKey, true, "Private Key") => NodePortType.ByteValue,
            (VBMetaSignNodeViewModel.SignTypeKey, false, "Signed") => NodePortType.ImagePath,
            _ => null
        };
}