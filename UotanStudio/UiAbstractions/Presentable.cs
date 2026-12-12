using Avalonia.Controls;

namespace UotanStudio.UiAbstractions;

/// <summary>
/// Ready-made <see cref="IPresentable"/> that wraps an existing control, so callers do not have to
/// write an adapter per surface.
/// <para>即用的 <see cref="IPresentable"/> 实现，包装一个既有控件，使调用方无需为每个表面手写适配器。</para>
/// </summary>
public sealed class Presentable : IPresentable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Presentable"/> class.
    /// <para>初始化 <see cref="Presentable"/> 类的新实例。</para>
    /// </summary>
    /// <param name="title">The title shown by the host. <para>宿主显示的标题。</para></param>
    /// <param name="content">The control the host places in its slot. <para>宿主放入槽位中的控件。</para></param>
    /// <param name="canClose">Whether the user may dismiss the surface. <para>用户是否可以关闭该表面。</para></param>
    /// <param name="onClosed">
    /// The close callback receiving the result, or <see langword="null"/> when the caller does not
    /// observe it.
    /// <para>接收关闭结果的回调；调用方不观察结果时为 <see langword="null"/>。</para>
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="title"/> or <paramref name="content"/> is <see langword="null"/>.
    /// <para><paramref name="title"/> 或 <paramref name="content"/> 为 <see langword="null"/> 时抛出。</para>
    /// </exception>
    public Presentable(string title, Control content, bool canClose = true, Action<object?>? onClosed = null)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(content);
        Title = title;
        Content = content;
        CanClose = canClose;
        _onClosed = onClosed;
    }

    private readonly Action<object?>? _onClosed;

    /// <inheritdoc/>
    public string Title { get; }

    /// <inheritdoc/>
    public bool CanClose { get; }

    /// <inheritdoc/>
    public Control Content { get; }

    /// <inheritdoc/>
    public Action<object?>? CloseRequested { get; set; }

    /// <summary>
    /// Forwards the result to the callback supplied at construction.
    /// <para>把结果转发给构造时提供的回调。</para>
    /// </summary>
    /// <param name="result">The result the surface closed with, or <see langword="null"/>.<para>表面关闭时的结果，或 <see langword="null"/>。</para></param>
    public void OnClosed(object? result) => _onClosed?.Invoke(result);
}