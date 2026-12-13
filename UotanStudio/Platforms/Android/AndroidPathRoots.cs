using Android.Content;
using UotanStudio.Paths;

namespace UotanStudio.Android;

/// <summary>
/// Binds the application's writable roots to Android storage, preferring a directory the user granted through the system
/// picker and otherwise app-private directories that need no runtime grant.
/// <para>把应用的可写根绑定到 Android 存储：优先使用用户通过系统选择器授权的目录，否则使用无需运行时授权的应用私有目录。</para>
/// </summary>
/// <remarks>
/// Values are read on every access, so a directory granted later replaces the previous answer without restarting the
/// process. <see cref="Root"/> and <see cref="TempRoot"/> stay app-private: they must exist before any grant, and moving
/// them would strand persisted settings, keys and caches.
/// <para>取值在每次访问时读取，因此稍后授权的目录会替换此前的答案而无需重启进程。<see cref="Root"/> 与
/// <see cref="TempRoot"/> 保持应用私有：它们必须在任何授权之前就存在，移动它们会让已持久化的设置、密钥与缓存失联。</para>
/// </remarks>
public sealed class AndroidPathRoots : IPathRoots
{
    private readonly string _root;
    private readonly string _tempRoot;
    private readonly string _fallbackProjectsRoot;
    private string _projectsRoot;

    /// <summary>
    /// Initializes the roots from <paramref name="context"/>.
    /// <para>从 <paramref name="context"/> 初始化各根目录。</para>
    /// </summary>
    /// <param name="context">The application context; its private and external-files directories supply the roots.
    /// <para>应用上下文；其私有目录与外置文件目录提供各根。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="context"/> is null.
    /// <para><paramref name="context"/> 为 null 时抛出。</para></exception>
    public AndroidPathRoots(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _root = context.FilesDir?.AbsolutePath ?? throw new InvalidOperationException("The app has no files directory.");
        _tempRoot = context.CacheDir?.AbsolutePath ?? _root;
        var external = context.GetExternalFilesDir(null)?.AbsolutePath;
        _fallbackProjectsRoot = Path.Combine(external ?? _root, "projects");
        _projectsRoot = _fallbackProjectsRoot;
    }

    /// <inheritdoc />
    public string Root => _root;

    /// <inheritdoc />
    public string DefaultProjectsRoot => _projectsRoot;

    /// <inheritdoc />
    public string TempRoot => _tempRoot;

    /// <summary>
    /// Gets whether the projects root is the user-granted directory rather than the app-private fallback.
    /// <para>获取项目根是否为用户授权的目录，而不是应用私有回退目录。</para>
    /// </summary>
    public bool UsesGrantedDirectory => !string.Equals(_projectsRoot, _fallbackProjectsRoot, StringComparison.Ordinal);

    /// <summary>
    /// Points solutions at a directory the user granted through the system picker.
    /// <para>把解决方案指向用户通过系统选择器授权的目录。</para>
    /// </summary>
    /// <param name="directory">The granted directory, or <see langword="null"/> to fall back to the app-private root.
    /// <para>已授权的目录；为 <see langword="null"/> 时回退到应用私有根。</para></param>
    /// <returns><see langword="true"/> when the granted directory was adopted.
    /// <para>采用了已授权目录时返回 <see langword="true"/>。</para></returns>
    public bool SetProjectsRoot(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            _projectsRoot = _fallbackProjectsRoot;
            return false;
        }

        _projectsRoot = directory;
        return true;
    }
}