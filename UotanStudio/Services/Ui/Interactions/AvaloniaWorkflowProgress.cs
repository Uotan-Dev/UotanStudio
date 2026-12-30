using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using UotanStudio.Services.Interactions;

namespace UotanStudio.Services.Ui.Interactions;

internal sealed class AvaloniaWorkflowProgress : IWorkflowProgress
{
    private readonly Window _window;
    private readonly TextBlock _message;
    private readonly ProgressBar _progress;
    private readonly CancellationTokenRegistration _registration;
    private bool _closed;

    internal AvaloniaWorkflowProgress(Window owner, string title, string message, double? progress, CancellationToken cancellationToken)
    {
        _message = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 8, IsIndeterminate = progress is null, Value = progress ?? 0 };
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        panel.Children.Add(_message);
        panel.Children.Add(_progress);
        _window = new Window
        {
            Title = title,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            MinHeight = 120,
            MinWidth = 260,
            CanResize = false,
            Content = panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        _window.Closed += (_, _) =>
        {
            _closed = true;
            _registration.Dispose();
        };
        _window.Show(owner);
        _registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(Close));
    }

    public async Task UpdateAsync(string message, double? progress, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.EnsureText(message, "message", WorkflowInteractionLimits.MaxMessageLength);
        if (progress is { } value && (!double.IsFinite(value) || value is < 0 or > 1))
        {
            throw new ArgumentOutOfRangeException(nameof(progress));
        }
        cancellationToken.ThrowIfCancellationRequested();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_closed)
            {
                _message.Text = message;
                _progress.IsIndeterminate = progress is null;
                _progress.Value = progress ?? 0;
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        await Dispatcher.UIThread.InvokeAsync(Close);
        _registration.Dispose();
    }

    private void Close()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        if (_window.IsVisible)
        {
            _window.Close();
        }
    }

    public override string ToString() => "Progress";
}