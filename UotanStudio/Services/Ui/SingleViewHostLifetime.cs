using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using UotanStudio.UiAbstractions;

namespace UotanStudio.Services.Ui;

/// <summary>
/// Wraps a single-view application lifetime (mobile shells, Android) behind <see cref="IHostLifetime"/>.
/// <para>把单视图应用生命周期（移动端外壳、Android）包装为 <see cref="IHostLifetime"/>。</para>
/// </summary>
/// <remarks>
/// A single-view host owns one top-level view and cannot open windows, so every window-facing member
/// reports empty and shutdown forwards to the controlled lifetime when the platform exposes one. No
/// member throws.
/// <para>单视图宿主只拥有一个顶层视图且无法打开窗口，因此所有面向窗口的成员都返回空值；当平台暴露受控
/// 生命周期时，关闭会转发过去。任何成员都不抛出异常。</para>
/// </remarks>
public sealed class SingleViewHostLifetime : IHostLifetime
{
    private readonly ISingleViewApplicationLifetime _lifetime;

    /// <summary>
    /// Initializes a wrapper around <paramref name="lifetime"/>.
    /// <para>初始化对 <paramref name="lifetime"/> 的包装。</para>
    /// </summary>
    /// <param name="lifetime">The single-view lifetime to forward to; must not be null.
    /// <para>要转发的单视图生命周期；不得为 null。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="lifetime"/> is null.
    /// <para><paramref name="lifetime"/> 为 null 时抛出。</para></exception>
    public SingleViewHostLifetime(ISingleViewApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        _lifetime = lifetime;
    }

    /// <summary>
    /// Gets the one top-level view the host renders, which is the single-view host's only top level.
    /// <para>获取宿主渲染的唯一顶层视图，它是单视图宿主唯一的顶层。</para>
    /// </summary>
    /// <value>The main view, or null before the platform created it.
    /// <para>主视图；平台尚未创建时为 null。</para></value>
    public Control? MainView => _lifetime.MainView;

    /// <inheritdoc />
    public bool IsDesktop => false;

    /// <inheritdoc />
    /// <value>Always null: a single-view host owns no windows.
    /// <para>恒为 null：单视图宿主不拥有任何窗口。</para></value>
    public Window? MainWindow => null;

    /// <inheritdoc />
    /// <value>Always empty and never null, so callers may enumerate it unconditionally.
    /// <para>恒为空且绝不为 null，调用方可以无条件枚举。</para></value>
    public IReadOnlyList<Window> Windows => [];

    /// <inheritdoc />
    /// <remarks>
    /// Forwards to <see cref="IControlledApplicationLifetime.Shutdown"/> when the platform lifetime
    /// implements it; otherwise the call is a no-op instead of throwing.
    /// <para>平台生命周期实现 <see cref="IControlledApplicationLifetime.Shutdown"/> 时转发过去；
    /// 否则该调用不做任何事，而不是抛出异常。</para>
    /// </remarks>
    public void Shutdown(int exitCode)
    {
        if (_lifetime is IControlledApplicationLifetime controlled)
        {
            controlled.Shutdown(exitCode);
        }
    }

    /// <inheritdoc />
    public bool TryPost(Action action) => HostThreadPost.TryPost(action);
}