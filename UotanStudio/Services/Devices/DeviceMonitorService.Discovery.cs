using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Ftdi;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Protocols.SpacemiT;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Comm.Routing;





namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    private const int SlowScanMilliseconds = 120;
    private const int AutomaticEdlProbeTimeoutSeconds = 20;

    /// <summary>Background budget for one automatic MTK boot handshake. <para>一次自动 MTK boot 握手的后台预算。</para></summary>
    private const int AutomaticMtkHandshakeTimeoutSeconds = 8;

    /// <summary>The baud rate of the MTK preloader VCOM port. <para>MTK preloader VCOM 端口的波特率。</para></summary>
    private const int AutomaticMtkBaudRate = 115200;

    /// <summary>Line speed used by the automatic Unisoc arrival-path handshake; the vendor download default.
    /// <para>紫光自动到达路径握手使用的线路速度；厂商下载默认值。</para></summary>
    private const int AutomaticUnisocBaudRate = 115200;
    /// <summary>
    /// How long a caller waits for the single scan slot before answering from the last published result. The window is
    /// longer than any healthy scan, so a caller waits instead of reporting a device list that was never observed, while
    /// a caller behind one genuinely slow scan still gets an answer instead of blocking indefinitely.
    /// <para>调用方在按上次已发布结果作答之前等待唯一扫描槽位的时长。该窗口长于任何健康扫描，因此调用方会等待，
    /// 而不是报告一份从未观测到的设备列表；同时，排在真正缓慢的扫描之后的调用方仍能得到答复，而不是无限阻塞。</para>
    /// </summary>
    private static readonly TimeSpan ScanLockWait = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan ScanLockRetryInterval = TimeSpan.FromMilliseconds(50);

    private readonly Lock _scanLock = new();
    private long _scanStartedTicks;
    private long _scanLockWaits;
    private long _scanLockTimeouts;
    private readonly Lock _scheduledEdlProbesGate = new();
    private readonly HashSet<string> _scheduledEdlProbes = new(StringComparer.Ordinal);
    private readonly Lock _scheduledMtkHandshakesGate = new();
    private readonly HashSet<string> _scheduledMtkHandshakes = new(StringComparer.Ordinal);
    private volatile IReadOnlyList<DetectedDevice>? _lastScan;
    /// <summary>
    /// Full scan of the direct-USB endpoints plus the adb and HDC server targets, cached until the
    /// next device change.
    /// <para>全量扫描直连 USB 端点并并入 adb 与 HDC server 目标，结果缓存至下一次设备变更。</para>
    /// </summary>
    /// <remarks>
    /// Scans are single-flight. A caller that cannot take the slot waits up to <see cref="ScanLockWait"/> in short
    /// intervals, so a device list that another thread is already producing is returned to it rather than a list from
    /// before that scan started. A waiting caller that never gets the slot answers from the last published result and
    /// reports the skip, because an empty list would claim "no devices" about a bus nobody has finished observing.
    /// <para>扫描是单飞式的。拿不到槽位的调用方按短间隔等待至多 <see cref="ScanLockWait"/>，从而拿到另一个线程正在
    /// 产出的设备列表，而不是该次扫描开始之前的列表。始终拿不到槽位的调用方按上次已发布结果作答并记录跳过，
    /// 因为返回空列表等于对一条尚未观测完的总线声称“没有设备”。</para>
    /// </remarks>
    /// <returns>The detected devices from this scan or from the cache. <para>本次扫描或缓存中的设备列表。</para></returns>
    public IReadOnlyList<DetectedDevice> Scan()
    {
        var cached = _cachedScan;
        if (cached is not null)
        {
            return cached;
        }

        if (!EnterScanSlot())
        {
            var previous = _lastScan;
            LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"Scan skipped after waiting {ScanLockWait.TotalMilliseconds:F0} ms for a running scan " +
                $"(started {Environment.TickCount64 - Interlocked.Read(ref _scanStartedTicks)} ms ago): returning the " +
                $"previous {previous?.Count ?? 0} device(s) rather than an empty list that would read as 'no devices'.");
            return previous ?? [];
        }

        try
        {
            cached = _cachedScan;
            if (cached is not null)
            {
                return cached;
            }

            var observedAtUtc = DateTimeOffset.UtcNow;
            var observedTimestamp = DeviceArrival.CaptureTimestamp();
            var version = Interlocked.Read(ref _scanVersion);
            var scanWatch = System.Diagnostics.Stopwatch.StartNew();
            Interlocked.Exchange(ref _scanStartedTicks, Environment.TickCount64);
            IReadOnlyList<DetectedDevice> devices;
            try
            {
                devices = ScanCore();
            }
            finally
            {
                Interlocked.Exchange(ref _scanStartedTicks, 0);
            }

            scanWatch.Stop();
            _lastScan = devices;
            if (scanWatch.ElapsedMilliseconds >= SlowScanMilliseconds)
            {
                LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
                    $"Full scan took {scanWatch.ElapsedMilliseconds} ms for {devices.Count} device(s); callers waiting on the " +
                    "scan lock stall for that long.");
            }
            if (version == Interlocked.Read(ref _scanVersion))
            {
                _cachedScan = devices;
            }

            ScheduleEdlStageProbes(devices, observedAtUtc, observedTimestamp);
            ScheduleMtkHandshakes(devices, observedAtUtc, observedTimestamp);
            return devices;
        }
        finally
        {
            _scanLock.Exit();
        }
    }

    /// <summary>
    /// Takes the single scan slot, waiting in short intervals instead of one long blocking attempt, so a caller keeps
    /// observing the cache another thread may be publishing while it waits.
    /// <para>取得唯一的扫描槽位，按短间隔等待而不是一次长阻塞，使调用方在等待期间能持续观察到另一个线程可能已发布的缓存。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the slot was taken and must be released by the caller.
    /// <para>取得槽位且必须由调用方释放时为 <see langword="true"/>。</para></returns>
    private bool EnterScanSlot()
    {
        var started = Environment.TickCount64;
        Interlocked.Increment(ref _scanLockWaits);
        do
        {
            if (_scanLock.TryEnter())
            {
                return true;
            }

            if (_cachedScan is not null)
            {
                return false;
            }

            Thread.Sleep(ScanLockRetryInterval);
        }
        while (Environment.TickCount64 - started < ScanLockWait.TotalMilliseconds);

        Interlocked.Increment(ref _scanLockTimeouts);
        return false;
    }

    /// <summary>
    /// Probes every newly discovered EDL endpoint once in the background, so the device list shows the real
    /// Sahara/Firehose stage instead of staying at the default unknown value until the details page is opened. A probe
    /// that is already running is skipped by the connection cache, and a failed probe keeps the last observed stage.
    /// <para>在后台对每个新发现的 EDL 端点探测一次，使设备列表显示真实的 Sahara/Firehose 阶段，而不是在打开详情页
    /// 之前一直停留在默认的未知值。正在运行的探测由连接缓存跳过，失败的探测保留上次观测到的阶段。</para>
    /// </summary>
    /// <param name="devices">The devices produced by this scan.<para>本次扫描得到的设备。</para></param>
    private void ScheduleEdlStageProbes(IReadOnlyList<DetectedDevice> devices,
        DateTimeOffset observedAtUtc, long observedTimestamp)
    {
        foreach (var device in devices)
        {
            if (device.Protocol != DeviceProtocolKind.Edl || device.EdlProtocol != EdlProtocolState.Unknown)
            {
                continue;
            }

            lock (_scheduledEdlProbesGate)
            {
                if (!_scheduledEdlProbes.Add(device.Key))
                {
                    continue;
                }
            }

            _ = _arrivalPipeline.Submit(new DeviceArrival(
                device.Key, DeviceProtocolKind.Edl, ArrivalQuality.Inventoried,
                NeedsHandshake(DeviceProtocolKind.Edl), null,
                ObservedAtUtc: observedAtUtc, ObservedTimestamp: observedTimestamp));
        }
    }

    /// <summary>
    /// Runs one automatic stage probe and forgets the key again when it produced no conclusion, so a later scan can
    /// retry a device that was busy or silent during this attempt.
    /// <para>执行一次自动阶段探测；未得出结论时再次忘记该键，使后续扫描可以重试本次繁忙或静默的设备。</para>
    /// </summary>
    /// <param name="device">The EDL endpoint to classify.<para>要分类的 EDL 端点。</para></param>
    private async Task ProbeEdlStageInBackgroundAsync(DetectedDevice device)
    {
        try
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(AutomaticEdlProbeTimeoutSeconds));
            var state = await ProbeEdlProtocolAsync(device, budget.Token).ConfigureAwait(false);
            if (state != EdlProtocolState.Unknown)
            {
                LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
                    $"Automatic EDL stage probe classified '{device.Key}' as {state}.");
                return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"Automatic EDL stage probe for '{device.Key}' ended without a conclusion: " +
                $"{ex.GetType().Name}: {ex.Message}");
        }

        lock (_scheduledEdlProbesGate)
        {
            _scheduledEdlProbes.Remove(device.Key);
        }
    }

    /// <summary>
    /// Forgets scheduled probes whose endpoint disappeared, so a reconnected device is classified again instead of
    /// inheriting the scheduling state of a previous attachment.
    /// <para>忘记端点已消失的探测记录，使重新连接的设备再次被分类，而不是继承上一次连接的计划状态。</para>
    /// </summary>
    /// <param name="devices">The devices produced by this scan.<para>本次扫描得到的设备。</para></param>
    private void ForgetRemovedEdlProbes(IReadOnlyList<DetectedDevice> devices)
    {
        var live = devices.Where(device => device.Protocol == DeviceProtocolKind.Edl)
            .Select(device => device.Key)
            .ToHashSet(StringComparer.Ordinal);
        lock (_scheduledEdlProbesGate)
        {
            _scheduledEdlProbes.RemoveWhere(key => !live.Contains(key));
        }
    }

    /// <summary>
    /// Performs the actual full enumeration and classification.
    /// <para>执行实际的全量枚举与分类。</para>
    /// </summary>
    /// <returns>The classified device list with same-endpoint entries coalesced. <para>分类后的设备列表，同端点条目已合并。</para></returns>
    /// <remarks>
    /// Discovery has already resolved the endpoint serial, including the memoized fastboot getvar probe, so a row
    /// takes that value instead of claiming the same interface a second time in one pass.
    /// <para>发现阶段已解析过端点 serial（包括带记忆化的 fastboot getvar 探测），条目直接采用该值，
    /// 而不是在同一轮内对同一接口重复认领一次。</para>
    /// </remarks>
    private IReadOnlyList<DetectedDevice> ScanCore()
    {
        List<DetectedDevice> devices = [];
        var refreshWatch = System.Diagnostics.Stopwatch.StartNew();
        var endpoints = _controller.RefreshAsync().GetAwaiter().GetResult().Endpoints;
        refreshWatch.Stop();
        if (refreshWatch.ElapsedMilliseconds >= SlowScanMilliseconds)
        {
            LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
                $"Controller refresh took {refreshWatch.ElapsedMilliseconds} ms for {endpoints.Length} endpoint(s).");
        }
        var usbEndpoints = endpoints.Where(endpoint => endpoint.UsbInfo is not null).ToArray();
        var usbInfos = usbEndpoints.Select(endpoint => endpoint.UsbInfo!).ToArray();
        var adbDevices = endpoints.Where(endpoint => endpoint.Protocol == "adb" &&
            endpoint.Route == "server").ToArray();
        RecordAdbServerTargets(adbDevices);
        var hdcTargets = endpoints.Where(endpoint => endpoint.Protocol == "hdc" &&
            endpoint.Route == "server").ToArray();
        ReconcileManualNetworkTargets(adbDevices);
        foreach (var usbEndpoint in usbEndpoints)
        {
            var info = usbEndpoint.UsbInfo!;
            var protocol = Classify(info);
            if (protocol is null)
            {
                continue;
            }

            var serial = IsUsableSerial(info.SerialNumber) ? info.SerialNumber : UsbSerialOf(usbEndpoint);
            if (protocol == DeviceProtocolKind.Rkdl && !IsUsableSerial(serial))
                serial = ReadRkdlSerial(info);
            devices.Add(new DetectedDevice
            {
                Key = info.DeviceKey,
                Serial = serial ?? $"{info.VendorId:X4}:{info.ProductId:X4}",
                PhysicalId = PhysicalIdFor(info, serial),
                Endpoint = usbEndpoint,
                BoundSerialPort = protocol == DeviceProtocolKind.Diagnostic &&
                    UsbProtocolClassifier.IsQualcommComposite(info.VendorId, info.ProductId)
                    ? _controller.ResolveBoundSerialPort(info) : null,
                Protocol = protocol.Value,
                Transport = DeviceTransportKind.Usb,
                State = protocol.Value switch
                {
                    DeviceProtocolKind.Adb => "device",
                    DeviceProtocolKind.Fastboot => "fastboot",
                    DeviceProtocolKind.Edl => "edl",
                    DeviceProtocolKind.Rkdl => RkdlState(info),
                    DeviceProtocolKind.Mtk => MtkState(info),
                    DeviceProtocolKind.Hdc => "device",
                    DeviceProtocolKind.Diagnostic => "diag",
                    DeviceProtocolKind.Sunxi => "sunxi",
                    DeviceProtocolKind.Unisoc => "connected",
                    DeviceProtocolKind.Ftdi => "bridge",
                    DeviceProtocolKind.Amlogic => "connected",
                    DeviceProtocolKind.WindowsPhone => "connected",
                    DeviceProtocolKind.IpOverUsb => "connected",
                    _ => string.Empty,
                },
                VendorId = info.VendorId,
                ProductId = info.ProductId,
                EdlProtocol = protocol == DeviceProtocolKind.Edl
                    ? _edlConnections.GetState(info.DeviceKey) : EdlProtocolState.Unknown,
                FastbootStage = protocol == DeviceProtocolKind.Fastboot
                    ? SpacemiTBootStageClassifier.FromIdentity(info.VendorId, info.ProductId, serial)
                    : SpacemiTBootStage.Unknown,
            });
        }

        foreach (var target in hdcTargets)
        {
            if (HdcDevice(target, usbInfos) is { } device)
            {
                devices.Add(device);
            }
        }

        var resolvedEndpoints = adbDevices
            .Where(target => target.AliasAddress is not null)
            .Select(target => target.AliasAddress!)
            .ToHashSet(StringComparer.Ordinal);
        var adbInventory = adbDevices.Length > 0 && usbInfos.Any(static info =>
            UsbProtocolClassifier.IsQualcommComposite(info.VendorId, info.ProductId))
            ? ListUsbDevices() : usbInfos;
        foreach (var target in adbDevices)
        {
            if (AdbDevice(target, adbInventory,
                target.AliasAddress ?? (resolvedEndpoints.Contains(target.Address) ? target.Address : null)) is { } device)
            {
                devices.Add(device);
            }
        }

        foreach (var target in ManualNetworkTargets.OrderByDescending(IsManualNetworkTargetVerified))
        {
            if (devices.Any(entry => string.Equals(entry.Serial, target, StringComparison.Ordinal)) ||
                HasAdbNetworkHost(devices, target))
            {
                continue;
            }

            devices.Add(new DetectedDevice
            {
                Key = "adb-tcp:" + target,
                Serial = target,
                NetworkAlias = resolvedEndpoints.Contains(target) ? target : null,
                Protocol = DeviceProtocolKind.Adb,
                Transport = DeviceTransportKind.Tcp,
                State = ManualNetworkTargetState(IsManualNetworkTargetVerified(target)),
            });
        }

        foreach (var target in ManualHdcTargets)
        {
            if (devices.Any(entry => string.Equals(entry.Serial, target, StringComparison.Ordinal)))
            {
                continue;
            }

            devices.Add(new DetectedDevice
            {
                Key = "hdc-tcp:" + target,
                Serial = target,
                NetworkAlias = resolvedEndpoints.Contains(target) ? target : null,
                Protocol = DeviceProtocolKind.Hdc,
                Transport = DeviceTransportKind.Tcp,
                State = ManualNetworkTargetState(IsManualHdcTargetVerified(target)),
            });
        }

        foreach (var target in ManualFastbootTargets)
        {
            if (devices.Any(entry => string.Equals(entry.Serial, target, StringComparison.Ordinal) &&
                    entry.Protocol == DeviceProtocolKind.Fastboot &&
                    entry.Transport == DeviceTransportKind.Tcp))
            {
                continue;
            }

            devices.Add(new DetectedDevice
            {
                Key = "fastboot-tcp:" + target,
                Serial = target,
                Protocol = DeviceProtocolKind.Fastboot,
                Transport = DeviceTransportKind.Tcp,
                State = ManualNetworkTargetState(IsManualFastbootTargetVerified(target)),
            });
        }

        foreach (var target in ManualFastbootUdpTargets)
        {
            if (devices.Any(entry => string.Equals(entry.Serial, target, StringComparison.Ordinal) &&
                    entry.Protocol == DeviceProtocolKind.Fastboot &&
                    entry.Transport == DeviceTransportKind.Udp))
            {
                continue;
            }

            devices.Add(new DetectedDevice
            {
                Key = "fastboot-udp:" + target,
                Serial = target,
                Protocol = DeviceProtocolKind.Fastboot,
                Transport = DeviceTransportKind.Udp,
                State = ManualNetworkTargetState(IsManualFastbootUdpTargetVerified(target)),
            });
        }

        _edlConnections.RetainDevices(devices.Where(device => device.Protocol == DeviceProtocolKind.Edl)
            .Select(device => device.Key).ToHashSet(StringComparer.Ordinal));
        ForgetRemovedEdlProbes(devices);
        _mtkConnections.RetainDevices(devices.Where(device => device.Protocol == DeviceProtocolKind.Mtk)
            .Select(device => device.Key).ToHashSet(StringComparer.Ordinal));
        ForgetRemovedMtkHandshakes(devices);
        return CoalesceSameEndpoint(devices);
    }

    internal static bool IsSupportedHdcTarget(HdcTargetInfo target)
        => MapServerTransport(target.Transport) is not DeviceTransportKind.Unknown;

    /// <summary>
    /// Projects one adb server target into a device row keyed by the target address.
    /// <para>把一条 adb server 目标投影为以目标地址为键的设备行。</para>
    /// </summary>
    /// <param name="target">The adb server endpoint to project. <para>要投影的 adb server 端点。</para></param>
    /// <param name="usbInfos">Direct-USB device information used to resolve a physical identity. <para>用于解析物理身份的直接 USB 设备信息。</para></param>
    /// <param name="networkAlias">Network endpoint resolved for this target, or null when absent. <para>为该目标解析出的网络端点；缺失时为 null。</para></param>
    /// <returns>The device row for the target, or <see langword="null"/> when the server reports it offline; offline targets are filtered out instead of producing a row.
    /// <para>该目标对应的设备行；server 报告其离线时为 <see langword="null"/>；离线目标会被过滤而不生成设备行。</para></returns>
    internal static DetectedDevice? AdbDevice(DeviceEndpoint target, IReadOnlyList<UsbDeviceInfo> usbInfos,
        string? networkAlias)
    {
        var transport = MapServerTransport(target.TargetTransport);
        var state = AdbServerState(target.State);
        if (IsOfflineServerState(state))
        {
            return null;
        }

        var physicalId = transport == DeviceTransportKind.Usb
            ? FindServerUsbIdentity(usbInfos, target.Address, DeviceProtocolKind.Adb) : null;
        var composite = physicalId is null ? null : usbInfos.FirstOrDefault(info =>
            UsbProtocolClassifier.IsQualcommComposite(info.VendorId, info.ProductId) &&
            UsbProtocolClassifier.Classify(info) == "adb" && UsbPhysicalIdentity.Of(info, info.SerialNumber) == physicalId);
        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
            $"adb server channel device: {target.Address} ({transport})");
        return new DetectedDevice
        {
            Key = "adb:" + target.Address,
            Serial = target.Address,
            PhysicalId = physicalId,
            ServerUsb = composite,
            VendorId = composite?.VendorId ?? 0,
            ProductId = composite?.ProductId ?? 0,
            NetworkAlias = networkAlias,
            Endpoint = target,
            Protocol = DeviceProtocolKind.Adb,
            Transport = transport,
            State = state,
        };
    }

    /// <summary>
    /// Projects one HDC server target into a device row and filters out targets reported offline.
    /// <para>把一条 HDC server 目标投影为设备行，并过滤掉离线目标。</para>
    /// </summary>
    /// <param name="target">The HDC server endpoint to project. <para>要投影的 HDC server 端点。</para></param>
    /// <param name="usbInfos">Direct-USB device information used to resolve a physical identity. <para>用于解析物理身份的直接 USB 设备信息。</para></param>
    /// <returns>The device row for the target, or <see langword="null"/> when the target is offline or its link class is unsupported.
    /// <para>该目标对应的设备行；目标离线或链路类别不受支持时为 <see langword="null"/>。</para></returns>
    internal static DetectedDevice? HdcDevice(DeviceEndpoint target, IReadOnlyList<UsbDeviceInfo> usbInfos)
    {
        var transport = MapServerTransport(target.TargetTransport);
        if (transport == DeviceTransportKind.Unknown)
        {
            return null;
        }

        var state = HdcServerState(target.State);
        if (IsOfflineServerState(state))
        {
            return null;
        }

        return new DetectedDevice
        {
            Key = "hdc:" + target.Address,
            Serial = target.Address,
            PhysicalId = transport == DeviceTransportKind.Usb
                ? FindServerUsbIdentity(usbInfos, target.Address, DeviceProtocolKind.Hdc) : null,
            Endpoint = target,
            Protocol = DeviceProtocolKind.Hdc,
            Transport = transport,
            State = state,
        };
    }

    /// <summary>
    /// Normalizes the ADB server state text used by device rows; a missing state reads as offline.
    /// <para>规范化设备行使用的 ADB server 状态文本；缺失状态按离线处理。</para>
    /// </summary>
    /// <param name="state">State text reported by the ADB server. <para>ADB server 上报的状态文本。</para></param>
    /// <returns>The normalized state text. <para>规范化后的状态文本。</para></returns>
    internal static string AdbServerState(string? state) => state?.Trim().ToLowerInvariant() ?? "offline";

    /// <summary>
    /// Maps the HDC verbose listing state to the device row state; only connected and unauthorized targets stay visible.
    /// <para>把 HDC 详细列表状态映射为设备行状态；只有已连接与未授权目标保持可见。</para>
    /// </summary>
    /// <param name="state">State text reported by the HDC server. <para>HDC server 上报的状态文本。</para></param>
    /// <returns><c>device</c>, <c>unauthorized</c>, or <c>offline</c>. <para><c>device</c>、<c>unauthorized</c> 或 <c>offline</c>。</para></returns>
    internal static string HdcServerState(string? state)
    {
        var normalized = state?.Trim();
        if (string.Equals(normalized, "Connected", StringComparison.OrdinalIgnoreCase))
        {
            return "device";
        }

        if (string.Equals(normalized, "Unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return "unauthorized";
        }

        return "offline";
    }

    /// <summary>
    /// Whether a server-reported or mapped target state represents an offline row that the device manager hides.
    /// <para>server 上报或映射后的目标状态是否表示设备管理器隐藏的离线行。</para>
    /// </summary>
    /// <param name="state">State text to test. <para>待检查的状态文本。</para></param>
    /// <returns><see langword="true"/> for an offline state. <para>状态为离线时为 <see langword="true"/>。</para></returns>
    internal static bool IsOfflineServerState(string? state)
        => string.Equals(state?.Trim(), "offline", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Maps server-reported link text to a transport kind, matching the label case-insensitively and
    /// returning Unknown only for a link class this host does not serve.
    /// <para>把 server 上报的链路文本映射为传输类型；标签按不区分大小写匹配，只有本宿主不支持的链路类别才返回 Unknown。</para>
    /// </summary>
    /// <param name="targetTransport">The server-reported link text. <para>server 上报的链路文本。</para></param>
    /// <returns>The transport kind for the link text. <para>该链路文本对应的传输类型。</para></returns>
    internal static DeviceTransportKind MapServerTransport(string? targetTransport) =>
        targetTransport?.Trim().ToUpperInvariant() switch
        {
            "USB" => DeviceTransportKind.Usb,
            "TCP" => DeviceTransportKind.Tcp,
            _ => DeviceTransportKind.Unknown,
        };

    private static string ProtocolToken(DeviceProtocolKind protocol) => protocol switch
    {
        DeviceProtocolKind.Adb => "adb",
        DeviceProtocolKind.Hdc => "hdc",
        DeviceProtocolKind.Fastboot => "fastboot",
        DeviceProtocolKind.Edl => "edl",
        DeviceProtocolKind.Rkdl => "rkdl",
        DeviceProtocolKind.Mtk => "mtk",
        DeviceProtocolKind.Sunxi => "sunxi",
        DeviceProtocolKind.Unisoc => "unisoc",
        DeviceProtocolKind.Tegra => "tegra",
        DeviceProtocolKind.Diagnostic => "diag",
        DeviceProtocolKind.Ftdi => "ftdi",
        DeviceProtocolKind.Amlogic => "amlogic",
        DeviceProtocolKind.WindowsPhone => "windowsphone",
        DeviceProtocolKind.IpOverUsb => "ipoverusb",
        _ => string.Empty
    };

    /// <summary>
    /// Maps a canonical protocol token back to its device kind. The string is produced by the shared Comm
    /// classifier, so no vendor id or protocol name is special-cased in the arrival paths.
    /// <para>把通用分类器给出的协议名映射回设备类型；字符串来自 Comm 分类器，到达路径不按厂商或协议区分。</para>
    /// </summary>
    internal static DeviceProtocolKind? ProtocolKindFromToken(string? token) => token switch
    {
        "adb" => DeviceProtocolKind.Adb,
        "hdc" => DeviceProtocolKind.Hdc,
        "fastboot" => DeviceProtocolKind.Fastboot,
        "edl" => DeviceProtocolKind.Edl,
        "rkdl" => DeviceProtocolKind.Rkdl,
        "mtk" => DeviceProtocolKind.Mtk,
        "sunxi" => DeviceProtocolKind.Sunxi,
        "unisoc" => DeviceProtocolKind.Unisoc,
        "tegra" => DeviceProtocolKind.Tegra,
        "diag" => DeviceProtocolKind.Diagnostic,
        "ftdi" => DeviceProtocolKind.Ftdi,
        "amlogic" => DeviceProtocolKind.Amlogic,
        "windowsphone" => DeviceProtocolKind.WindowsPhone,
        "ipoverusb" => DeviceProtocolKind.IpOverUsb,
        _ => null
    };

    internal static string? PhysicalUsbId(UsbDeviceInfo info, string? serial)
        => UsbPhysicalIdentity.Of(info, serial);

    /// <summary>
    /// Physical identity for one discovered row. FTDI bridges enumerate as several interfaces (composite
    /// parent, vendor-driver interfaces and two serial ports) whose container ids and reported serials
    /// differ or are missing, so the generic identity would scatter one chip across several rows. All
    /// interfaces of one bridge therefore share a VID/PID-based identity; the per-channel serial and
    /// configuration are supplied by the D2XX enumeration behind the device card.
    /// <para>单条发现行的物理身份。FTDI 桥接芯片会枚举为多个接口（复合父节点、厂商驱动接口与两个串口），其容器 ID
    /// 与上报序列号各不相同或缺失，通用身份会把一颗芯片拆成多行。因此同一桥接芯片的所有接口共用基于 VID/PID 的
    /// 身份；逐通道的序列号与配置由设备卡片背后的 D2XX 枚举提供。</para>
    /// </summary>
    private static string? PhysicalIdFor(UsbDeviceInfo info, string? serial)
        => FtdiDeviceRecognizer.IsEepromBridge(info.VendorId, info.ProductId)
            ? $"usb-ftdi:{info.VendorId:X4}:{info.ProductId:X4}"
            : PhysicalUsbId(info, IsUsableSerial(info.SerialNumber) ? info.SerialNumber : serial);

    internal static string? FindServerUsbIdentity(IReadOnlyList<UsbDeviceInfo> infos, string serial,
        DeviceProtocolKind protocol)
        => UsbPhysicalIdentity.ServerPhysicalId(infos, serial, ProtocolToken(protocol));

    internal static IReadOnlyList<IReadOnlyList<DetectedDevice>> GroupPhysicalDevices(
        IEnumerable<DetectedDevice> endpoints)
        => [.. endpoints.GroupBy(device => device.GroupId, StringComparer.Ordinal).Select(group => OrderGroupLeader([.. group]))];

    /// <summary>
    /// Puts the row carrying a dialable address first so a merged group defaults to the endpoint the
    /// server lists directly. For an FTDI bridge group the physical USB parent endpoint is put first so its
    /// serial and identity name the card instead of a vendor COM-port or interface child; for a Windows Phone in
    /// normal mode the Nokia Care Suite information interface is put before the IpOverUsb MI_01 tunnel so the
    /// Windows Phone identity leads the group. Qualcomm 90DB prefers ADB; otherwise discovery order is kept.
    /// <para>把带可拨号地址的行放到组首，使合并组默认使用 server 直接列出的端点。FTDI 桥接设备组把物理 USB 父节点
    /// 放到组首，使卡片的序列号与身份来自设备本身而不是厂商串口或接口子节点；正常模式下的 Windows Phone 把
    /// Nokia Care Suite 信息接口放到 IpOverUsb MI_01 隧道之前，使 Windows Phone 身份主导该组；高通 90DB 优先 ADB，其他情况保持发现顺序。</para>
    /// </summary>
    /// <param name="group">The device rows sharing one physical identity. <para>属于同一物理身份的设备行。</para></param>
    /// <returns>The reordered device rows. <para>重排后的设备行。</para></returns>
    internal static IReadOnlyList<DetectedDevice> OrderGroupLeader(IReadOnlyList<DetectedDevice> group)
    {
        if (group.Count > 1 && group.Any(static device => device.IsQualcommComposite))
        {
            var adb = group.FirstOrDefault(static device => device.Protocol == DeviceProtocolKind.Adb);
            return adb is null || ReferenceEquals(adb, group[0])
                ? group : [adb, .. group.Where(device => !ReferenceEquals(device, adb))];
        }

        var alias = group.FirstOrDefault(device => device.NetworkAlias is not null)?.NetworkAlias;
        if (alias is not null && group[0].Serial != alias)
        {
            return [.. group.OrderBy(device => device.Serial == alias ? 0 : 1)];
        }

        if (group.Count > 1 && group[0].Protocol == DeviceProtocolKind.Ftdi)
        {
            var physical = group.FirstOrDefault(IsFtdiPhysicalEndpoint);
            if (physical is not null && !ReferenceEquals(physical, group[0]))
            {
                return [physical, .. group.Where(device => !ReferenceEquals(device, physical))];
            }
        }

        if (group.Count > 1 && group[0].Protocol == DeviceProtocolKind.IpOverUsb)
        {
            var phone = group.FirstOrDefault(device => device.Protocol == DeviceProtocolKind.WindowsPhone);
            if (phone is not null && !ReferenceEquals(phone, group[0]))
            {
                return [phone, .. group.Where(device => !ReferenceEquals(device, phone))];
            }
        }

        return group;
    }

    private static bool IsFtdiPhysicalEndpoint(DetectedDevice device)
    {
        var path = device.Endpoint?.Usb?.Path;
        return !string.IsNullOrEmpty(path) &&
            path.StartsWith(@"\\?\usb#", StringComparison.OrdinalIgnoreCase) &&
            !path.Contains("&mi_", StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<DetectedDevice> CoalesceSameEndpoint(IEnumerable<DetectedDevice> candidates)
    {
        var byKey = new Dictionary<string, DetectedDevice>(StringComparer.Ordinal);
        foreach (var device in candidates)
        {
            if (byKey.TryGetValue(device.Key, out var existing))
            {
                if (EndpointStateRank(device.State) > EndpointStateRank(existing.State))
                    byKey[device.Key] = device;
            }
            else
            {
                byKey.Add(device.Key, device);
            }
        }
        return [.. byKey.Values];
    }

    /// <summary>
    /// Reports whether a live ADB network endpoint already uses the same device host as
    /// <paramref name="target"/>, so a remembered direct endpoint never becomes a second row for a phone the
    /// server (or another transport) already lists at its current port. Offline rows do not count: when the
    /// server gave up on the device, the remembered endpoint is the one worth showing.
    /// <para>判断已有可用的 ADB 网络端点是否与 <paramref name="target"/> 属于同一设备主机，使已记住的直连端点不会为
    /// server（或另一条传输）已按当前端口列出的手机再生成一行。离线行不计入：server 已放弃该设备时，真正值得显示的是
    /// 已记住的端点。</para>
    /// </summary>
    /// <param name="devices">The rows enumerated so far. <para>目前已枚举出的行。</para></param>
    /// <param name="target">The remembered <c>host:port</c> value. <para>已记住的 <c>host:port</c> 值。</para></param>
    /// <returns><see langword="true"/> when another ADB TCP row uses that host.
    /// <para>已有另一条 ADB TCP 行使用该主机时为 <see langword="true"/>。</para></returns>
    internal static bool HasAdbNetworkHost(IReadOnlyList<DetectedDevice> devices, string target)
    {
        if (!DebugBridgeNetworkAddress.TrySplitEndpoint(target, out var host, out _))
        {
            return false;
        }

        foreach (var device in devices)
        {
            if (device.Protocol != DeviceProtocolKind.Adb || device.Transport != DeviceTransportKind.Tcp ||
                string.Equals(device.State, "offline", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (DebugBridgeNetworkAddress.TrySplitEndpoint(device.Serial, out var serialHost, out _) &&
                string.Equals(serialHost, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (DebugBridgeNetworkAddress.TrySplitEndpoint(device.NetworkAlias, out var aliasHost, out _) &&
                string.Equals(aliasHost, host, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int EndpointStateRank(string state) => state switch
    {
        "device" or "online" or "fastboot" or "usbplug" => 2,
        "unauthorized" => 1,
        _ => 0
    };

    /// <summary>
    /// Whether a descriptor serial is usable as a device identity: present and not the placeholder some
    /// backends report for a device that exposes no iSerial.
    /// <para>描述符序列号是否可用作设备身份：存在且不是某些后端为未暴露 iSerial 的设备所报的占位值。</para>
    /// </summary>
    /// <param name="serial">The reported serial. <para>上报的序列号。</para></param>
    /// <returns><see langword="true"/> when the serial can identify the device.
    /// <para>该序列号足以标识设备时为 <see langword="true"/>。</para></returns>
    private static bool IsUsableSerial(string? serial) => !string.IsNullOrWhiteSpace(serial) && serial != "UNKNOWN";

    /// <summary>
    /// Reads the serial discovery resolved for an endpoint, rejecting the descriptor placeholder so a probe
    /// that failed is not mistaken for a real identity.
    /// <para>读取发现层为该端点解析出的序列号，并拒绝描述符占位值，使失败的探测不会被误认为真实身份。</para>
    /// </summary>
    /// <param name="endpoint">The discovered endpoint. <para>已发现的端点。</para></param>
    /// <returns>The usable serial, or <see langword="null"/>.
    /// <para>可用的序列号，或 <see langword="null"/>。</para></returns>
    private static string? UsbSerialOf(DeviceEndpoint endpoint)
        => IsUsableSerial(endpoint.Serial) ? endpoint.Serial : null;

    /// <summary>
    /// Probes the display identity for one Rockchip bootrom/loader node.
    /// <para>探测单个瑞芯微 bootrom/loader 节点的显示身份。</para>
    /// </summary>
    /// <param name="info">The discovered USB device. <para>已发现的 USB 设备。</para></param>
    /// <returns>The display identity, or <c>null</c> when the probe failed.
    /// <para>显示身份；探测失败时返回 <c>null</c>。</para></returns>
    private string? ReadRkdlSerial(UsbDeviceInfo info)
    {
        var serial = _controller.ReadRkdlSerial(info);
        if (serial is null)
        {
            LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
                $"RKDL display serial unavailable for {info.DeviceKey}.");
        }
        return serial;
    }

    /// <summary>
    /// Requests an incremental refresh: the next scan re-observes the bus but answers every interface the
    /// Windows inventory already classified from its cached evidence.
    /// <para>请求一次增量刷新：下一轮重新观察总线，但清单已经分类过的接口一律由缓存证据作答。</para>
    /// </summary>
    /// <returns>A completed task; the scan itself is driven by the change notification.
    /// <para>已完成的任务；实际扫描由变更通知驱动。</para></returns>
    public Task ForceRefreshAsync()
    {
        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor", "Manual device refresh requested.");
        ScheduleChange();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Drops cached detail information (EDL snapshots and stable property bundles) so the next pass re-reads it.
    /// Serial numbers and other identity markers stay cached: forcing a refresh must not change which device a
    /// row represents.
    /// <para>丢弃已缓存的详情信息（EDL 快照与稳定属性包），使下一轮重新读取；序列号等身份标识保持缓存，
    /// 强制刷新不得改变某一行所代表的设备。</para></summary>
    internal void InvalidateDeviceInformationCaches()
    {
        InvalidateEdlDetails();
        _controller.ClearCachedProperties();
    }

    /// <summary>
    /// Requests the refresh the user asked for by pressing refresh: the Windows enumeration inventory is
    /// dropped, so the next pass re-reads every interface's registry evidence and does not reuse the results
    /// the previous pass already knew. Every automatic pass stays incremental.
    /// <para>请求用户按下刷新按钮所要求的那次刷新：丢弃 Windows 枚举清单，使下一轮重读每个接口的注册表证据，
    /// 不复用上一轮已知结果。所有自动触发的遍历仍保持增量。</para>
    /// </summary>
    /// <returns>A completed task; the scan itself is driven by the change notification.
    /// <para>已完成的任务；实际扫描由变更通知驱动。</para></returns>
    public Task ForceFullRefreshAsync()
    {
        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor",
            "Manual device refresh requested with a full USB inventory and device information re-read.");
        InvalidateDeviceInformationCaches();
        _controller.ResetUsbEnumerationCache();
        InvalidateUsbInventoryCache();
        ScheduleChange();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Finds a device from the current scan result by serial; returns <c>null</c> when absent.
    /// <para>按序列号查找当前扫描结果中的设备；找不到时返回 <c>null</c>。</para>
    /// </summary>
    /// <param name="serial">The device serial to look up. <para>要查找的设备序列号。</para></param>
    /// <returns>The matching device, or <see langword="null"/> when absent. <para>匹配的设备；缺失时为 <see langword="null"/>。</para></returns>
    public DetectedDevice? FindDeviceBySerial(string serial)
    {
        var matches = Scan().Where(d => d.Serial == serial).Take(2).ToArray();
        if (matches.Length > 1) throw new InvalidOperationException("Device serial is ambiguous; select a physical device explicitly.");
        return matches.FirstOrDefault();
    }

    /// <summary>
    /// Maps a USB device to a protocol kind by interface class and VID/PID.
    /// <para>按接口类与 VID/PID 把 USB 设备映射为协议类型。</para>
    /// A <c>tegra</c> classification follows the same <see cref="TegraConstants.IsTegraRcmEndpoint"/> test the
    /// Comm classifier applies, so the discovery row and the endpoint inventory never disagree; NVIDIA products
    /// outside the RCM device-id table stay unclassified, which also keeps a Xiaomi 3 fastboot port
    /// (0x18D1:0xD00D) out of Tegra.
    /// <para><c>tegra</c> 分类沿用 Comm 分类器所用的同一个 <see cref="TegraConstants.IsTegraRcmEndpoint"/> 判定，
    /// 因此发现行与端点清单的结论永不分歧；RCM 设备 ID 表之外的 NVIDIA 产品保持未分类，小米 3 的 fastboot 端口
    /// （0x18D1:0xD00D）也因此不会被归入 Tegra。</para>
    /// </summary>
    /// <param name="info">The USB device information to classify. <para>要分类的 USB 设备信息。</para></param>
    /// <returns>The protocol kind, or <see langword="null"/> when unclassified. <para>协议类型；无法分类时为 <see langword="null"/>。</para></returns>
    private static DeviceProtocolKind? Classify(UsbDeviceInfo info)
        => UsbProtocolClassifier.Classify(info) switch
        {
            "adb" => DeviceProtocolKind.Adb,
            "hdc" => DeviceProtocolKind.Hdc,
            "fastboot" => DeviceProtocolKind.Fastboot,
            "edl" => DeviceProtocolKind.Edl,
            "rkdl" => DeviceProtocolKind.Rkdl,
            "mtk" => DeviceProtocolKind.Mtk,
            "diag" => DeviceProtocolKind.Diagnostic,
            "sunxi" => DeviceProtocolKind.Sunxi,
            "unisoc" => DeviceProtocolKind.Unisoc,
            "tegra" => DeviceProtocolKind.Tegra,
            "ftdi" => DeviceProtocolKind.Ftdi,
            "amlogic" => DeviceProtocolKind.Amlogic,
            "windowsphone" => DeviceProtocolKind.WindowsPhone,
            "ipoverusb" => DeviceProtocolKind.IpOverUsb,
            _ => null
        };

    /// <summary>
    /// Labels the Rockchip stage from the device descriptor's <c>bcdUSB</c> bit using the vendor wiki's terms:
    /// a clear bit is the maskrom (boot ROM) mode, a set bit is the usbplug mode the boot download step produces,
    /// and an unreadable descriptor falls back to <c>bootrom</c>.
    /// <para>依据设备描述符的 <c>bcdUSB</c> 位按厂商 wiki 的术语标注瑞芯微阶段：位为 0 是 maskrom（Boot ROM）模式，
    /// 位为 1 是引导下载产生的 usbplug 模式；后端读不到该位时退回 <c>bootrom</c>。</para>
    /// </summary>
    /// <param name="info">The enumerated USB device. <para>已枚举的 USB 设备。</para></param>
    /// <returns>The stage label shown in the device list. <para>设备列表中显示阶段标签。</para></returns>
    private static string RkdlState(UsbDeviceInfo info)
        => RkdlConstants.ClassifyMode(info.ProductId, info.BcdUsb) switch
        {
            RkdlDeviceMode.Maskrom => "maskrom",
            RkdlDeviceMode.Loader => "usbplug",
            _ => "bootrom",
        };

    private static string MtkState(UsbDeviceInfo info)
        => MtkModeClassifier.Classify(info).Mode switch
        {
            MtkUsbMode.BootRom => "brom",
            MtkUsbMode.Preloader => "preloader",
            MtkUsbMode.DaRuntime => "da",
            MtkUsbMode.LoggingOnly => "logging",
            MtkUsbMode.AgentlessAdb => "adb",
            _ => string.Empty,
        };

}