using System.Globalization;
using Avalonia;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Scripting;
using UotanStudio.ViewModels.Shell.Devices;
using UotanStudio.Workflow.Execution;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Unified device command node: ADB/HDC shell, Fastboot variable queries and HDC package install/uninstall share one
/// operation-discriminated node so retired device-specific nodes keep their behaviour.
/// <para>统一设备命令节点：ADB/HDC shell、Fastboot 变量查询与 HDC 包安装/卸载共用一个带操作判别端口的节点，
/// 使已停用的设备专用节点保留原有行为。</para>
/// </summary>
public sealed class DeviceShellNodeViewModel : FlowNodeViewModel
{
    private const string OperationShell = "Shell";
    private const string OperationGetVariable = "GetVariable";
    private const string OperationInstall = "Install";
    private const string OperationUninstall = "Uninstall";

    private DeviceShellNodeViewModel(string title) : base(title, NodeCategory.Flash) { }

    /// <summary>
    /// Catalog-independent specifications for the device shell and command nodes.
    /// <para>设备 shell 与命令节点的目录外规格。</para>
    /// </summary>
    public static IReadOnlyList<DeviceProtocolNodeSpec> Specs { get; } =
    [
        new("Device.Shell", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice, CreateNode,
            NameResourceKey: "Node_Device_Shell", DescriptionResourceKey: "Node_Desc_Device_Shell",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Hdc),
        new("Device.Command", null, NodeCapability.RequiresDevice | NodeCapability.MutatesDevice, CreateCommandNode,
            NameResourceKey: "Node_Device_Command", DescriptionResourceKey: "Node_Desc_Device_Command",
            RequiredStates: DeviceRequiredState.Adb | DeviceRequiredState.Fastboot | DeviceRequiredState.Hdc)
    ];

    /// <summary>Creates the plain device shell node.<para>创建普通设备 shell 节点。</para></summary>
    /// <returns>The configured node instance.<para>配置完成的节点实例。</para></returns>
    public static DeviceShellNodeViewModel CreateNode() => Create("Device Shell", "Device.Shell");

    /// <summary>Creates the operation-discriminated device command node.<para>创建带操作判别端口的设备命令节点。</para></summary>
    /// <returns>The configured node instance.<para>配置完成的节点实例。</para></returns>
    public static DeviceShellNodeViewModel CreateCommandNode() => Create("Execute Command", "Device.Command");

    private static DeviceShellNodeViewModel Create(string title, string typeKey)
    {
        var node = new DeviceShellNodeViewModel(title) { Location = new Point(100, 100), TypeKey = typeKey };
        node.Input.Add(new NodeConnectorViewModel { Title = "Device", PortType = NodePortType.Device, IsRequired = true });
        node.Input.Add(new NodeConnectorViewModel { Title = "Protocol", PortType = NodePortType.Text, InitialValue = "any" });
        node.Input.Add(new NodeConnectorViewModel { Title = "Command", PortType = NodePortType.Text, IsRequired = true });
        node.Output.Add(new NodeConnectorViewModel { Title = "Output", PortType = NodePortType.Text });
        node.Output.Add(new NodeConnectorViewModel { Title = "Result", PortType = NodePortType.Boolean });
        node.Output.Add(new NodeConnectorViewModel { Title = "Status", PortType = NodePortType.Text });
        if (typeKey == "Device.Command")
        {
            node.Input.Add(new NodeConnectorViewModel { Title = "Operation", PortType = NodePortType.Text, InitialValue = OperationShell });
            node.Input.Add(new NodeConnectorViewModel { Title = "Target", PortType = NodePortType.Text });
            node.Output.Add(new NodeConnectorViewModel { Title = "Value", PortType = NodePortType.Text });
        }
        return node;
    }

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context)
    {
        var device = NodeDataUtil.ToDevice(ReadInput("Device"))
            ?? throw new InvalidOperationException("The Device input is required.");
        var protocol = Text(ReadInput("Protocol"))?.Trim().ToLowerInvariant();
        if (protocol is not (null or "" or "any" or "adb" or "hdc" or "fastboot")
            || ((protocol is "adb" or "hdc" or "fastboot")
                && !string.Equals(device.Protocol.ToString(), protocol, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("The command node requires a matching ADB, Fastboot or HDC endpoint.");
        }

        var operation = Text(ReadInput("Operation"));
        if (string.IsNullOrWhiteSpace(operation))
        {
            operation = OperationShell;
        }

        switch (operation.Trim().ToLowerInvariant())
        {
            case "shell":
                if (device.Protocol is not (DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc))
                {
                    throw new InvalidOperationException("Shell commands require an ADB or HDC endpoint.");
                }
                var command = RequireText("Command");
                var output = device.Protocol == DeviceProtocolKind.Adb
                    ? await DeviceScriptToolGateway.Default.ShellAsync(device, command, context.CancellationToken).ConfigureAwait(false)
                    : await HdcDeviceService.FromSettings().ShellAsync(device, command, context.CancellationToken).ConfigureAwait(false);
                WriteOutput("Output", output);
                break;

            case "getvariable":
                var name = RequireText("Target");
                var result = await FlashService.Default.GetDevicePropertyAsync(
                    new DeviceInfo(device), name, context.CancellationToken).ConfigureAwait(false);
                if (!result.Success)
                {
                    WriteOutput("Status", result.Summary);
                    throw new InvalidOperationException(result.Summary);
                }
                var value = ExtractValue(result.Summary);
                WriteOutput("Output", value);
                WriteOutput("Value", value);
                break;

            case "install":
                RequireHdc(device, OperationInstall);
                var package = RequireText("Target");
                WriteOutput("Output", await HdcDeviceService.FromSettings()
                    .InstallAsync(device, package, context.CancellationToken).ConfigureAwait(false));
                break;

            case "uninstall":
                RequireHdc(device, OperationUninstall);
                var bundle = RequireText("Target");
                WriteOutput("Output", await HdcDeviceService.FromSettings()
                    .UninstallAsync(device, bundle, context.CancellationToken).ConfigureAwait(false));
                break;

            default:
                throw new InvalidOperationException($"Unsupported device operation '{operation}'.  不支持的设备操作。");
        }

        WriteOutput("Result", true);
        WriteOutput("Status", "completed");
    }

    private string RequireText(string title)
    {
        var value = Text(ReadInput(title));
        if (string.IsNullOrWhiteSpace(value))
        {
            WriteOutput("Status", "missing-" + title.ToLowerInvariant().Replace(' ', '-'));
            throw new InvalidOperationException($"The {title} input is required.");
        }
        return value;
    }

    private static void RequireHdc(DetectedDevice device, string operation)
    {
        if (device.Protocol != DeviceProtocolKind.Hdc)
        {
            throw new InvalidOperationException($"{operation} requires an HDC endpoint.");
        }
    }

    private static string ExtractValue(string summary)
    {
        var separator = summary.IndexOf('=');
        return separator < 0 ? summary : summary[(separator + 1)..];
    }

    private static string? Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);
}