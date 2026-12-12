using Avalonia.Controls.ApplicationLifetimes;
using Dock.Model.Core;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Selects how floating dock panes are hosted: as native windows on the desktop, or re-docked inside the single
/// main window on a mobile single-view host.
/// <para>选择浮动停靠面板的承载方式：桌面下作为原生窗口，移动端单视图宿主下重新停靠回唯一主窗口。</para>
/// </summary>
/// <remarks>
/// <see cref="Desktop"/> is the default and keeps every historical code path; <see cref="SingleRoot"/> is only
/// reported when the Avalonia application lifetime is a single-view one, where presenting a <c>HostWindow</c> would
/// open a second top level the platform cannot show.
/// <para><see cref="Desktop"/> 是默认值并保留全部历史路径；只有 Avalonia 应用生命周期为单视图时才会报告
/// <see cref="SingleRoot"/>，因为此时呈现 <c>HostWindow</c> 会打开平台无法显示的第二顶层。</para>
/// </remarks>
public enum DockHostingMode
{
    /// <summary>
    /// Floating panes get their own native top level window.
    /// <para>浮动面板使用各自的原生顶层窗口。</para>
    /// </summary>
    Desktop,

    /// <summary>
    /// Floating panes stay inside the single top level and are re-docked instead of being floated.
    /// <para>浮动面板留在唯一顶层内：不再真正浮动，而是重新停靠。</para>
    /// </summary>
    SingleRoot
}

/// <summary>
/// Decision logic that turns the host lifetime into the dock hosting mode the factories must follow.
/// <para>把宿主生命周期转换为各工厂必须遵循的停靠承载模式的决策逻辑。</para>
/// </summary>
/// <remarks>
/// Every mode-taking overload is a pure function of its arguments, so the policy can be exercised without a running
/// UI. The parameterless overloads read the process-wide application lifetime at call time and never cache it,
/// because a later test host can replace the application object.
/// <para>所有接收模式的形态都是其参数的纯函数，因此无需运行中的界面即可验证该策略。无参形态在调用时读取进程级
/// 应用生命周期且不缓存，因为后续测试宿主可能替换应用对象。</para>
/// </remarks>
public static class DockSingleRootStrategy
{
    /// <summary>
    /// The mode used when no application lifetime is available, which is the historical desktop behaviour.
    /// <para>没有可用应用生命周期时采用的模式，即历史桌面行为。</para>
    /// </summary>
    public const DockHostingMode DefaultMode = DockHostingMode.Desktop;

    /// <summary>
    /// Runs <paramref name="singleRoot"/> for <see cref="DockHostingMode.SingleRoot"/> and <paramref name="desktop"/>
    /// otherwise.
    /// <para>在 <see cref="DockHostingMode.SingleRoot"/> 下执行 <paramref name="singleRoot"/>，否则执行 <paramref name="desktop"/>。</para>
    /// </summary>
    /// <typeparam name="TResult">The branch result type. <para>分支结果类型。</para></typeparam>
    /// <param name="mode">The hosting mode to apply. <para>要应用的承载模式。</para></param>
    /// <param name="desktop">The desktop branch, keeping native floating windows. <para>桌面分支，保留原生浮动窗口。</para></param>
    /// <param name="singleRoot">The single-root branch, absorbing floating panes. <para>单根分支，吸收浮动面板。</para></param>
    /// <returns>The value produced by the selected branch. <para>所选分支产生的值。</para></returns>
    /// <remarks>
    /// Callers pass the historical implementation as <paramref name="desktop"/>, so no mode can change desktop
    /// behaviour by accident.
    /// <para>调用方把历史实现作为 <paramref name="desktop"/> 传入，因此任何模式都不会意外改变桌面行为。</para>
    /// </remarks>
    public static TResult Select<TResult>(DockHostingMode mode, Func<TResult> desktop, Func<TResult> singleRoot)
        => mode == DockHostingMode.SingleRoot ? singleRoot() : desktop();

    /// <summary>
    /// Runs <paramref name="singleRoot"/> when the current application lifetime is single-view, and
    /// <paramref name="desktop"/> otherwise.
    /// <para>当前应用生命周期为单视图时执行 <paramref name="singleRoot"/>，否则执行 <paramref name="desktop"/>。</para>
    /// </summary>
    /// <typeparam name="TResult">The branch result type. <para>分支结果类型。</para></typeparam>
    /// <param name="desktop">The desktop branch, keeping native floating windows. <para>桌面分支，保留原生浮动窗口。</para></param>
    /// <param name="singleRoot">The single-root branch, absorbing floating panes. <para>单根分支，吸收浮动面板。</para></param>
    /// <returns>The value produced by the selected branch. <para>所选分支产生的值。</para></returns>
    public static TResult Select<TResult>(Func<TResult> desktop, Func<TResult> singleRoot)
        => Select(ResolveMode(), desktop, singleRoot);

    /// <summary>
    /// Reports whether floating panes must stay inside the single top level for <paramref name="mode"/>.
    /// <para>报告在 <paramref name="mode"/> 下浮动面板是否必须留在唯一顶层内。</para>
    /// </summary>
    /// <param name="mode">The hosting mode to test. <para>待测试的承载模式。</para></param>
    /// <returns>
    /// <see langword="true"/> for <see cref="DockHostingMode.SingleRoot"/>; <see langword="false"/> for
    /// <see cref="DockHostingMode.Desktop"/>.
    /// <para><see cref="DockHostingMode.SingleRoot"/> 返回 <see langword="true"/>；<see cref="DockHostingMode.Desktop"/> 返回 <see langword="false"/>。</para>
    /// </returns>
    public static bool IsSingleRootRequired(DockHostingMode mode) => mode == DockHostingMode.SingleRoot;

    /// <summary>
    /// Reports whether the current host requires floating panes to stay inside the single top level.
    /// <para>报告当前宿主是否要求浮动面板留在唯一顶层内。</para>
    /// </summary>
    /// <returns>
    /// <see langword="true"/> for a single-view host; <see langword="false"/> for the desktop default.
    /// <para>单视图宿主返回 <see langword="true"/>；桌面默认返回 <see langword="false"/>。</para>
    /// </returns>
    public static bool IsSingleRootRequired() => IsSingleRootRequired(ResolveMode());

    /// <summary>
    /// Selects the host window creator a dock factory must publish for <paramref name="mode"/>.
    /// <para>为 <paramref name="mode"/> 选择停靠工厂必须发布的宿主窗口创建器。</para>
    /// </summary>
    /// <param name="mode">The hosting mode to apply. <para>要应用的承载模式。</para></param>
    /// <param name="desktop">The historical factory method returning the native floating host.
    /// <para>返回原生浮动宿主的历史工厂方法。</para></param>
    /// <returns>
    /// <paramref name="desktop"/> unchanged for the desktop mode, because returning <see langword="null"/> would
    /// suppress native floating windows; the absorbing host creator otherwise.
    /// <para>桌面模式下原样返回 <paramref name="desktop"/>，因为返回 <see langword="null"/> 会抑制原生浮动窗口；
    /// 其它模式返回吸收宿主创建器。</para>
    /// </returns>
    /// <remarks>
    /// A <see langword="null"/> host is a supported Dock state — <c>HostAdapter.Present</c>, <c>HostAdapter.Exit</c>
    /// and <c>RemoveWindow</c> all test <c>Host != null</c> before use — but it also drops the floating window
    /// entirely. The single-root mode therefore keeps a host object that owns no native top level, so the dock model
    /// still exposes a window the workspace can query and close.
    /// <para><see langword="null"/> 宿主是 Dock 支持的状态（<c>HostAdapter.Present</c>、<c>HostAdapter.Exit</c> 与
    /// <c>RemoveWindow</c> 都在使用前判定 <c>Host != null</c>），但它同时会完全丢弃浮动窗口。因此单根模式保留一个
    /// 不拥有原生顶层的宿主对象，使停靠模型仍暴露一个可查询、可关闭的窗口。</para>
    /// </remarks>
    public static Func<IHostWindow?> SelectHostWindowCreator(DockHostingMode mode, Func<IHostWindow?> desktop)
        => mode == DockHostingMode.SingleRoot ? CreateSingleRootHostWindow : desktop;

    /// <summary>
    /// Creates the host used in the single-root mode: an object that owns no native top level.
    /// <para>创建单根模式使用的宿主：一个不拥有原生顶层的对象。</para>
    /// </summary>
    /// <returns>A host that keeps Dock's window model valid without opening a window.
    /// <para>在不打开窗口的前提下保持 Dock 窗口模型有效的宿主。</para>
    /// </returns>
    public static IHostWindow CreateSingleRootHostWindow() => new SingleRootHostWindow();

    /// <summary>
    /// Resolves the hosting mode from the current application lifetime, falling back to <see cref="DefaultMode"/>.
    /// <para>依据当前应用生命周期解析承载模式，回退到 <see cref="DefaultMode"/>。</para>
    /// </summary>
    /// <returns>The mode the dock factories must follow. <para>停靠工厂必须遵循的模式。</para></returns>
    /// <remarks>
    /// Only <c>ISingleViewApplicationLifetime</c> selects the single-root mode: a host exposing neither lifetime, or a
    /// desktop host, keeps native floating windows. <c>IClassicDesktopStyleApplicationLifetime</c> is checked first so
    /// a host implementing both interfaces still floats.
    /// <para>只有 <c>ISingleViewApplicationLifetime</c> 会选择单根模式：未暴露任一生命周期或为桌面宿主时都保留原生浮动窗口。
    /// 先判定 <c>IClassicDesktopStyleApplicationLifetime</c>，使同时实现两种接口的宿主仍然允许浮动。</para>
    /// </remarks>
    public static DockHostingMode ResolveMode()
        => ResolveMode(Avalonia.Application.Current?.ApplicationLifetime);

    /// <summary>
    /// Resolves the hosting mode from <paramref name="lifetime"/> without reading ambient application state.
    /// <para>在不读取周边应用状态的前提下，依据 <paramref name="lifetime"/> 解析承载模式。</para>
    /// </summary>
    /// <param name="lifetime">
    /// The application lifetime to classify; <see langword="null"/> yields <see cref="DefaultMode"/>.
    /// <para>要分类的应用生命周期；为 <see langword="null"/> 时返回 <see cref="DefaultMode"/>。</para>
    /// </param>
    /// <returns>The mode matching the lifetime. <para>与该生命周期匹配的模式。</para></returns>
    public static DockHostingMode ResolveMode(IApplicationLifetime? lifetime) => lifetime switch
    {
        IClassicDesktopStyleApplicationLifetime => DockHostingMode.Desktop,
        ISingleViewApplicationLifetime => DockHostingMode.SingleRoot,
        _ => DefaultMode
    };
}