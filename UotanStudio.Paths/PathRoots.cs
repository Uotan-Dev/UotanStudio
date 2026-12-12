namespace UotanStudio.Paths;

/// <summary>
/// Supplies the writable location roots the whole application resolves its persisted files against.
/// <para>提供整个应用解析其持久化文件所依据的可写位置根目录。</para>
/// </summary>
/// <remarks>
/// Desktop hosts answer once from platform conventions and never change the answer during the process
/// lifetime. A host whose roots depend on a runtime grant (a directory the user picked, an external-storage
/// permission that can be revoked while the process runs) supplies an implementation whose values may change,
/// so every consumer reads them per use instead of caching them in a static field.
/// <para>桌面宿主按平台约定回答一次，进程生命期内不再改变。根的取值依赖运行时授权的宿主（用户选定的目录、
/// 进程运行期间可能被撤销的外置存储权限）提供的实现取值可以变化，因此每个消费方在每次使用时读取，而不是把它们
/// 缓存进静态字段。</para>
/// </remarks>
public interface IPathRoots
{
    /// <summary>
    /// Writable per-user data root hosting settings, keys, logs, caches and plugins.
    /// <para>承载设置、密钥、日志、缓存与插件的可写按用户数据根目录。</para>
    /// </summary>
    /// <value>An absolute directory path that need not exist yet.
    /// <para>绝对目录路径，不要求已经存在。</para></value>
    string Root { get; }

    /// <summary>
    /// Default parent directory offered when the user creates a new solution.
    /// <para>用户新建解决方案时提供的默认父目录。</para>
    /// </summary>
    /// <value>An absolute directory path that need not exist yet.
    /// <para>绝对目录路径，不要求已经存在。</para></value>
    string DefaultProjectsRoot { get; }

    /// <summary>
    /// Directory for transient scratch files that are removed after use.
    /// <para>易失刮擦文件的目录，使用后即删除。</para>
    /// </summary>
    /// <value>An absolute directory path that need not exist yet.
    /// <para>绝对目录路径，不要求已经存在。</para></value>
    string TempRoot { get; }
}

/// <summary>
/// Process-wide resolution point for <see cref="IPathRoots"/>.
/// <para><see cref="IPathRoots"/> 的进程级解析入口。</para>
/// </summary>
/// <remarks>
/// The host publishes its roots once during start-up, before any service reads a storage path. A process that
/// never publishes keeps the platform-convention defaults, so tests and headless entry points run unchanged.
/// <para>宿主在启动期间、任何服务读取存储路径之前公布一次根目录。从未公布的生产进程沿用平台约定默认值，
/// 因此测试与无头入口无需改动即可运行。</para>
/// </remarks>
public static class PathRoots
{
    private static readonly Lock Sync = new();
    private static IPathRoots? published;

    /// <summary>
    /// Publishes the host's roots. The last publication wins, so a host that re-resolves a granted directory
    /// replaces the previous answer.
    /// <para>公布宿主的根目录。后公布者生效，因此重新解析授权目录的宿主会替换先前的答案。</para>
    /// </summary>
    /// <param name="roots">Implementation that supplies the roots; <see langword="null"/> restores the defaults.
    /// <para>提供根目录的实现；<see langword="null"/> 恢复默认值。</para></param>
    public static void Register(IPathRoots? roots)
    {
        lock (Sync)
        {
            published = roots;
        }
    }

    /// <summary>
    /// Gets the roots in force: the published implementation, or the platform-convention defaults.
    /// <para>获取当前生效的根目录：已公布的实现，或平台约定默认值。</para>
    /// </summary>
    /// <value>Never <see langword="null"/>. <para>永不为 <see langword="null"/>。</para></value>
    public static IPathRoots Current
    {
        get
        {
            lock (Sync)
            {
                return published ?? PlatformPathRoots.Instance;
            }
        }
    }

    /// <summary>
    /// Gets the writable data root currently in force.
    /// <para>获取当前生效的可写数据根目录。</para>
    /// </summary>
    public static string Root => Current.Root;

    /// <summary>
    /// Gets the default solution parent directory currently in force.
    /// <para>获取当前生效的默认解决方案父目录。</para>
    /// </summary>
    public static string DefaultProjectsRoot => Current.DefaultProjectsRoot;

    /// <summary>
    /// Gets the transient scratch directory currently in force.
    /// <para>获取当前生效的易失刮擦目录。</para>
    /// </summary>
    /// <remarks>
    /// Consumers build file paths by combining this value and commonly open them with a create-new mode, so a host
    /// that publishes a directory which does not exist yet would fail at the first write. The accessor therefore
    /// creates the directory when it is absent; a failure to create it is not raised here, because callers report
    /// their own I/O errors against the path they were given.
    /// <para>消费方会用本值拼接文件路径并常以"仅新建"模式打开，因此若宿主公布的目录尚不存在，第一次写入即会失败。
    /// 访问器因此在目录缺失时创建它；创建失败不在此抛出，因为调用方会针对自己拿到的路径报告各自的 I/O 错误。</para>
    /// </remarks>
    public static string TempRoot
    {
        get
        {
            var root = Current.TempRoot;
            if (!string.IsNullOrWhiteSpace(root))
            {
                try
                {
                    Directory.CreateDirectory(root);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            return root;
        }
    }
}

/// <summary>
/// The platform-convention roots used when a host publishes nothing, and the defaults a desktop host derives
/// from them.
/// <para>宿主未公布任何实现时使用的平台约定根目录，以及桌面宿主据此推导出的默认值。</para>
/// </summary>
/// <remarks>
/// Windows resolves <c>%APPDATA%\UotanStudio</c>, macOS <c>~/Library/Application Support/UotanStudio</c> and
/// Linux the XDG data home <c>~/.local/share/UotanStudio</c>. Scratch data uses the system temporary directory.
/// <para>Windows 解析 <c>%APPDATA%\UotanStudio</c>，macOS 解析 <c>~/Library/Application Support/UotanStudio</c>，
/// Linux 使用 XDG 数据目录 <c>~/.local/share/UotanStudio</c>。刮擦数据使用系统临时目录。</para>
/// </remarks>
public sealed class PlatformPathRoots : IPathRoots
{
    private static readonly Lazy<string> DataRoot = new(ComputeDataRoot);
    private static readonly Lazy<string> ProjectsRoot = new(ComputeProjectsRoot);

    /// <summary>
    /// Shared instance, so callers that only need the platform convention allocate nothing per call.
    /// <para>共享实例，使只需平台约定的调用方每次调用都不产生分配。</para>
    /// </summary>
    public static PlatformPathRoots Instance { get; } = new();

    /// <inheritdoc />
    public string Root => DataRoot.Value;

    /// <inheritdoc />
    public string DefaultProjectsRoot => ProjectsRoot.Value;

    /// <inheritdoc />
    public string TempRoot => Path.GetTempPath();

    private static string ComputeDataRoot()
    {
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "UotanStudio");
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UotanStudio");
    }

    private static string ComputeProjectsRoot()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        return string.IsNullOrWhiteSpace(documents)
            ? Path.Combine(Path.GetTempPath(), "UotanStudio-projects")
            : Path.Combine(documents, "UotanStudio");
    }
}