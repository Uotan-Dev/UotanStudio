using System.Collections.Concurrent;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// Event-driven USB hotplug monitoring through the platform's attach/detach broadcast.
/// <para>经平台接入/拔出广播实现的事件驱动 USB 热插拔监视。</para>
/// </summary>
/// <remarks>
/// The platform announces a device attach or detach as a broadcast to registered receivers. Receiving one
/// requires registering a receiver object with the application's context, which is an object the host owns; this
/// monitor therefore only participates when the host registered a receiver through
/// <see cref="AndroidUsbHost.RegisterHotplugSink"/> and pushes the device name of each event. Every event becomes
/// one specific probe hint, so a pass re-probes that single device instead of walking the bus.
/// <para>平台以广播形式向已注册的接收者宣告设备接入或拔出。接收广播需要把接收器对象注册到应用上下文，而该对象由宿主
/// 持有；因此只有当宿主经 <see cref="AndroidUsbHost.RegisterHotplugSink"/> 注册了接收器并把每个事件的设备名推送进来时，
/// 本监视器才参与工作。每个事件都会变成一个具体的探测提示，使一轮处理只重新探测那一台设备而不必遍历总线。</para>
/// <para>When the host registers no sink, this monitor throws at construction and the communication layer falls back
/// to its polling monitor, exactly as the other event-driven backends do when their native notifications are
/// unavailable.
/// 当宿主未注册接收器时，本监视器在构造时抛出，由通信层回退到轮询监视器，这与其它事件驱动后端在原生通知不可用时的
/// 行为一致。</para>
/// </remarks>
internal sealed class AndroidUsbHotplugMonitor : IDisposable
{
    private readonly Func<IReadOnlyList<UsbDeviceProbeHint>, IReadOnlyList<UsbDeviceChange>> _pass;
    private readonly Action<IReadOnlyList<UsbDeviceChange>> _onChanged;
    private readonly Action<Exception>? _onError;
    private readonly ConcurrentQueue<UsbDeviceProbeHint> _hints = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly AndroidUsbHost.IAndroidUsbHotplugSink _sink;
    private readonly bool _fireInitialSnapshot;
    private int _pending;
    private bool _disposed;

    /// <summary>
    /// Creates the monitor and subscribes to the host's hotplug pushes.
    /// <para>创建监视器并订阅宿主的接入/拔出推送。</para>
    /// </summary>
    /// <param name="pass">The incremental pass that answers a batch of hints.
    /// <para>处理一批提示的增量轮次。</para></param>
    /// <param name="initialDevices">The snapshot already enumerated. <para>已枚举的快照。</para></param>
    /// <param name="onChanged">The change callback. <para>变化回调。</para></param>
    /// <param name="onError">Optional error callback. <para>可选错误回调。</para></param>
    /// <param name="fireInitialSnapshot">Whether to report the initial snapshot as additions.
    /// <para>是否把初始快照报告为新增。</para></param>
    public AndroidUsbHotplugMonitor(
        Func<IReadOnlyList<UsbDeviceProbeHint>, IReadOnlyList<UsbDeviceChange>> pass,
        IReadOnlyList<UsbDeviceInfo> initialDevices,
        Action<IReadOnlyList<UsbDeviceChange>> onChanged,
        Action<Exception>? onError,
        bool fireInitialSnapshot = false)
    {
        _pass = pass ?? throw new ArgumentNullException(nameof(pass));
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        _onError = onError;
        _fireInitialSnapshot = fireInitialSnapshot;
        _sink = new Sink(this);
        if (!AndroidUsbHost.RegisterHotplugSink(_sink))
        {
            throw new NotSupportedException(
                "The host registered no Android USB hotplug sink; attach/detach events are unavailable.");
        }

        if (fireInitialSnapshot && initialDevices.Count > 0)
        {
            try
            {
                _onChanged([.. initialDevices.Select(device => new UsbDeviceChange
                {
                    Kind = UsbDeviceChangeKind.Added,
                    Device = device
                })]);
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
                UsbTrace.Log($"AndroidUsbHotplugMonitor initial callback failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private void Enqueue(UsbDeviceProbeHint hint)
    {
        _hints.Enqueue(hint);
        if (Interlocked.CompareExchange(ref _pending, 1, 0) != 0)
        {
            return;
        }

        // The platform delivers broadcasts on its main thread; the incremental pass walks the bus, so it runs on
        // the thread pool and never blocks the application's UI thread.
        _ = Task.Run(Pump);
    }

    private void Pump()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                var batch = new List<UsbDeviceProbeHint>();
                while (_hints.TryDequeue(out var hint))
                {
                    batch.Add(hint);
                }

                if (batch.Count == 0)
                {
                    return;
                }

                var changes = _pass(batch);
                if (changes.Count > 0)
                {
                    _onChanged(changes);
                }
            }
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
            UsbTrace.Log($"AndroidUsbHotplugMonitor pass failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _pending, 0);
            if (!_hints.IsEmpty && Interlocked.CompareExchange(ref _pending, 1, 0) == 0)
            {
                _ = Task.Run(Pump);
            }
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdown.Cancel();
        AndroidUsbHost.UnregisterHotplugSink(_sink);
        _shutdown.Dispose();
    }

    /// <summary>
    /// Receives the host's attach/detach pushes and turns them into probe hints.
    /// <para>接收宿主的接入/拔出推送并转换为探测提示。</para>
    /// </summary>
    private sealed class Sink(AndroidUsbHotplugMonitor owner) : AndroidUsbHost.IAndroidUsbHotplugSink
    {
        /// <inheritdoc/>
        public void OnDeviceChanged(string deviceName, bool attached)
            => owner.Enqueue(new UsbDeviceProbeHint
            {
                Kind = attached ? UsbDeviceChangeKind.Added : UsbDeviceChangeKind.Removed,
                DevicePath = deviceName
            });
    }
}
