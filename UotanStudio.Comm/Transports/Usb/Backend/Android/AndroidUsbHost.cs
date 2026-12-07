namespace UotanStudio.Comm.Transports.Usb.Backend.Android;

/// <summary>
/// Requests USB device permission from the application that hosts this process.
/// <para>向承载本进程的应用请求 USB 设备权限。</para>
/// </summary>
/// <remarks>
/// Android grants access to a USB device only after the user approves it, and the approval is delivered through
/// an activity the application owns. That activity belongs to the host, not to this transport layer, so the host
/// supplies the interaction here instead of this project creating an activity of its own.
/// <para>Android 只有在用户批准后才授予 USB 设备访问权，而批准结果经应用自己的 Activity 投递。该 Activity 属于宿主
/// 而非本传输层，因此由宿主在此处提供交互，本项目不自行创建 Activity。</para>
/// </remarks>
public interface IAndroidUsbPermissionRequester
{
    /// <summary>
    /// Asks the user to grant access to one device and completes when the answer is known.
    /// <para>请求用户授予某设备的访问权，并在得知结果后完成。</para>
    /// </summary>
    /// <param name="deviceName">The platform device name (the value of <c>UsbDevice.getDeviceName()</c>).
    /// <para>平台设备名（<c>UsbDevice.getDeviceName()</c> 的值）。</para></param>
    /// <param name="vendorId">The vendor id, for a prompt that names the product.
    /// <para>厂商 ID，用于在提示中指明产品。</para></param>
    /// <param name="productId">The product id, for a prompt that names the product.
    /// <para>产品 ID，用于在提示中指明产品。</para></param>
    /// <param name="cancellationToken">Cancels the wait; the platform prompt itself cannot be dismissed.
    /// <para>取消等待；平台提示本身无法被撤销。</para></param>
    /// <returns><see langword="true"/> when access was granted. <para>授予访问权时返回 <see langword="true"/>。</para></returns>
    ValueTask<bool> RequestAsync(string deviceName, ushort vendorId, ushort productId, CancellationToken cancellationToken);
}

/// <summary>
/// The process-wide facts the Android USB backend needs from its host application.
/// <para>Android USB 后端需要其宿主应用提供的进程级事实。</para>
/// </summary>
/// <remarks>
/// The backend reaches the platform's USB service through the application's <c>android.content.Context</c>.
/// A managed process cannot obtain that context by itself, so the host publishes it once during its own
/// start-up; without it the backend reports itself unsupported and every enumeration returns nothing, which is
/// the same answer a desktop process gives.
/// <para>后端经应用的 <c>android.content.Context</c> 访问平台 USB 服务。托管进程无法自行取得该上下文，因此由宿主在
/// 自身启动期间公布一次；未公布时后端报告自身不可用、每次枚举返回空，与桌面进程给出的答案一致。</para>
/// </remarks>
public static class AndroidUsbHost
{
    private static readonly Lock Sync = new();
    private static IntPtr _context;
    private static IAndroidUsbPermissionRequester? _requester;

    /// <summary>
    /// Gets whether the backend can run: a Java VM and a published context are both required.
    /// <para>获取后端能否运行：需要 Java VM 与已公布的上下文两者。</para>
    /// </summary>
    public static bool IsAvailable => AndroidJni.JavaVm != IntPtr.Zero && Volatile.Read(ref _context) != IntPtr.Zero;

    /// <summary>Gets the published context handle, or zero. <para>获取已公布的上下文句柄，或零。</para></summary>
    internal static IntPtr ContextHandle => Volatile.Read(ref _context);

    /// <summary>Gets the registered permission requester, if any.
    /// <para>获取已注册的权限请求器（若有）。</para></summary>
    internal static IAndroidUsbPermissionRequester? PermissionRequester => Volatile.Read(ref _requester);

    /// <summary>
    /// Publishes the application context this backend drives the USB service through.
    /// <para>公布后端用于驱动 USB 服务的应用上下文。</para>
    /// </summary>
    /// <param name="context">The <c>android.content.Context</c> as a JNI reference.
    /// <para>作为 JNI 引用的 <c>android.content.Context</c>。</para></param>
    /// <returns><see langword="true"/> when the context was accepted. <para>接受该上下文时返回 <see langword="true"/>。</para></returns>
    /// <remarks>
    /// The reference must stay valid for the process lifetime: the caller passes a global reference it owns, and
    /// this type never deletes it. Replacing a published context releases the previous global reference so a host
    /// that restarts its activity does not leak one per start.
    /// <para>该引用必须在进程生命期内保持有效：调用方传入自己持有的全局引用，本类型不会删除它。替换已公布的上下文会
    /// 释放先前的全局引用，使重启 Activity 的宿主不会每次启动都泄漏一个。</para>
    /// </remarks>
    public static bool PublishContext(IntPtr context)
    {
        if (context == IntPtr.Zero)
        {
            return false;
        }

        IntPtr previous;
        lock (Sync)
        {
            previous = _context;
            Volatile.Write(ref _context, context);
        }

        if (previous != IntPtr.Zero && previous != context && AndroidJni.TryGetEnvironment(out var env))
        {
            AndroidJniEnv.DeleteGlobalRef(env, previous);
        }

        return true;
    }

    /// <summary>
    /// Receives the platform's device attach and detach announcements.
    /// <para>接收平台的设备接入与拔出宣告。</para>
    /// </summary>
    /// <remarks>
    /// The host owns the broadcast receiver, because receiving a broadcast requires registering a receiver into
    /// the application's context. It forwards each announcement here so the transport layer never creates an
    /// Android component of its own.
    /// <para>广播接收器属于宿主，因为接收广播需要把接收器注册到应用上下文。宿主把每次宣告转发到这里，使传输层从不自行
    /// 创建 Android 组件。</para>
    /// </remarks>
    public interface IAndroidUsbHotplugSink
    {
        /// <summary>Reports one attach or detach announcement.
        /// <para>报告一次接入或拔出宣告。</para>
        /// </summary>
        /// <param name="deviceName">The platform device name the event named.
        /// <para>事件所指的平台设备名。</para></param>
        /// <param name="attached">Whether the device arrived rather than left.
        /// <para>设备是接入而非离开。</para></param>
        void OnDeviceChanged(string deviceName, bool attached);
    }

    private static IAndroidUsbHotplugSink? _hotplugSink;

    /// <summary>
    /// Registers the sink that the host forwards attach and detach announcements to.
    /// <para>注册宿主转发接入与拔出宣告的目标接收器。</para>
    /// </summary>
    /// <param name="sink">The sink, or <see langword="null"/> to clear it.
    /// <para>接收器；传 <see langword="null"/> 时清除。</para></param>
    /// <returns><see langword="true"/> when a sink was accepted. <para>接受接收器时返回 <see langword="true"/>。</para></returns>
    internal static bool RegisterHotplugSink(IAndroidUsbHotplugSink? sink)
    {
        Volatile.Write(ref _hotplugSink, sink);
        return sink is not null;
    }

    /// <summary>Clears the hotplug sink when it is still the one named.
    /// <para>当指定的接收器仍是当前接收器时清除它。</para>
    /// </summary>
    /// <param name="sink">The sink that is being disposed. <para>正在释放的接收器。</para></param>
    internal static void UnregisterHotplugSink(IAndroidUsbHotplugSink sink)
        => Interlocked.CompareExchange(ref _hotplugSink, null, sink);

    /// <summary>
    /// Registers the requester that obtains user approval for a device, or clears it with <see langword="null"/>.
    /// <para>注册为设备取得用户批准的请求器；传 <see langword="null"/> 时清除。</para>
    /// </summary>
    /// <param name="requester">The requester, or <see langword="null"/>.
    /// <para>请求器，或 <see langword="null"/>。</para></param>
    /// <remarks>
    /// With no requester the backend stays fail-closed: a device without standing permission is reported but never
    /// opened, so a missing prompt cannot turn into an unauthorized transfer.
    /// <para>没有请求器时后端保持 fail-closed：未持有既有权限的设备会被报告，但绝不会被打开，因此缺少提示不会变成
    /// 未授权的传输。</para>
    /// </remarks>
    public static void RegisterPermissionRequester(IAndroidUsbPermissionRequester? requester)
        => Volatile.Write(ref _requester, requester);

    /// <summary>Clears the published context and the requester, for tests and for host shutdown.
    /// <para>清除已公布的上下文与请求器，供测试与宿主关闭时使用。</para>
    /// </summary>
    internal static void Reset()
    {
        IntPtr previous;
        lock (Sync)
        {
            previous = _context;
            Volatile.Write(ref _context, IntPtr.Zero);
        }

        Volatile.Write(ref _requester, null);
        Volatile.Write(ref _hotplugSink, null);
        if (previous != IntPtr.Zero && AndroidJni.TryGetEnvironment(out var env))
        {
            AndroidJniEnv.DeleteGlobalRef(env, previous);
        }
    }
}
