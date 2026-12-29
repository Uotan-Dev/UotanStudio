using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using UotanStudio.Paths;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.ViewModels.Editors.MultiColumnBrowser;



namespace UotanStudio.Views.Editors.MultiColumnBrowser;



public partial class MultiColumnBrowserView

{




    private PointerPressedEventArgs? _dragTrigger;

    private CompareRowViewModel? _dragRow;

    private ListBox? _dragList;

    private Point _dragOrigin;








    private string? _draggingPath;




    private CompareColumnViewModel? _dragSourceColumn;




    private CompareRowViewModel? _contextRow;

    private CompareColumnViewModel? _contextColumn;



    /// <summary>Records a file or directory row as a drag candidate, excluding text rows. <para>记录拖拽候选：只有文件/文件夹行（非文本编辑行）可以拖出。</para></summary>

    private void OnPreviewPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        ClearDragCandidate();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || FindRowControl(e.Source as Visual) is not { } hit
            || FindListFor(hit.Control) is not { } list)
        {
            return;
        }

        var (source, row) = hit;
        var index = IndexOfRow(list, row);
        if (index < 0)
        {
            return;
        }

        if (list.Selection is { } selection)
        {
            selection.Clear();
            selection.Select(index);
        }

        var column = FindColumnFor(source);
        if (column is not null)
        {
            column.SelectedIndex = index;
        }

        if (DataContext is MultiColumnBrowserViewModel vm && column is { IsCompareSide: true })
        {
            vm.SelectedIndex = index;
        }

        if (e.ClickCount >= 2 && (e.ClickCount & 1) == 0)
        {
            e.Handled = true;
            ActivateRow(row, list);
            return;
        }

        if (e.ClickCount > 1 || source is TextBox || row.TreeNode is null)
        {
            return;
        }

        _dragTrigger = e;
        _dragRow = row;
        _dragList = list;
        _dragOrigin = e.GetPosition(this);
        _dragSourceColumn = column;
    }

    /// <summary>
    /// Walks up from a hit visual to find the enclosing row control and its <see cref="CompareRowViewModel"/>.
    /// <para>从命中的可视元素向上查找承载 <see cref="CompareRowViewModel"/> 的行控件。</para>
    /// </summary>
    private static (Control Control, CompareRowViewModel Row)? FindRowControl(Visual? visual)
    {
        if (visual is null)
        {
            return null;
        }

        foreach (var ancestor in visual.GetSelfAndVisualAncestors())
        {
            if (ancestor is Control { DataContext: CompareRowViewModel row } control)
            {
                return (control, row);
            }

            if (ancestor is ListBox)
            {
                break;
            }
        }

        return null;
    }



    /// <summary>
    /// Starts a drag once the pointer moved past the threshold: the row's full path becomes the drag payload (text format),
    /// and dropping it on another folder row copies it into that folder.
    /// <para>移动超过阈值时开始拖拽：把该行的完整路径放进拖拽数据（文本格式），
    /// 落到另一个文件夹行上即复制进该目录。</para>
    /// </summary>

    private async void OnPreviewPointerMoved(object? sender, PointerEventArgs e)

    {



        var trigger = _dragTrigger;

        var row = _dragRow;

        var list = _dragList;

        if (trigger is null || row is null || list is null)

        {

            return;

        }



        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)

        {

            ClearDragCandidate();

            return;

        }



        var position = e.GetPosition(this);

        if (Math.Abs(position.X - _dragOrigin.X) < DragThreshold

            && Math.Abs(position.Y - _dragOrigin.Y) < DragThreshold)

        {

            return;

        }



        ClearDragCandidate();

        if (ResolveRowPath(row, list) is not { } path)

        {

            return;

        }



        var transfer = new DataTransfer();

        transfer.Add(DataTransferItem.CreateText(path));

        _draggingPath = path;

        await DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Copy);

    }







    /// <summary>Gets the index of a row in the document list. <para>取行在列表中的索引（列表的 ItemsSource 就是文档的行列表）。</para></summary>

    private static int IndexOfRow(ListBox list, CompareRowViewModel row)

    {

        if (list.ItemsSource is not IReadOnlyList<CompareRowViewModel> rows)

        {

            return -1;

        }



        for (var index = 0; index < rows.Count; index++)

        {

            if (ReferenceEquals(rows[index], row))

            {

                return index;

            }

        }



        return -1;

    }



    /// <summary>Clears the current drag candidate. <para>清空当前拖拽候选。</para></summary>

    private void ClearDragCandidate()

    {

        _dragTrigger = null;

        _dragRow = null;

        _dragList = null;

    }



    /// <summary>Clears the drag candidate on pointer release. <para>松开鼠标时清空拖拽候选。</para></summary>

    private void OnPreviewPointerReleased(object? sender, PointerReleasedEventArgs e)

    {

        ClearDragCandidate();

    }



    /// <summary>Resolves the absolute tree path from the browsing row or the comparison root and relative path.
    /// <para>解析树行对应的绝对路径（浏览行自带路径，对比行用所在侧的根目录加相对路径）。</para></summary>

    private string? ResolveRowPath(CompareRowViewModel row, ListBox list)

    {

        if (row.TreeNode is not { } node)

        {

            return null;

        }



        if (node.FullPath.Length > 0)

        {

            return node.FullPath;

        }



        if (DataContext is not MultiColumnBrowserViewModel vm || FindColumnFor(list) is not { } column)

        {

            return null;

        }



        var root = column.Side == CompareColumnSide.Right && vm.IsComparing ? vm.RightPath : column.Path;

        return root.Length == 0

            ? null

            : Path.Combine(root, node.RelativePath.Replace('/', Path.DirectorySeparatorChar));

    }



    /// <summary>
    /// Text comparison: copies the selected rows' text to the same rows on the other side (the right template passes
    /// Tag=Right).
    /// <para>文本对比：把选中行的文本复制到同一行的另一侧（右侧模板传入 Tag=Right）。</para>
    /// </summary>

    private void OnCopyTextToOtherSide(object? sender, RoutedEventArgs e)

    {

        if (DataContext is MultiColumnBrowserViewModel vm)

        {

            vm.CopySelectedTextRows(fromLeftToRight: !ContextIsRightSide(sender));

        }

    }



    /// <summary>Copies the directory comparison entry to the other side. <para>目录对比：把该行条目复制到另一边。</para></summary>

    private async void OnCopyToOtherSide(object? sender, RoutedEventArgs e)

        => await TransferComparedEntryAsync(sender, move: false);



    /// <summary>Moves the directory comparison entry to the other side. <para>目录对比：把该行条目移动到另一边。</para></summary>

    private async void OnMoveToOtherSide(object? sender, RoutedEventArgs e)

        => await TransferComparedEntryAsync(sender, move: true);



    /// <summary>
    /// Browsing: copies or moves the row's entry into the neighbouring column's folder (the tag gives the direction).
    /// <para>浏览状态：把该行条目复制/移动到相邻列的目录（Tag 给出方向）。</para>
    /// </summary>

    private async void OnCopyToNeighbourColumn(object? sender, RoutedEventArgs e)

        => await TransferToNeighbourAsync(sender, move: false);



    /// <summary>Moves the entry into the adjacent browsing column’s directory. <para>浏览状态：把该行条目移动到相邻列的目录。</para></summary>

    private async void OnMoveToNeighbourColumn(object? sender, RoutedEventArgs e)

        => await TransferToNeighbourAsync(sender, move: true);



    /// <summary>Confirms deletion, removes the entry recursively and refreshes the view. <para>删除该行条目（目录递归删除），确认后执行并刷新视图。</para></summary>

    private async void OnDeleteEntry(object? sender, RoutedEventArgs e)

    {

        var (path, isDirectory, column) = ResolveEntry(sender);

        if (path is null)

        {

            return;

        }



        var owner = DialogService.GetOwnerWindow();

        if (owner is null)

        {

            return;

        }



        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

        if (!await DialogService.ConfirmAsync(owner,

                LanguageService.Instance.GetString("Dialog_ConfirmDelete"),

                string.Format(LanguageService.Instance.GetString("Dialog_ConfirmDeleteMessage"), name),

                LanguageService.Instance.GetString("Menu_Delete")))

        {

            return;

        }



        if (column is { IsDeviceColumn: true, DeviceTarget: { } device })

        {

            try

            {

                await column.DeleteDeviceEntryAsync(device, path, isDirectory);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        if (column is { IsRemoteColumn: true })

        {

            try

            {

                await column.DeleteRemoteEntryAsync(path, isDirectory);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        try

        {

            if (isDirectory)

            {

                Directory.Delete(path, recursive: true);

            }

            else

            {

                File.Delete(path);

            }



            await ReloadAfterEntryChangeAsync(column);

        }

        catch (Exception ex)

        {

            ReportOperationFailure(ex);

        }

    }



    /// <summary>Renames the entry and refreshes the view on success. <para>重命名该行条目（文件或目录），成功后刷新视图。</para></summary>

    private async void OnRenameEntry(object? sender, RoutedEventArgs e)

    {

        var (path, isDirectory, column) = ResolveEntry(sender);

        if (path is null)

        {

            return;

        }



        var owner = DialogService.GetOwnerWindow();

        if (owner is null)

        {

            return;

        }



        var oldName = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

        var newName = await DialogService.InputAsync(owner, LanguageService.Instance.GetString("Dialog_Rename"), oldName);

        if (string.IsNullOrWhiteSpace(newName) || newName == oldName

            || newName.AsSpan().ContainsAny(PathSearchValues.InvalidFileName))

        {

            return;

        }



        if (column is { IsDeviceColumn: true, DeviceTarget: { } device })

        {

            try

            {

                await column.RenameDeviceEntryAsync(device, path, newName);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        if (column is { IsRemoteColumn: true })

        {

            try

            {

                await column.RenameRemoteEntryAsync(path, newName);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        var target = Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, newName);

        try

        {

            if (isDirectory)

            {

                Directory.Move(path, target);

            }

            else

            {

                File.Move(path, target);

            }



            await ReloadAfterEntryChangeAsync(column);

        }

        catch (Exception ex)

        {

            ReportOperationFailure(ex);

        }

    }



    /// <summary>Creates a folder in the selected directory or the file’s parent and refreshes the view on success.
    /// <para>在该行所在目录（目录行则为它本身）新建文件夹，成功后刷新视图。</para></summary>

    private async void OnCreateFolder(object? sender, RoutedEventArgs e)

    {

        var (path, isDirectory, column) = ResolveEntry(sender);

        if (path is null)

        {

            return;

        }



        var owner = DialogService.GetOwnerWindow();

        if (owner is null)

        {

            return;

        }



        var directory = isDirectory ? path : Path.GetDirectoryName(path);

        if (string.IsNullOrEmpty(directory))

        {

            return;

        }



        if (column is { IsDeviceColumn: true, DeviceTarget: { } device })

        {

            var folderName = await DialogService.InputAsync(owner, LanguageService.Instance.GetString("Explorer_NewFolder"), string.Empty);

            if (string.IsNullOrWhiteSpace(folderName))

            {

                return;

            }



            try

            {

                await column.CreateDeviceDirectoryAsync(device, path, isDirectory, folderName);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        if (column is { IsRemoteColumn: true })

        {

            var folderName = await DialogService.InputAsync(owner, LanguageService.Instance.GetString("Explorer_NewFolder"), string.Empty);

            if (string.IsNullOrWhiteSpace(folderName))

            {

                return;

            }



            try

            {

                await column.CreateRemoteDirectoryAsync(path, isDirectory, folderName);

                await ReloadAfterEntryChangeAsync(column);

            }

            catch (Exception ex)

            {

                ReportOperationFailure(ex);

            }



            return;

        }



        if (await ExplorerItemCreationService.CreateAsync(owner, directory, isDirectory: true) is not null)

        {

            await ReloadAfterEntryChangeAsync(column);

        }

    }



    /// <summary>Copies the full entry path to the clipboard. <para>复制该行条目的完整路径到剪贴板。</para></summary>

    private async void OnCopyEntryPath(object? sender, RoutedEventArgs e)

    {

        var (path, _, _) = ResolveEntry(sender);

        if (path is null)

        {

            return;

        }



        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;

        if (clipboard is not null)

        {

            await clipboard.SetTextAsync(path);

        }

    }



    /// <summary>Locates the entry in the system file manager. <para>在系统文件资源管理器中定位该行条目。</para></summary>
    /// <summary>
    /// "Enter this folder" while browsing: re-roots the column at the chosen directory (the path box follows).
    /// <para>浏览状态下「进入此文件夹」：把该列重新根到双击的目录（路径框同步为新路径）。</para>
    /// </summary>

    private async void OnEnterFolder(object? sender, RoutedEventArgs e)

    {

        if (_contextRow?.TreeNode is not { IsDirectory: true } node || _contextColumn is not { } column)

        {

            return;

        }



        await column.EnterDirectoryAsync(node);

    }



    private void OnOpenEntryInExplorer(object? sender, RoutedEventArgs e)

    {

        var (path, _, _) = ResolveEntry(sender);

        if (path is null)

        {

            return;

        }



        try

        {

            if (OperatingSystem.IsWindows() && File.Exists(path))

            {

                Process.Start(new ProcessStartInfo

                {

                    FileName = "explorer.exe",

                    Arguments = $"/select,\"{path}\"",

                    UseShellExecute = true

                });

                return;

            }



            var directory = Directory.Exists(path) ? path : Path.GetDirectoryName(path);

            if (directory is not null)

            {

                Process.Start(new ProcessStartInfo { FileName = directory, UseShellExecute = true });

            }

        }

        catch (Exception ex)

        {

            LogService.Instance.Write(LogLevel.Error, "Compare", ex.Message);

        }

    }



    /// <summary>Copies or moves an entry to the same relative path on the other side. <para>目录对比中把某侧条目复制/移动到另一侧（同一相对路径）。</para></summary>

    private async Task TransferComparedEntryAsync(object? sender, bool move)

    {

        var (path, _, column) = ResolveEntry(sender);

        if (DataContext is not MultiColumnBrowserViewModel vm || path is null)

        {

            return;

        }



        var sourceIsLeft = !ContextIsRightSide(sender);

        var targetColumn = sourceIsLeft

            ? vm.Columns.FirstOrDefault(candidate => candidate.Side == CompareColumnSide.Right)

            : vm.Columns.FirstOrDefault(candidate => candidate.Side == CompareColumnSide.Left);

        var target = targetColumn?.Path;

        if (string.IsNullOrEmpty(target) || !Directory.Exists(target))

        {

            vm.ReportError(LanguageService.Instance.GetString("Compare_NoNeighbourFolder"));

            return;

        }



        await TransferAsync(vm, column ?? _contextColumn, path, target, move);

    }



    /// <summary>Copies or moves an entry into the adjacent browsing column’s directory. <para>浏览状态中把条目复制/移动到相邻列的目录。</para></summary>

    private async Task TransferToNeighbourAsync(object? sender, bool move)
    {
        var (path, _, column) = ResolveEntry(sender);
        if (DataContext is not MultiColumnBrowserViewModel vm || path is null || column is null)
        {
            return;
        }

        var index = vm.Columns.IndexOf(column);
        var neighbourIndex = index + (ContextIsRightSide(sender) ? 1 : -1);
        var targetColumn = neighbourIndex >= 0 && neighbourIndex < vm.Columns.Count
            ? vm.Columns[neighbourIndex]
            : null;
        var target = targetColumn?.Path ?? string.Empty;

        if (targetColumn is { IsDeviceColumn: true } or { IsRemoteColumn: true })
        {
            if (move)
            {
                vm.ReportError(LanguageService.Instance.GetString("Compare_NoNeighbourFolder"));
                return;
            }

            await TransferToNonLocalColumnAsync(vm, column, targetColumn, [path], droppedDirectoryRow: null);
            return;
        }

        if (column is { IsDeviceColumn: true, DeviceTarget: { } srcDev } && Directory.Exists(target))
        {
            if (move)
            {
                vm.ReportError(LanguageService.Instance.GetString("Compare_NoNeighbourFolder"));
                return;
            }

            try
            {
                var pulled = false;
                await RunTrackedTransferAsync(vm, 1, async (reportUnits, ct) =>
                {
                    await column.PullFromDeviceAsync(srcDev, path, target, ct);
                    reportUnits(1);
                    pulled = true;
                });
                if (pulled)
                {
                    await ReloadAfterEntryChangeAsync(targetColumn);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                ReportOperationFailure(ex);
            }

            return;
        }

        if (column is { IsRemoteColumn: true } remoteSource && Directory.Exists(target))
        {
            if (move)
            {
                vm.ReportError(LanguageService.Instance.GetString("Compare_NoNeighbourFolder"));
                return;
            }

            try
            {
                var downloaded = false;
                await RunTrackedTransferAsync(vm, 1, async (reportUnits, ct) =>
                {
                    await remoteSource.DownloadFromRemoteAsync(path, target, ct);
                    reportUnits(1);
                    downloaded = true;
                });
                if (downloaded)
                {
                    await ReloadAfterEntryChangeAsync(targetColumn);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                ReportOperationFailure(ex);
            }

            return;
        }
        if (target.Length == 0 || !Directory.Exists(target))
        {
            vm.ReportError(LanguageService.Instance.GetString("Compare_NoNeighbourFolder"));
            return;
        }

        await TransferAsync(vm, targetColumn, path, target, move, secondaryColumn: move ? column : null);
    }

    /// <summary>
    /// Runs one non-overwriting copy/move (reusing the explorer's transfer implementation) and refreshes the affected
    /// views afterwards.
    /// <para>执行一次不覆盖的复制/移动（复用资源管理器的传输实现），成功后刷新相关视图。</para>
    /// </summary>
    private async Task TransferAsync(
        MultiColumnBrowserViewModel vm,
        CompareColumnViewModel? column,
        string source,
        string targetDirectory,
        bool move,
        CompareColumnViewModel? secondaryColumn = null)
    {
        try
        {
            var totalBytes = await Task.Run(() => ExplorerFileOperations.MeasureBytes([source]));
            var completed = false;
            await RunTrackedTransferAsync(vm, totalBytes, async (reportBytes, ct) =>
            {
                await ExplorerFileOperations.TransferAsync(source, targetDirectory, move, reportBytes, ct);
                completed = true;
            });
            if (completed)
            {
                await ReloadAfterEntryChangeAsync(column);
                if (!vm.IsComparing && secondaryColumn is not null && !ReferenceEquals(secondaryColumn, column))
                {
                    await secondaryColumn.ReloadContentAsync();
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ReportOperationFailure(ex);
        }
    }

    /// <summary>
    /// Runs a file transfer while displaying live percentage, throughput and a cancel button in the toolbar progress bar.
    /// <para>执行文件传输并在顶栏进度条中实时展示完成百分比、传输速度与取消按钮。</para>
    /// </summary>
    private static async Task RunTrackedTransferAsync(
        MultiColumnBrowserViewModel vm,
        long totalBytes,
        Func<Action<long>, CancellationToken, Task> transferBody)
    {
        var ct = vm.BeginTransfer();
        var stopwatch = Stopwatch.StartNew();
        long transferred = 0;
        long lastUiTickMs = -100;
        var syncLock = new object();

        void ReportBytes(long delta)
        {
            if (delta <= 0)
            {
                return;
            }

            long current;
            var elapsedMs = stopwatch.ElapsedMilliseconds;
            var shouldPost = false;
            lock (syncLock)
            {
                transferred += delta;
                current = transferred;
                if (elapsedMs - lastUiTickMs >= 50 || (totalBytes > 0 && current >= totalBytes))
                {
                    lastUiTickMs = elapsedMs;
                    shouldPost = true;
                }
            }

            if (shouldPost)
            {
                var speed = elapsedMs > 0 ? current / (elapsedMs / 1000.0) : 0.0;
                Dispatcher.UIThread.Post(() => vm.ReportTransferProgress(current, totalBytes, speed));
            }
        }

        try
        {
            await transferBody(ReportBytes, ct);
            if (!ct.IsCancellationRequested)
            {
                var elapsedSeconds = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001);
                var finalBytes = Math.Max(transferred, totalBytes);
                vm.ReportTransferProgress(finalBytes, Math.Max(totalBytes, finalBytes), finalBytes / elapsedSeconds);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            vm.EndTransfer();
        }
    }

    /// <summary>
    /// Refreshes the view after an entry changed (copy/move/delete/rename/new folder): comparing re-runs the
    /// comparison and browsing reloads that column.
    /// <para>条目变化（复制/移动/删除/重命名/新建文件夹）后刷新视图：对比中重新比对两侧，
    /// 浏览中重新加载该列。</para>
    /// </summary>
    private async Task ReloadAfterEntryChangeAsync(CompareColumnViewModel? column, string? expandDirectoryPath = null)
    {
        if (DataContext is not MultiColumnBrowserViewModel vm)
        {
            return;
        }

        if (vm.IsComparing)
        {
            await vm.RefreshCompareAsync();
            return;
        }

        if (column is not null)
        {
            await column.ReloadContentAsync(expandDirectoryPath);
            return;
        }

        foreach (var visuals in _columnVisuals.ToList())
        {
            await visuals.Column.ReloadContentAsync(expandDirectoryPath);
        }
    }



    /// <summary>Displays the operation error in the comparison view and logs it. <para>把操作失败写入对比视图的错误区（并留下日志）。</para></summary>

    private void ReportOperationFailure(Exception ex)

    {

        LogService.Instance.Write(LogLevel.Error, "Compare", ex.Message);

        if (DataContext is MultiColumnBrowserViewModel vm)

        {

            vm.ReportError(UserError.Describe(ex));

        }

    }



    /// <summary>
    /// Resolves the entry behind a menu click or drop: absolute path, whether it is a directory and the owning column.
    /// A browsing row's node carries the absolute path; a compared row rebuilds it from the clicked side's comparison
    /// root plus the relative path.
    /// <para>解析菜单/拖拽目标对应的条目：返回绝对路径、是否为目录与所在列。
    /// 浏览行的节点自带绝对路径；对比行用点击那一侧的对比根目录加相对路径还原。</para>
    /// </summary>

    private (string? Path, bool IsDirectory, CompareColumnViewModel? Column) ResolveEntry(object? sender)

    {

        var row = _contextRow

            ?? (sender as Control)?.DataContext as CompareRowViewModel;

        if (DataContext is not MultiColumnBrowserViewModel vm || row?.TreeNode is not { } node)

        {

            return (null, false, null);

        }



        var column = _contextColumn

            ?? ((sender as Control) is { } control ? FindColumnFor(control) : null);

        if (node.FullPath.Length > 0)

        {

            return (node.FullPath, node.IsDirectory, column);

        }



        if (column is null)

        {

            return (null, node.IsDirectory, null);

        }



        var sourceIsLeft = !IsRightTagged(sender);

        var rootColumn = vm.IsComparing

            ? vm.Columns.FirstOrDefault(candidate => candidate.Side == (sourceIsLeft ? CompareColumnSide.Left : CompareColumnSide.Right)) ?? column

            : column;

        var root = rootColumn.Path;

        if (root.Length == 0)

        {

            return (null, node.IsDirectory, column);

        }



        var relative = node.RelativePath.Replace('/', Path.DirectorySeparatorChar);

        return (Path.Combine(root, relative), node.IsDirectory, column);

    }



    /// <summary>Checks the menu item tag for the right-hand template. <para>读取菜单项的 Tag 判断它是否来自右侧模板。</para></summary>

    private static bool IsRightTagged(object? sender)

        => sender is MenuItem { Tag: string tag } && string.Equals(tag, "Right", StringComparison.Ordinal);



    /// <summary>Identifies the right column from the context click or the menu item tag. <para>判断右键目标是否位于右侧栏：优先用右键时记录的列，回退到菜单项 Tag。</para></summary>

    private bool ContextIsRightSide(object? sender)

        => _contextColumn is { UsesRightCells: true } || IsRightTagged(sender);



    /// <summary>
    /// Context request: when the row offers no menu (hex/metadata rows and text rows while browsing) the request is
    /// swallowed so no empty popup appears; otherwise the row's <c>ContextMenu</c> opens as usual.
    /// <para>右键请求：行没有提供菜单（十六进制/元数据行、浏览状态下的文本行）时吞掉请求，
    /// 避免弹出空菜单；其余情况交给行上挂的 <c>ContextMenu</c>。</para>
    /// </summary>

    private void OnRowContextRequested(object? sender, ContextRequestedEventArgs e)

    {

        if (e.Source is not Control { DataContext: CompareRowViewModel row } control)

        {

            return;

        }



        _contextRow = row;

        _contextColumn = FindColumnFor(control);

        if (row.Menu == CompareRowMenuKind.None)

        {

            e.Handled = true;

        }

    }



    /// <summary>
    /// Drag-over event: accepts copy drops of file/folder paths only (the current UI framework's
    /// <c>DataTransfer</c> payload with the <c>DataFormat.File</c> format).
    /// OS-originated drags (e.g. from Windows Explorer) may expose the file format as a
    /// platform instance that <c>Contains(DataFormat.File)</c> misses, so the handler also
    /// probes <c>TryGetFiles</c> directly, keeping the cursor in sync with what Drop consumes.
    /// <para>拖拽悬停事件：仅接受文件/文件夹路径的复制拖放（当前 UI 框架的
    /// <c>DataTransfer</c> 数据载体与 <c>DataFormat.File</c> 格式）。
    /// OS 拖拽（如 Windows 资源管理器）的文件格式可能以平台实例暴露，
    /// <c>Contains(DataFormat.File)</c> 不命中，故再以 <c>TryGetFiles</c> 直接探测，
    /// 保证光标与 Drop 的实际消费结果一致。</para>
    /// </summary>

    private void OnDragOver(object? sender, DragEventArgs e)

    {

        e.DragEffects = HasFilePayload(e.DataTransfer) ? DragDropEffects.Copy : DragDropEffects.None;

        e.Handled = true;

    }



    /// <summary>
    /// Determines whether the drag payload carries file/folder paths: checks the universal file format
    /// first (in-process drags), then probes <c>TryGetFiles</c> directly (matching what Drop consumes),
    /// and finally scans the format list for the OS file-format name.
    /// <para>判定拖放数据是否携带文件/文件夹路径：先检查通用文件格式（应用内/进程内拖拽），
    /// 再以 <c>TryGetFiles</c> 直接探测（与 Drop 消费一致），最后扫描格式列表中的系统文件格式名。</para>
    /// </summary>

    private bool HasFilePayload(IDataTransfer transfer)

        => Controls.FileDropPaths.HasFilePayload(transfer, "MultiColumnBrowserView")

            || LooksLikeExistingPath(transfer)

            || _draggingPath is not null;



    /// <summary>
    /// Drop event: hands the dropped file/folder paths to the view model, where each path takes one file
    /// column (including platform-format extraction for OS drags). Marks <c>Handled</c> and consumes the
    /// payload immediately, then loads asynchronously — so an async failure cannot leave the drop
    /// unhandled.
    /// <para>拖放事件：把拖入的文件/文件夹路径交给视图模型，每个路径占用一个文件列
    /// （含 OS 拖拽的平台格式提取）。立即标记 <c>Handled</c> 并消费数据，再异步加载——避免异步
    /// 异常导致拖放状态丢失。</para>
    /// </summary>

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;

        if (DataContext is not MultiColumnBrowserViewModel vm)
        {
            return;
        }

        var paths = ExtractDropPaths(e.DataTransfer);
        var inViewDrag = _draggingPath is not null;
        var dragSourceColumn = _dragSourceColumn;
        _draggingPath = null;
        _dragSourceColumn = null;
        if (paths.Count == 0)
        {
            return;
        }

        var pointerInColumns = e.GetPosition(ColumnGrid);
        var targetCol = (e.Source as Visual) is { } hitVisual
            ? FindColumnFor(hitVisual) ?? ResolveColumnAt(pointerInColumns)
            : ResolveColumnAt(pointerInColumns);
        var droppedDirectoryRow = ResolveDroppedDirectoryRow(e.Source, targetCol);

        if (targetCol is { IsDeviceColumn: true } or { IsRemoteColumn: true })
        {
            await TransferToNonLocalColumnAsync(vm, inViewDrag ? dragSourceColumn : null, targetCol, paths, droppedDirectoryRow);
            return;
        }

        var localColumn = targetCol is { IsDeviceColumn: false, IsRemoteColumn: false } ? targetCol : null;
        var dropTarget = droppedDirectoryRow
            ?? ResolveLocalColumnDirectory(localColumn, vm)
            ?? (inViewDrag ? ResolveInViewDropFolder(pointerInColumns, dragSourceColumn, out localColumn) : null);

        if (inViewDrag && dragSourceColumn is { IsDeviceColumn: true, DeviceTarget: { } srcDev }
            && dropTarget is not null && Directory.Exists(dropTarget))
        {
            var pulled = false;
            await RunTrackedTransferAsync(vm, paths.Count, async (reportUnits, ct) =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await dragSourceColumn.PullFromDeviceAsync(srcDev, path, dropTarget, ct);
                        reportUnits(1);
                        pulled = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        ReportOperationFailure(ex);
                    }
                }
            });

            if (pulled)
            {
                var reloadColumn = localColumn ?? FindColumnOwningDirectory(dropTarget);
                await ReloadAfterEntryChangeAsync(reloadColumn, droppedDirectoryRow);
            }

            return;
        }

        if (inViewDrag && dragSourceColumn is { IsRemoteColumn: true } remoteSource
            && dropTarget is not null && Directory.Exists(dropTarget))
        {
            var downloaded = false;
            await RunTrackedTransferAsync(vm, paths.Count, async (reportUnits, ct) =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await remoteSource.DownloadFromRemoteAsync(path, dropTarget, ct);
                        reportUnits(1);
                        downloaded = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        ReportOperationFailure(ex);
                    }
                }
            });

            if (downloaded)
            {
                var reloadColumn = localColumn ?? FindColumnOwningDirectory(dropTarget);
                await ReloadAfterEntryChangeAsync(reloadColumn, droppedDirectoryRow);
            }

            return;
        }

        if (dropTarget is not null && Directory.Exists(dropTarget))
        {
            var copied = false;
            var totalBytes = await Task.Run(() => ExplorerFileOperations.MeasureBytes(paths));
            await RunTrackedTransferAsync(vm, totalBytes, async (reportBytes, ct) =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        await ExplorerFileOperations.TransferAsync(path, dropTarget, move: false, reportBytes, ct);
                        copied = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        ReportOperationFailure(ex);
                    }
                }
            });

            if (copied)
            {
                var reloadColumn = localColumn ?? FindColumnOwningDirectory(dropTarget);
                await ReloadAfterEntryChangeAsync(reloadColumn, droppedDirectoryRow);
            }

            return;
        }

        if (!inViewDrag && paths.Count > 0)
        {
            await vm.TryAddPathsAsync(paths);
        }
    }

    /// <summary>
    /// Copies files/folders into an ADB/HDC device column or a remote server column.
    /// Local sources are pushed/uploaded directly; non-local sources (ADB, HDC, SFTP/SCP/FTP/WebDAV)
    /// are staged through a temporary directory under <c>%TEMP%\UotanStudio\CompareRelay</c> and deleted afterwards.
    /// <para>向 ADB/HDC 设备列或远程服务器列复制文件/文件夹：本地来源直接推送/上传；
    /// 非本地来源（ADB/HDC/远程文件）自动经 <c>%TEMP%\UotanStudio\CompareRelay</c> 临时目录中转并在结束后清理。</para>
    /// </summary>
    private async Task TransferToNonLocalColumnAsync(
        MultiColumnBrowserViewModel vm,
        CompareColumnViewModel? sourceColumn,
        CompareColumnViewModel targetColumn,
        IReadOnlyList<string> paths,
        string? droppedDirectoryRow)
    {
        var rawDest = droppedDirectoryRow ?? targetColumn.Path;
        if (targetColumn.IsDeviceColumn && string.IsNullOrWhiteSpace(rawDest))
        {
            return;
        }

        var normalizedDest = string.IsNullOrWhiteSpace(rawDest)
            ? "/"
            : (rawDest.EndsWith('/') ? rawDest : rawDest + "/");

        var sourceIsNonLocal = sourceColumn is { IsDeviceColumn: true } or { IsRemoteColumn: true };
        var transferred = false;

        if (!sourceIsNonLocal)
        {
            var totalBytes = await Task.Run(() => ExplorerFileOperations.MeasureBytes(paths));
            await RunTrackedTransferAsync(vm, totalBytes, async (reportBytes, ct) =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var itemBytes = await Task.Run(() => ExplorerFileOperations.MeasureBytes([path]), ct);
                        await DeliverLocalToNonLocalColumnAsync(targetColumn, path, normalizedDest, ct);
                        reportBytes(itemBytes);
                        transferred = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        ReportOperationFailure(ex);
                    }
                }
            });
        }
        else
        {
            await RunTrackedTransferAsync(vm, paths.Count * 2L, async (reportUnits, ct) =>
            {
                foreach (var path in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    var stagingDir = Path.Combine(
                        PathRoots.TempRoot,
                        "UotanStudio",
                        "CompareRelay",
                        Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(stagingDir);
                    try
                    {
                        var stagedPath = await StageNonLocalEntryAsync(sourceColumn!, path, stagingDir, ct);
                        reportUnits(1);

                        await DeliverLocalToNonLocalColumnAsync(targetColumn, stagedPath, normalizedDest, ct);
                        reportUnits(1);
                        transferred = true;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        ReportOperationFailure(ex);
                    }
                    finally
                    {
                        TryDeleteTempDirectory(stagingDir);
                    }
                }
            });
        }

        if (transferred)
        {
            await ReloadAfterEntryChangeAsync(targetColumn, droppedDirectoryRow);
        }
    }

    private static async Task<string> StageNonLocalEntryAsync(
        CompareColumnViewModel sourceColumn,
        string sourcePath,
        string stagingDirectory,
        CancellationToken cancellationToken)
    {
        if (sourceColumn is { IsDeviceColumn: true, DeviceTarget: { } srcDev })
        {
            await sourceColumn.PullFromDeviceAsync(srcDev, sourcePath, stagingDirectory, cancellationToken);
        }
        else if (sourceColumn.IsRemoteColumn)
        {
            await sourceColumn.DownloadFromRemoteAsync(sourcePath, stagingDirectory, cancellationToken);
        }
        else
        {
            throw new InvalidOperationException("Unsupported relay source column.");
        }

        var trimmed = sourcePath.TrimEnd('/');
        var lastSlash = trimmed.LastIndexOf('/');
        var entryName = lastSlash >= 0 ? trimmed[(lastSlash + 1)..] : trimmed;
        var expected = Path.Combine(stagingDirectory, entryName);
        if (File.Exists(expected) || Directory.Exists(expected))
        {
            return expected;
        }

        return Directory.EnumerateFileSystemEntries(stagingDirectory).FirstOrDefault()
            ?? throw new FileNotFoundException("Staged transfer entry not found.", expected);
    }

    private static Task DeliverLocalToNonLocalColumnAsync(
        CompareColumnViewModel targetColumn,
        string localPath,
        string normalizedDestination,
        CancellationToken cancellationToken)
    {
        if (targetColumn is { IsDeviceColumn: true, DeviceTarget: { } targetDev })
        {
            return targetColumn.PushToDeviceAsync(targetDev, localPath, normalizedDestination, cancellationToken);
        }

        if (targetColumn.IsRemoteColumn)
        {
            return targetColumn.UploadToRemoteAsync(localPath, normalizedDestination, cancellationToken);
        }

        throw new InvalidOperationException("Unsupported relay target column.");
    }

    private static void TryDeleteTempDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Returns the local directory path for a column if it currently shows an existing local directory.
    /// <para>如果列当前显示已存在的本地目录，则返回该目录路径。</para>
    /// </summary>
    private static string? ResolveLocalColumnDirectory(CompareColumnViewModel? column, MultiColumnBrowserViewModel vm)
    {
        if (column is null || column.IsDeviceColumn || column.IsRemoteColumn)
        {
            return null;
        }

        var path = column.Side == CompareColumnSide.Right && vm.IsComparing
            ? vm.RightPath
            : column.Path;
        return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) ? path : null;
    }

    /// <summary>
    /// Finds the column whose root path matches or contains the given local directory.
    /// <para>查找根路径匹配或包含指定本地目录的列。</para>
    /// </summary>
    private CompareColumnViewModel? FindColumnOwningDirectory(string directory)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        foreach (var visuals in _columnVisuals)
        {
            var colPath = visuals.Column.Path;
            if (string.IsNullOrWhiteSpace(colPath) || visuals.Column.IsDeviceColumn || visuals.Column.IsRemoteColumn)
            {
                continue;
            }

            var normalizedCol = Path.TrimEndingDirectorySeparator(Path.GetFullPath(colPath));
            if (string.Equals(normalizedCol, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return visuals.Column;
            }
        }

        foreach (var visuals in _columnVisuals)
        {
            var colPath = visuals.Column.Path;
            if (string.IsNullOrWhiteSpace(colPath) || visuals.Column.IsDeviceColumn || visuals.Column.IsRemoteColumn)
            {
                continue;
            }

            var normalizedCol = Path.TrimEndingDirectorySeparator(Path.GetFullPath(colPath));
            if (normalized.StartsWith(normalizedCol + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return visuals.Column;
            }
        }

        return null;
    }

    /// <summary>
    /// Position-based fallback for an in-view drag: first the folder of the column under the pointer, then the first folder column that
    /// is not the drag source.
    /// <para>视图内拖拽按指针位置兜底定位目标目录：先用指针所在列的目录，再退一步取「不是拖拽来源列」的第一个目录列。</para>
    /// </summary>
    private string? ResolveInViewDropFolder(
        Point positionInColumnGrid,
        CompareColumnViewModel? dragSourceColumn,
        out CompareColumnViewModel? resolvedColumn)
    {
        var column = ResolveColumnAt(positionInColumnGrid);
        if (column is { IsDeviceColumn: false, IsRemoteColumn: false } && Directory.Exists(column.Path))
        {
            resolvedColumn = column;
            return column.Path;
        }

        foreach (var visuals in _columnVisuals)
        {
            if (!ReferenceEquals(visuals.Column, dragSourceColumn)
                && !visuals.Column.IsDeviceColumn
                && !visuals.Column.IsRemoteColumn
                && Directory.Exists(visuals.Column.Path))
            {
                resolvedColumn = visuals.Column;
                return visuals.Column.Path;
            }
        }

        resolvedColumn = null;
        return null;
    }

    /// <summary>Returns the column under the pointer in ColumnGrid coordinates, or the closest one.
    /// <para>取指针所在（或最接近）的列（坐标相对于 ColumnGrid）。</para></summary>
    private CompareColumnViewModel? ResolveColumnAt(Point positionInColumnGrid)
    {
        CompareColumnViewModel? nearest = null;
        var nearestDistance = double.MaxValue;
        foreach (var visuals in _columnVisuals)
        {
            var bounds = visuals.Container.Bounds;
            if (bounds.Contains(positionInColumnGrid))
            {
                return visuals.Column;
            }

            var distance = Math.Min(
                Math.Abs(positionInColumnGrid.X - bounds.Left),
                Math.Abs(positionInColumnGrid.X - bounds.Right));
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = visuals.Column;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Resolves the directory path when the drop landed directly on a directory tree row; returns <c>null</c>
    /// when the drop landed on a file row or empty space.
    /// <para>当拖放直接落在目录树行（目录）上时返回该目录路径；落在文件行或空白区域时返回 <c>null</c>。</para>
    /// </summary>
    private string? ResolveDroppedDirectoryRow(object? source, CompareColumnViewModel? targetColumn)
    {
        if (FindRowControl(source as Visual) is not { Row.TreeNode: { IsDirectory: true } node } hit)
        {
            return null;
        }

        if (node.FullPath.Length > 0)
        {
            return node.FullPath;
        }

        var column = targetColumn ?? FindColumnFor(hit.Control);
        if (column is null)
        {
            return null;
        }

        var root = column.Side == CompareColumnSide.Right && DataContext is MultiColumnBrowserViewModel comparing && comparing.IsComparing
            ? comparing.RightPath
            : column.Path;
        return root.Length == 0
            ? null
            : Path.Combine(root, node.RelativePath.Replace('/', Path.DirectorySeparatorChar));
    }



    /// <summary>
    /// Extracts file/folder paths from the drag payload: first via the universal file format, then
    /// via the platform file format (<c>FileDrop</c>) reading the item data as an enumerable of
    /// <see cref="IStorageItem"/>.
    /// <para>从拖放数据提取文件/文件夹路径：先按通用文件格式取条目，失败时再按平台文件
    /// 格式（<c>FileDrop</c>）取条目数据（宽容枚举 <see cref="IStorageItem"/>）。</para>
    /// </summary>

    private static IReadOnlyList<string> TryExtractPaths(IDataTransfer transfer)

        => Controls.FileDropPaths.TryExtractPaths(transfer, "MultiColumnBrowserView");



    /// <summary>
    /// Extracts paths from a drag payload: the platform file formats first (external drags such as Explorer), then the
    /// text format (an in-view row drag, which must name an existing path).
    /// <para>从拖放数据取路径：优先平台文件格式（资源管理器等外部拖拽），其次文本格式
    /// （视图内从行拖出的负载，必须是真实存在的路径）。</para>
    /// </summary>

    private IReadOnlyList<string> ExtractDropPaths(IDataTransfer transfer)

    {

        var paths = TryExtractPaths(transfer);

        if (paths.Count > 0)

        {

            return paths;

        }



        if (TryGetDragText(transfer) is { } text && (File.Exists(text) || Directory.Exists(text)))

        {

            return [text];

        }



        if (_draggingPath is { Length: > 0 } recorded
            && (_dragSourceColumn is { IsDeviceColumn: true } or { IsRemoteColumn: true }
                || File.Exists(recorded)
                || Directory.Exists(recorded)))
        {
            return [recorded];
        }



        return paths;

    }



    /// <summary>Checks for an internal row path to provide drag cursor feedback. <para>判断拖放数据是否是「视图内拖出的行路径」（用于拖拽光标反馈）。</para></summary>

    private static bool LooksLikeExistingPath(IDataTransfer transfer)

        => TryGetDragText(transfer) is { } text && (File.Exists(text) || Directory.Exists(text));



    /// <summary>Reads the dragged text path, returning <c>null</c> on failure or empty input.
    /// <para>读取拖放数据中的文本负载（内建拖拽用文本格式携带路径）；异常与空文本返回 <c>null</c>。</para></summary>

    private static string? TryGetDragText(IDataTransfer transfer)

    {

        try

        {

            var text = transfer.TryGetText();

            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        }

        catch (Exception)

        {

            return null;

        }

    }

}