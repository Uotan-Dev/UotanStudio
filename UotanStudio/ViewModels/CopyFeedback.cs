using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace UotanStudio.ViewModels;

/// <summary>
/// Short-lived "copied" confirmation shown next to a copy action: it becomes visible when
/// <see cref="Show"/> is called and hides itself after a few seconds.
/// <para>复制成功后短暂显示的「已复制」确认：调用 <see cref="Show"/> 后可见，几秒后自动隐藏。</para>
/// </summary>
public sealed class CopyFeedback : ObservableObject
{
    /// <summary>
    /// How long the confirmation stays visible.
    /// <para>确认提示的显示时长。</para>
    /// </summary>
    private static readonly TimeSpan VisibleDuration = TimeSpan.FromSeconds(2);

    private DispatcherTimer? _timer;
    private bool _isVisible;

    /// <summary>
    /// Whether the confirmation is currently shown.
    /// <para>当前是否显示确认提示。</para>
    /// </summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>
    /// Shows the confirmation and restarts the auto-hide countdown.
    /// <para>显示确认提示并重新开始自动隐藏计时。</para>
    /// </summary>
    public void Show()
    {
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = VisibleDuration };
            _timer.Tick += OnTick;
        }

        _timer.Stop();
        IsVisible = true;
        _timer.Start();
    }

    /// <summary>
    /// Hides the confirmation immediately and stops the countdown.
    /// <para>立即隐藏确认提示并停止计时。</para>
    /// </summary>
    public void Hide()
    {
        _timer?.Stop();
        IsVisible = false;
    }

    private void OnTick(object? sender, EventArgs e) => Hide();
}
