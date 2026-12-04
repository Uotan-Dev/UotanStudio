using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Discovery;

/// <summary>
/// Watches the platform serial-port list and reports the instant a boot-protocol port appears, so device discovery
/// owns the arrival signal instead of leaving a 100 ms poll loop in the host.
/// <para>监视平台串口列表，在启动协议端口出现的瞬间上报，使设备发现拥有到达信号，而不是把一个 100 毫秒轮询循环
/// 留在宿主里。</para>
/// </summary>
/// <remarks>
/// Only ports the read-only PnP tree classifies as a known boot protocol are reported; an unrelated serial device
/// stays untouched. The callback runs on the watcher's own loop, so it must not block.
/// <para>只上报只读 PnP 树判定为已知启动协议的端口；无关串口设备保持原样。回调在监视器自身的循环上运行，因此不得
/// 阻塞。</para>
/// </remarks>
public sealed class BootPortWatcher : IDisposable
{
    /// <summary>Scan cadence: fast enough to meet a preloader window, cheap enough to run continuously.
    /// <para>扫描节奏：快到足以赶上 preloader 窗口，又便宜到可以持续运行。</para></summary>
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(100);

    private readonly Action<string> _onPortArrived;
    private readonly Action<Exception>? _onError;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly HashSet<string> _knownPorts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();
    private Task? _loop;
    private bool _disposed;

    /// <summary>Creates a watcher that reports classified boot ports as they appear.
    /// <para>创建在已分类启动端口出现时上报的监视器。</para>
    /// </summary>
    /// <param name="onPortArrived">Receives each newly appeared port name. <para>接收每个新出现的端口名。</para></param>
    /// <param name="onError">Optional sink for callback failures. <para>回调失败的可选接收器。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="onPortArrived"/> is <see langword="null"/>.
    /// <para><paramref name="onPortArrived"/> 为 <see langword="null"/>。</para></exception>
    public BootPortWatcher(Action<string> onPortArrived, Action<Exception>? onError = null)
    {
        _onPortArrived = onPortArrived ?? throw new ArgumentNullException(nameof(onPortArrived));
        _onError = onError;
    }

    /// <summary>Starts scanning after seeding the baseline, so ports already present are not reported.
    /// <para>建立基线后开始扫描，使启动前已存在的端口不被上报。</para>
    /// </summary>
    /// <exception cref="ObjectDisposedException">The watcher was already disposed.
    /// <para>监视器已被释放。</para></exception>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_loop is not null)
            {
                return;
            }

            foreach (var port in EnumeratePorts())
            {
                _knownPorts.Add(port);
            }

            _loop = Task.Run(() => RunAsync(_lifetime.Token));
        }
    }

    /// <summary>Forgets a port so a later reappearance is reported again.
    /// <para>遗忘某个端口，使其再次出现时重新上报。</para>
    /// </summary>
    /// <param name="port">Port name to forget. <para>要遗忘的端口名。</para></param>
    public void Forget(string port)
    {
        lock (_gate)
        {
            _knownPorts.Remove(port);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            loop = _loop;
            _loop = null;
        }

        _lifetime.Cancel();
        try
        {
            loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _lifetime.Dispose();
    }

    private static IReadOnlyList<string> EnumeratePorts()
    {
        try
        {
            return SerialTransport.GetAvailablePorts();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ScanInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                foreach (var port in EnumeratePorts())
                {
                    bool isNew;
                    lock (_gate)
                    {
                        if (_disposed)
                        {
                            return;
                        }

                        isNew = _knownPorts.Add(port);
                    }

                    if (!isNew)
                    {
                        continue;
                    }

                    if (OperatingSystem.IsWindows() && FastBootPortEnumerator.ClassifyPort(port) is null)
                    {
                        continue;
                    }

                    try
                    {
                        _onPortArrived(port);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        _onError?.Invoke(ex);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}