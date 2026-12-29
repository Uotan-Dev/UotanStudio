using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    private readonly MtkConnectionCache _mtkConnections;

    internal sealed class MtkProbe(string? port)
    {
        internal string? Port { get; } = port;
        internal CancellationTokenSource Lifetime { get; } = new(TimeSpan.FromSeconds(AutomaticMtkHandshakeTimeoutSeconds));
        internal volatile bool Completed;
    }

    /// <summary>
    /// Ensures the lease-generation liveness probe is installed before a parked MTK lease is reused, so a
    /// stored lease is only consumed while its transport generation still matches the current one.
    /// <para>在复用暂存 MTK 租约之前安装租约代际判活探针，使已存放的租约仅在其传输代际与当前代际一致时被消费。</para>
    /// </summary>
    private void EnsureMtkLivenessProbe() => _mtkConnections.LeaseCurrentProbe ??= IsMtkLeaseGenerationCurrent;

    private bool IsMtkLeaseGenerationCurrent(DeviceLease lease) =>
        lease.Generation is not { } generation
        || lease.Endpoint.UsbInfo is not { } info
        || PhysicalDeviceIdentity.From(info) is not { } identity
        || !_controller.TryPeekTransportGeneration(identity, out var current)
        || current == generation;

    /// <summary>
    /// Handshakes the endpoint immediately, reusing the lease the automatic probe parked with a completed
    /// boot handshake; a preloader/BROM port only accepts the complemented handshake for a short window after
    /// enumeration, so this entry point exists for callers that must not pay the window cost again.
    /// <para>立即握手该端点，复用自动探测暂存的已完成 boot 握手的租约；preloader/BROM 端口仅在枚举后的
    /// 短窗口内接受反码握手，因此为不应再次支付窗口成本的调用方保留该入口。</para>
    /// </summary>
    /// <param name="device">The MTK endpoint to handshake. <para>要握手的 MTK 端点。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>The lease holding the handshaken session. <para>持有已完成握手会话的租约。</para></returns>
    internal Task<DeviceLease> HandshakeMtkAsync(DetectedDevice device, CancellationToken cancellationToken = default)
    {
        EnsureMtkLivenessProbe();
        return _mtkConnections.HandshakeAsync(device, cancellationToken);
    }

    internal static void ApplyMtkHandshake(DetectedDevice device, MtkDeviceInfo? identity)
    {
        if (identity is null || device.State is not ("" or "brom" or "preloader"))
        {
            return;
        }

        device.MtkIdentity = identity;
        device.State = identity.BlVersion switch
        {
            0xFE => "brom",
            null => device.State,
            _ => "preloader",
        };
    }

    /// <summary>
    /// Handles an OS arrival path: when it names a MediaTek download port, handshakes it immediately over that
    /// exact path. This runs before any inventory pass, which is the only way to meet a preloader's few-second
    /// window; the handler must therefore return at once and let the work run in the background.
    /// <para>处理操作系统到达路径：当它指向联发科下载端口时，立即在该精确路径上握手。本处理早于任何清单遍历，
    /// 是赶上 preloader 数秒窗口的唯一方式；因此处理程序必须立即返回，让工作在后台运行。</para>
    /// </summary>
    private void OnUsbArrivalPath(string devicePath)
    {
        var observedAtUtc = DateTimeOffset.UtcNow;
        var observedTimestamp = DeviceArrival.CaptureTimestamp();
        var token = UsbProtocolClassifier.ClassifyPath(devicePath);
        var protocol = ProtocolKindFromToken(token);
        if (protocol is null)
        {
            return;
        }

        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
            $"{protocol.Value} arrival path observed: '{devicePath}'.");
        _ = _arrivalPipeline.Submit(new DeviceArrival(
            devicePath,
            protocol,
            ArrivalQuality.ArrivalPath,
            NeedsHandshake(protocol.Value),
            null,
            devicePath,
            observedAtUtc,
            observedTimestamp));
    }

    private BootPortWatcher? _comPortProbe;

    /// <summary>
    /// Starts the serial-port watcher, which handshakes a VCOM preloader the moment its port appears. This is the
    /// only watcher that can meet the few-second window: a full USB inventory walk takes longer than the window.
    /// <para>启动串口监视器，在 VCOM preloader 端口出现的瞬间握手。这是唯一能赶上数秒窗口的监视方式：
    /// 整棵 USB 清单遍历比该窗口更慢。</para>
    /// </summary>
    private void StartFastComPortProbe()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_comPortProbe is not null)
            {
                return;
            }
        }

        var probe = new BootPortWatcher(
            OnComPortArrived,
            ex => LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"Boot COM port probe callback failed: {ex.GetType().Name}: {ex.Message}"),
            OnComPortRemoved);
        lock (_sync)
        {
            if (_disposed)
            {
                probe.Dispose();
                return;
            }

            _comPortProbe = probe;
        }

        probe.Start();
        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
            "Fast boot COM port watcher started; a classified boot port is submitted as soon as it appears.");
    }

    /// <summary>
    /// Handshakes MediaTek boot VCOM ports that were already present when the monitor started. Vendor VCOM
    /// bindings hide these endpoints from the USB inventory, so the PnP hardware ids are the only way to find
    /// them; unrelated serial devices are never probed.
    /// <para>握手监视器启动时已存在的联发科启动 VCOM 端口。厂商 VCOM 绑定使这些端点不出现在 USB 清单中，
    /// 因此 PnP 硬件 ID 是唯一的识别途径；无关串口设备绝不探测。</para>
    /// </summary>
    private void SubmitAlreadyPresentBootPorts()
    {
        var observedAtUtc = DateTimeOffset.UtcNow;
        var observedTimestamp = DeviceArrival.CaptureTimestamp();
        IReadOnlyList<UotanStudio.Comm.Transports.Usb.Backend.Windows.FastBootPort> bootPorts;
        try
        {
            bootPorts = _controller.EnumerateFastBootPorts();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"Fast boot port enumeration failed: {ex.GetType().Name}: {ex.Message}");
            return;
        }

        foreach (var port in bootPorts)
        {
            var protocol = ProtocolKindFromToken(port.Protocol);
            if (protocol is null || !NeedsHandshake(protocol.Value))
            {
                continue;
            }

            LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
                $"{protocol.Value} boot port '{port.PortName}' ({port.VendorId:X4}:{port.ProductId:X4}) was already present at startup; submitting handshake.");
            _ = _arrivalPipeline.Submit(new DeviceArrival(
                port.PortName, protocol, ArrivalQuality.ComPort, true, null, port.PortName,
                observedAtUtc, observedTimestamp));
        }
    }

    /// <summary>
    /// Handshakes one newly appeared COM port. Ports that do not answer the boot handshake are simply left alone:
    /// a Bluetooth serial port is a legitimate COM device on this machine and must not be treated as a failure.
    /// <para>对刚出现的 COM 口执行握手。不应答 boot 握手的端口会被直接放过：蓝牙串口在本机是合法的 COM 设备，
    /// 不得当作失败。</para>
    /// </summary>
    private void OnComPortArrived(string port)
    {
        OnComPortArrivedForPipeline(port);
    }

    /// <summary>
    /// Starts a boot handshake as soon as a USB topology <c>Added</c> event names an MTK BROM/preloader port.
    /// The event carries the fresh descriptors, so this path does not wait for the debounced full scan that a
    /// short-lived preloader cannot survive.
    /// <para>USB 拓扑 <c>Added</c> 事件一报告 MTK BROM/preloader 端口就立刻发起 boot 握手。事件携带最新描述符，
    /// 因此不必等待短暂 preloader 无法存活的去抖动全量扫描。</para>
    /// </summary>
    /// <param name="info">The freshly enumerated USB device from the topology event.
    /// <para>来自拓扑事件的刚枚举出的 USB 设备。</para></param>
    private void ScheduleImmediateMtkHandshake(UsbDeviceInfo info,
        DateTimeOffset observedAtUtc, long observedTimestamp)
    {
        if (!ShouldHandshakeArrival(info))
        {
            return;
        }

        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
            $"MTK arrival: submitting descriptor for '{info.DeviceKey}' ({info.VendorId:X4}:{info.ProductId:X4}).");
        OnDeviceArrived(info, ArrivalQuality.Descriptor, observedAtUtc, observedTimestamp);
    }

    /// <summary>
    /// Decides whether an arriving USB device must be handshaken immediately. BROM and preloader ports (and ports
    /// whose interface metadata is not complete yet) qualify; stages that provably must not receive boot bytes do not.
    /// <para>判断到达的 USB 设备是否必须立即握手。BROM、preloader 端口（以及接口元数据尚不完整的端口）符合条件；
    /// 确证不能接收 boot 字节的阶段不符合。</para>
    /// </summary>
    internal static bool ShouldHandshakeArrival(UsbDeviceInfo info)
    {
        if (info is null || string.IsNullOrWhiteSpace(info.DeviceKey)
            || !string.Equals(UsbProtocolClassifier.Classify(info), "mtk", StringComparison.Ordinal))
        {
            return false;
        }

        var mode = MtkModeClassifier.Classify(info).Mode;
        return mode is not (MtkUsbMode.LoggingOnly or MtkUsbMode.DaRuntime or MtkUsbMode.AgentlessAdb);
    }


    /// <summary>
    /// Schedules automatic handshakes for every newly discovered MTK BROM/preloader endpoint; already scheduled
    /// an exact serial binding that appears later starts a new probe for the same endpoint.
    /// <para>为新发现的 MTK 启动端点调度握手；同一端点稍后出现精确串口绑定时重新探测。</para>
    /// </summary>
    /// <param name="devices">The devices produced by this scan. <para>本次扫描得到的设备。</para></param>
    private void ScheduleMtkHandshakes(IReadOnlyList<DetectedDevice> devices,
        DateTimeOffset observedAtUtc, long observedTimestamp)
    {
        foreach (var device in devices)
        {
            if (device.Protocol != DeviceProtocolKind.Mtk
                || !IsBootHandshakeStage(device))
            {
                continue;
            }

            if (device.MtkIdentity is not null)
            {
                continue;
            }

            var info = device.Endpoint?.UsbInfo;
            if (info is null)
            {
                continue;
            }

            var port = device.BoundSerialPort;
            if (BeginMtkProbe(device.Key, port) is not { } probe)
            {
                continue;
            }

            if (port is null)
            {
                OnDeviceArrived(info, ArrivalQuality.Inventoried, observedAtUtc, observedTimestamp);
            }
            _ = Task.Run(() => ProbeMtkPortAsync(info, probe));
        }
    }

    internal MtkProbe? BeginMtkProbe(string key, string? port)
    {
        MtkProbe? previous;
        MtkProbe probe;
        lock (_scheduledMtkHandshakesGate)
        {
            if (_disposed || (_scheduledMtkHandshakes.TryGetValue(key, out previous)
                && string.Equals(previous.Port, port, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
            _scheduledMtkHandshakes[key] = probe = new MtkProbe(port);
        }
        DeviceArrivalPipeline.CancelQuietly(previous?.Lifetime);
        return probe;
    }

    private async Task ProbeMtkPortAsync(UsbDeviceInfo info, MtkProbe probe)
    {
        using var budget = probe.Lifetime;
        var token = budget.Token;
        try
        {
            if (probe.Port is not { } port)
            {
                if (OperatingSystem.IsWindows())
                {
                    foreach (var delay in new[] { 100, 200, 400, 800, 1600 })
                    {
                        await Task.Delay(delay, token).ConfigureAwait(false);
                        if (_controller.ResolveBoundSerialPort(info) is not null)
                        {
                            ScheduleChange();
                            return;
                        }
                    }
                }
                return;
            }

            var backoff = 200;
            for (var attempt = 1; attempt <= 6; attempt++)
            {
                token.ThrowIfCancellationRequested();
                if (!string.Equals(_controller.ResolveBoundSerialPort(info), port, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                DeviceLease? lease;
                try
                {
                    lease = await _mtkConnections.HandshakePortAsync(port, ct => OpenMtkPortAsync(async (intent, openToken) =>
                    {
                        if (!string.Equals(_controller.ResolveBoundSerialPort(info), port, StringComparison.OrdinalIgnoreCase))
                        {
                            return null;
                        }
                        return await _controller.BringUpAsync(new DeviceBringUpSignal
                        {
                            ProtocolToken = "mtk",
                            Kind = DeviceArrivalKind.UsbDescriptors,
                            Address = info.DeviceKey,
                            Descriptors = info,
                            BaudRate = AutomaticMtkBaudRate,
                            Intent = intent,
                        }, openToken).ConfigureAwait(false);
                    }, ct), token).ConfigureAwait(false);
                }
                catch (SerialPortUnavailableException) when (attempt < 6)
                {
                    lease = null;
                }
                if (lease is not null)
                {
                    LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
                        $"MTK identity ready on {port} (attempt {attempt}).");
                    return;
                }
                if (attempt < 6)
                {
                    await Task.Delay(backoff, token).ConfigureAwait(false);
                    backoff = Math.Min(backoff * 2, 1000);
                }
            }
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"MTK identity unavailable: could not lease {port} after six attempts; refresh to retry.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"MTK identity probe on {probe.Port} failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            probe.Completed = true;
        }
    }

    internal static async Task<DeviceLease?> OpenMtkPortAsync(
        Func<DeviceBringUpIntent, CancellationToken, Task<DeviceLease?>> open, CancellationToken token)
    {
        try
        {
            return await open(DeviceBringUpIntent.Automatic, token).ConfigureAwait(false);
        }
        catch (MtkProtocolException ex) when (ex.FailureKind == MtkProtocolFailureKind.BootHandshakeNotSynchronized)
        {
            token.ThrowIfCancellationRequested();
        }

        var lease = await open(DeviceBringUpIntent.AttachExistingStage, token).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }
        try
        {
            if (!lease.TryGetSession<MtkSession>(out var session))
            {
                throw new InvalidOperationException("A MediaTek serial lease requires an MTK session.");
            }
            await session.AdoptCommandModeAsync(token).ConfigureAwait(false);
            return lease;
        }
        catch
        {
            await lease.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private void ReleaseRemovedMtkPort(UsbDeviceInfo removed)
    {
        if (string.IsNullOrWhiteSpace(removed.DevicePath) || _lastScan is not { } devices)
        {
            return;
        }
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var device in devices)
        {
            if (device.Protocol == DeviceProtocolKind.Mtk && device.BoundSerialPort is { } port
                && string.Equals(device.UsbInfo?.DevicePath, removed.DevicePath, comparison))
            {
                ForgetMtkProbes(pair => pair.Key == device.Key);
                _mtkConnections.RemovePort(port);
            }
        }
    }

    /// <summary>
    /// Reports whether a projected MTK device sits in a stage that accepts the boot handshake. The projection's
    /// state text can be empty when interface metadata was not observed during enumeration, so the live USB
    /// descriptors are classified again instead of trusting that string.
    /// <para>报告投影出的 MTK 设备是否处于接受 boot 握手的阶段。枚举时未观测到接口元数据时投影状态文本可能为空，
    /// 因此重新分类实时 USB 描述符，而不盲信该字符串。</para>
    /// </summary>
    private static bool IsBootHandshakeStage(DetectedDevice device)
    {
        if (device.Endpoint?.UsbInfo is { } info)
        {
            var mode = MtkModeClassifier.Classify(info).Mode;
            return mode is not (MtkUsbMode.LoggingOnly or MtkUsbMode.DaRuntime or MtkUsbMode.AgentlessAdb);
        }

        return device.State is "brom" or "preloader";
    }
    /// <summary>
    /// Forgets scheduled handshakes whose endpoint disappeared, so a reconnected preloader port is handshaken
    /// again instead of inheriting the scheduling state of a previous attachment.
    /// <para>忘记端点已消失的握手记录，使重新连接的 preloader 端口再次被握手，而不是继承上一次连接的计划状态。</para>
    /// </summary>
    /// <param name="devices">The devices produced by this scan. <para>本次扫描得到的设备。</para></param>
    private void ForgetRemovedMtkHandshakes(IReadOnlyList<DetectedDevice> devices)
    {
        var live = devices.Where(device => device.Protocol == DeviceProtocolKind.Mtk)
            .Select(device => device.Key)
            .ToHashSet(StringComparer.Ordinal);
        ForgetMtkProbes(pair => !live.Contains(pair.Key));
    }

    private void ForgetMtkProbes(Func<KeyValuePair<string, MtkProbe>, bool> remove)
    {
        KeyValuePair<string, MtkProbe>[] removed;
        lock (_scheduledMtkHandshakesGate)
        {
            removed = _scheduledMtkHandshakes.Where(remove).ToArray();
            foreach (var pair in removed)
            {
                _scheduledMtkHandshakes.Remove(pair.Key);
            }
        }
        foreach (var pair in removed)
        {
            DeviceArrivalPipeline.CancelQuietly(pair.Value.Lifetime);
        }
    }
}