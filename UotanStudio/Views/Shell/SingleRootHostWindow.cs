using Dock.Model.Core;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Floating-window host used in the single-root mode: it keeps Dock's window model valid while owning no native
/// top level, so a floated pane is absorbed by the one window instead of opening a second one.
/// <para>单根模式使用的浮动窗口宿主：在不拥有原生顶层的前提下保持 Dock 窗口模型有效，使浮动面板被唯一窗口吸收
/// 而不是打开第二个窗口。</para>
/// </summary>
/// <remarks>
/// Dock accepts a <see langword="null"/> host (<c>HostAdapter.Present</c>, <c>HostAdapter.Exit</c> and
/// <c>Factory.RemoveWindow</c> all test <c>Host != null</c> first), but a null host makes the floating
/// <c>IDockWindow</c> a dead entry: it is never presented and never cleaned up. This implementation keeps the model
/// addressable and idempotent — every presentation and position request is recorded locally and no window, taskbar
/// entry or pointer state is produced.
/// <para>Dock 接受 <see langword="null"/> 宿主（<c>HostAdapter.Present</c>、<c>HostAdapter.Exit</c> 与
/// <c>Factory.RemoveWindow</c> 都先判定 <c>Host != null</c>），但 null 宿主会让浮动的 <c>IDockWindow</c> 变成无效条目：
/// 既不会被呈现，也不会被清理。本实现让模型仍可寻址且幂等——每次呈现与位置请求只记录在本地，不产生窗口、任务栏条目或指针状态。</para>
/// </remarks>
public sealed class SingleRootHostWindow : IHostWindow, IHostWindowCloseState
{
    private double _x;
    private double _y;
    private double _width;
    private double _height;
    private DockWindowState _windowState = DockWindowState.Normal;
    private string? _title;

    /// <summary>
    /// Gets the host window state, which this host never provides because it owns no native window.
    /// <para>获取宿主窗口状态；本宿主不拥有原生窗口，因此始终不提供该状态。</para>
    /// </summary>
    public IHostWindowState? HostWindowState => null;

    /// <summary>
    /// Gets or sets whether the host size and position are tracked; tracking is recorded but never applied to a
    /// native window.
    /// <para>获取或设置是否跟踪宿主尺寸与位置；跟踪会被记录，但绝不应用到原生窗口。</para>
    /// </summary>
    public bool IsTracked { get; set; }

    /// <summary>
    /// Gets or sets the dock window this host absorbs.
    /// <para>获取或设置本宿主所吸收的停靠窗口。</para>
    /// </summary>
    public IDockWindow? Window { get; set; }

    /// <summary>
    /// Gets whether the host has finished closing; it is never closed because it never opened a native window.
    /// <para>获取宿主是否已完成关闭；本宿主从未打开原生窗口，因此永远不处于关闭完成状态。</para>
    /// </summary>
    /// <remarks>
    /// Reporting <see langword="false"/> makes <c>Factory.RemoveWindow</c> remove the model entry instead of leaving
    /// it behind waiting for a close callback that would never arrive.
    /// <para>返回 <see langword="false"/> 使 <c>Factory.RemoveWindow</c> 直接移除模型条目，而不是把它留给一个永不发生的关闭回调。</para>
    /// </remarks>
    public bool IsClosed => false;

    /// <summary>
    /// Records that the absorbed pane should be shown; nothing is presented because the single root already draws it.
    /// <para>记录被吸收的面板应当显示；单根已经绘制它，因此不呈现任何窗口。</para>
    /// </summary>
    /// <param name="isDialog">Whether the caller requested a modal presentation; ignored.
    /// <para>调用方是否请求模态呈现；该参数被忽略。</para></param>
    public void Present(bool isDialog)
    {
    }

    /// <summary>
    /// Resets the recorded geometry and title so a subsequent presentation starts from the dock model's own values.
    /// <para>重置已记录的几何与标题，使后续呈现从停靠模型自身的值开始。</para>
    /// </summary>
    public void Exit()
    {
        _x = 0;
        _y = 0;
        _width = 0;
        _height = 0;
        _windowState = DockWindowState.Normal;
        _title = null;
    }

    /// <summary>
    /// Records the position the dock model asked for.
    /// <para>记录停靠模型请求的位置。</para>
    /// </summary>
    /// <param name="x">The requested X coordinate. <para>请求的 X 坐标。</para></param>
    /// <param name="y">The requested Y coordinate. <para>请求的 Y 坐标。</para></param>
    public void SetPosition(double x, double y)
    {
        _x = x;
        _y = y;
    }

    /// <summary>
    /// Reports the recorded position.
    /// <para>报告已记录的位置。</para>
    /// </summary>
    /// <param name="x">Receives the recorded X coordinate. <para>接收已记录的 X 坐标。</para></param>
    /// <param name="y">Receives the recorded Y coordinate. <para>接收已记录的 Y 坐标。</para></param>
    public void GetPosition(out double x, out double y)
    {
        x = _x;
        y = _y;
    }

    /// <summary>
    /// Records the size the dock model asked for.
    /// <para>记录停靠模型请求的尺寸。</para>
    /// </summary>
    /// <param name="width">The requested width. <para>请求的宽度。</para></param>
    /// <param name="height">The requested height. <para>请求的高度。</para></param>
    public void SetSize(double width, double height)
    {
        _width = width;
        _height = height;
    }

    /// <summary>
    /// Reports the recorded size.
    /// <para>报告已记录的尺寸。</para>
    /// </summary>
    /// <param name="width">Receives the recorded width. <para>接收已记录的宽度。</para></param>
    /// <param name="height">Receives the recorded height. <para>接收已记录的高度。</para></param>
    public void GetSize(out double width, out double height)
    {
        width = _width;
        height = _height;
    }

    /// <summary>
    /// Records the requested window state; the single root always stays normal.
    /// <para>记录请求的窗口状态；单根始终保持常规状态。</para>
    /// </summary>
    /// <param name="windowState">The requested state. <para>请求的状态。</para></param>
    /// <remarks>
    /// The value is stored for round-tripping but never surfaced, because an absorbed pane cannot be minimised or
    /// maximised independently of the single root.
    /// <para>该值会被保存以便往返读取但绝不生效，因为被吸收的面板无法独立于单根最小化或最大化。</para>
    /// </remarks>
    public void SetWindowState(DockWindowState windowState) => _windowState = windowState;

    /// <summary>
    /// Reports the normal window state, which is the only state an absorbed pane can have.
    /// <para>报告常规窗口状态；这是被吸收面板唯一可能的状态。</para>
    /// </summary>
    /// <returns>The normal state. <para>常规状态。</para></returns>
    public DockWindowState GetWindowState() => DockWindowState.Normal;

    /// <summary>
    /// Records the title the dock model asked for; the single root keeps its own title.
    /// <para>记录停靠模型请求的标题；单根保留自己的标题。</para>
    /// </summary>
    /// <param name="title">The requested title. <para>请求的标题。</para></param>
    public void SetTitle(string? title) => _title = title;

    /// <summary>
    /// Accepts the layout the dock model hands to the host; the layout stays owned by the dock tree.
    /// <para>接受停靠模型交给宿主的布局；该布局仍由停靠树持有。</para>
    /// </summary>
    /// <param name="layout">The layout being presented. <para>正在呈现的布局。</para></param>
    public void SetLayout(IDock layout)
    {
    }

    /// <summary>
    /// Requests activation; an absorbed pane is activated by focusing its dockable in the single root.
    /// <para>请求激活；被吸收的面板通过聚焦单根中的停靠项来激活。</para>
    /// </summary>
    public void SetActive()
    {
    }
}