using Avalonia;
using Avalonia.Controls;
using UotanStudio.ViewModels.Workspace;

namespace UotanStudio.Views.Workspace;

public partial class PatchToolView : UserControl
{
    public PatchToolView()
    {
        InitializeComponent();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        (DataContext as PluginToolViewModel)?.Refresh();
    }
}