using System.Collections.Concurrent;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.HandshakeEvidence;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Services.Devices;

public sealed partial class DeviceMonitorService
{
    /// <summary>Coordinates the 3s classification-plus-handshake path for every device-arrival signal.</summary>
    private readonly DeviceArrivalPipeline _arrivalPipeline;

    private readonly ConcurrentDictionary<string, WeakReference<DeviceLease>> _edlHandshakeLeases =
        new(StringComparer.Ordinal);

    private Action<IReadOnlyList<UsbDeviceChange>>? _usbTopologyHandler;
    private Timer? _debounce;
    private Action<bool, bool>? _debugBridgeAvailabilityHandler;
    private volatile bool _disposed;
    private long _scanVersion;

    /// <summary>
    /// The version advanced by every change request. A refresh that already scanned at this value has covered the
    /// pending debounced notification, so a second pass would only repeat the scan and the detail pull.
    /// <para>每次变更请求推进的版本号。已在该版本上扫描过的刷新已经覆盖了待处理的去抖动通知，再来一轮只会重复
    /// 扫描与详情拉取。</para>
    /// </summary>
    internal long CurrentScanVersion => Interlocked.Read(ref _scanVersion);

    private volatile bool _started;
    private volatile IReadOnlyList<DetectedDevice>? _cachedScan;
    private readonly Lock _sync = new();

    /// <summary>
    /// Raised when the device list changed (hotplug, adb-server change or completed force refresh).
    /// <para>设备列表发生变化（热插拔、adb server 变更或强制刷新完成）时触发。</para>
    /// </summary>
    public event EventHandler? DevicesChanged;

    private DeviceMonitorService()
    {
        _controller = Comm.Devices.Services.DeviceControllerFactory.CreateDefault();
        _arrivalPipeline = new DeviceArrivalPipeline(BuildArrivalWork, OnArrivalResult, OnArrivalFault,
            OnArrivalOperationReady);
        // Open by stable key instead of the snapshot-based path: a transient preloader must be handshaken before
        // the debounced inventory refresh can classify it, and OpenLeaseByKeyAsync opens the exact device directly.
        // 按稳定键开租约，而非走基于快照的路径：短暂 preloader 必须在去抖动清单刷新完成前完成握手，
        // OpenLeaseByKeyAsync 直接打开精确设备。
        _mtkConnections = new MtkConnectionCache(
            async (device, token) =>
            {
                var lease = await _controller
                    .OpenLeaseByKeyAsync(device.Key, Comm.Contracts.DeviceSessionKind.Mtk, token)
                    .ConfigureAwait(false)
                    ?? throw new IOException($"The MTK device '{device.Key}' is no longer present.");
                _controller.SettleAndBorrow(lease, Comm.Contracts.DeviceSessionKind.Mtk);
                return lease;
            },
            ScheduleChange,
            async (info, baudRate, token) =>
            {
                var lease = await _controller.BringUpAsync(new Comm.Devices.BringUp.DeviceBringUpSignal
                {
                    ProtocolToken = "mtk",
                    Kind = Comm.Devices.BringUp.DeviceArrivalKind.UsbDescriptors,
                    Address = info.DeviceKey,
                    Descriptors = info,
                    BaudRate = baudRate,
                }, token).ConfigureAwait(false);
                if (lease is not null)
                {
                    _controller.SettleAndBorrow(lease, Comm.Contracts.DeviceSessionKind.Mtk);
                }

                return lease;
            },
            portResolver: info =>
            {
                try
                {
                    return _controller.ResolveBoundSerialPort(info);
                }
                catch (Exception)
                {
                    return null;
                }
            });
        _edlConnections = new EdlConnectionCache(async (device, token) =>
        {
            var lease = await Task.Run(
                () => LeaseEndpoint(device, sessionKind: Comm.Contracts.DeviceSessionKind.Edl,
                    cancellationToken: token), token).ConfigureAwait(false);
            _edlHandshakeLeases[device.Key] = new WeakReference<DeviceLease>(lease);
            return lease;
        }, ScheduleChange);
        _mtkConnections.ReleaseDevice = ReleaseDeviceLeaseAsync;
        _edlConnections.ReleaseDevice = ReleaseDeviceLeaseAsync;
        _edlConnections.ReconnectWaiter = async (offer, timeoutMs, cancellationToken) =>
        {
            var previous = offer.PreviousEndpoint;
            if (previous is null)
            {
                return null;
            }

            var policy = offer.Correlation switch
            {
                Comm.Devices.Services.ModeTransitionEvidence.Container =>
                    Comm.Devices.Services.UsbReconnectIdentityPolicy.Container,
                Comm.Devices.Services.ModeTransitionEvidence.PhysicalPort =>
                    Comm.Devices.Services.UsbReconnectIdentityPolicy.PhysicalPort,
                _ => Comm.Devices.Services.UsbReconnectIdentityPolicy.PhysicalLocation,
            };
            return await _controller.WaitForUsbReconnectAsync(previous, Comm.Contracts.DeviceSessionKind.Edl,
                policy, timeoutMs, cancellationToken).ConfigureAwait(false);
        };
        RestorePairedNetworkTargets();
    }

    /// <summary>
    /// Gives a device back to the controller: the borrow is returned first so the custody drain sees no outstanding
    /// claim, then custody itself is dropped so the endpoint is really free again.
    /// <para>把设备交还给控制器：先归还借用，使保管排空时不再有未结认领，随后撤销保管，使端点真正空闲。</para>
    /// </summary>
    /// <param name="lease">The lease the caller currently borrows. <para>调用方当前借用的租约。</para></param>
    /// <returns>A task completing after the endpoint is released. <para>端点释放后完成的任务。</para></returns>
    private async Task ReleaseDeviceLeaseAsync(DeviceLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var endpoint = lease.Endpoint.Id;
        await lease.DisposeAsync().ConfigureAwait(false);
        try
        {
            await _controller.ReleaseSettledDeviceAsync(endpoint).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"Releasing the settled device {endpoint.Address} failed: {exception.GetType().Name}: {exception.Message}");
        }
    }

    /// <summary>
    /// Reads read-only handshake facts from the lease the EDL probe parked for this endpoint.
    /// <para>从 EDL 探测为该端点暂存的租约读取只读握手事实。</para>
    /// </summary>
    /// <param name="key">The endpoint cache key. <para>端点缓存键。</para></param>
    /// <returns>The captured facts, or empty when no live lease was recorded.
    /// <para>捕获到的事实；没有记录的在线租约时为空快照。</para></returns>
    private HandshakeEvidenceFacts ReadEdlHandshakeEvidence(string key)
        => _edlHandshakeLeases.TryGetValue(key, out var reference) && reference.TryGetTarget(out var lease)
            ? HandshakeEvidenceAdapters.FromLease(lease)
            : HandshakeEvidenceFacts.Empty;

    /// <summary>
    /// Returns the stable properties cached for an endpoint, or null when this endpoint has none yet.
    /// <para>返回某端点缓存的稳定属性；该端点尚无缓存时返回 null。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint to look up.<para>要查询的端点。</para></param>
    /// <returns>The cached properties, or <see langword="null"/> when nothing is cached.
    /// <para>缓存的属性；没有缓存时为 <see langword="null"/>。</para></returns>
    internal IReadOnlyDictionary<string, string>? CachedDeviceProperties(DeviceEndpoint endpoint)
        => _controller.GetCachedProperties(endpoint);

    /// <summary>
    /// Caches properties that stay stable while the device stays connected; existing keys keep their values.
    /// <para>缓存设备连接期间保持稳定的属性；已有键保留原值。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint the properties belong to.<para>属性所属的端点。</para></param>
    /// <param name="properties">Properties to add for keys not cached yet.<para>为尚未缓存的键新增的属性。</para></param>
    internal void CacheDeviceProperties(DeviceEndpoint endpoint, IEnumerable<KeyValuePair<string, string>> properties)
        => _controller.CacheProperties(endpoint, properties);

    /// <summary>
    /// Starts the service: performs one full scan immediately and begins monitoring USB
    /// hotplug and Comm-published debug bridge availability changes. Idempotent.
    /// <para>启动服务：立即执行一次全量扫描，并开始监听 USB 热插拔与 Comm 发布的调试桥可用性变化。
    /// 幂等，可安全多次调用。</para>
    /// </summary>
    /// <remarks>
    /// A vanished endpoint also has to let go of anything still querying it, and it has to force a rescan: the
    /// topology diff only reports devices it could classify, so an endpoint whose descriptors were already half
    /// gone would otherwise leave its row on screen indefinitely.
    /// <para>消失的端点还必须放开仍在查询它的一切，并且必须强制一次重扫：拓扑差异只上报能被分类的设备，
    /// 否则描述符已缺失一半的端点会使其条目无限期留在屏幕上。</para>
    /// </remarks>
    public void Start()
    {
        lock (_sync)
        {
            if (_started || _disposed)
            {
                return;
            }

            _started = true;
        }

        LogService.Instance.Write(LogLevel.Info, "DeviceMonitor", "Device monitor starting (initial full USB scan).");
        SubmitAlreadyPresentBootPorts();
        StartFastComPortProbe();

        Action<IReadOnlyList<UsbDeviceChange>> handler = changes =>
        {
            var observedAtUtc = DateTimeOffset.UtcNow;
            var observedTimestamp = DeviceArrival.CaptureTimestamp();
            LogDeviceChanges(changes);
            // A preloader/BROM port accepts the boot handshake only for a few seconds after enumeration. Handshake
            // arrivals here, from the event's fresh descriptors, instead of waiting for the debounced full scan.
            // preloader/BROM 端口仅在枚举后数秒内接受 boot 握手；在此直接用事件携带的最新描述符握手，
            // 不等去抖动后的全量扫描。
            foreach (var change in changes)
            {
                if (change.Kind == UsbDeviceChangeKind.Added)
                {
                    ScheduleImmediateMtkHandshake(change.Device, observedAtUtc, observedTimestamp);
                }
            }

            if (changes.Any(static c => IsRelevantDevice(c.Device)))
            {
                ScheduleChange();
            }
        };
        Action<bool, bool> availabilityHandler = OnDebugBridgeAvailabilityChanged;
        _controller.DebugBridgeAvailabilityChanged += availabilityHandler;
        _controller.UsbTopologyChanged += handler;
        _controller.UsbArrivalPathObserved += OnUsbArrivalPath;
        _controller.DeviceRemoved += OnEndpointGone;
        _controller.DeviceChanged += OnEndpointGone;
        lock (_sync)
        {
            if (_disposed)
            {
                _controller.DebugBridgeAvailabilityChanged -= availabilityHandler;
                _controller.UsbTopologyChanged -= handler;
                _controller.UsbArrivalPathObserved -= OnUsbArrivalPath;
                _controller.DeviceRemoved -= OnEndpointGone;
                _controller.DeviceChanged -= OnEndpointGone;
                return;
            }

            _usbTopologyHandler = handler;
            _debugBridgeAvailabilityHandler = availabilityHandler;
        }
    }

    /// <summary>
    /// Handles one Comm-published debug bridge availability change by scheduling only the UI list refresh.
    /// Handshake work is dispatched separately from the USB arrival signal and is never debounced.
    /// <para>处理 Comm 发布的一次调试桥可用性变化，只调度界面列表刷新。握手工作由 USB 到达信号单独派发，
    /// 不经过去抖动。</para>
    /// </summary>
    /// <param name="adbLive">Whether the adb server is conclusively listening.
    /// <para>adb server 是否确定性监听。</para></param>
    /// <param name="hdcLive">Whether the HDC server is conclusively listening.
    /// <para>HDC server 是否确定性监听。</para></param>
    private void OnDebugBridgeAvailabilityChanged(bool adbLive, bool hdcLive)
    {
        LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor",
            $"Debug bridge availability changed: adb={adbLive}, hdc={hdcLive}.");
        ScheduleChange();
    }

    /// <summary>
    /// Handles one endpoint that disappeared or changed identity: cancels the detail queries still waiting on
    /// it and schedules a rescan so its row is dropped in the next pass.
    /// <para>处理某个已消失或身份已变化的端点：取消仍在等它的详情查询，并调度一次重扫以便下一轮丢弃其条目。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint reported by the controller.
    /// <para>控制器上报的端点。</para></param>
    private void OnEndpointGone(DeviceEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        CancelBackgroundEndpointWork(endpoint);
        ScheduleChange();
    }

    /// <summary>
    /// Writes USB device add, remove and change events into the unified log, logging relevant
    /// devices at Info and the rest at Debug.
    /// <para>把 USB 设备的增删与变更写入统一日志，相关设备记为 Info，其余记为 Debug。</para>
    /// </summary>
    /// <param name="changes">The device change events to log. <para>要记录的变更事件。</para></param>
    private static void LogDeviceChanges(IReadOnlyList<UsbDeviceChange> changes)
    {
        foreach (var change in changes)
        {
            var d = change.Device;
            var identity = $"{d.VendorId:X4}:{d.ProductId:X4}" +
                (string.IsNullOrEmpty(d.SerialNumber) ? string.Empty : $" ({d.SerialNumber})");
            var level = IsRelevantDevice(d) ? LogLevel.Info : LogLevel.Debug;
            switch (change.Kind)
            {
                case UsbDeviceChangeKind.Added:
                    LogService.Instance.Write(level, "DeviceMonitor", $"USB device added: {identity}");
                    break;
                case UsbDeviceChangeKind.Removed:
                    LogService.Instance.Write(level, "DeviceMonitor", $"USB device removed: {identity}");
                    break;
                case UsbDeviceChangeKind.Changed:
                    LogService.Instance.Write(LogLevel.Debug, "DeviceMonitor", $"USB device changed: {identity}");
                    break;
                default:
                    break;
            }
        }
    }

    /// <summary>
    /// Determines whether a USB device classifies to a supported protocol such as ADB, Fastboot,
    /// EDL or RKDL.
    /// <para>判断 USB 设备能否归类为受支持的协议，例如 ADB、Fastboot、EDL 或 RKDL。</para>
    /// </summary>
    /// <param name="info">The USB device information to test. <para>要判断的 USB 设备信息。</para></param>
    /// <returns>True when the device classifies to a supported protocol. <para>设备能归类为受支持协议时为 true。</para></returns>
    private static bool IsRelevantDevice(UsbDeviceInfo info) => Classify(info) is not null;

    /// <summary>
    /// Schedules a debounced device-list change notification.
    /// <para>调度一次去抖动的设备列表刷新通知。</para>
    /// </summary>
    private void ScheduleChange()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            Interlocked.Increment(ref _scanVersion);
            _cachedScan = null;
            _debounce ??= new Timer(_ => RaiseDevicesChanged(), null, 300, Timeout.Infinite);
            _debounce.Change(300, Timeout.Infinite);
        }
    }

    private void RaiseDevicesChanged()
    {
        if (_disposed)
        {
            return;
        }

        var handlers = DevicesChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                LogService.Instance.Write(LogLevel.Error, "DeviceMonitor",
                    $"A DevicesChanged subscriber failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Releases every device lease this monitor holds — direct USB interfaces included — and waits up to
    /// <paramref name="timeout"/> for that teardown, so a closing application hands the device back to the operating
    /// system instead of keeping it claimed until the process exits. Idempotent; the regular <see cref="Dispose"/>
    /// path reuses the same controller teardown.
    /// <para>释放本监视实例持有的全部设备租约（含直连 USB 接口），最多等待 <paramref name="timeout"/>，使正在关闭的
    /// 应用把设备交还操作系统，而不是占用到进程退出。幂等；随后的 <see cref="Dispose"/> 复用同一条控制器清理路径。</para>
    /// </summary>
    /// <param name="timeout">Upper bound on the wait. <para>等待上限。</para></param>
    /// <returns><see langword="true"/> when every lease was released within the budget.
    /// <para>全部租约在预算内释放完成时为 <see langword="true"/>。</para></returns>
    public bool ReleaseUsbOccupancy(TimeSpan timeout)
    {
        try
        {
            _mtkConnections.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"MTK connection cache release failed: {ex.Message}");
        }

        try
        {
            _edlConnections.Dispose();
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "DeviceMonitor",
                $"EDL connection cache release failed: {ex.Message}");
        }

        DisposeSharedAdbSessions();
        return _controller.ReleaseAllLeases(timeout);
    }

    /// <summary>
    /// Stops monitoring and releases resources, including the device controller's own removal watch,
    /// server-lifecycle watch and outstanding leases.
    /// <para>停止监视并释放资源，包括设备控制器自身的移除监视、server 监视与未完成的租约。</para>
    /// </summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_usbTopologyHandler is not null)
            {
                _controller.UsbTopologyChanged -= _usbTopologyHandler;
                _usbTopologyHandler = null;
            }

            if (_debugBridgeAvailabilityHandler is not null)
            {
                _controller.DebugBridgeAvailabilityChanged -= _debugBridgeAvailabilityHandler;
                _debugBridgeAvailabilityHandler = null;
            }

            _controller.UsbArrivalPathObserved -= OnUsbArrivalPath;
            _controller.DeviceRemoved -= OnEndpointGone;
            _controller.DeviceChanged -= OnEndpointGone;

            _debounce?.Dispose();
            _debounce = null;
            _started = false;
        }

        _comPortProbe?.Dispose();
        _comPortProbe = null;
        _mtkConnections.Dispose();
        _edlConnections.Dispose();
        _arrivalPipeline.Dispose();
        DisposeSharedAdbSessions();
        _controller.Dispose();
    }
}