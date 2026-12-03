using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Ui;
using UotanStudio.ViewModels.Workspace;

namespace UotanStudio.Views.Workspace;

/// <summary>
/// Exports Super/Payload source configurations from derived sub-projects or from container files.
/// <para>从解包子项目或容器文件导出 Super/Payload 源配置。</para>
/// </summary>
public partial class ProjectExplorerView
{
    private void OnExportSuperConfig(object? sender, RoutedEventArgs e) => _ = ExportConfigAsync("super");

    private void OnExportPayloadConfig(object? sender, RoutedEventArgs e) => _ = ExportConfigAsync("payload");

    private async Task ExportConfigAsync(string kind)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode { IsPlaceholder: false } node
            || GetOwnerWindow() is not { } owner)
        {
            return;
        }

        if (kind == "super" ? !node.CanExportSuperConfig : !node.CanExportPayloadConfig)
        {
            return;
        }

        var language = LanguageService.Instance;
        var title = language.GetString("Explorer_ExportConfigTitle");
        try
        {
            var settings = SourceContainerMetadataService.ReadForExport(node.Path, node.IsDirectory, kind);
            var suggested = node.IsDirectory
                ? $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(node.Path))}-{kind}-config.json"
                : $"{Path.GetFileNameWithoutExtension(node.Path)}-config.json";
            using var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggested,
                DefaultExtension = "json",
                FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }, FilePickerFileTypes.All]
            });
            if (file?.TryGetLocalPath() is not { } destination) return;

            await SourceContainerMetadataService.ExportAsync(node.Path, node.IsDirectory, kind, destination);
            await DialogService.ShowAsync(owner, title,
                string.Format(language.GetString("Explorer_ConfigExported"), destination),
                Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", $"Export {kind} config failed: {ex.Message}");
            await DialogService.ShowAsync(owner, title, UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }
}