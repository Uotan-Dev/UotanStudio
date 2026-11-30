using System.Runtime.Versioning;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Transports.Usb.Drivers;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

/// <summary>
/// Read-only Windows driver-occupancy probe. It reuses the PnP instance id derivation and the state query
/// used by the existing driver tooling, then walks only the endpoint's own devnode and its direct children
/// for a Ports-class serial binding. It never installs, rebinds or restarts a driver.
/// <para>Windows 只读驱动占用探针。它复用现有驱动工具使用的 PnP 实例 ID 推导与状态查询，只遍历端点自身的
/// 设备节点及其直接子节点，寻找 Ports 类串口绑定。它绝不安装、重绑或重启驱动。</para>
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsDriverBindingProbe
{
    private const int MaxChildDepth = 2;

    private static readonly Guid PortsClassGuid = new("4D36E978-E325-11CE-BFC1-08002BE10318");

    /// <summary>Probes one device-interface path and reports whether a serial driver owns that exact instance.
    /// <para>探测一个设备接口路径，报告是否有串口驱动占用该精确实例。</para></summary>
    /// <param name="devicePath">The endpoint's exact device-interface path. <para>端点的精确设备接口路径。</para></param>
    /// <returns>The read-only observation. <para>只读观测结果。</para></returns>
    internal static DriverBindingObservation Probe(string? devicePath)
    {
        var instanceId = MtkSerialPortFallback.TryDeriveInstanceId(devicePath);
        if (instanceId is null)
        {
            return DriverBindingObservation.Unavailable(
                $"The USB device path '{devicePath}' carries no usable PnP instance id.");
        }

        var installer = new WinUsbDriverInstaller();
        var state = installer.QueryState(instanceId);
        if (!state.DevicePresent)
        {
            return DriverBindingObservation.Unavailable(
                $"The PnP instance '{instanceId}' is not present, so its driver binding cannot be read.");
        }

        if (!UsbPnpNative.TryLocateDevNode(instanceId, out var devInst))
        {
            return DriverBindingObservation.Unavailable(
                $"The PnP instance '{instanceId}' could not be located for a read-only binding probe.");
        }

        var tail = InstanceTail(instanceId);
        var rootProperties = UsbPnpNative.ReadProperties(devInst, instanceId);
        var rootGuid = FormatGuid(rootProperties.ClassGuid);
        var candidates = new List<SerialCandidate>();
        Collect(devInst, 0, installer, candidates);
        if (candidates.Count == 0)
        {
            return DriverBindingObservation.Native(instanceId, tail, state.DriverService, state.DriverInfPath,
                state.DriverProvider, rootGuid);
        }

        string[] ports = [.. candidates.Select(candidate => candidate.Port)
            .Where(port => !string.IsNullOrWhiteSpace(port))
            .Select(port => port!)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
        if (ports.Length == 0)
        {
            var first = candidates[0];
            return DriverBindingObservation.Serial(instanceId, tail, first.Service, first.Inf, first.Provider,
                first.ClassGuid, ports,
                $"A Ports-class driver owns '{instanceId}' but none of its nodes publishes an exact COM port name.");
        }

        var chosen = candidates.First(candidate =>
            string.Equals(candidate.Port, ports[0], StringComparison.OrdinalIgnoreCase));
        return DriverBindingObservation.Serial(instanceId, tail, chosen.Service, chosen.Inf, chosen.Provider,
            chosen.ClassGuid, ports);
    }

    private static void Collect(uint devInst, int depth, WinUsbDriverInstaller installer,
        List<SerialCandidate> found)
    {
        var instanceId = UsbPnpNative.GetDeviceId(devInst);
        if (!string.IsNullOrEmpty(instanceId))
        {
            var properties = UsbPnpNative.ReadProperties(devInst, instanceId);
            if (properties.ClassGuid == PortsClassGuid &&
                !MtkSerialPortFallback.IsWinUsbBoundNode(properties.DriverService))
            {
                var state = installer.QueryState(instanceId);
                found.Add(new SerialCandidate(
                    UsbPnpNative.GetDeviceId(devInst) ?? instanceId,
                    MtkSerialPortFallback.TryReadSerialPortName(devInst),
                    FormatGuid(properties.ClassGuid),
                    properties.DriverService,
                    state.DriverInfPath,
                    state.DriverProvider));
            }
        }

        if (depth >= MaxChildDepth || !UsbPnpNative.TryGetChild(devInst, out var child))
        {
            return;
        }

        do
        {
            Collect(child, depth + 1, installer, found);
        }
        while (UsbPnpNative.TryGetSibling(child, out child));
    }

    private static string InstanceTail(string instanceId)
    {
        var index = instanceId.LastIndexOf('\\');
        return index >= 0 && index + 1 < instanceId.Length ? instanceId[(index + 1)..] : instanceId;
    }

    private static string? FormatGuid(Guid? guid) => guid?.ToString("B");

    private sealed record SerialCandidate(string InstanceId, string? Port, string? ClassGuid, string? Service,
        string? Inf, string? Provider);
}