using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;
using UotanStudio.Views.Controls;

namespace UotanStudio.Services.Ui.Interactions;

internal sealed class AvaloniaWorkflowPanel : IAsyncDisposable
{
    private readonly Window _window;
    private readonly StackPanel _rows;
    private readonly WorkflowPanelChannel _channel = new();
    private readonly CancellationTokenRegistration _registration;
    private bool _closed;

    internal AvaloniaWorkflowPanel(Window owner, string title, CancellationToken cancellationToken)
    {
        _rows = new StackPanel { Spacing = 10 };
        var scroll = new ScrollViewer
        {
            Classes = { "smooth-scroll" },
            Content = _rows,
            Padding = new Thickness(16),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _window = new Window
        {
            Title = title,
            Width = 460,
            Height = 340,
            MinWidth = 320,
            MinHeight = 200,
            Content = scroll,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false
        };
        _window.Closed += (_, _) =>
        {
            _closed = true;
            _channel.Close();
            _registration.Dispose();
        };
        _window.Show(owner);
        _registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(Close));
    }

    internal async Task<WorkflowPanelEvent> ShowAsync(IReadOnlyList<WorkflowPanelUpdate> rows, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_closed)
            {
                throw new InvalidOperationException("The display panel is closed.");
            }
            foreach (var update in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _rows.Children.Add(CreateRow(update));
            }
        });
        return await _channel.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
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
        _channel.Close();
        if (_window.IsVisible)
        {
            _window.Close();
        }
    }

    private Control CreateRow(WorkflowPanelUpdate update)
    {
        switch (update)
        {
            case WorkflowPanelTextUpdate text:
                var textRow = new ResponsiveFormRow { MinLabelWidth = 0, MaxLabelWidth = 180, ColumnSpacing = 8, RowSpacing = 2 };
                textRow.Children.Add(CreateLabel(text.Label));
                textRow.Children.Add(new TextBlock { Text = text.Text, TextWrapping = TextWrapping.Wrap });
                return textRow;
            case WorkflowPanelProgressUpdate progress:
                var stack = new StackPanel { Spacing = 4 };
                stack.Children.Add(CreateLabel(progress.Label));
                stack.Children.Add(new TextBlock { Text = progress.Message, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
                stack.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 1,
                    Height = 8,
                    IsIndeterminate = progress.Progress is null,
                    Value = progress.Progress ?? 0
                });
                return stack;
            case WorkflowPanelButtonUpdate button:
                var buttonId = button.RowId;
                var control = new Button { HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 88 };
                control.Click += (_, _) => _channel.PublishButton(buttonId);
                control.Content = button.Label;
                control.IsEnabled = button.Enabled;
                if (button.Style == WorkflowButtonStyle.Primary)
                {
                    control.Classes.Add("accent");
                }
                else if (button.Style == WorkflowButtonStyle.Danger)
                {
                    control.Classes.Add("danger");
                }
                return control;
            case WorkflowPanelDividerUpdate:
                return new Separator();
            default:
                throw new InvalidDataException("Unknown panel update.");
        }
    }

    private static TextBlock CreateLabel(string text) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Opacity = 0.8,
        IsVisible = text.Length > 0
    };

    public override string ToString() => "Display panel";
}