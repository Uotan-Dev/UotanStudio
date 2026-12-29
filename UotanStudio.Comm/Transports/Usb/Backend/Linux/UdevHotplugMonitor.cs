using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Transports.Usb.Abstractions;



namespace UotanStudio.Comm.Transports.Usb.Backend.Linux;

internal sealed class UdevHotplugMonitor : IDisposable
{
    private const int AfNetlink = 16;
    private const int NetlinkKobjectUevent = 15;
    private const int SockDGram = 2;
    private const int SockCloexec = 0x80000;
    private static readonly TimeSpan ReceiveShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly Func<IReadOnlyList<UsbDeviceProbeHint>, IReadOnlyList<UsbDeviceChange>> _pass;
    private readonly ConcurrentQueue<UsbDeviceProbeHint> _hints = new();
    private readonly Action<IReadOnlyList<UsbDeviceChange>> _onChanged;
    private readonly Action<Exception>? _onError;
    private readonly Lock _gate = new();
    private readonly int _socket;
    private CancellationTokenSource? _receiveLoop;
    private Task? _receiveTask;
    private volatile bool _disposed;
    private CancellationToken _token;
    private int _polling, _pending;

    public UdevHotplugMonitor(
        Func<IReadOnlyList<UsbDeviceProbeHint>, IReadOnlyList<UsbDeviceChange>> pass,
        IReadOnlyList<UsbDeviceInfo> initialDevices,
        Action<IReadOnlyList<UsbDeviceChange>> onChanged,
        Action<Exception>? onError,
        bool fireInitialSnapshot = false)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
        {
            throw new PlatformNotSupportedException("The uevent netlink monitor is Linux-only.");
        }

        _pass = pass ?? throw new ArgumentNullException(nameof(pass));
        _onChanged = onChanged ?? throw new ArgumentNullException(nameof(onChanged));
        _onError = onError;

        _socket = UdevLibcInterop.socket(AfNetlink, SockDGram | SockCloexec, NetlinkKobjectUevent);
        if (_socket < 0)
        {
            throw new IOException($"Could not create the uevent netlink socket (errno {Marshal.GetLastWin32Error()}).");
        }

        try
        {
            var address = SockaddrNetlink.FromGroups(1);
            if (UdevLibcInterop.bind(_socket, ref address, SockaddrNetlink.Size) < 0)
            {
                throw new IOException($"Could not bind the uevent netlink socket (errno {Marshal.GetLastWin32Error()}).");
            }
        }
        catch
        {
            UdevLibcInterop.close(_socket);
            throw;
        }

        _receiveLoop = new CancellationTokenSource();
        _token = _receiveLoop.Token;
        _receiveTask = Task.Run(() => ReceiveLoop(_token));
        RaiseInitialSnapshot(initialDevices, fireInitialSnapshot);
    }

    /// <summary>
    /// Reports the baseline inventory as additions once the uevent loop is running, so a caller that asks
    /// for the initial snapshot does not depend on a device event to learn what is already present.
    /// <para>在 uevent 循环启动后把基线清单作为新增上报一次，使请求初始快照的调用方无需等待设备事件就能知道
    /// 当前已在位的设备。</para>
    /// </summary>
    private void RaiseInitialSnapshot(IReadOnlyList<UsbDeviceInfo> initialDevices, bool fireInitialSnapshot)
    {
        if (!fireInitialSnapshot || initialDevices.Count == 0)
        {
            return;
        }

        var changes = initialDevices
            .Select(device => new UsbDeviceChange { Kind = UsbDeviceChangeKind.Added, Device = device })
            .ToList();
        try
        {
            _onChanged(changes);
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
            UsbTrace.Log($"UdevHotplugMonitor initial snapshot callback failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ReceiveLoop(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var received = ReceiveFrom(buffer);
                if (_disposed)
                {
                    return;
                }

                if (received <= 0)
                {
                    if (!ShouldRetryAfterReceive(received, Marshal.GetLastWin32Error()))
                    {
                        break;
                    }

                    continue;
                }

                if (!TryParseUsbHint(buffer, received, out var hint))
                {
                    continue;
                }

                _hints.Enqueue(hint);
                TriggerPoll();
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
            UsbTrace.Log($"UdevHotplugMonitor receive loop failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void TriggerPoll()
    {
        if (_disposed)
        {
            return;
        }

        Interlocked.Exchange(ref _pending, 1);
        if (Interlocked.CompareExchange(ref _polling, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                do
                {
                    await Task.Delay(100, _token).ConfigureAwait(false);
                    PollOnce();
                }
                while (Interlocked.Exchange(ref _pending, 0) != 0);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
                UsbTrace.Log($"UdevHotplugMonitor poll failed: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _polling, 0);
                if (!_disposed && Volatile.Read(ref _pending) != 0)
                {
                    TriggerPoll();
                }
            }
        }, _token);
    }

    /// <summary>Blocking recvfrom into the managed buffer; isolated so the loop stays await-safe. <para>以阻塞方式将数据报读入托管缓冲区。</para></summary>
    private unsafe int ReceiveFrom(byte[] buffer)
    {
        fixed (byte* bufferPointer = buffer)
        {
            var source = SockaddrNetlink.None;
            var sourceSize = SockaddrNetlink.Size;
            return UdevLibcInterop.recvfrom(_socket, bufferPointer, buffer.Length, 0, ref source, ref sourceSize);
        }
    }

    /// <summary>
    /// Decides whether a non-positive recvfrom result keeps the uevent receive loop alive. A
    /// return of <c>0</c> is a legitimate interrupted/no-data datagram receive on the netlink
    /// socket and must not be reported as a socket failure, so it continues regardless of the
    /// (possibly stale) errno value. A negative return with EINTR is the standard syscall-restart
    /// case. Every other non-positive result is a real failure and ends the loop so the caller
    /// can fall back to polling.
    /// <para>判定非正的 recvfrom 结果是否让 uevent 接收循环继续存活：netlink 套接字上返回 <c>0</c>
    /// 是合法的中断/无数据数据报接收，不得上报为套接字故障，因此无论 errno（可能已过期）为何值都继续。
    /// 返回负值且 errno 为 EINTR 是标准的系统调用重启场景。其余非正结果都是真实故障，结束循环让
    /// 调用方回退到轮询。</para>
    /// </summary>
    /// <param name="received">The recvfrom return value; only non-positive values are consulted here. <para>recvfrom 的返回值；此处仅判定非正值。</para></param>
    /// <param name="lastError">The errno captured after the receive call. <para>接收调用后捕获的 errno。</para></param>
    /// <returns><c>true</c> when the loop should wait for the next datagram instead of exiting. <para>循环应继续等待下一个数据报而非退出时为 <c>true</c>。</para></returns>
    internal static bool ShouldRetryAfterReceive(int received, int lastError)
        => received == 0 || received < 0 && lastError == LinuxUsbAPI.EINTR;

    private static bool IsUsbDeviceUevent(byte[] buffer, int length)
    {
        var span = new ReadOnlySpan<byte>(buffer, 0, length);
        var text = Encoding.UTF8.GetString(span);
        if (!text.StartsWith("add@", StringComparison.Ordinal) &&
            !text.StartsWith("remove@", StringComparison.Ordinal) &&
            !text.StartsWith("change@", StringComparison.Ordinal))
        {
            return false;
        }

        return text.Contains("SUBSYSTEM=usb", StringComparison.Ordinal) &&
            text.Contains("DEVTYPE=usb_device", StringComparison.Ordinal);
    }

    /// <summary>
    /// Extracts the single-device identity carried by a USB uevent.
    /// <para>提取 USB uevent 携带的单台设备身份。</para>
    /// </summary>
    internal static bool TryParseUsbHint(byte[] buffer, int length, out UsbDeviceProbeHint hint)
    {
        hint = null!;
        if (!IsUsbDeviceUevent(buffer, length))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(buffer, 0, length);
        var kind = text.StartsWith("add@", StringComparison.Ordinal)
            ? UsbDeviceChangeKind.Added
            : text.StartsWith("remove@", StringComparison.Ordinal)
                ? UsbDeviceChangeKind.Removed
                : UsbDeviceChangeKind.Changed;

        string? devicePath = null;
        string? devicePort = null;
        ushort? vendorId = null;
        ushort? productId = null;

        foreach (var line in text.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator];
            var value = line[(separator + 1)..];
            switch (key)
            {
                case "DEVNAME":
                    devicePath = NormalizeDevNamePath(value);
                    break;
                case "DEVPATH":
                    devicePort = value;
                    break;
                case "PRODUCT":
                    var parts = value.Split('/');
                    if (parts.Length >= 2 &&
                        ushort.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vid) &&
                        ushort.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var pid))
                    {
                        vendorId = vid;
                        productId = pid;
                    }

                    break;
            }
        }

        hint = new UsbDeviceProbeHint
        {
            Kind = kind,
            DevicePath = devicePath,
            PhysicalPortPath = devicePort,
            VendorId = vendorId,
            ProductId = productId
        };
        return hint.IsSpecific;
    }

    /// <summary>
    /// Resolves a kernel uevent <c>DEVNAME</c> value to the absolute usbfs node path. The kernel reports
    /// <c>DEVNAME</c> relative to <c>/dev</c> (for example <c>bus/usb/009/003</c>), while the backend opens
    /// the absolute <c>/dev/bus/usb/009/003</c> node.
    /// <para>把内核 uevent 的 <c>DEVNAME</c> 解析为 usbfs 节点的绝对路径。内核上报的 <c>DEVNAME</c> 相对于
    /// <c>/dev</c>（如 <c>bus/usb/009/003</c>），而后端打开的是绝对路径 <c>/dev/bus/usb/009/003</c>。</para>
    /// </summary>
    /// <param name="value">The <c>DEVNAME</c> value. <para><c>DEVNAME</c> 取值。</para></param>
    /// <returns>The absolute device node path, or <see langword="null"/> when the value is empty.
    /// <para>绝对设备节点路径；值为空时为 <see langword="null"/>。</para></returns>
    internal static string? NormalizeDevNamePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.StartsWith("/dev/", StringComparison.Ordinal))
        {
            return trimmed;
        }

        return trimmed.StartsWith('/') ? "/dev" + trimmed : "/dev/" + trimmed;
    }

    private void PollOnce()
    {
        if (_disposed)
        {
            return;
        }

        var hints = DrainHints();
        if (hints.Count == 0)
        {
            return;
        }

        IReadOnlyList<UsbDeviceChange> changes;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            changes = _pass(hints);
        }

        if (changes.Count > 0)
        {
            try
            {
                _onChanged(changes);
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
                UsbTrace.Log($"UdevHotplugMonitor change callback failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private List<UsbDeviceProbeHint> DrainHints()
    {
        var hints = new List<UsbDeviceProbeHint>();
        while (_hints.TryDequeue(out var hint))
        {
            hints.Add(hint);
        }

        return hints;
    }

    public void Dispose()
    {
        Task? receiveTask;
        CancellationTokenSource? lifetime;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            receiveTask = _receiveTask;
            _receiveTask = null;
            lifetime = _receiveLoop;
            _receiveLoop = null;
        }

        lifetime?.Cancel();
        UdevLibcInterop.close(_socket);
        if (receiveTask is not null)
        {
            try
            {
                receiveTask.WaitAsync(ReceiveShutdownTimeout).GetAwaiter().GetResult();
            }
            catch (TimeoutException)
            {
                UsbTrace.Log("UdevHotplugMonitor receive loop did not stop within the shutdown timeout.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                UsbTrace.Log($"UdevHotplugMonitor receive loop faulted during shutdown: {ex.GetType().Name}: {ex.Message}");
            }
        }

        lifetime?.Dispose();
        while (_hints.TryDequeue(out _))
        {
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SockaddrNetlink
    {
        public ushort Family;
        public ushort Padding;
        public uint Pid;
        public uint Groups;

        public const int Size = 12;

        public static SockaddrNetlink None => default;

        public static SockaddrNetlink FromGroups(uint groups) => new()
        {
            Family = AfNetlink,
            Pid = 0,
            Groups = groups
        };
    }
}

internal static unsafe partial class UdevLibcInterop
{
    [LibraryImport("libc", SetLastError = true)]
    internal static partial int socket(int domain, int type, int protocol);

    [LibraryImport("libc", SetLastError = true)]
    internal static partial int bind(int socket, ref UdevHotplugMonitor.SockaddrNetlink address, int addressLength);

    [LibraryImport("libc", SetLastError = true)]
    internal static partial int recvfrom(
        int socket, byte* buffer, int length, int flags, ref UdevHotplugMonitor.SockaddrNetlink source, ref int sourceLength);

    [LibraryImport("libc", SetLastError = true)]
    internal static partial int close(int socket);
}