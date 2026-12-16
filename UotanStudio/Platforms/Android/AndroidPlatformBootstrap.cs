using Android.App;
using Android.Content;
using Android.Runtime;
using UotanStudio.Comm.Transports.Usb.Backend.Android;

namespace UotanStudio.Android;

/// <summary>
/// Publishes the platform services the shared transports and path contracts need, once per process.
/// <para>每个进程公布一次共享传输层与路径契约所需的平台服务。</para>
/// </summary>
/// <remarks>
/// Publishing happens before the Avalonia lifecycle completes, because services create their storage paths and probe
/// for devices during their own start-up. Failures are contained here: a host that cannot publish the JNI context keeps
/// running with app-private roots and a USB transport that reports itself unavailable.
/// <para>公布发生在 Avalonia 生命周期完成之前，因为各服务在自身启动期间会创建存储路径并探测设备。失败在此收敛：
/// 无法公布 JNI 上下文的宿主仍以应用私有根继续运行，USB 传输报告自身不可用。</para>
/// </remarks>
internal static class AndroidPlatformBootstrap
{
    private static Activity? _activity;
    private static AndroidUsbOthBridge? _usb;
    private static SafWorkDirectory? _storage;

    /// <summary>
    /// Gets the activity the shell is hosted in, or null before it was created.
    /// <para>获取承载 Shell 的 Activity；创建之前为 null。</para>
    /// </summary>
    internal static Activity? Activity => _activity;

    /// <summary>
    /// Gets the app-private path roots in force. <para>获取当前生效的应用私有路径根。</para>
    /// </summary>
    internal static AndroidPathRoots? Roots { get; private set; }

    /// <summary>
    /// Gets the storage picker that resolves user-granted directories, or null before attachment.
    /// <para>获取解析用户授权目录的存储选择器；挂接之前为 null。</para>
    /// </summary>
    internal static SafWorkDirectory? Storage => _storage;

    /// <summary>
    /// Raised after a user-granted directory replaced the projects root, so views can refresh.
    /// <para>用户授权目录替换项目根之后触发，供视图刷新。</para>
    /// </summary>
    internal static event Action? PathRootsChanged;

    /// <summary>
    /// Opens the system directory picker through the hosting activity.
    /// <para>经承载 Activity 打开系统目录选择器。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the picker was started.
    /// <para>已启动选择器时返回 <see langword="true"/>。</para></returns>
    internal static bool PickWorkDirectory()
    {
        if (_activity is not { } activity)
        {
            return false;
        }

        activity.StartActivityForResult(SafWorkDirectory.CreatePickerIntent(), SafWorkDirectory.RequestCode);
        return true;
    }

    /// <summary>
    /// Routes an activity result to the storage picker and reports whether the projects root changed.
    /// <para>把 Activity 结果交给存储选择器，并报告项目根是否已改变。</para>
    /// </summary>
    /// <param name="requestCode">The result request code. <para>结果请求码。</para></param>
    /// <param name="resultCode">The result code. <para>结果码。</para></param>
    /// <param name="data">The result intent. <para>结果意图。</para></param>
    internal static void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (_storage?.Accept(requestCode, resultCode, data) is not { } granted)
        {
            return;
        }

        Roots?.SetProjectsRoot(granted);
        PathRootsChanged?.Invoke();
    }

    /// <summary>
    /// Attaches the platform services to <paramref name="activity"/>; repeated calls replace the previous attachment.
    /// <para>把平台服务挂接到 <paramref name="activity"/>；重复调用会替换已有挂接。</para>
    /// </summary>
    /// <remarks>
    /// A grant persisted by an earlier process is restored here, before any service creates its storage paths.
    /// The USB transport keeps its application context for the process lifetime and never releases it, so the host
    /// publishes a global JNI reference it owns and deletes it when the transport rejects it.
    /// <para>更早进程持久化的授权在这里恢复，早于任何服务创建存储路径。USB 传输层在整个进程生命周期内保留应用上下文
    /// 且从不释放，因此宿主发布一个自己持有的 JNI 全局引用，传输层拒绝时立即删除。</para>
    /// </remarks>
    /// <param name="activity">The activity hosting the single view. <para>承载单视图的 Activity。</para></param>
    internal static void Attach(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;

        Roots = new AndroidPathRoots(activity);
        UotanStudio.Paths.PathRoots.Register(Roots);

        _storage = new SafWorkDirectory(activity);
        if (_storage.Restore() is { } granted)
        {
            Roots.SetProjectsRoot(granted);
        }

        var global = JNIEnv.NewGlobalRef(activity.Handle);
        if (!AndroidUsbHost.PublishContext(global))
        {
            JNIEnv.DeleteGlobalRef(global);
        }

        _usb?.Dispose();
        _usb = new AndroidUsbOthBridge(activity);
        _usb.Install();
    }
}