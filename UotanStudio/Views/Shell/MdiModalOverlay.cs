using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using UotanStudio.Services.Ui;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Composes modal surfaces inside the one top level a single-view host can show, settling each awaiting caller
/// through a completion source.
/// <para>在单视图宿主唯一可显示的顶层内合成模态表面，并通过完成源结算每个等待中的调用方。</para>
/// </summary>
/// <remarks>
/// The overlay consumes the same <see cref="IModalOverlay"/> contract the desktop implementation satisfies, so
/// callers never branch on platform. A surface handed in as an already configured <see cref="Window"/> is hosted by
/// its inner content, because this host has no platform window to show; its title is reused for the caption. Every
/// member runs on the UI thread only.
/// <para>本叠加层实现桌面实现同样满足的 <see cref="IModalOverlay"/> 契约，因此调用方无需按平台分支。以已配置好的
/// <see cref="Window"/> 形式交入的表面改由其内部内容承载，因为本宿主没有可显示该窗口的平台窗口；其标题被复用作题注。
/// 所有成员只在 UI 线程上运行。</para>
/// </remarks>
public sealed class MdiModalOverlay : IModalOverlay
{
    private readonly MdiLayerHost _host;
    private readonly List<Entry> _entries = [];

    /// <summary>
    /// Initializes the overlay over <paramref name="host"/>.
    /// <para>在 <paramref name="host"/> 之上初始化叠加层。</para>
    /// </summary>
    /// <param name="host">The layer host that renders the surfaces. <para>渲染各表面的层宿主。</para></param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="host"/> is null.
    /// <para><paramref name="host"/> 为 null 时抛出。</para></exception>
    public MdiModalOverlay(MdiLayerHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _host.Veil.PointerPressed += OnVeilPressed;
    }

    /// <inheritdoc />
    public bool IsOpen => _entries.Count > 0;

    /// <inheritdoc />
    public Task<TResult> ShowAsync<TResult>(Control content, ModalOverlayOptions options)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(options);

        var completion = new TaskCompletionSource<TResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var surface = content as Window is { } window
            ? window.Content as Control ?? new TextBlock { Text = window.Title }
            : content;
        _entries.Add(new Entry(surface, options,
            result => completion.TrySetResult(result is TResult typed ? typed : default!)));

        Render();
        return completion.Task;
    }

    /// <inheritdoc />
    public void Close(object? result)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        var entry = _entries[^1];
        _entries.RemoveAt(_entries.Count - 1);
        Render();
        entry.Settle(result);
    }

    private void OnVeilPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_entries.Count == 0 || !_entries[^1].Options.DismissOnScrimTap)
        {
            return;
        }

        e.Handled = true;
        Close(null);
    }

    private void Render()
    {
        if (_entries.Count == 0)
        {
            _host.SetVeil(false);
            _host.ClearOverlay();
            return;
        }

        var top = _entries[^1];
        _host.Veil.Background = new SolidColorBrush(
            Color.FromArgb((byte)Math.Clamp(top.Options.ScrimOpacity * 255, 0, 255), 0, 0, 0));
        _host.SetVeil(top.Options.HasScrim);

        if (top.Options.Alignment == ModalOverlayAlignment.Bottom)
        {
            _host.ShowSheet(top.Surface);
        }
        else
        {
            _host.ShowCard(top.Surface);
        }
    }

    private sealed class Entry(Control surface, ModalOverlayOptions options, Action<object?> settle)
    {
        public Control Surface { get; } = surface;

        public ModalOverlayOptions Options { get; } = options;

        public Action<object?> Settle { get; } = settle;
    }
}