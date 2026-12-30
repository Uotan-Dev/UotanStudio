using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using UotanStudio.Pipeline.Projects.Interactions;
using UotanStudio.Services.Interactions;

namespace UotanStudio.Services.Ui.Interactions;

/// <summary>
/// Presents workflow surfaces on the desktop UI thread and closes each surface before any wait completes.
/// <para>在桌面 UI 线程上呈现工作流界面，并在任何等待完成前关闭对应界面。</para>
/// </summary>
public sealed class AvaloniaWorkflowInteractionService : IWorkflowInteractionService
{
    private readonly Func<Window?> _owner;
    private readonly bool _hasOwnerProvider;

    /// <summary>
    /// Initializes the service with an optional owner-window provider.
    /// <para>以可选的所属窗口提供程序初始化该服务。</para>
    /// </summary>
    /// <param name="owner">Resolves the window that owns new surfaces; defaults to the running host window.
    /// <para>解析新界面的所属窗口；默认使用正在运行的宿主窗口。</para></param>
    public AvaloniaWorkflowInteractionService(Func<Window?>? owner = null)
    {
        _owner = owner ?? (() => HostLifetimeProvider.Current?.MainWindow);
        _hasOwnerProvider = owner is not null;
    }

    /// <inheritdoc />
    public bool IsSupported => _hasOwnerProvider || HostLifetimeProvider.Current is not null;

    /// <inheritdoc />
    public async Task<WorkflowPanelEvent> ShowPanelAsync(WorkflowPanelRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidatePanelRequest(request);
        cancellationToken.ThrowIfCancellationRequested();
        var panel = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owner = _owner() ?? throw new NotSupportedException("No display window is available.");
            return new AvaloniaWorkflowPanel(owner, request.Title, cancellationToken);
        });
        try
        {
            return await panel.ShowAsync(request.Rows, request.Timeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await panel.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IWorkflowProgress> OpenProgressAsync(WorkflowProgressRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateProgressRequest(request);
        cancellationToken.ThrowIfCancellationRequested();
        return await Dispatcher.UIThread.InvokeAsync<IWorkflowProgress>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owner = _owner() ?? throw new NotSupportedException("No progress window is available.");
            return new AvaloniaWorkflowProgress(owner, request.Title, request.Message, request.Progress, cancellationToken);
        });
    }

    /// <inheritdoc />
    public async Task<WorkflowDialogResult> ShowDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateDialogRequest(request);
        cancellationToken.ThrowIfCancellationRequested();
        return await Dispatcher.UIThread.InvokeAsync(() => PresentDialogAsync(request, cancellationToken));
    }

    /// <inheritdoc />
    public async Task<bool> ShowAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken)
    {
        WorkflowInteractionLimits.ValidateAlertRequest(request);
        cancellationToken.ThrowIfCancellationRequested();
        return await Dispatcher.UIThread.InvokeAsync(() => PresentAlertAsync(request, cancellationToken));
    }

    private async Task<WorkflowDialogResult> PresentDialogAsync(WorkflowDialogRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = _owner() ?? throw new NotSupportedException("No interaction window is available.");
        var completion = new TaskCompletionSource<WorkflowDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        Window? window = null;
        var content = new StackPanel { Spacing = 12, Margin = new Avalonia.Thickness(20) };
        if (!string.IsNullOrWhiteSpace(request.Title))
        {
            content.Children.Add(new TextBlock
            {
                Text = request.Title,
                FontWeight = FontWeight.SemiBold,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (request.Message.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = request.Message, TextWrapping = TextWrapping.Wrap });
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        window = new Window
        {
            Title = request.Title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            MinWidth = 320,
            MaxWidth = 720,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = content
        };
        foreach (var button in request.Buttons)
        {
            var buttonId = button.Id;
            var control = CreateButton(button.Label, button.Style);
            control.Click += (_, _) =>
            {
                completion.TrySetResult(new WorkflowDialogResult
                {
                    Outcome = WorkflowDialogOutcome.Button,
                    ButtonId = buttonId
                });
                CloseSurface(window);
            };
            buttons.Children.Add(control);
        }
        content.Children.Add(buttons);
        window.Closed += (_, _) => completion.TrySetResult(new WorkflowDialogResult { Outcome = WorkflowDialogOutcome.Closed });
        _ = ModalOverlayProvider.Current.ShowAsync<object>(window, new ModalOverlayOptions { Owner = owner });
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            completion.TrySetCanceled(cancellationToken);
            CloseSurface(window);
        }));
        try
        {
            return await completion.Task;
        }
        finally
        {
            CloseSurface(window);
        }
    }

    private async Task<bool> PresentAlertAsync(WorkflowAlertRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = _owner() ?? throw new NotSupportedException("No alert window is available.");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Window? window = null;
        var content = new StackPanel { Spacing = 12, Margin = new Avalonia.Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = SeverityHeading(request.Severity),
            FontWeight = FontWeight.SemiBold,
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrWhiteSpace(request.Title))
        {
            content.Children.Add(new TextBlock
            {
                Text = request.Title,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
        }
        if (request.Message.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = request.Message, TextWrapping = TextWrapping.Wrap });
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var acknowledge = CreateButton(LanguageService.Instance.GetString("Interaction_Ok"), WorkflowButtonStyle.Primary);
        acknowledge.Click += (_, _) =>
        {
            completion.TrySetResult(true);
            CloseSurface(window);
        };
        actions.Children.Add(acknowledge);
        content.Children.Add(actions);
        window = new Window
        {
            Title = request.Title,
            Width = 440,
            SizeToContent = SizeToContent.Height,
            MinWidth = 320,
            MaxWidth = 700,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Content = content
        };
        window.Closed += (_, _) => completion.TrySetResult(false);
        _ = ModalOverlayProvider.Current.ShowAsync<object>(window, new ModalOverlayOptions { Owner = owner });
        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            completion.TrySetCanceled(cancellationToken);
            CloseSurface(window);
        }));
        try
        {
            return await completion.Task;
        }
        finally
        {
            CloseSurface(window);
        }
    }

    private static string SeverityHeading(WorkflowAlertSeverity severity) => LanguageService.Instance.GetString(severity switch
    {
        WorkflowAlertSeverity.Info => "Interaction_Alert_Info",
        WorkflowAlertSeverity.Warning => "Interaction_Alert_Warning",
        _ => "Interaction_Alert_Error"
    });

    private static Button CreateButton(string label, WorkflowButtonStyle style)
    {
        var button = new Button { Content = label, MinWidth = 88 };
        if (style == WorkflowButtonStyle.Primary)
        {
            button.Classes.Add("accent");
        }
        else if (style == WorkflowButtonStyle.Danger)
        {
            button.Bind(Button.ForegroundProperty, new DynamicResourceExtension("LogErrorBrush"));
        }
        return button;
    }

    private static void CloseSurface(Window? window)
    {
        if (window is null)
        {
            return;
        }
        if (HostLifetimeProvider.Current is { IsDesktop: true } || window.IsVisible)
        {
            if (window.IsVisible)
            {
                window.Close();
            }
            return;
        }
        ModalOverlayProvider.Current.Close(null);
    }
}