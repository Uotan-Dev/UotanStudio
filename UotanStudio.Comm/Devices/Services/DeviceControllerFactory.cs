using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Routing;



namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Composes the standard discovery sources, route-validating opener, and session factories into one controller.
/// <para>将标准发现源、路由校验开启器与会话工厂组合成单一控制器。</para>
/// Desktop and headless consumers must build their controller through this factory so the route rules and
/// endpoint identity semantics stay identical across hosts.
/// <para>桌面与 headless 消费者必须经此工厂构建控制器，使路由规则与端点身份语义在各宿主间保持一致。</para>
/// </summary>
public static class DeviceControllerFactory
{
    /// <summary>
    /// Creates the default controller over the shared communication kit, so callers need not name <c>CommKit</c>.
    /// Creation fixes the persisted route mode, probes the default adb and HDC endpoints once and applies
    /// <para>用共享通信套件与标准本机调试桥端点创建默认控制器，使调用方无需直接命名 CommKit。
    /// 创建时先固定持久化路由模式，再对默认 adb 与 HDC 端点各做一次启动探测，把结论作为同一份快照应用，
    /// 然后由 server 监视循环保持更新（启动冻结模式除外）。</para>
    /// both outcomes as one snapshot; the server-state watch then keeps them fresh except in
    /// <see cref="DebugBridgeRouteMode.StartupFrozen"/> mode.</summary>
    /// <returns>A controller with removal and server-state watches already running.
    /// <para>已启动移除监视与 server 状态监视的控制器。</para></returns>
    public static DeviceController CreateDefault() => CreateDefault(CommKit.Default);

    /// <summary>
    /// Creates a controller with no discovery sources and no background USB/server watches, intended for a
    /// diagnostic host that handshakes a named serial port directly. A background USB monitor probes every
    /// arriving node (opening WinUSB on it), which disturbs a Unisoc BootROM whose answer window is one-shot
    /// and only ~2 s long; a host that owns the download port must not run such a monitor concurrently.
    /// <para>创建一个无发现源、无后台 USB/server 监视的控制器，供直接握手指定串口的诊断宿主使用。后台 USB 监视器会在
    /// 设备到达时探测每个节点（对其打开 WinUSB），会惊扰只有一次性、约 2 秒应答窗口的紫光 BootROM；持有下载端口的
    /// 宿主不应同时运行该监视器。</para>
    /// </summary>
    /// <returns>A controller whose direct serial handshake is the only supported entry point.
    /// <para>仅支持直接串口握手的控制器。</para></returns>
    public static DeviceController CreateForDirectSerial()
    {
        DebugBridgeRoute.ConfigureMode(DeviceCommunicationConfiguration.Current.RouteMode);
        return new DeviceController(
            [],
            new CommDeviceTransportOpener(CommKit.Default),
            DefaultDeviceSessionFactories.All,
            CommKit.Default);
    }

    /// <summary>Creates the default controller over the supplied communication kit and the standard localhost debug-bridge endpoints. <para>使用指定的通信组件和本机默认调试桥端点创建控制器。</para></summary>
    internal static DeviceController CreateDefault(ICommKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        DebugBridgeRoute.ConfigureMode(DeviceCommunicationConfiguration.Current.RouteMode);
        var controller = new DeviceController(
            [
                new UsbDiscoverySource(kit, UsbApiKind.Auto),
                new AdbServerDiscoverySource(),
                new HdcServerDiscoverySource()
            ],
            new CommDeviceTransportOpener(kit),
            DefaultDeviceSessionFactories.All,
            kit);
        controller.StartRemovalWatch();
        controller.StartServerStateWatch();
        var probe = DebugBridgeRoute.BeginDefaultEndpointProbeAsync();
        _ = SpeculativeUsbOpenAsync(controller, kit, probe);
        return controller;
    }

    private static async Task SpeculativeUsbOpenAsync(DeviceController controller, ICommKit kit, Task probe)
    {
        try
        {
            var devices = await kit.EnumerateUsbDevicesAsync(UsbApiKind.Auto, null, CancellationToken.None).ConfigureAwait(false);
            var candidates = new List<(UsbDeviceInfo Info, DeviceSessionKind Kind)>();
            foreach (var info in devices)
            {
                var protocol = UsbProtocolClassifier.Classify(info);
                if (protocol is "adb") candidates.Add((info, DeviceSessionKind.Adb));
                else if (protocol is "hdc") candidates.Add((info, DeviceSessionKind.Hdc));
            }

            var opens = candidates.Select(async candidate =>
            {
                try
                {
                    var lease = await controller.OpenLeaseByKeyAsync(candidate.Info.DeviceKey, candidate.Kind,
                        CancellationToken.None).ConfigureAwait(false);
                    if (lease is not null)
                    {
                        controller.AdoptStartupLease(candidate.Info.DeviceKey, lease);
                    }
                }
                catch (Exception ex)
                {
                    UsbTrace.Log($"Speculative USB open for {candidate.Info.DeviceKey} failed: {ex.GetType().Name}: {ex.Message}");
                }
            });
            await Task.WhenAll(opens).ConfigureAwait(false);
            await probe.ConfigureAwait(false);
            foreach (var candidate in candidates)
            {
                var serverOwns = candidate.Kind == DeviceSessionKind.Adb
                    ? DebugBridgeRoute.AdbServerAvailable
                    : DebugBridgeRoute.HdcServerAvailable;
                if (serverOwns)
                {
                    controller.DisposeStartupLease(candidate.Info.DeviceKey);
                }
            }
        }
        catch (Exception ex)
        {
            UsbTrace.Log($"Speculative startup open failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}