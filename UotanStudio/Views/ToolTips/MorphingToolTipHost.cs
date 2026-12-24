using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace UotanStudio.Views.ToolTips;

/// <summary>
/// Installs a window-scoped morphing tooltip service on every window opened by the application.
/// <para>为应用打开的每个窗口安装窗口级变形 Tooltip 服务。</para>
/// </summary>
internal static class MorphingToolTipHost
{
    private static readonly AttachedProperty<HostAttachment?> AttachmentProperty =
        AvaloniaProperty.RegisterAttached<Window, HostAttachment?>("MorphingToolTipAttachment", typeof(MorphingToolTipHost));

    private static int _installed;

    /// <summary>
    /// Registers the global window-opened hook once; later calls are ignored.
    /// <para>注册全局窗口打开钩子一次；后续调用会被忽略。</para>
    /// </summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) != 0)
        {
            return;
        }

        Window.WindowOpenedEvent.AddClassHandler<Window>(OnWindowOpened);
    }

    private static void OnWindowOpened(Window window, RoutedEventArgs e)
    {
        if (TryAttach(window))
        {
            return;
        }

        // WindowOpenedEvent fires before the window template is applied; wait for the template so
        // the VisualLayerManager and its overlay layer exist.
        window.TemplateApplied += OnWindowTemplateApplied;
        void OnWindowTemplateApplied(object? sender, TemplateAppliedEventArgs args)
        {
            if (!TryAttach(window))
            {
                return;
            }

            window.TemplateApplied -= OnWindowTemplateApplied;
        }
    }

    private static bool TryAttach(Window window)
    {
        if (window.GetValue(AttachmentProperty) is not null)
        {
            return true;
        }

        var layerManager = window.GetVisualDescendants().OfType<VisualLayerManager>().FirstOrDefault();
        if (layerManager is { EnableOverlayLayer: false })
        {
            layerManager.EnableOverlayLayer = true;
        }

        if (OverlayLayer.GetOverlayLayer(window) is not { } overlayLayer)
        {
            return false;
        }

        var hostPanel = new Panel
        {
            IsHitTestVisible = false,
            Focusable = false,
        };
        overlayLayer.Children.Add(hostPanel);

        var service = new MorphingToolTipService(window, hostPanel);
        window.SetValue(AttachmentProperty, new HostAttachment(overlayLayer, hostPanel, service));
        window.Closed += (_, _) => Detach(window);
        return true;
    }

    private static void Detach(Window window)
    {
        if (window.GetValue(AttachmentProperty) is not { } attachment)
        {
            return;
        }

        window.ClearValue(AttachmentProperty);
        attachment.Dispose();
    }

    private sealed class HostAttachment(OverlayLayer overlayLayer, Panel hostPanel, MorphingToolTipService service) : IDisposable
    {
        public void Dispose()
        {
            service.Dispose();
            overlayLayer.Children.Remove(hostPanel);
        }
    }
}