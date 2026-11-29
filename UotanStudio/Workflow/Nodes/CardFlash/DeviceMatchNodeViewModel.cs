using System.Globalization;
using Avalonia;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Workflow.Nodes;

/// <summary>
/// Device matching node: resolves a device through the device monitor by serial and protocol without
/// opening a USB or socket session, and reports whether a mainline match was found.
/// <para>设备匹配节点：仅经设备监视服务按序列号与协议解析设备，不打开 USB 或套接字会话，并报告是否匹配成功。</para>
/// </summary>
public sealed class DeviceMatchNodeViewModel : FlowNodeViewModel
{
    /// <summary>
    /// Creates a device-match node with the specified display title.
    /// <para>创建具有指定显示标题的设备匹配节点。</para>
    /// </summary>
    /// <param name="title">The display title of the node. <para>节点的显示标题。</para></param>
    public DeviceMatchNodeViewModel(string title) : base(title, NodeCategory.Flash)
    {
    }

    /// <summary>
    /// Creates the device match node with serial and protocol inputs.
    /// <para>创建带序列号与协议输入的设备匹配节点。</para>
    /// </summary>
    /// <returns>The configured node instance. <para>配置完成的节点实例。</para></returns>
    public static FlowNodeViewModel CreateMatchNode()
    {
        var node = new DeviceMatchNodeViewModel("Match Device")
        {
            Location = new Point(100, 100),
            TypeKey = "Device.Match.Select"
        };
        node.Input.Add(new NodeConnectorViewModel { Title = "Serial", PortType = NodePortType.Text });
        node.Input.Add(new NodeConnectorViewModel { Title = "Protocol", PortType = NodePortType.Text });
        node.Output.Add(new NodeConnectorViewModel { Title = "Device", PortType = NodePortType.Device });
        node.Output.Add(new NodeConnectorViewModel { Title = "Matched", PortType = NodePortType.Boolean });
        return node;
    }

    /// <summary>
    /// Matches a scanned device against the serial and protocol; unmatched runs output a null device and
    /// <see langword="false"/> with a warning log.
    /// <para>按序列号与协议匹配已扫描设备；未匹配时输出空设备与 <see langword="false"/>，并记警告日志。</para>
    /// </summary>
    /// <param name="context">The execution context. <para>执行上下文。</para></param>
    /// <returns>A task representing the asynchronous execution. <para>表示异步执行的任务。</para></returns>
    public override Task ExecuteAsync(INodeExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(TypeKey, "Device.Match.Select", StringComparison.Ordinal))
        {
            return base.ExecuteAsync(context);
        }

        var serial = Text(ReadInput("Serial"));
        var protocol = Text(ReadInput("Protocol"));
        if (!TryParseProtocol(protocol, out var expected))
        {
            return NoMatch(context, serial, protocol, $"Unsupported protocol '{protocol}'.  不支持的协议。");
        }

        DetectedDevice? device;
        try
        {
            var monitor = App.DeviceMonitor;
            if (!string.IsNullOrWhiteSpace(serial))
            {
                device = expected is null
                    ? monitor.FindDeviceBySerial(serial)
                    : monitor.Scan().FirstOrDefault(candidate =>
                        string.Equals(candidate.Serial, serial, StringComparison.Ordinal)
                        && candidate.Protocol == expected.Value);
            }
            else
            {
                device = monitor.Scan().FirstOrDefault(candidate =>
                    expected is null || candidate.Protocol == expected.Value);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return NoMatch(context, serial, protocol, $"Device resolution failed: {ex.Message}  设备解析失败。");
        }

        if (device is null)
        {
            return NoMatch(context, serial, protocol, "No matching device found.  未找到匹配的设备。");
        }

        WriteOutput("Device", device);
        WriteOutput("Matched", true);
        context.Log.Write(LogLevel.Info, Title,
            $"Matched device {device.Serial} ({device.Protocol}).  已匹配设备。");
        return Task.CompletedTask;
    }

    private Task NoMatch(INodeExecutionContext context, string? serial, string? protocol, string reason)
    {
        WriteOutput("Device", null);
        WriteOutput("Matched", false);
        context.Log.Write(LogLevel.Warn, Title,
            $"No device matched serial '{serial}' and protocol '{protocol}': {reason}");
        return Task.CompletedTask;
    }

    private static bool TryParseProtocol(string? text, out DeviceProtocolKind? protocol)
    {
        protocol = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var value = text.Trim();
        if (string.Equals(value, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Enum.TryParse(value, ignoreCase: true, out DeviceProtocolKind parsed)
            && Enum.IsDefined(typeof(DeviceProtocolKind), parsed))
        {
            protocol = parsed;
            return true;
        }

        return false;
    }

    private static string? Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture);
}