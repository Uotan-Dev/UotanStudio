using UotanStudio.Assets;
using UotanStudio.Services.Network;

namespace UotanStudio.Services.Assets;

/// <summary>
/// Installs the runtime asset overlay during startup and refreshes it from the remote asset catalog in the
/// background, so a running process never pins the resource version that shipped with its build.
/// <para>在启动期装载运行期资源覆盖层，并在后台从远程资源目录刷新，使运行中的进程不再固定使用随包分发的资源版本。</para>
/// </summary>
/// <remarks>
/// <see cref="Start"/> is synchronous only for the already-cached overlay below <see cref="RuntimeDirectory"/>: it calls
/// <see cref="AssetOverlay.Load(string, string)"/> and <see cref="AssetStore.SetOverlay(AssetOverlay?)"/> before the first
/// window exists, so the splash and every later read see the newer resource set. The remote check then runs on a
/// thread-pool task with the application lifetime token; <see cref="AssetUpdateService"/> is created with
/// <c>Ref = "main"</c> and without an expected version or revision, so the build never locks a resource version. Every
/// failure is written to <see cref="LogService"/> only: the cached overlay, then the embedded frames, keep working and
/// nothing escapes the startup path.
/// <para><see cref="Start"/> 只对 <see cref="RuntimeDirectory"/> 下已缓存的覆盖层保持同步：它在第一个窗口存在之前调用
/// <see cref="AssetOverlay.Load(string, string)"/> 与 <see cref="AssetStore.SetOverlay(AssetOverlay?)"/>，使启动窗与之后
/// 每次读取都看到较新的资源集合。远程检查随后以应用生命周期令牌在线程池任务中运行；<see cref="AssetUpdateService"/>
/// 以 <c>Ref = "main"</c> 创建，且不设置期望版本或修订号，因此构建从不锁定资源版本。任何失败只写入
/// <see cref="LogService"/>：缓存覆盖层与内嵌帧继续可用，且不会有异常逃出启动路径。</para>
/// </remarks>
internal sealed class AssetOverlayCoordinator
{
    private const string AssetRef = "main";

    private const string LogSource = "Assets";

    private static readonly Lazy<AssetOverlayCoordinator> LazyShared =
        new(static () => new AssetOverlayCoordinator(), LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly CancellationTokenSource _lifetime = new();

    private int _started;

    private int _stopped;

    /// <summary>
    /// Gets the process-wide coordinator owned by the composition root.
    /// <para>获取由组合根持有的进程级协调器。</para>
    /// </summary>
    /// <value>The lazily created shared instance. <para>惰性创建的共享实例。</para></value>
    internal static AssetOverlayCoordinator Shared => LazyShared.Value;

    /// <summary>
    /// Root of the writable runtime asset state below <see cref="AppPaths.Root"/>; it holds the payload directory and
    /// the <c>state.json</c> file that <see cref="AssetOverlay"/> requires.
    /// <para><see cref="AppPaths.Root"/> 下可写的运行期资源状态根目录；它保存 <see cref="AssetOverlay"/> 需要的负载目录与
    /// <c>state.json</c>。</para>
    /// </summary>
    /// <value><c>&lt;Root&gt;/assets/runtime/main</c>. <para><c>&lt;Root&gt;/assets/runtime/main</c>。</para></value>
    internal static string RuntimeDirectory => Path.Combine(AppPaths.Root, "assets", "runtime", AssetRef);

    /// <summary>
    /// Directory that receives the synchronized <c>&lt;bundle&gt;/&lt;path&gt;</c> files.
    /// <para>接收已同步 <c>&lt;bundle&gt;/&lt;path&gt;</c> 文件的目录。</para>
    /// </summary>
    /// <value><c><see cref="RuntimeDirectory"/>/payload</c>. <para><c><see cref="RuntimeDirectory"/>/payload</c>。</para></value>
    internal static string PayloadDirectory => Path.Combine(RuntimeDirectory, "payload");

    /// <summary>
    /// Path of the committed update state written by <see cref="AssetUpdateService"/>, next to its catalog snapshot.
    /// <para><see cref="AssetUpdateService"/> 写出的已提交更新状态路径，与其目录快照同级。</para>
    /// </summary>
    /// <value><c><see cref="RuntimeDirectory"/>/state.json</c>. <para><c><see cref="RuntimeDirectory"/>/state.json</c>。</para></value>
    internal static string StateFilePath => Path.Combine(RuntimeDirectory, "state.json");

    /// <summary>
    /// Installs the cached overlay synchronously and starts the background remote refresh; repeated calls after the
    /// first are a no-op. The background failure path is contained inside the coordinator, so this method never throws
    /// for asset problems and never blocks on the network.
    /// <para>同步装载已缓存的覆盖层并启动后台远程刷新；首次之后的重复调用为空操作。后台失败路径由协调器自行消化，
    /// 因此本方法不会因资源问题抛出异常，也不会等待网络。</para>
    /// </summary>
    internal void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        InstallCachedOverlay();
        var cancellationToken = _lifetime.Token;
        _ = Task.Run(() => CheckForUpdatesAsync(cancellationToken));
    }

    /// <summary>
    /// Cancels the background refresh at application exit; safe to call more than once and before <see cref="Start"/>.
    /// <para>在应用退出时取消后台刷新；可重复调用，也可在 <see cref="Start"/> 之前调用。</para>
    /// </summary>
    internal void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        try
        {
            _lifetime.Cancel();
        }
        catch (Exception ex) when (ex is AggregateException or ObjectDisposedException)
        {
            LogService.Instance.Write(LogLevel.Warn, LogSource,
                $"Cancelling the runtime asset update failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Loads the overlay already committed under <see cref="RuntimeDirectory"/> and publishes it through
    /// <see cref="AssetStore.SetOverlay(AssetOverlay?)"/>; a missing overlay keeps the embedded frames, and a load
    /// failure is logged and also leaves the embedded frames in effect.
    /// <para>装载 <see cref="RuntimeDirectory"/> 下已提交的覆盖层并经 <see cref="AssetStore.SetOverlay(AssetOverlay?)"/>
    /// 发布；覆盖层缺失时保持内嵌帧，装载失败只记录日志并同样保持内嵌帧。</para>
    /// </summary>
    private static void InstallCachedOverlay()
    {
        if (!TryLoadOverlay(out var overlay))
        {
            AssetStore.SetOverlay(null);
            return;
        }

        AssetStore.SetOverlay(overlay);
        if (overlay is null)
        {
            LogService.Instance.Write(LogLevel.Info, LogSource,
                "No cached runtime asset overlay is present; the embedded assets stay in effect.");
            return;
        }

        LogService.Instance.Write(LogLevel.Info, LogSource,
            $"Installed the runtime asset overlay from {RuntimeDirectory}.");
    }

    /// <summary>
    /// Checks the remote catalog on a thread-pool thread, applies a changed catalog, and republishes the overlay only
    /// when the new state is loadable; every failure is logged and leaves the installed overlay untouched.
    /// <para>在线程池线程上检查远程目录，应用发生变化的目录，并且只在新状态可装载时重新发布覆盖层；任何失败都只记录日志，
    /// 已装载的覆盖层保持不变。</para>
    /// </summary>
    /// <param name="cancellationToken">The application lifetime token cancelled by <see cref="Stop"/>.
    /// <para>由 <see cref="Stop"/> 取消的应用生命周期令牌。</para></param>
    /// <returns>A task that completes when the check finished or was cancelled. <para>检查结束或被取消时完成的任务。</para></returns>
    private static async Task CheckForUpdatesAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (!IsAutomaticCheckEnabled())
            {
                LogService.Instance.Write(LogLevel.Info, LogSource,
                    "The startup runtime asset update check is disabled by settings.");
                return;
            }

            var options = new AssetSourceOptions { Ref = AssetRef };
            var service = new AssetUpdateService(SharedHttpClient.Shared, options);
            var result = await service.CheckAndUpdateAsync(PayloadDirectory, RuntimeDirectory, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryLoadOverlay(out var overlay))
            {
                return;
            }

            AssetStore.SetOverlay(overlay);
            LogService.Instance.Write(LogLevel.Info, LogSource, DescribeUpdate(result));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (AssetSyncException ex)
        {
            LogService.Instance.Write(LogLevel.Warn, LogSource,
                $"The runtime asset update failed: {ex.ErrorCode}: {ex.Message}");
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, LogSource,
                $"The runtime asset update failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Builds the global log line that reports the remote catalog version the check read and the version now installed;
    /// the remote version is always included, including when the catalog only confirmed the installed payload.
    /// <para>构建记录本次检查读到的远程目录版本与当前已安装版本的全局日志行；即使目录只是确认了已安装负载，
    /// 也始终包含远程版本。</para>
    /// </summary>
    /// <param name="result">The update result returned by <see cref="AssetUpdateService"/>.
    /// <para><see cref="AssetUpdateService"/> 返回的更新结果。</para></param>
    /// <returns>The log message. <para>日志文案。</para></returns>
    internal static string DescribeUpdate(AssetUpdateResult result)
    {
        var remote = FormattableString.Invariant(
            $"remote catalog version {result.RemoteSourceVersion} revision {result.RemoteSourceRevision}");
        var installed = FormattableString.Invariant(
            $"version {result.CurrentState?.SourceVersion} revision {result.CurrentState?.SourceRevision}");
        return result.Outcome == AssetUpdateOutcome.Updated
            ? $"Applied the runtime asset overlay from {remote}; installed {installed}."
            : $"The runtime asset overlay is unchanged; {remote} matches the installed {installed}.";
    }

    /// <summary>
    /// Loads the overlay for the configured directories and reports whether a load was possible; a malformed state or
    /// snapshot is logged and reported as a failure so the caller keeps whatever overlay is already installed.
    /// <para>为配置的目录装载覆盖层并报告装载是否可行；状态或快照格式错误时记录日志并报告失败，使调用方保留已装载的覆盖层。</para>
    /// </summary>
    /// <param name="overlay">The loaded overlay, or <see langword="null"/> when no committed state exists.
    /// <para>已装载的覆盖层；没有已提交状态时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the load completed; <see langword="false"/> when it failed and was logged.
    /// <para>装载完成时为 <see langword="true"/>；装载失败并已记录日志时为 <see langword="false"/>。</para></returns>
    private static bool TryLoadOverlay(out AssetOverlay? overlay)
    {
        overlay = null;
        try
        {
            overlay = AssetOverlay.Load(PayloadDirectory, RuntimeDirectory);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or AssetSyncException or IOException
            or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            LogService.Instance.Write(LogLevel.Error, LogSource,
                $"Loading the runtime asset overlay failed, so the embedded assets stay in effect: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Reads the persisted startup update switch; the same <c>AutoCheckUpdates</c> choice that gates the application
    /// update check also gates the runtime asset refresh.
    /// <para>读取持久化的启动更新开关；与约束应用更新检查的 <c>AutoCheckUpdates</c> 同一选择也约束运行期资源刷新。</para>
    /// </summary>
    /// <returns><see langword="true"/> when the background refresh may run. <para>允许运行后台刷新时为 <see langword="true"/>。</para></returns>
    private static bool IsAutomaticCheckEnabled()
    {
        try
        {
            return SettingsPersistenceService.Instance.LoadSettings().AutoCheckUpdates;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogService.Instance.Write(LogLevel.Warn, LogSource,
                $"Reading the automatic update-check setting failed, so the runtime asset update check is skipped: {ex.Message}");
            return false;
        }
    }
}