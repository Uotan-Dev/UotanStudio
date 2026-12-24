using Avalonia.Controls;

namespace UotanStudio.UiAbstractions;

/// <summary>
/// A surface the shell can present without knowing whether the host opens real windows.
/// <para>Shell 可以呈现的表面，且无需知道宿主是否打开真实窗口。</para>
/// </summary>
/// <remarks>
/// The content is exposed as the UI framework <see cref="Control"/> base type only: the contract never
/// mentions a project window type, so the same surface can be hosted inside a native window (desktop)
/// or inside an in-process overlay (single-window). Implementations supply the title, decide whether
/// the user may close the surface, and receive the close result exactly once.
/// <para>内容只以 UI 框架 <see cref="Control"/> 基类型暴露：契约从不提及项目的窗口类型，
/// 因此同一个表面既可以承载在原生窗口内（桌面），也可以承载在进程内叠加层中（单窗口）。
/// 实现负责提供标题、决定用户能否关闭该表面，并恰好接收一次关闭结果。</para>
/// </remarks>
public interface IPresentable
{
    /// <summary>
    /// Gets the title shown in the surface's title bar or page header.
    /// <para>获取表面标题栏或页面头部显示的标题。</para>
    /// </summary>
    /// <value>The already-localized title text.<para>已本地化的标题文本。</para></value>
    string Title { get; }

    /// <summary>
    /// Gets a value indicating whether the user may dismiss the surface.
    /// <para>获取一个值，指示用户是否可以主动关闭该表面。</para>
    /// </summary>
    /// <value>
    /// <see langword="false"/> for surfaces that must run to completion (a blocking transfer, an
    /// irreversible operation); hosts hide the close affordance and ignore the back gesture.
    /// <para>必须运行至完成（不可中断的传输、不可逆操作）的表面返回 <see langword="false"/>；
    /// 宿主会隐藏关闭入口并忽略返回手势。</para>
    /// </value>
    bool CanClose { get; }

    /// <summary>
    /// Gets the visual content the host places inside its window or overlay slot.
    /// <para>获取宿主放入窗口或叠加槽位中的可视内容。</para>
    /// </summary>
    /// <value>The root control of the surface.<para>该表面的根控件。</para></value>
    Control Content { get; }

    /// <summary>
    /// Called by the host exactly once when the surface has been removed, delivering its result.
    /// <para>表面被移除后由宿主恰好调用一次，用于传递其结果。</para>
    /// </summary>
    /// <param name="result">
    /// The result the surface completed with, or <see langword="null"/> when it closed without one.
    /// <para>表面完成时的结果；未带结果直接关闭时为 <see langword="null"/>。</para>
    /// </param>
    void OnClosed(object? result);

    /// <summary>
    /// Gets or sets the callback the host assigns to let the content request its own dismissal.
    /// <para>获取或设置宿主指派的回调，供内容自行请求关闭。</para>
    /// </summary>
    /// <value>
    /// The delegate invoked with the result the content wants to close with, or <see langword="null"/>
    /// while the surface is not hosted. Calling it when <see cref="CanClose"/> is
    /// <see langword="false"/> must not close the surface.
    /// <para>内容希望带结果关闭时调用的委托；表面未承载时为 <see langword="null"/>。
    /// 当 <see cref="CanClose"/> 为 <see langword="false"/> 时调用它不得关闭表面。</para>
    /// </value>
    Action<object?>? CloseRequested { get; set; }
}