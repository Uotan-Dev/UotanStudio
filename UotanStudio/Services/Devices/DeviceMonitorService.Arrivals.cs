using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.HandshakeEvidence;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>
    /// Quality of each arrival signal; a later, more precise descriptor supersedes a coarser path signal for the
    /// same physical device instead of starting a second handshake on the same short-lived port.
    /// <para>各到达信号的质量；同一物理设备后续更精确的描述符会抢占较粗的路径信号，而不是在同一短暂端口上
    /// 发起第二次握手。</para>
    /// </summary>
    private static class ArrivalQuality
    {
        public const int ArrivalPath = 1;
        public const int ComPort = 2;
        public const int Descriptor = 3;
        public const int Inventoried = 4;
    }

    /// <summary>
    /// Builds the minimal HandshakeReady work and the detached OperationReady pass for one classified arrival.
    /// The handshake must settle inside the 500 ms critical path; identity refresh and other heavy work are
    /// deferred to OperationReady and bounded separately.
    /// <para>为一次已分类到达构建最小 HandshakeReady 工作与独立的 OperationReady 阶段。握手必须在 500 ms
    /// 关键路径内结束；身份刷新与其它重工作延后至 OperationReady 并单独设硬上限。</para>
    /// </summary>
    private DeviceArrivalWork? BuildArrivalWork(DeviceArrival arrival)
    {
        if (arrival.Protocol is null)
        {
            return null;
        }

        return arrival.Protocol switch
        {
            DeviceProtocolKind.Mtk => BuildMtkArrivalWork(arrival),
            DeviceProtocolKind.Unisoc => BuildUnisocArrivalWork(arrival),
            DeviceProtocolKind.Edl => BuildEdlArrivalWork(arrival),
            _ => new DeviceArrivalWork(_ => Task.CompletedTask,
                _ => RefreshDeviceListAsync(), ResolveProfile(arrival),
                () => ProtocolHandshakeEvidence.FromFacts(
                    HandshakeEvidenceAdapters.FromUsbDescriptor(FindUsbInfoByKey(arrival.StableKey)))),
        };
    }

    private DeviceArrivalWork BuildMtkArrivalWork(DeviceArrival arrival)
    {
        var facts = HandshakeEvidenceFacts.Empty;

        async Task HandshakeAsync(CancellationToken token)
        {
            if (arrival.FallbackKey is { } fallback)
            {
                var lease = await _controller.BringUpAsync(new DeviceBringUpSignal
                {
                    ProtocolToken = "mtk",
                    Kind = LooksLikeComPort(fallback)
                        ? DeviceArrivalKind.SerialPort
                        : DeviceArrivalKind.UsbDevicePath,
                    Address = fallback,
                    BaudRate = AutomaticMtkBaudRate,
                }, token).ConfigureAwait(false);
                if (lease is not null)
                {
                    facts = facts.Union(HandshakeEvidenceAdapters.FromLease(lease));
                    RememberMtkIdentity(arrival.StableKey, lease);
                    if (!LooksLikeComPort(fallback))
                    {
                        await _mtkConnections.ParkArrivalLeaseAsync(lease, fallback, token).ConfigureAwait(false);
                    }
                    return;
                }

                return;
            }

            var device = new DetectedDevice
            {
                Key = arrival.StableKey,
                Serial = arrival.StableKey,
                Protocol = DeviceProtocolKind.Mtk,
                Transport = DeviceTransportKind.Usb,
            };

            var info = FindUsbInfoByKey(arrival.StableKey);
            if (info is not null)
            {
                var vcom = await _mtkConnections.HandshakeVcomAsync(info, device, AutomaticMtkBaudRate, token)
                    .ConfigureAwait(false);
                if (vcom is not null)
                {
                    facts = facts.Union(HandshakeEvidenceAdapters.FromLease(vcom));
                    RememberMtkIdentity(arrival.StableKey, vcom);
                    return;
                }
            }

            var handshaken = await _mtkConnections.HandshakeAsync(device, token, info).ConfigureAwait(false);
            facts = facts.Union(HandshakeEvidenceAdapters.FromLease(handshaken));
            RememberMtkIdentity(arrival.StableKey, handshaken);
        }

        return new DeviceArrivalWork(HandshakeAsync, _ => RefreshDeviceListAsync(), ResolveProfile(arrival),
            () => ProtocolHandshakeEvidence.FromFacts(facts));
    }

    private void RememberMtkIdentity(string stableKey, DeviceLease lease)
    {
        if (lease.TryGetSession<MtkSession>(out var session) && session.DeviceInfo is { } identity)
        {
            _mtkHandshakeIdentities[stableKey] = identity;
        }
    }

    private DeviceArrivalWork BuildUnisocArrivalWork(DeviceArrival arrival)
    {
        var facts = HandshakeEvidenceFacts.Empty;

        async Task HandshakeAsync(CancellationToken token)
        {
            if (arrival.FallbackKey is { } fallbackKey)
            {
                var lease = await _controller.BringUpAsync(new DeviceBringUpSignal
                {
                    ProtocolToken = "unisoc",
                    Kind = LooksLikeComPort(fallbackKey)
                        ? DeviceArrivalKind.SerialPort
                        : DeviceArrivalKind.UsbDevicePath,
                    Address = fallbackKey,
                    BaudRate = AutomaticUnisocBaudRate,
                }, token).ConfigureAwait(false);
                if (lease is null)
                {
                    throw new IOException(
                        $"Unisoc arrival path '{fallbackKey}' answered neither the serial nor the USB shape.");
                }

                facts = facts.Union(HandshakeEvidenceAdapters.FromLease(lease));
                lease.Dispose();
                return;
            }

            var device = new DetectedDevice
            {
                Key = arrival.StableKey,
                Serial = arrival.StableKey,
                Protocol = DeviceProtocolKind.Unisoc,
                Transport = DeviceTransportKind.Usb,
            };
            var status = await QueryUnisocStatusAsync(device, token).ConfigureAwait(false);
            facts = facts.Union(HandshakeEvidenceAdapters.FromUnisocStage(status.Stage, true));
            _ = status;
        }

        return new DeviceArrivalWork(HandshakeAsync, _ => RefreshDeviceListAsync(), ResolveProfile(arrival),
            () => ProtocolHandshakeEvidence.FromFacts(facts));
    }

    private DeviceArrivalWork BuildEdlArrivalWork(DeviceArrival arrival)
    {
        var facts = HandshakeEvidenceFacts.Empty;

        async Task HandshakeAsync(CancellationToken token)
        {
            var device = new DetectedDevice
            {
                Key = arrival.StableKey,
                Serial = arrival.StableKey,
                Protocol = DeviceProtocolKind.Edl,
                Transport = DeviceTransportKind.Usb,
            };
            await ProbeEdlProtocolAsync(device, token).ConfigureAwait(false);
            facts = facts.Union(ReadEdlHandshakeEvidence(arrival.StableKey));
        }

        return new DeviceArrivalWork(HandshakeAsync, _ => RefreshDeviceListAsync(), ResolveProfile(arrival),
            () => ProtocolHandshakeEvidence.FromFacts(facts));
    }

    private static bool LooksLikeComPort(string key)
        => key.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("/dev/tty", StringComparison.Ordinal)
            || key.StartsWith("/dev/cu.", StringComparison.Ordinal);

    private UsbDeviceInfo? FindUsbInfoByKey(string key)
    {
        foreach (var info in ListUsbDevices())
        {
            if (string.Equals(info.DeviceKey, key, StringComparison.Ordinal))
            {
                return info;
            }
        }
        return null;
    }

    private Task RefreshDeviceListAsync()
    {
        ScheduleChange();
        return Task.CompletedTask;
    }

    private Task OnArrivalResult(DeviceArrivalResult result)
    {
        var level = result.HandshakeState is ArrivalStageState.Ready ? LogLevel.Info : LogLevel.Debug;
        LogService.Instance.Write(level, "DeviceMonitor",
            $"Arrival '{result.StableKey}' ({result.Protocol?.ToString() ?? "unknown"}): " +
            $"handshake={result.HandshakeState} in {result.HandshakeMilliseconds} ms, " +
            $"operation={result.OperationState} in {result.OperationMilliseconds} ms" +
            (string.IsNullOrEmpty(result.OverLimitReason) ? string.Empty : $" [{result.OverLimitReason}]") +
            (string.IsNullOrEmpty(result.Reason) ? string.Empty : $" ({result.Reason})"));
        return Task.CompletedTask;
    }

    private Task OnArrivalOperationReady(DeviceArrivalResult result)
    {
        LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
            $"Arrival '{result.StableKey}' operation ready: {result.OperationState} in " +
            $"{result.OperationMilliseconds} ms" +
            (string.IsNullOrEmpty(result.OverLimitReason) ? string.Empty : $" [{result.OverLimitReason}]") +
            (string.IsNullOrEmpty(result.Reason) ? string.Empty : $" ({result.Reason})"));
        return Task.CompletedTask;
    }

    private void OnArrivalFault(Exception exception)
        => LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
            $"Arrival pipeline fault: {exception.GetType().Name}: {exception.Message}");

    private static IProtocolHandshakeProfile? ResolveProfile(DeviceArrival arrival)
    {
        if (arrival.Protocol is null)
        {
            return null;
        }

        var route = LooksLikeServerTarget(arrival.FallbackKey)
            ? HandshakeRoute.Server
            : HandshakeRoute.Direct;
        return ProtocolHandshakeProfiles.Resolve(arrival.Protocol.Value, route);
    }

    private static bool LooksLikeServerTarget(string? key)
        => key is not null
            && (key.StartsWith("tcp:", StringComparison.Ordinal)
                || key.StartsWith("adb:", StringComparison.Ordinal)
                || key.StartsWith("hdc:", StringComparison.Ordinal));

    /// <summary>Submits a USB arrival carrying full descriptors to the pipeline.</summary>
    /// <param name="info">The USB descriptors carried by the arrival event.</param>
    /// <param name="quality">Evidence quality of this arrival signal.</param>
    /// <param name="observedAtUtc">Wall-clock instant the original USB event was received.</param>
    /// <param name="observedTimestamp">Pipeline-clock instant the original USB event was received.</param>
    internal void OnDeviceArrived(UsbDeviceInfo info, int quality,
        DateTimeOffset? observedAtUtc = null, long? observedTimestamp = null)
    {
        var protocol = Classify(info);
        if (protocol is null)
        {
            return;
        }

        _ = _arrivalPipeline.Submit(new DeviceArrival(
            info.DeviceKey,
            protocol,
            quality,
            NeedsHandshake(protocol.Value),
            null,
            ObservedAtUtc: observedAtUtc ?? DateTimeOffset.UtcNow,
            ObservedTimestamp: observedTimestamp ?? DeviceArrival.CaptureTimestamp()));
    }

    /// <summary>Submits an OS arrival path to the pipeline using the canonical VID/PID classification.</summary>
    internal void OnArrivalPathArrived(string devicePath)
    {
        var observedAtUtc = DateTimeOffset.UtcNow;
        var observedTimestamp = DeviceArrival.CaptureTimestamp();
        var token = UotanStudio.Comm.Devices.Discovery.UsbProtocolClassifier.ClassifyPath(devicePath);
        var protocol = ProtocolKindFromToken(token);
        if (protocol is null || !NeedsHandshake(protocol.Value))
        {
            return;
        }

        _ = _arrivalPipeline.Submit(new DeviceArrival(
            devicePath,
            protocol,
            ArrivalQuality.ArrivalPath,
            true,
            null,
            devicePath,
            observedAtUtc,
            observedTimestamp));
    }

    /// <summary>Submits a bare COM port arrival using the canonical PnP hardware-id classification.</summary>
    internal void OnComPortArrivedForPipeline(string port)
    {
        var observedAtUtc = DateTimeOffset.UtcNow;
        var observedTimestamp = DeviceArrival.CaptureTimestamp();
        string? token = null;
        if (OperatingSystem.IsWindows())
        {
            token = UotanStudio.Comm.Transports.Usb.Backend.Windows.FastBootPortEnumerator.ClassifyPort(port);
        }

        var protocol = ProtocolKindFromToken(token);
        if (protocol is null || !NeedsHandshake(protocol.Value))
        {
            return;
        }

        _ = _arrivalPipeline.Submit(new DeviceArrival(
            port,
            protocol,
            ArrivalQuality.ComPort,
            true,
            null,
            port,
            observedAtUtc,
            observedTimestamp));
    }

    private static bool NeedsHandshake(DeviceProtocolKind protocol) => protocol is
        DeviceProtocolKind.Mtk or DeviceProtocolKind.Unisoc or DeviceProtocolKind.Edl;
}