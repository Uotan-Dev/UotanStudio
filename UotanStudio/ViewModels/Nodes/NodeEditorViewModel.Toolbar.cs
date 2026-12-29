using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    internal Func<Task>? ImportTemplateHandler { get; set; }
    internal Func<Task>? ExportCompositeHandler { get; set; }
    internal Func<Task>? EncapsulateHandler { get; set; }

    /// <summary>
    /// Whether the current selection can be encapsulated into a composite node.
    /// <para>当前选择是否可封装为组合节点。</para>
    /// </summary>
    public bool CanEncapsulateSelection => CanEditGraph && HasSelectedNodes;

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private Task ImportTemplateFromFileAsync() =>
        CanEditGraph && ImportTemplateHandler is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private Task ExportTemplateToFileAsync() =>
        CanEditGraph && ExportDraftAsync is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private Task ExportCompositeToFileAsync() =>
        CanEditGraph && ExportCompositeHandler is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanEncapsulateSelection))]
    private Task EncapsulateSelectionDialogAsync() =>
        CanEncapsulateSelection && EncapsulateHandler is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private void ExpandComposite()
    {
        if (!CanEditGraph)
        {
            return;
        }
        try
        {
            ExpandSelectedComposite();
        }
        catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            ExecutionStatus = LanguageService.Instance.GetString("Node_OperationFailed", ex.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCollapseExpandedComposite))]
    private void CollapseComposite() => CollapseExpandedComposite();

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void UndoEdit() => Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void RedoEdit() => Redo();
}