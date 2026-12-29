using Avalonia.Controls;
using Avalonia.Interactivity;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Ui;
using UotanStudio.ViewModels.Nodes;
using UotanStudio.Views.Shell;

namespace UotanStudio.Views.Nodes;

public partial class NodeEditorView
{
    private void OnEncapsulateClick(object? sender, RoutedEventArgs e) => _ = EncapsulateAsync();

    private async Task EncapsulateAsync()
    {
        if (DataContext is not NodeEditorViewModel vm || vm.IsExecuting || vm.SelectedNodes.Count == 0
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        try
        {
            var preview = new CompositeInterfaceWindow(vm.AnalyzeSelection());
            if (await ModalOverlayProvider.Current.ShowAsync<bool>(
                    preview, new ModalOverlayOptions { Owner = owner }))
            {
                vm.EncapsulateSelection(preview.CompositeName, preview.GetBoundary());
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            vm.ExecutionStatus = LanguageService.Instance.GetString("Node_OperationFailed", ex.Message);
        }
    }

    private Task ExportCompositeAsync() => ExportPackageAsync(VisualPluginKind.CompositeNode);

    private void OnExpandCompositeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NodeEditorViewModel vm)
        {
            try
            {
                vm.ExpandSelectedComposite();
            }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
            {
                vm.ExecutionStatus = LanguageService.Instance.GetString("Node_OperationFailed", ex.Message);
            }
        }
    }

    private void OnCollapseCompositeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is NodeEditorViewModel vm)
        {
            vm.CollapseExpandedComposite();
        }
    }

}