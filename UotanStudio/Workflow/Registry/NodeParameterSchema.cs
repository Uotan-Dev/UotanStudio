using System.Diagnostics;
using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;

namespace UotanStudio.Workflow.Registry;

/// <summary>Presentation rules for existing operation contracts; hidden values remain part of execution.<para>面向既有操作契约的呈现规则；隐藏值仍参与执行。</para></summary>
internal static class NodeParameterSchema
{
    internal static void Apply(FlowNodeViewModel node)
    {
        if (node is PatchNodeViewModel)
        {
            PatchNodePorts.ApplyPanelFlags(node);
            return;
        }
        string[] required = node.TypeKey switch
        {
            "Firmware.Cpio.Pack" => ["Input Dir"],
            "Validation.Signature.Verify" => ["Firmware"],
            "Boot.CommandLine.Edit" => ["Image", "Parameter", "Output Path"],
            "Firmware.Cpio.Unpack" => ["Archive Path"],
            "Device.Property.Read" => ["Device", "Name"],
            "Device.Partition.Flash" => ["Device", "Partition", "Image"],
            "Device.Power.Reboot" or "Device.Slot.Query" or "Device.Slot.Switch" => ["Device"],
            "Device.Partition.Erase" => ["Device", "Partition"],
            "File.Binary.Read" or "File.Artifact.Open" => ["Path"],
            "Input.File" => ["Path"],
            "Data.Value.Convert" => ["Input"],
            "Data.Value.Compare" => ["Data A", "Data B"],
            "Network.File.Download" => ["URL", "Output Path"],
            "File.Artifact.Publish" => ["Path"],
            _ => []
        };
        foreach (var title in required)
        {
            Configure(node, title, port => port.IsRequired = true);
        }

        switch (node.TypeKey)
        {
            case "File.Artifact.Publish":
                Configure(node, "Data", port => port.IsRequired = false);
                Configure(node, "Artifact", port => port.IsRequired = false);
                break;
        }
    }

    private static void Configure(FlowNodeViewModel node, string title, Action<NodeConnectorViewModel> configure)
    {
        if (node.Input.FirstOrDefault(port => port.Title == title) is { } port)
        {
            configure(port);
        }
        else
        {
            Debug.Fail($"Parameter schema port '{title}' is missing on '{node.TypeKey}'.");
            LogService.Instance.Write(LogLevel.Warn, "NodeSchema",
                $"Parameter schema port '{title}' is missing on '{node.TypeKey}'.");
        }
    }
}