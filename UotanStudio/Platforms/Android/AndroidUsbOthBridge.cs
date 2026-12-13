using Android.Content;
using Android.Hardware.Usb;
using UotanStudio.Comm.Transports.Usb.Backend.Android;

namespace UotanStudio.Android;

/// <summary>
/// One attached USB device as the platform's USB Host API reports it, together with the facts the shell lists.
/// <para>平台 USB Host API 报告的一台接入设备，以及 Shell 需要列出的平台事实。</para>
/// </summary>
/// <param name="DeviceName">The platform device name, unique per attached device.
/// <para>平台设备名，对每台接入设备唯一。</para></param>
/// <param name="VendorId">The vendor id. <para>厂商 ID。</para></param>
/// <param name="ProductId">The product id. <para>产品 ID。</para></param>
/// <param name="DeviceClass">The device-level class code. <para>设备级类代码。</para></param>
/// <param name="InterfaceClasses">The class code of each declared interface, in platform order.
/// <para>每个已声明接口的类代码，按平台顺序。</para></param>
/// <param name="HasPermission">Whether the process already holds permission for the device.
/// <para>进程是否已持有该设备的权限。</para></param>
public sealed record AndroidUsbDeviceInfo(
    string DeviceName,
    ushort VendorId,
    ushort ProductId,
    int DeviceClass,
    IReadOnlyList<byte> InterfaceClasses,
    bool HasPermission)
{
    /// <summary>
    /// Gets the identifier in the <c>vvvv:pppp</c> form device tables use.
    /// <para>获取设备表使用的 <c>vvvv:pppp</c> 形式标识。</para>
    /// </summary>
    public string Identifier => $"{VendorId:x4}:{ProductId:x4}";
}

/// <summary>
/// Supplies the Android platform facts the USB transport needs: the application context, the user-approval prompt and
/// the attach/detach announcements, and lists the attached devices for the shell.
/// <para>提供 USB 传输所需的 Android 平台事实：应用上下文、用户批准提示与接入/拔出宣告，并为 Shell 列出接入设备。</para>
/// </summary>
/// <remarks>
/// The transport layer never creates Android components of its own; this host side owns the broadcast receiver and the
/// pending-intent prompt, and forwards each approval to <see cref="AndroidUsbHost"/>. The prompt answers on an
/// app-private action, which is the documented use of <c>UsbManager.requestPermission</c>: the platform keeps the
/// pending intent's action and adds <c>EXTRA_DEVICE</c> and <c>EXTRA_PERMISSION_GRANTED</c> to the broadcast.
/// <para>传输层从不自行创建 Android 组件；由宿主侧持有广播接收器与待处理意图提示，并把每次批准转发给
/// <see cref="AndroidUsbHost"/>。提示在应用私有的 action 上作答，这正是 <c>UsbManager.requestPermission</c> 的文档化用法：
/// 平台保留待处理意图的 action，并给广播附加 <c>EXTRA_DEVICE</c> 与 <c>EXTRA_PERMISSION_GRANTED</c>。</para>
/// <para>Attach and detach announcements refresh the snapshot this type publishes. The transport layer exposes no public
/// registration point for its hotplug sink, so the events are not forwarded to it.
/// 接入与拔出宣告会刷新本类型发布的快照。传输层没有公开的热插拔接收器注册口，因此事件不会转发给它。</para>
/// </remarks>
public sealed class AndroidUsbOthBridge : IAndroidUsbPermissionRequester, IDisposable
{
    private const string PermissionAction = "cn.uotan.studio.action.USB_PERMISSION";

    private const string DeviceNameExtra = "cn.uotan.studio.extra.USB_PERMISSION_DEVICE";

    private static readonly TimeSpan PermissionTimeout = TimeSpan.FromSeconds(30);

    private static AndroidUsbOthBridge? _current;

    private readonly Activity _activity;
    private readonly Lock _sync = new();
    private readonly Dictionary<string, TaskCompletionSource<bool>> _pending = new(StringComparer.Ordinal);
    private readonly IntentFilter _filter;
    private readonly BroadcastReceiver _receiver;
    private AndroidUsbDeviceInfo[] _devices = [];
    private int _requestCode;
    private bool _installed;
    private bool _disposed;

    /// <summary>
    /// Initializes the bridge over the hosting activity.
    /// <para>在承载 Activity 之上初始化桥接。</para>
    /// </summary>
    /// <param name="activity">The activity that receives the permission result.
    /// <para>接收授权结果的 Activity。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="activity"/> is null.
    /// <para><paramref name="activity"/> 为 null 时抛出。</para></exception>
    public AndroidUsbOthBridge(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
        _receiver = new BridgeReceiver(this);
        _filter = new IntentFilter();
        _filter.AddAction(PermissionAction);
        _filter.AddAction(UsbManager.ActionUsbDeviceAttached);
        _filter.AddAction(UsbManager.ActionUsbDeviceDetached);
    }

    /// <summary>
    /// Gets the bridge the host installed most recently, or null before one is installed.
    /// <para>获取宿主最近安装的桥接；安装之前为 null。</para>
    /// </summary>
    internal static AndroidUsbOthBridge? Current => Volatile.Read(ref _current);

    /// <summary>
    /// Raised when <see cref="Current"/> changes, so a view can rebind without polling.
    /// <para>当 <see cref="Current"/> 变化时触发，使视图无需轮询即可重新绑定。</para>
    /// </summary>
    internal static event EventHandler? CurrentChanged;

    /// <summary>
    /// Gets the value <see cref="AndroidUsbHost.IsAvailable"/> reported when this bridge was installed.
    /// <para>获取本桥接安装时 <see cref="AndroidUsbHost.IsAvailable"/> 的取值。</para>
    /// </summary>
    public bool AvailableAtInstall { get; private set; }

    /// <summary>
    /// Gets whether the Android USB transport can run right now.
    /// <para>获取 Android USB 传输此刻能否运行。</para>
    /// </summary>
    public bool IsTransportAvailable => AndroidUsbHost.IsAvailable;

    /// <summary>
    /// Gets the devices enumerated by the last refresh.
    /// <para>获取上一次刷新枚举到的设备。</para>
    /// </summary>
    public IReadOnlyList<AndroidUsbDeviceInfo> Devices => Volatile.Read(ref _devices);

    /// <summary>
    /// Gets the description of the last platform announcement this bridge handled, or null before the first one.
    /// <para>获取本桥接处理的最近一次平台宣告描述；第一次之前为 null。</para>
    /// </summary>
    public string? LastEventDescription { get; private set; }

    /// <summary>
    /// Raised after the device snapshot changed, on whichever thread reported the change.
    /// <para>设备快照变化后触发，线程即报告该变化的线程。</para>
    /// </summary>
    public event EventHandler? DevicesChanged;

    /// <summary>
    /// Registers this bridge as the transport's permission requester, starts receiving platform announcements and takes
    /// the first device snapshot. Repeated calls are ignored.
    /// <para>把本桥接注册为传输层的授权请求器，开始接收平台宣告并取得第一份设备快照。重复调用会被忽略。</para>
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when the bridge was already disposed.
    /// <para>桥接已释放时抛出。</para></exception>
    public void Install()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_installed)
            {
                return;
            }

            _installed = true;
        }

        AndroidUsbHost.RegisterPermissionRequester(this);
        AvailableAtInstall = AndroidUsbHost.IsAvailable;
        _ = _activity.RegisterReceiver(_receiver, _filter);
        _ = Interlocked.Exchange(ref _current, this);
        LastEventDescription = AvailableAtInstall
            ? "Android USB 平台已挂接。"
            : "Android USB 平台不可用：JavaVm 或已公布的应用上下文未就绪，传输层保持 fail-closed。";
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        _ = RefreshDevices();
    }

    /// <summary>
    /// Re-enumerates the attached devices, publishes the new snapshot and raises <see cref="DevicesChanged"/>.
    /// <para>重新枚举接入设备，发布新快照并触发 <see cref="DevicesChanged"/>。</para>
    /// </summary>
    /// <remarks>
    /// A device can leave between the enumeration and the descriptor read; such an entry is skipped instead of
    /// failing the whole pass.
    /// <para>设备可能在枚举与读取描述符之间离开；这类条目被跳过，而不是让整轮枚举失败。</para>
    /// </remarks>
    /// <returns>The devices now attached; empty when the platform cannot be queried.
    /// <para>当前接入的设备；平台无法查询时为空。</para></returns>
    public IReadOnlyList<AndroidUsbDeviceInfo> RefreshDevices()
    {
        var devices = new List<AndroidUsbDeviceInfo>();
        var manager = ResolveManager();
        if (manager?.DeviceList is { } deviceList)
        {
            foreach (var entry in deviceList)
            {
                var device = entry.Value;
                if (device is null)
                {
                    continue;
                }

                try
                {
                    var info = Describe(manager, device);
                    if (info is not null)
                    {
                        devices.Add(info);
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        var snapshot = devices.ToArray();
        Volatile.Write(ref _devices, snapshot);
        DevicesChanged?.Invoke(this, EventArgs.Empty);
        return snapshot;
    }

    /// <inheritdoc />
    public async ValueTask<bool> RequestAsync(string deviceName, ushort vendorId, ushort productId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceName) || cancellationToken.IsCancellationRequested || _disposed)
        {
            return false;
        }

        var manager = ResolveManager();
        if (manager is null)
        {
            return false;
        }

        var device = FindDevice(manager, deviceName);
        if (device is null)
        {
            return false;
        }

        if (manager.HasPermission(device))
        {
            return true;
        }

        var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync)
        {
            _pending[deviceName] = request;
        }

        LastEventDescription = $"已向用户请求 {vendorId:x4}:{productId:x4}（{deviceName}）的访问授权。";
        try
        {
            if (!RaisePrompt(manager, device, deviceName))
            {
                return false;
            }

            using var timeout = new CancellationTokenSource(PermissionTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            using var registration = linked.Token.Register(() => request.TrySetCanceled(linked.Token));
            try
            {
                return await request.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
        finally
        {
            lock (_sync)
            {
                _pending.Remove(deviceName);
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The platform throws when the receiver is already unregistered; teardown does not depend on that call succeeding.
    /// <para>接收器已注销时平台会抛异常；清理流程不依赖该调用成功。</para>
    /// </remarks>
    public void Dispose()
    {
        TaskCompletionSource<bool>[] waiting;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            waiting = [.. _pending.Values];
            _pending.Clear();
        }

        foreach (var request in waiting)
        {
            request.TrySetResult(false);
        }

        AndroidUsbHost.RegisterPermissionRequester(null);
        if (_installed)
        {
            _installed = false;
            try
            {
                _activity.UnregisterReceiver(_receiver);
            }
            catch (Exception)
            {
            }
        }

        _receiver.Dispose();
        _ = Interlocked.CompareExchange(ref _current, null, this);
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    private UsbManager? ResolveManager()
    {
        if (_disposed)
        {
            return null;
        }

        try
        {
            return _activity.GetSystemService(Context.UsbService) as UsbManager;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static UsbDevice? FindDevice(UsbManager manager, string deviceName)
    {
        if (manager.DeviceList is not { } deviceList)
        {
            return null;
        }

        foreach (var entry in deviceList)
        {
            var device = entry.Value;
            if (device is not null && string.Equals(device.DeviceName, deviceName, StringComparison.Ordinal))
            {
                return device;
            }
        }

        return null;
    }

    private static AndroidUsbDeviceInfo? Describe(UsbManager manager, UsbDevice device)
    {
        var name = device.DeviceName;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var classes = new List<byte>();
        var interfaceCount = device.InterfaceCount;
        for (var index = 0; index < interfaceCount; index++)
        {
            var iface = device.GetInterface(index);
            if (iface is null)
            {
                continue;
            }

            classes.Add((byte)iface.InterfaceClass);
        }

        return new AndroidUsbDeviceInfo(
            name,
            (ushort)device.VendorId,
            (ushort)device.ProductId,
            (int)device.DeviceClass,
            classes,
            manager.HasPermission(device));
    }

    private bool RaisePrompt(UsbManager manager, UsbDevice device, string deviceName)
    {
        try
        {
            using var intent = new Intent(PermissionAction);
            var packageName = _activity.PackageName;
            if (!string.IsNullOrEmpty(packageName))
            {
                intent.SetPackage(packageName);
            }

            intent.PutExtra(DeviceNameExtra, deviceName);
            var code = Interlocked.Increment(ref _requestCode) & 0x7FFFFFFF;
            using var pendingIntent = PendingIntent.GetBroadcast(_activity, code, intent, PendingIntentFlags.Immutable);
            if (pendingIntent is null)
            {
                return false;
            }

            manager.RequestPermission(device, pendingIntent);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnPermissionResult(Intent? intent)
    {
        if (intent is null)
        {
            return;
        }

        var deviceName = intent.GetStringExtra(DeviceNameExtra);
        var granted = intent.GetBooleanExtra(UsbManager.ExtraPermissionGranted, false);
        Settle(deviceName, granted);
        LastEventDescription = granted
            ? $"已获得 {deviceName ?? "设备"} 的访问授权。"
            : $"未获得 {deviceName ?? "设备"} 的访问授权。";
        _ = RefreshDevices();
    }

    private void OnDeviceAnnouncement(string? action)
    {
        var attached = string.Equals(action, UsbManager.ActionUsbDeviceAttached, StringComparison.Ordinal);
        LastEventDescription = attached ? "已检测到 USB 设备接入。" : "已检测到 USB 设备拔出。";
        _ = RefreshDevices();
    }

    private void Settle(string? deviceName, bool granted)
    {
        TaskCompletionSource<bool>? request = null;
        lock (_sync)
        {
            if (deviceName is not null)
            {
                _pending.Remove(deviceName, out request);
            }

            if (request is null && _pending.Count == 1)
            {
                foreach (var entry in _pending)
                {
                    request = entry.Value;
                    _pending.Remove(entry.Key);
                    break;
                }
            }
        }

        if (request is not null)
        {
            _ = request.TrySetResult(granted);
        }
    }

    private sealed class BridgeReceiver(AndroidUsbOthBridge owner) : BroadcastReceiver
    {
        public override void OnReceive(Context? _, Intent? intent)
        {
            var action = intent?.Action;
            if (string.Equals(action, PermissionAction, StringComparison.Ordinal))
            {
                owner.OnPermissionResult(intent);
                return;
            }

            owner.OnDeviceAnnouncement(action);
        }
    }
}