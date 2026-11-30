using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Dock.Model.Core;
using UotanStudio.ViewModels;
using UotanStudio.ViewModels.Editors;
using Ursa.Controls;

namespace UotanStudio.Services.Ui.Workspace;

/// <summary>
/// Shares explicit document saving and close confirmation.
/// <para>复用文档手动保存与关闭确认。</para>
/// </summary>
internal static class DocumentSaveService
{
    private static readonly SemaphoreSlim SaveGate = new(1, 1);

    internal static bool CanSave(object? document) => document is ISaveableDocument;

    internal static bool IsDirty(object? document) => document is ISaveableDocument { IsDirty: true };

    internal static async Task<bool> SaveAsync(object document, Window? owner = null)
    {
        owner ??= DialogService.GetOwnerWindow();
        await SaveGate.WaitAsync();
        try
        {
            if (document is FileViewModel text)
            {
                if (string.IsNullOrWhiteSpace(text.FilePath))
                {
                    if (owner is null) return false;
                    var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                    {
                        Title = LanguageService.Instance.GetString("Menu_SaveAs"),
                        SuggestedFileName = text.Title
                    });
                    if (file?.TryGetLocalPath() is not { } path) return false;
                    await text.SaveAsAsync(path);
                }
                else await text.SaveAsync();
            }
            else
            {
                var command = (document as ICommandSaveableDocument)?.SaveCommand;
                if (command is null) return false;
                if (command.IsRunning && command.ExecutionTask is { } pending) await pending;
                else if (command.CanExecute(null)) await command.ExecuteAsync(null);
            }

            var error = (document as ISaveableDocument)?.CompileError ?? string.Empty;
            if (!string.IsNullOrEmpty(error) || IsDirty(document))
                throw new IOException(string.IsNullOrEmpty(error)
                    ? LanguageService.Instance.GetString("Dialog_SaveIncomplete") : error);
            return true;
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Editor", $"Save document failed: {ex}");
            if (owner is not null && owner.IsVisible)
                await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Dialog_SaveFailed"), ex.Message, MessageBoxIcon.Error);
            return false;
        }
        finally { SaveGate.Release(); }
    }

    internal static async Task<CloseConfirmOutcome> ConfirmCloseAsync(IDockable document, Window? owner = null)
    {
        if (!IsDirty(document)) return CloseConfirmOutcome.Confirmed;
        owner ??= DialogService.GetOwnerWindow();
        if (owner is null)
        {
            // 没有窗口就没人能回答提示：这不是「用户不关闭」，必须留下可诊断的记录。
            // With no window nobody can answer the prompt: this is not a user decline and must leave a trace.
            LogService.Instance.Write(LogLevel.Error, "Editor",
                $"Cannot confirm closing '{document.Title ?? string.Empty}': no owner window is available.");
            return CloseConfirmOutcome.Unavailable;
        }

        var result = await DialogService.SaveChangesAsync(owner, document.Title ?? string.Empty);
        if (result == MessageBoxResult.Cancel) return CloseConfirmOutcome.Declined;
        if (result == MessageBoxResult.No) return CloseConfirmOutcome.Confirmed;
        return result == MessageBoxResult.Yes && await SaveAsync(document, owner)
            ? CloseConfirmOutcome.Confirmed
            : CloseConfirmOutcome.Declined;
    }

    internal static async Task<CloseConfirmOutcome> ConfirmAllAsync(IEnumerable<IDockable> documents, Window? owner = null)
    {
        foreach (var document in documents.Where(IsDirty).Distinct().ToArray())
        {
            var outcome = await ConfirmCloseAsync(document, owner);
            if (outcome != CloseConfirmOutcome.Confirmed) return outcome;
        }

        return CloseConfirmOutcome.Confirmed;
    }
}