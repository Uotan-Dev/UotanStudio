using CommunityToolkit.Mvvm.Input;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    internal Func<Task>? ImportTemplateHandler { get; set; }

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private Task ImportTemplateFromFileAsync() =>
        CanEditGraph && ImportTemplateHandler is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanEditGraph))]
    private Task ExportTemplateToFileAsync() =>
        CanEditGraph && ExportDraftAsync is { } handler ? handler() : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void UndoEdit() => Undo();

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void RedoEdit() => Redo();
}