using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Messages;
using UotanStudio.Pipeline.Projects;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.Services.Ui.Projects;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.Views.Controls;
using UotanStudio.Views.Shell;
using Ursa.Controls;

namespace UotanStudio.Views.Workspace;

/// <summary>
/// Project explorer view, handling directory expansion loading, double-click opening and the
/// right-click open-with menu for file nodes.
/// <para>项目资源管理器视图，处理目录展开加载、文件双击打开与右键打开方式。</para>
/// </summary>
public partial class ProjectExplorerView : UserControl
{
    /// <summary>
    /// Creates the project explorer view, subscribing to tree-item expansion events to trigger lazy directory loading.
    /// <para>创建项目资源管理器视图，订阅树节点的展开事件以触发目录惰性加载。</para>
    /// </summary>
    public ProjectExplorerView()
    {
        InitializeComponent();
        ProjectTree.AddHandler(TreeViewItem.ExpandedEvent, OnItemExpanded);
        ProjectTree.AddHandler(DoubleTappedEvent, OnTreeDoubleTapped, handledEventsToo: true);
        ProjectTree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel);
    }

    private void OnItemExpanded(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Control { DataContext: ExplorerNode node })
        {
            node.EnsureChildrenLoaded();
        }
    }

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Control { DataContext: ExplorerNode node } source
            || node.IsPlaceholder
            || FindDoubleTapExpandTarget(source) is not { } treeViewItem)
        {
            return;
        }

        if (!e.Handled && treeViewItem.ItemCount > 0)
        {
            treeViewItem.SetCurrentValue(TreeViewItem.IsExpandedProperty, !treeViewItem.IsExpanded);
            e.Handled = true;
        }

        if (node.RepackConfigurationPath is { } configurationPath)
        {
            WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(
                configurationPath, EditorOpenMode.Text));
            e.Handled = true;
            return;
        }

        if (node.IsDirectory && node.IsProjectFolder)
        {
            OpenProjectFileForFolder(node);
            return;
        }

        if (!node.IsDirectory)
        {
            if (string.Equals(Path.GetExtension(node.Path), ".uotannode", StringComparison.OrdinalIgnoreCase))
            {
                WeakReferenceMessenger.Default.Send(new OpenNodeProjectRequestMessage(
                    Path.GetFileNameWithoutExtension(node.Path)));
            }
            else
            {
                WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(node.Path));
            }
        }
    }

    /// <summary>
    /// Walks the visual parent chain from a double-tapped element to the owning <see cref="TreeViewItem"/>
    /// header row, returning <see langword="null"/> when the pointer landed on the expand chevron or inside
    /// a child items presenter.
    /// <para>从双击命中的元素沿可视父链查找所属的 <see cref="TreeViewItem"/> 标题行；若落在展开箭头或子项面板内则返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="source">The double-tapped visual element. <para>被双击的可视元素。</para></param>
    /// <returns>The owning <see cref="TreeViewItem"/>, or <see langword="null"/> when the double-tap did not land on an item header.
    /// <para>所属的 <see cref="TreeViewItem"/>；未落在节点标题行上时返回 <see langword="null"/>。</para></returns>
    internal static TreeViewItem? FindDoubleTapExpandTarget(Visual? source)
    {
        for (var current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is ToggleButton or ItemsPresenter)
            {
                return null;
            }

            if (current is TreeViewItem item)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds and opens the project config file when a project folder is double-clicked: a sub-project
    /// directory opens its .uotanfw, the root directory opens its .uotan.
    /// <para>双击项目文件夹时查找并打开其项目配置文件：子项目目录打开 .uotanfw，顶层目录打开 .uotan。</para>
    /// </summary>
    private static void OpenProjectFileForFolder(ExplorerNode node)
    {

        if (Directory.Exists(node.Path))
        {
            foreach (var f in Directory.EnumerateFiles(node.Path, "*.uotanfw"))
            {
                WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(f));
                return;
            }
        }

        foreach (var f in Directory.EnumerateFiles(node.Path, "*.uotan"))
        {
            WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(f));
            return;
        }

        var parentDir = Path.GetDirectoryName(node.Path);
        if (parentDir is not null)
        {
            foreach (var f in Directory.EnumerateFiles(parentDir, "*.uotan"))
            {
                if (File.Exists(f))
                {
                    WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(f));
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Opens the right-clicked picture in the image viewer with an explicit mode, so the request bypasses
    /// automatic detection without changing the default route used by double-click.
    /// <para>以显式方式在图片查看器中打开被右键的图片；该请求不经过自动识别，也不改变双击使用的默认路由。</para>
    /// </summary>
    private void OnViewImage(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is ExplorerNode { IsDirectory: false, IsPlaceholder: false } node)
        {
            WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(node.Path, EditorOpenMode.Image));
        }
    }

    /// <summary>
    /// Opens the right-clicked logo/splash partition in the logo workbench with an explicit mode,
    /// leaving the double-click auto-detection chain unchanged.
    /// <para>以显式方式在 Logo 工作台中打开被右键的 Logo/splash 分区，不改变双击使用的自动识别链路。</para>
    /// </summary>
    private void OnViewLogoPartition(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is ExplorerNode { IsDirectory: false, IsPlaceholder: false } node)
        {
            WeakReferenceMessenger.Default.Send(
                new OpenDocumentRequestMessage(node.Path, EditorOpenMode.LogoPartition));
        }
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(ProjectTree).Properties.PointerUpdateKind != PointerUpdateKind.RightButtonPressed ||
            e.Source is not Control { DataContext: ExplorerNode node } source)
        {
            return;
        }

        ProjectTree.SelectedItem = node;
        if (FindOwningContextMenu(source) is not { } menu)
        {
            return;
        }

        menu.DataContext = node;
        FindOpenAsMenuItem(menu)?.RefreshFor(node);
    }

    /// <summary>
    /// Walks the visual parent chain for the nearest context menu owner. The right-click lands on the row's
    /// icon or text, whose own ContextMenu is null, so the menu attached to the TreeViewItem has to be found.
    /// <para>沿可视父链查找最近的右键菜单所有者。右键落在行内图标或文字上，这些控件自身的 ContextMenu 为空，
    /// 因此必须上溯到 TreeViewItem 上挂载的菜单。</para>
    /// </summary>
    /// <param name="source">The right-clicked element. <para>被右键的元素。</para></param>
    /// <returns>The owning context menu, or null when the source is not inside a menu owner. <para>所属右键菜单；元素不在菜单所有者内时为 null。</para></returns>
    internal static ContextMenu? FindOwningContextMenu(Visual? source)
    {
        for (var current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is Control { ContextMenu: { } menu })
            {
                return menu;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the explorer's open-as entry inside a context menu.
    /// <para>在右键菜单中查找资源管理器的「打开方式」入口。</para>
    /// </summary>
    /// <param name="menu">The context menu to search. <para>待搜索的右键菜单。</para></param>
    /// <returns>The open-as entry, or null when the menu carries none. <para>「打开方式」入口；菜单不含它时为 null。</para></returns>
    internal static OpenAsMenuItem? FindOpenAsMenuItem(ContextMenu? menu)
        => menu?.Items.OfType<OpenAsMenuItem>().FirstOrDefault();

    /// <summary>
    /// Sparse conversion: converts between raw and sparse images in either direction; the source file type
    /// decides the direction, so the two former entries are merged into one.
    /// <para>稀疏转换：原始镜像与稀疏镜像之间的双向转换（需求上两项合一，方向由源文件类型决定）。</para>
    /// </summary>
    private void OnConvertSparse(object? sender, RoutedEventArgs e)
        => _ = ConvertSelectedImageAsync(ImageViewModel.ConvertSparse);

    private void OnConvertImgToDat(object? sender, RoutedEventArgs e)
        => _ = ConvertSelectedImageAsync(ImageViewModel.ConvertImgToDat);

    private void OnConvertImgToBr(object? sender, RoutedEventArgs e)
        => _ = ConvertSelectedImageAsync(ImageViewModel.ConvertImgToBr);

    /// <summary>
    /// Shows a confirmation dialog with the operation and expected output files, then runs the conversion
    /// whose progress is reported to the image manager panel.
    /// <para>弹出确认对话框展示操作内容与预期输出文件，确认后执行格式转换并把进度上报到镜像管理面板。</para>
    /// </summary>
    /// <param name="direction">Conversion direction key (see <see cref="ImageViewModel"/>). <para>转换方向键（见 <see cref="ImageViewModel"/>）。</para></param>
    private async Task ConvertSelectedImageAsync(string direction)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode { IsDirectory: false, IsPlaceholder: false } node
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var language = LanguageService.Instance;
        try
        {
            var preview = ImageViewModel.Instance.GetFormatConversionPreview(node.Path, direction);
            var message = string.Format(language.GetString("Image_ConvertConfirm"),
                preview.Operation, string.Join("\n", preview.OutputPaths));
            if (!await DialogService.ConfirmAsync(owner, language.GetString("Image_ConvertTitle"), message))
            {
                return;
            }

            await ImageViewModel.Instance.RunExplorerFormatConversionAsync(node.Path, direction);
            await DialogService.ShowAsync(owner, language.GetString("Image_ConvertTitle"),
                ImageViewModel.Instance.StatusText, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", ex.Message);
            await DialogService.ShowAsync(owner, language.GetString("Image_ConvertTitle"), UserError.Describe(ex),
                MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Opens the checksum window: reuses the existing instance, otherwise creates one owned by the main window.
    /// <para>打开校验窗口：复用已打开的实例，否则新建并作为主窗口的附属窗口显示。</para>
    /// </summary>
    private void OnChecksum(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode { IsDirectory: false, IsPlaceholder: false } node)
        {
            return;
        }

        UiWindowService.Shared.ShowChecksumWindow(node.Path);
    }

    /// <summary>
    /// Opens the boot patch window with the selected image file loaded as the boot image.
    /// <para>打开修补 Boot 窗口，并将所选镜像文件载入为 Boot 镜像。</para>
    /// </summary>
    private async void OnBootPatch(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode { IsDirectory: false, IsPlaceholder: false } node
            || GetOwnerWindow() is not { } owner)
        {
            return;
        }

        var window = new BootPatchWindow(node.Path);
        await window.ShowDialog(owner);
    }

    /// <summary>
    /// Opens the AVB tool window switched to the disable-AVB tab with the selected image file.
    /// <para>打开 AVB 工具窗口，切换到禁用 AVB 标签页并载入所选镜像文件。</para>
    /// </summary>
    private async void OnDisableAvb(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode { IsDirectory: false, IsPlaceholder: false } node
            || GetOwnerWindow() is not { } owner)
        {
            return;
        }

        var window = new AvbToolWindow(node.Path);
        await window.ShowDialog(owner);
    }

    private void OnNewEmptySubProject(object? sender, RoutedEventArgs e)
    {

        WeakReferenceMessenger.Default.Send(new AddSubProjectRequestMessage());
    }

    private void OnImportExistingSubProject(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is ExplorerNode node && node.IsDirectory)
        {
            _ = ProjectOperationsService.Instance.ImportSubProjectAsync(node.Path);
        }
    }

    private Window? GetOwnerWindow() =>
        TopLevel.GetTopLevel(this) as Window ??
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    private async void OnCopyFullPath(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(node.Path);
            await clipboard.FlushAsync();
        }
    }

    private void OnOpenInFileExplorer(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        try
        {
            var target = node.IsDirectory ? node.Path : Path.GetDirectoryName(node.Path);
            Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true });
        }
        catch (Exception ex) { LogService.Instance.Write(LogLevel.Error, "Explorer", $"Open in explorer failed: {ex.Message}"); }
    }

    /// <summary>
    /// Opens the selected file or folder in the multi-column file browser (the former compare document): it loads as a file column
    /// without starting a comparison.
    /// <para>在多列文件浏览器（原对比文档）中打开选中的文件或目录：作为文件列载入，不自动开始对比。</para>
    /// </summary>
    private void OnOpenInMultiColumnBrowser(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder)
        {
            return;
        }

        WeakReferenceMessenger.Default.Send(new OpenCompareRequestMessage { Path = node.Path });
    }

    /// <summary>
    /// Opens the selected file or folder in a new multi-column file browser tab.
    /// <para>在新的多列文件浏览器标签页中打开选中的文件或目录。</para>
    /// </summary>
    private void OnOpenInNewMultiColumnBrowser(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder)
        {
            return;
        }

        WeakReferenceMessenger.Default.Send(new OpenCompareRequestMessage { Path = node.Path, OpenInNewTab = true });
    }

    private void OnOpenInTerminal(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder) return;
        try { Process.Start(new ProcessStartInfo { FileName = "wt.exe", Arguments = $"-d \"{node.Path}\"", UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = $"/k cd /d \"{node.Path}\"", UseShellExecute = true }); }
            catch (Exception ex) { LogService.Instance.Write(LogLevel.Error, "Explorer", $"Open terminal failed: {ex.Message}"); }
        }
    }

    private void OnExportSuperConfig(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder)
        {
            return;
        }
    }

    private void OnExportPayloadConfig(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder)
        {
            return;
        }
    }

    private async void OnRename(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        var owner = GetOwnerWindow(); if (owner is null) return;
        var oldName = node.IsDirectory ? Path.GetFileName(Path.TrimEndingDirectorySeparator(node.Path)) : Path.GetFileName(node.Path);
        var newName = await DialogService.InputAsync(owner, LanguageService.Instance.GetString("Dialog_Rename"), oldName);
        if (string.IsNullOrWhiteSpace(newName) || newName == oldName) return;
        var newPath = Path.Combine(Path.GetDirectoryName(node.Path) ?? "", newName);
        try { if (node.IsDirectory) Directory.Move(node.Path, newPath); else File.Move(node.Path, newPath); }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", $"Rename failed: {ex.Message}");
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Dialog_RenameFailed"), UserError.Describe(ex), MessageBoxIcon.Error);
        }
    }

    private void OnCut(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        ExplorerClipboard.Paths.Clear(); ExplorerClipboard.Paths.Add(node.Path); ExplorerClipboard.IsCutMode = true;
    }

    private void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        ExplorerClipboard.Paths.Clear(); ExplorerClipboard.Paths.Add(node.Path); ExplorerClipboard.IsCutMode = false;
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        var owner = GetOwnerWindow(); if (owner is null) return;
        _ = DeleteAsync(node, owner);
    }

    private async Task DeleteAsync(ExplorerNode node, Window owner)
    {
        var name = node.IsDirectory ? Path.GetFileName(Path.TrimEndingDirectorySeparator(node.Path)) : Path.GetFileName(node.Path);
        if (!await DialogService.ConfirmAsync(owner, LanguageService.Instance.GetString("Dialog_ConfirmDelete"),
                string.Format(LanguageService.Instance.GetString("Dialog_ConfirmDeleteMessage"), name),
                LanguageService.Instance.GetString("Menu_Delete"))) return;
        try
        {

            var subProject = FindSubProject(node);
            if (subProject is not null)
            {
                await ProjectOperationsService.Instance.RemoveSubProjectAsync(subProject.Name);
            }
            if (node.IsDirectory) Directory.Delete(node.Path, true); else File.Delete(node.Path);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", $"Delete failed: {ex.Message}");
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Dialog_DeleteFailed"), UserError.Describe(ex), MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Returns the sub-project context when the node is a registered sub-project root of the open
    /// solution; otherwise <c>null</c>.
    /// <para>若节点是当前解决方案注册的子项目根目录，返回其上下文；否则返回 <c>null</c>。</para>
    /// </summary>
    private static SubProjectContext? FindSubProject(ExplorerNode node)
    {
        if (!node.IsDirectory) return null;
        var context = ProjectContextService.Instance;
        if (!context.IsProjectOpen) return null;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return context.SubProjects.FirstOrDefault(sp => string.Equals(
            Path.TrimEndingDirectorySeparator(sp.RootPath),
            Path.TrimEndingDirectorySeparator(node.Path), comparison));
    }

    private async void OnNewFile(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder) return;
        var owner = GetOwnerWindow(); if (owner is null) return;
        if (await ExplorerItemCreationService.CreateAsync(owner, node.Path, isDirectory: false) is not null)
            node.RefreshChildren();
    }

    private async void OnImportExistingFile(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder)
        {
            return;
        }

        var owner = GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var title = LanguageService.Instance.GetString("Explorer_ImportExistingFile");
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });
            var source = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(source))
            {
                return;
            }

            await ExplorerFileOperations.TransferAsync(source, node.Path, move: false);
            node.RefreshChildren();
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", $"Import existing file failed: {ex.Message}");
            await DialogService.ShowAsync(owner, title, UserError.Describe(ex), MessageBoxIcon.Error);
        }
    }

    private async void OnNewFolder(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || !node.IsDirectory || node.IsPlaceholder) return;
        var owner = GetOwnerWindow(); if (owner is null) return;
        if (await ExplorerItemCreationService.CreateAsync(owner, node.Path, isDirectory: true) is not null)
            node.RefreshChildren();
    }

    private async void OnPaste(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsPlaceholder) return;
        var owner = GetOwnerWindow();
        if (owner is null) return;
        var destination = node.IsDirectory ? node.Path : Path.GetDirectoryName(node.Path);
        if (destination is null) return;
        var sources = ExplorerClipboard.Paths.ToArray();
        var move = ExplorerClipboard.IsCutMode;
        try
        {
            foreach (var source in sources)
            {
                await Task.Run(() => ExplorerFileOperations.Transfer(source, destination, move));
                if (move && ExplorerClipboard.IsCutMode) ExplorerClipboard.Paths.Remove(source);
            }
            if (node.IsDirectory) node.RefreshChildren();
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Explorer", ex.Message);
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Menu_Paste"), UserError.Describe(ex), MessageBoxIcon.Error);
        }
    }

    private async void OnUnpack(object? sender, RoutedEventArgs e)
    {
        if (ProjectTree.SelectedItem is not ExplorerNode node || node.IsDirectory || node.IsPlaceholder) return;
        await ImageViewModel.Instance.RunExplorerOperationAsync(node.Path, false);
    }

}

internal static class ExplorerClipboard
{
    public static List<string> Paths { get; } = new();
    public static bool IsCutMode { get; set; }
}