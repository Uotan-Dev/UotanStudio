using Android.App;
using Android.Content;
using Android.Runtime;
using UotanStudio.Comm.Transports.Usb.Backend.Android;

namespace UotanStudio.Android;

internal static class AndroidPlatformBootstrap
{
    private static Activity? _activity;
    private static AndroidUsbOthBridge? _usb;
    private static SafWorkDirectory? _storage;

    internal static Activity? Activity => _activity;

    internal static AndroidPathRoots? Roots { get; private set; }

    internal static SafWorkDirectory? Storage => _storage;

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