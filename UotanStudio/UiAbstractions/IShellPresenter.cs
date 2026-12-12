namespace UotanStudio.UiAbstractions;

/// <summary>
/// Presents surfaces for the shell, mapping each <see cref="PresentKind"/> onto native windows on a
/// desktop host and onto layers of a single overlay stack on a single-window host.
/// <para>为 Shell 呈现表面：桌面宿主把每种 <see cref="PresentKind"/> 映射到原生窗口，
/// 单窗口宿主则映射到单一叠加栈的各层。</para>
/// </summary>
/// <remarks>
/// Implementations guarantee that <see cref="IsSingleWindow"/> reflects the active strategy, so
/// callers never need to inspect the lifetime themselves. Every member is callable from the UI
/// thread only.
/// <para>实现保证 <see cref="IsSingleWindow"/> 反映当前生效的策略，因此调用方无需自行检查生命周期。
/// 所有成员只能在 UI 线程上调用。</para>
/// </remarks>
public interface IShellPresenter
{
    /// <summary>
    /// Gets a value indicating whether surfaces are composed inside one top-level view rather than
    /// opened as native windows.
    /// <para>获取一个值，指示表面是否在单个顶层视图内合成，而不是作为原生窗口打开。</para>
    /// </summary>
    /// <value>
    /// <see langword="true"/> on a single-window host; <see langword="false"/> on a desktop host.
    /// <para>单窗口宿主返回 <see langword="true"/>；桌面宿主返回 <see langword="false"/>。</para>
    /// </value>
    bool IsSingleWindow { get; }

    /// <summary>
    /// Presents a surface without waiting for it to close.
    /// <para>呈现一个表面，不等待其关闭。</para>
    /// </summary>
    /// <param name="presentable">The surface to present. <para>要呈现的表面。</para></param>
    /// <param name="kind">How the surface should be offered to the user. <para>该表面提供给用户的方式。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="presentable"/> is <see langword="null"/>.<para><paramref name="presentable"/> 为 <see langword="null"/> 时抛出。</para></exception>
    void Present(IPresentable presentable, PresentKind kind);

    /// <summary>
    /// Presents a surface and completes with the result it was closed with.
    /// <para>呈现一个表面，并在其关闭时以关闭结果完成。</para>
    /// </summary>
    /// <typeparam name="TResult">The result type the surface completes with. <para>表面完成时的结果类型。</para></typeparam>
    /// <param name="presentable">The modal surface to present. <para>要呈现的模态表面。</para></param>
    /// <param name="kind">How the surface should be offered; must block the background. <para>该表面提供给用户的方式；必须阻断背景。</para></param>
    /// <returns>
    /// A task completing with the surface result once it is removed; if the surface closed without a
    /// result, with <see langword="default"/> for <typeparamref name="TResult"/>.
    /// <para>表面被移除后以该结果完成的任务；若表面未带结果关闭，则以 <typeparamref name="TResult"/>
    /// 的 <see langword="default"/> 完成。</para>
    /// </returns>
    /// <remarks>
    /// Unlike <see cref="Avalonia.Controls.Window.ShowDialog{TResult}"/>, the returned task never
    /// re-enters the UI message loop: the caller returns to its message pump immediately and the
    /// surface settles the task when it closes. On a desktop host the implementation still opens a
    /// native modal window, so the observable behaviour there is unchanged.
    /// <para>与 <see cref="Avalonia.Controls.Window.ShowDialog{TResult}"/> 不同，返回的任务不会重入 UI
    /// 消息循环：调用方立即返回其消息泵，表面关闭时再由表面结算该任务。桌面宿主上实现仍会打开原生模态窗口，
    /// 因此那里的可观察行为保持不变。</para>
    /// </remarks>
    Task<TResult> PresentModalAsync<TResult>(IPresentable presentable, PresentKind kind);

    /// <summary>
    /// Brings an already presented surface to the front, or does nothing when it is not presented.
    /// <para>把已呈现的表面提到最前；若该表面未被呈现则不做任何事。</para>
    /// </summary>
    /// <param name="presentable">The surface to activate. <para>要激活的表面。</para></param>
    void Activate(IPresentable presentable);

    /// <summary>
    /// Removes a presented surface, delivering the given result to it.
    /// <para>移除已呈现的表面，并把给定结果传递给它。</para>
    /// </summary>
    /// <param name="presentable">The surface to remove. <para>要移除的表面。</para></param>
    /// <param name="result">
    /// The result passed to <see cref="IPresentable.OnClosed"/>, or <see langword="null"/>.
    /// <para>传递给 <see cref="IPresentable.OnClosed"/> 的结果，或 <see langword="null"/>。</para>
    /// </param>
    /// <returns>
    /// <see langword="true"/> when the surface was presented and has been removed;
    /// <see langword="false"/> when it was unknown or cannot be closed yet.
    /// <para>表面原本已呈现并已被移除时返回 <see langword="true"/>；表面未知或当前不可关闭时返回
    /// <see langword="false"/>。</para>
    /// </returns>
    bool Close(IPresentable presentable, object? result);
}