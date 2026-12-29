using System.Collections.Concurrent;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;



namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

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