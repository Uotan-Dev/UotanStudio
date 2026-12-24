using Avalonia.Controls;

namespace UotanStudio.Services.Ui;

/// <summary>
/// Desktop <see cref="IModalOverlay"/>: every surface still becomes a native modal window, so the desktop
/// behaviour the call sites relied on is unchanged.
/// <para>桌面 <see cref="IModalOverlay"/>：每个表面仍变成原生模态窗口，因此调用点依赖的桌面行为不变。</para>
/// </summary>
/// <remarks>
/// <para>A window the caller already configured is shown with
/// <see cref="Window.ShowDialog{TResult}(Window)"/> and every property the caller set (owner, startup
/// location, sizing, taskbar flag, custom resources) therefore keeps applying. In the current UI framework that call only
/// creates and shows the window and returns a task: the UI message loop keeps running in the caller's
/// dispatcher, the task completes when the window closes, and the close result travels through the window's
/// own <see cref="Window.Close(object)"/> call. The desktop path consequently needs no completion source of
/// its own and never re-enters a nested message loop.</para>
/// <para>调用方已配置好的窗口用 <see cref="Window.ShowDialog{TResult}(Window)"/> 显示，因此调用方设置的每个属性
/// （所有者、启动位置、尺寸、任务栏标志、自定义资源）都继续生效。在当前 UI 框架中该调用只创建并显示窗口并
/// 返回一个任务：UI 消息循环仍在调用方的调度器里继续运行，任务在窗口关闭时完成，关闭结果经窗口自身的
/// <see cref="Window.Close(object)"/> 调用传递。因此桌面路径不需要自备完成源，也绝不重入嵌套消息循环。</para>
/// <para>Content that is not a window is hosted in a minimal native window, because the desktop host has no
/// composed layer to place it in. Scrim and alignment options describe an in-process overlay and are not
/// represented by a native window; see <see cref="ModalOverlayOptions"/>.</para>
/// <para>不是窗口的内容会被承载到一个最小原生窗口中，因为桌面宿主没有可放置它的合成层。遮罩与对齐选项描述的是
/// 进程内叠加层，原生窗口无法表达；见 <see cref="ModalOverlayOptions"/>。</para>
/// <para>An invalid window state (closed owner, owner equal to the surface) still surfaces the
/// <see cref="InvalidOperationException"/> the UI framework raises, exactly as the direct <c>ShowDialog</c> call did;
/// only the missing-owner case degrades. Every member runs on the UI thread.</para>
/// <para>非法的窗口状态（所有者已关闭、所有者与表面为同一窗口）仍会抛出 UI 框架的
/// <see cref="InvalidOperationException"/>，与直接调用 <c>ShowDialog</c> 时完全一致；只有缺少所有者的情况会降级。
/// 所有成员都在 UI 线程上运行。</para>
/// </remarks>
public sealed class WindowModalOverlay : IModalOverlay
{
    private readonly List<Window> _modals = [];

    /// <summary>
    /// Gets the shared desktop implementation.
    /// <para>获取共享的桌面实现。</para>
    /// </summary>
    /// <value>The process-wide desktop overlay. <para>进程范围的桌面叠加层。</para></value>
    public static WindowModalOverlay Shared { get; } = new();

    /// <inheritdoc />
    public bool IsOpen => _modals.Count > 0;

    /// <inheritdoc />
    public Task<TResult> ShowAsync<TResult>(Control content, ModalOverlayOptions options)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);

        var window = content as Window ?? CreateSurfaceWindow(content, options);
        if (!options.Modal)
        {
            return ShowModeless<TResult>(window, options.Owner);
        }

        if (options.Owner is not { } owner)
        {
            return Degrade<TResult>(content, "the host has no owner window");
        }

        return ShowModalAsync<TResult>(window, owner);
    }

    /// <inheritdoc />
    public void Close(object? result)
    {
        for (var index = _modals.Count - 1; index >= 0; index--)
        {
            var window = _modals[index];
            if (!window.IsVisible)
            {
                continue;
            }

            window.Close(result);
            return;
        }
    }

    private Task<TResult> ShowModalAsync<TResult>(Window window, Window owner)
    {
        window.Closed += OnSurfaceClosed;
        _modals.Add(window);
        try
        {
            return window.ShowDialog<TResult>(owner);
        }
        catch
        {
            window.Closed -= OnSurfaceClosed;
            _modals.Remove(window);
            throw;
        }
    }

    private static Task<TResult> ShowModeless<TResult>(Window window, Window? owner)
    {
        if (HostLifetimeProvider.Current is not { IsDesktop: true })
        {
            return Degrade<TResult>(window, "the host does not own native windows");
        }

        if (owner is null)
        {
            window.Show();
        }
        else
        {
            window.Show(owner);
        }

        return Task.FromResult(default(TResult)!);
    }

    private static Task<TResult> Degrade<TResult>(Control content, string reason)
    {
        LogService.Instance.Write(LogLevel.Debug, "Dialog",
            $"Surface '{content.GetType().Name}' was not presented: {reason}.");
        return Task.FromResult(default(TResult)!);
    }

    private static Window CreateSurfaceWindow(Control content, ModalOverlayOptions options) =>
        new()
        {
            Title = options.Title ?? string.Empty,
            Content = content,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false
        };

    private void OnSurfaceClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.Closed -= OnSurfaceClosed;
            _modals.Remove(window);
        }
    }
}

/// <summary>
/// Resolves the <see cref="IModalOverlay"/> the running host presents surfaces with.
/// <para>解析正在运行的宿主用于呈现表面的 <see cref="IModalOverlay"/>。</para>
/// </summary>
/// <remarks>
/// The desktop host uses the shared <see cref="WindowModalOverlay"/>. A single-window host installs its
/// in-process overlay during startup, before the first surface is shown, so every call site keeps using one
/// entry point regardless of the host it runs on.
/// <para>桌面宿主使用共享的 <see cref="WindowModalOverlay"/>。单窗口宿主在启动期、第一个表面呈现之前安装
/// 自己的进程内叠加层，因此无论运行在哪种宿主上，所有调用点都使用同一个入口。</para>
/// </remarks>
public static class ModalOverlayProvider
{
    private static IModalOverlay? _installed;

    /// <summary>
    /// Gets the overlay call sites must use.
    /// <para>获取调用点必须使用的叠加层。</para>
    /// </summary>
    /// <value>
    /// The installed overlay, or the shared desktop implementation when none was installed.
    /// <para>已安装的叠加层；未安装时返回共享的桌面实现。</para>
    /// </value>
    public static IModalOverlay Current => Volatile.Read(ref _installed) ?? WindowModalOverlay.Shared;

    /// <summary>
    /// Installs the overlay a single-window host presents surfaces with.
    /// <para>安装单窗口宿主用于呈现表面的叠加层。</para>
    /// </summary>
    /// <param name="overlay">
    /// The overlay to install; <see langword="null"/> restores the desktop implementation.
    /// <para>要安装的叠加层；为 <see langword="null"/> 时恢复桌面实现。</para>
    /// </param>
    /// <remarks>
    /// Call on the UI thread during host startup. Installing an overlay after surfaces were shown only affects
    /// the surfaces presented afterwards.
    /// <para>在宿主启动期的 UI 线程上调用。表面已经呈现之后再安装，只影响此后呈现的表面。</para>
    /// </remarks>
    public static void Install(IModalOverlay? overlay) => Volatile.Write(ref _installed, overlay);
}