using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using UotanStudio.UiAbstractions;

namespace UotanStudio.Services.Ui;

/// <summary>
/// Wraps a classic desktop application lifetime behind <see cref="IHostLifetime"/> so callers stop
/// depending on the Avalonia desktop interface directly.
/// <para>把经典桌面应用生命周期包装为 <see cref="IHostLifetime"/>，使调用方不再直接依赖 Avalonia 的
/// 桌面生命周期接口。</para>
/// </summary>
/// <remarks>
/// Every member forwards to the wrapped lifetime without changing its semantics, so the desktop
/// behaviour stays exactly as before. Resolution is an explicit pattern match, never reflection.
/// <para>每个成员都原样转发到被包装的生命周期，语义不变，因此桌面行为与之前完全一致。解析采用显式
/// 模式匹配，绝不使用反射。</para>
/// </remarks>
public sealed class DesktopHostLifetime : IHostLifetime
{
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;

    /// <summary>
    /// Initializes a wrapper around <paramref name="lifetime"/>.
    /// <para>初始化对 <paramref name="lifetime"/> 的包装。</para>
    /// </summary>
    /// <param name="lifetime">The desktop lifetime to forward to; must not be null.
    /// <para>要转发的桌面生命周期；不得为 null。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lifetime"/> is null.
    /// <para><paramref name="lifetime"/> 为 null 时抛出。</para></exception>
    public DesktopHostLifetime(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        _lifetime = lifetime;
    }

    /// <summary>
    /// Gets the wrapped Avalonia desktop lifetime, for the desktop-only call sites that must assign the
    /// main window or subscribe to its exit event.
    /// <para>获取被包装的 Avalonia 桌面生命周期，供必须设置主窗口或订阅退出事件的桌面专属调用点使用。</para>
    /// </summary>
    /// <value>The wrapped lifetime. <para>被包装的生命周期。</para></value>
    public IClassicDesktopStyleApplicationLifetime Lifetime => _lifetime;

    /// <inheritdoc />
    public bool IsDesktop => true;

    /// <inheritdoc />
    /// <remarks>
    /// Assigning forwards to the wrapped lifetime, so the startup splash can still install itself as the
    /// main window exactly as before.
    /// <para>赋值会转发到被包装的生命周期，因此启动窗仍可像以前一样把自己装为主窗口。</para>
    /// </remarks>
    public Window? MainWindow
    {
        get => _lifetime.MainWindow;
        set => _lifetime.MainWindow = value;
    }

    /// <inheritdoc />
    public IReadOnlyList<Window> Windows => _lifetime.Windows;

    /// <summary>
    /// Raised after the application has accepted a shutdown request.
    /// <para>应用接受关闭请求后引发。</para>
    /// </summary>
    public event EventHandler<ControlledApplicationLifetimeExitEventArgs>? Exit
    {
        add => _lifetime.Exit += value;
        remove => _lifetime.Exit -= value;
    }

    /// <inheritdoc />
    public void Shutdown(int exitCode) => _lifetime.Shutdown(exitCode);

    /// <inheritdoc />
    public bool TryPost(Action action) => HostThreadPost.TryPost(action);
}

/// <summary>
/// Resolves the current <see cref="IHostLifetime"/> from Avalonia's application lifetime with an
/// explicit pattern match, caching one wrapper per lifetime instance.
/// <para>以显式模式匹配从 Avalonia 的应用生命周期解析当前的 <see cref="IHostLifetime"/>，并为每个生命周期
/// 实例缓存一个包装器。</para>
/// </summary>
/// <remarks>
/// Never uses reflection, so it stays NativeAOT safe. A host exposing neither lifetime yields null, and
/// callers keep the degraded behaviour they already had for that case.
/// <para>绝不使用反射，因此保持 NativeAOT 安全。未暴露任一生命周期的宿主返回 null，调用方沿用该情形下
/// 已有的降级行为。</para>
/// </remarks>
public static class HostLifetimeProvider
{
    private static readonly Lock Gate = new();
    private static IApplicationLifetime? _cachedFor;
    private static IHostLifetime? _cached;

    /// <summary>
    /// Gets the host lifetime of the running application, or null when the platform exposes neither a
    /// desktop nor a single-view lifetime.
    /// <para>获取正在运行应用的宿主生命周期；平台既未暴露桌面生命周期也未暴露单视图生命周期时为 null。</para>
    /// </summary>
    /// <value>The resolved lifetime wrapper, or null. <para>解析到的生命周期包装器；无则为 null。</para></value>
    public static IHostLifetime? Current => Resolve(Application.Current?.ApplicationLifetime);

    /// <summary>
    /// Resolves the host lifetime for <paramref name="lifetime"/> without reading ambient application state.
    /// <para>在不读取周边应用状态的前提下，为 <paramref name="lifetime"/> 解析宿主生命周期。</para>
    /// </summary>
    /// <param name="lifetime">The Avalonia lifetime to wrap; null yields null.
    /// <para>要包装的 Avalonia 生命周期；为 null 时返回 null。</para></param>
    /// <returns>The matching wrapper, or null when the lifetime is neither a desktop nor a single-view
    /// lifetime. <para>匹配的包装器；该生命周期既非桌面也非单视图时为 null。</para></returns>
    public static IHostLifetime? Resolve(IApplicationLifetime? lifetime)
    {
        if (lifetime is null)
        {
            return null;
        }

        if (ReferenceEquals(Volatile.Read(ref _cachedFor), lifetime) && Volatile.Read(ref _cached) is { } cached)
        {
            return cached;
        }

        lock (Gate)
        {
            if (ReferenceEquals(_cachedFor, lifetime) && _cached is { } retained)
            {
                return retained;
            }

            var created = Create(lifetime);
            _cached = created;
            Volatile.Write(ref _cachedFor, lifetime);
            return created;
        }
    }

    private static IHostLifetime? Create(IApplicationLifetime lifetime) => lifetime switch
    {
        IClassicDesktopStyleApplicationLifetime desktop => new DesktopHostLifetime(desktop),
        ISingleViewApplicationLifetime singleView => new SingleViewHostLifetime(singleView),
        _ => null
    };
}

/// <summary>
/// Posts work to the host's UI thread once, so both lifetimes degrade the same way when the dispatcher
/// is shutting down.
/// <para>把工作投递到宿主 UI 线程的统一入口，使两种生命周期在调度器关闭时具有相同的降级行为。</para>
/// </summary>
internal static class HostThreadPost
{
    private static int _shutdownStarted;
    private static int _hookInstalled;

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread, or reports that it was dropped.
    /// <para>在 UI 线程上运行 <paramref name="action"/>，或报告其已被丢弃。</para>
    /// </summary>
    /// <param name="action">The work to run on the UI thread. <para>要在 UI 线程上运行的工作。</para></param>
    /// <returns>
    /// True when the action ran or was posted; false when the dispatcher is shutting down or the platform
    /// exposes no UI dispatcher.
    /// <para>操作已运行或已投递时返回 true；调度器正在关闭或平台没有 UI 调度器时返回 false。</para>
    /// </returns>
    internal static bool TryPost(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            var dispatcher = Dispatcher.UIThread;
            if (dispatcher.CheckAccess())
            {
                action();
                return true;
            }

            if (Volatile.Read(ref _shutdownStarted) != 0)
            {
                return false;
            }

            InstallShutdownHook(dispatcher);
            dispatcher.Post(action, DispatcherPriority.Normal);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            LogService.Instance.Write(LogLevel.Debug, "Lifecycle", $"Posting to the UI thread failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void InstallShutdownHook(Dispatcher dispatcher)
    {
        if (Interlocked.Exchange(ref _hookInstalled, 1) != 0)
        {
            return;
        }

        try
        {
            dispatcher.ShutdownStarted += (_, _) => Volatile.Write(ref _shutdownStarted, 1);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or NotSupportedException)
        {
            LogService.Instance.Write(LogLevel.Debug, "Lifecycle", $"Watching the UI dispatcher shutdown failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}