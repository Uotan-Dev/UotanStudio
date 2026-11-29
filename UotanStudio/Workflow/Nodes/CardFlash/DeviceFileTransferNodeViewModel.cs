using Avalonia;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>Unified ADB/HDC file transfer nodes. <para>统一的 ADB/HDC 文件传输节点。</para></summary>
public sealed class DeviceFileTransferNodeViewModel : FlowNodeViewModel
{
    private DeviceFileTransferNodeViewModel(string title) : base(title, NodeCategory.Flash) { }

    public static IReadOnlyList<DeviceProtocolNodeSpec> Specs { get; } =
    [
        new("Device.File.Push", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice, CreatePushNode,
            NameResourceKey: "Node_Device_File_Push", DescriptionResourceKey: "Node_Desc_Device_File_Push",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Hdc),
        new("Device.File.Pull", null, NodeCapability.RequiresDevice | NodeCapability.ReadsDevice | NodeCapability.PatchSafe,
            CreatePullNode, NameResourceKey: "Node_Device_File_Pull",
            DescriptionResourceKey: "Node_Desc_Device_File_Pull",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Hdc)
    ];

    public static DeviceFileTransferNodeViewModel CreatePushNode() => Create("Send File to Device", "Device.File.Push", true);
    public static DeviceFileTransferNodeViewModel CreatePullNode() => Create("Pull File from Device", "Device.File.Pull", false);

    private static DeviceFileTransferNodeViewModel Create(string title, string typeKey, bool push)
    {
        var node = new DeviceFileTransferNodeViewModel(title) { Location = new Point(100, 100), TypeKey = typeKey };
        node.Input.Add(new NodeConnectorViewModel { Title = "Device", PortType = NodePortType.Device, IsRequired = true });
        node.Input.Add(new NodeConnectorViewModel { Title = "Protocol", PortType = NodePortType.Text, InitialValue = "any" });
        if (push)
        {
            node.Input.Add(new NodeConnectorViewModel { Title = "Local Path", PortType = NodePortType.Path, IsRequired = true });
            node.Input.Add(new NodeConnectorViewModel { Title = "Remote Path", PortType = NodePortType.Text, IsRequired = true });
        }
        else
        {
            node.Input.Add(new NodeConnectorViewModel { Title = "Remote Path", PortType = NodePortType.Text, IsRequired = true });
            node.Input.Add(new NodeConnectorViewModel { Title = "Local Path", PortType = NodePortType.Path, IsRequired = true });
        }
        node.Output.Add(new NodeConnectorViewModel { Title = "Result", PortType = NodePortType.Boolean });
        node.Output.Add(new NodeConnectorViewModel { Title = "Path", PortType = NodePortType.Path });
        node.Output.Add(new NodeConnectorViewModel { Title = "Status", PortType = NodePortType.Text });
        return node;
    }

    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        var device = ResolveDevice(context);
        var protocol = ReadProtocol();
        if (protocol is not (null or DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc) ||
            (protocol is not null && device.Protocol != protocol))
        {
            WriteOutput("Status", "wrong-protocol");
            throw new InvalidOperationException("The file transfer node accepts only matching ADB or HDC endpoints.");
        }
        var push = string.Equals(TypeKey, "Device.File.Push", StringComparison.Ordinal);
        var local = RequireText(push ? "Local Path" : "Local Path", "missing-local");
        var remote = RequireText("Remote Path", "missing-remote");
        if (push)
        {
            local = Path.GetFullPath(local);
            if (!File.Exists(local) && !Directory.Exists(local)) throw new FileNotFoundException("The local file or directory was not found.", local);
            if (device.Protocol == DeviceProtocolKind.Adb)
                await App.DeviceMonitor.PushAdbFileAsync(device, local, remote, context.CancellationToken).ConfigureAwait(false);
            else
                await HdcDeviceService.FromSettings().SendFileAsync(device, local, remote, context.CancellationToken).ConfigureAwait(false);
            WriteOutput("Path", local);
        }
        else
        {
            var destination = Path.GetFullPath(local);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (device.Protocol == DeviceProtocolKind.Adb)
                await App.DeviceMonitor.PullAdbFileAsync(device, remote, destination, context.CancellationToken).ConfigureAwait(false);
            else
                await HdcDeviceService.FromSettings().ReceiveFileAsync(device, remote, destination, context.CancellationToken).ConfigureAwait(false);
            WriteOutput("Path", destination);
        }
        WriteOutput("Result", true);
        WriteOutput("Status", "completed");
    }

    private DetectedDevice ResolveDevice(INodeExecutionContext context)
    {
        var device = NodeDataUtil.ToDevice(ReadInput("Device"));
        if (device is null)
        {
            WriteOutput("Status", "no-device");
            context.Log.Write(LogLevel.Warn, Title, "No device connected. 未连接设备。");
            throw new InvalidOperationException(LanguageService.Instance.GetString("Node_Device_InvalidInput"));
        }
        return device;
    }

    private string RequireText(string title, string status)
    {
        var value = Convert.ToString(ReadInput(title), System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(value)) { WriteOutput("Status", status); throw new InvalidOperationException("Required input is missing."); }
        return value;
    }

    private DeviceProtocolKind? ReadProtocol() => Convert.ToString(ReadInput("Protocol"), System.Globalization.CultureInfo.InvariantCulture)?.Trim().ToLowerInvariant() switch
    {
        null or "" or "any" => null,
        "adb" => DeviceProtocolKind.Adb,
        "hdc" => DeviceProtocolKind.Hdc,
        _ => throw new InvalidOperationException("Protocol must be any, adb or hdc.")
    };
}