using Avalonia.Controls;

namespace UotanStudio.UiAbstractions;

/// <summary>
/// Abstracts the difference between a desktop application lifetime, which owns several real windows,
/// and a single-view lifetime, which owns exactly one top-level view and cannot open windows at all.
/// <para>抽象「拥有多个真实窗口的桌面应用生命周期」与「只拥有一个顶层视图、完全无法打开窗口的
/// 单视图生命周期」之间的差异。</para>
/// </summary>
/// <remarks>
/// Every member is safe to call on a single-view host: it reports empty or does nothing instead of
/// throwing. Resolution from the UI framework's lifetimes is an explicit pattern match performed by the
/// implementations, never reflection, so the contract stays NativeAOT safe.
/// <para>在单视图宿主上，每个成员都可以安全调用：返回空值或不做任何事，而不是抛出异常。
/// 从 UI 框架生命周期解析由实现以显式模式匹配完成，绝不使用反射，因此该契约保持 NativeAOT 安全。</para>
/// </remarks>
public interface IHostLifetime
{
    /// <summary>
    /// Gets a value indicating whether this host owns real desktop windows.
    /// <para>获取一个值，指示该宿主是否拥有真实桌面窗口。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> for a classic desktop lifetime; <see langword="false"/> for a
    /// single-view lifetime.
    /// <para>经典桌面生命周期返回 <see langword="true"/>；单视图生命周期返回 <see langword="false"/>。</para>
    /// </value>
    bool IsDesktop { get; }

    /// <summary>
    /// Gets the main window, used as the owner for modal dialogs and as the TopLevel accessor.
    /// <para>获取主窗口，用作模态对话框的所有者以及 TopLevel 的访问入口。</para>
    /// </summary>
    /// <value>
    /// The main <see cref="Window"/>, or <see langword="null"/> on a single-view host or before the
    /// window exists.
    /// <para>主 <see cref="Window"/>；单视图宿主上或窗口尚未创建时为 <see langword="null"/>。</para>
    /// </value>
    Window? MainWindow { get; }

    /// <summary>
    /// Gets every open window, in the lifetime's own order.
    /// <para>获取所有已打开窗口，顺序与生命周期自身一致。</para>
    /// </summary>
    /// <value>
    /// The open windows; always empty on a single-view host, never <see langword="null"/>.
    /// <para>已打开的窗口；单视图宿主上恒为空，且绝不为 <see langword="null"/>。</para>
    /// </value>
    IReadOnlyList<Window> Windows { get; }

    /// <summary>
    /// Requests application shutdown with the given process exit code.
    /// <para>以给定的进程退出码请求关闭应用。</para>
    /// </summary>
    /// <param name="exitCode">The process exit code reported to the operating system. <para>报告给操作系统的进程退出码。</para></param>
    /// <remarks>
    /// On a single-view host this forwards to the single-view lifetime's shutdown instead of
    /// throwing; the call is a no-op when no lifetime is attached.
    /// <para>在单视图宿主上，该调用转发到单视图生命周期的关闭入口而不是抛出异常；
    /// 未附着任何生命周期时该调用不做任何事。</para>
    /// </remarks>
    void Shutdown(int exitCode);

    /// <summary>
    /// Posts an action to the host's UI thread.
    /// <para>把一个操作投递到宿主的 UI 线程。</para>
    /// </summary>
    /// <param name="action">The work to run on the UI thread. <para>要在 UI 线程上运行的工作。</para></param>
    /// <returns>
    /// <see langword="true"/> when the action was posted or already ran on the UI thread;
    /// <see langword="false"/> when the dispatcher is shutting down and the action was dropped, so
    /// callers can fall back instead of losing work silently.
    /// <para>操作已投递，或当前就在 UI 线程上而直接执行时返回 <see langword="true"/>；
    /// 调度器正在关闭、操作被丢弃时返回 <see langword="false"/>，以便调用方回退而不静默丢失工作。</para>
    /// </returns>
    bool TryPost(Action action);
}