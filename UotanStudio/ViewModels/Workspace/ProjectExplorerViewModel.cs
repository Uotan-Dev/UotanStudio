using System.Collections.ObjectModel;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;

namespace UotanStudio.ViewModels.Workspace;

/// <summary>
/// Project explorer view model, showing the real directory tree rooted at the current project's
/// <c>images/</c> and <c>output/</c> folders, rebuilding on project open/close via the
/// project-context-changed message.
/// <para>项目资源管理器视图模型，以当前工程的 <c>images/</c> 与 <c>output/</c> 目录为根展示真实目录树，
/// 订阅工程上下文变更消息并在打开/关闭工程时重建树。</para>
/// </summary>
internal partial class ProjectExplorerViewModel : Tool, IDisposable
{
    /// <summary>
    /// Root nodes for the project and a folder opened from the File menu.
    /// <para>树根节点集合，包含工程根和通过文件菜单打开的普通文件夹。</para>
    /// </summary>
    public AvaloniaList<ExplorerNode> TreeViewContent { get; } = [];

    [ObservableProperty] private ExplorerNode? _selectedNode;
    private ExplorerNode? _openedFolder;
    private FileSystemWatcher? _folderWatcher;
    private bool _disposed;

    internal string? CreationDirectory => SelectedNode is { IsPlaceholder: false } node
        ? node.IsDirectory ? node.Path : Path.GetDirectoryName(node.Path)
        : _openedFolder?.Path ?? ProjectContextService.Instance.RootDirectory;

    /// <summary>
    /// Captures the expanded directory paths relative to the solution root so they can be stored with the solution.
    /// <para>捕获相对解决方案根的已展开目录路径，以便随解决方案保存。</para>
    /// </summary>
    /// <returns>The project-root-relative paths, or <see langword="null"/> when no solution root is open.
    /// <para>相对工程根的路径；未打开解决方案根时为 <see langword="null"/>。</para></returns>
    internal List<string>? CaptureExpandedPaths()
    {
        var root = ProjectContextService.Instance.RootDirectory;
        return string.IsNullOrEmpty(root) ? null : ExplorerExpansionState.Capture(TreeViewContent, root);
    }

    /// <summary>
    /// Expands the directories stored with the solution after the tree was rebuilt for that solution, loading the
    /// lazily scanned children along each route.
    /// <para>在为该解决方案重建树之后展开随解决方案保存的目录，并沿途加载惰性扫描的子节点。</para>
    /// </summary>
    /// <param name="relativePaths">Project-root-relative paths; empty leaves the tree untouched.
    /// <para>工程根相对路径；为空时不改变树。</para></param>
    /// <returns>A task that completes after the reachable paths are expanded and loaded.
    /// <para>可达路径完成展开与加载后完成的任务。</para></returns>
    internal async Task RestoreExpandedPathsAsync(IReadOnlyList<string> relativePaths)
    {
        var root = ProjectContextService.Instance.RootDirectory;
        if (string.IsNullOrEmpty(root))
        {
            return;
        }

        try
        {
            await ExplorerExpansionState.RestoreAsync(TreeViewContent, root, relativePaths);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "Explorer", $"Restore explorer expansion failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Scans the tree roots that are already visible and completes once their children have been applied, so a
    /// caller can guarantee the explorer shows a populated top level before doing further work.
    /// <para>扫描已可见的树根，并在其子节点应用完成后结束，使调用方能确保资源管理器在继续其它工作之前
    /// 已展示完整的第一层内容。</para>
    /// </summary>
    /// <returns>A task that completes after every root has finished its pending scan.
    /// <para>每个根节点完成其待处理的扫描后完成的任务。</para></returns>
    internal async Task EnsureRootLoadedAsync()
    {
        foreach (var root in TreeViewContent.ToArray())
        {
            if (root is { IsDirectory: true })
            {
                await root.EnsureChildrenLoadedAsync().ConfigureAwait(true);
            }
        }
    }

    internal void OpenFolder(string directory)
    {
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        var existing = TreeViewContent.FirstOrDefault(node => string.Equals(node.Path, directory,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
        if (existing is not null)
        {
            existing.EnsureChildrenLoaded();
            existing.IsExpanded = true;
            SelectedNode = existing;
            return;
        }

        _folderWatcher?.Dispose();
        _folderWatcher = null;
        if (_openedFolder is not null) TreeViewContent.Remove(_openedFolder);
        _openedFolder = new ExplorerNode(directory, isDirectory: true);
        _openedFolder.EnsureChildrenLoaded();
        _openedFolder.IsExpanded = true;
        TreeViewContent.Add(_openedFolder);
        SelectedNode = _openedFolder;
        try
        {
            _folderWatcher = new FileSystemWatcher(directory);
            ConfigureWatcher(_folderWatcher, includeChanged: false);
        }
        catch (Exception)
        {
            _folderWatcher?.Dispose();
            _folderWatcher = null;
        }
    }

    /// <summary>
    /// Watches the project <c>images/</c> and <c>output/</c> directories so the tree
    /// auto-syncs after external file changes.
    /// <para>监听工程 <c>images/</c> 与 <c>output/</c> 目录的文件系统变更，
    /// 在外部增删改后自动同步树结构。</para>
    /// </summary>
    private FileSystemWatcher? _watcher;

    /// <summary>
    /// Debounce timer for file-system events: coalesces bursts (bulk copies etc.) into one refresh.
    /// <para>文件系统变更事件的防抖计时器：合并高频事件（批量复制等）后统一刷新。</para>
    /// </summary>
    private readonly Timer _fsDebounceTimer;

    /// <summary>
    /// Creates the project explorer view model, subscribing to project-context-changed messages and building the initial directory tree.
    /// <para>创建项目资源管理器视图模型，订阅工程上下文变更消息并构建初始目录树。</para>
    /// </summary>
    public ProjectExplorerViewModel()
    {
        WeakReferenceMessenger.Default.Register<ProjectContextChangedMessage>(this, OnProjectContextChanged);

        _fsDebounceTimer = new Timer(
            _ => Avalonia.Threading.Dispatcher.UIThread.Post(ApplyFileSystemChanges),
            null,
            Timeout.Infinite,
            Timeout.Infinite);

        Refresh();
    }

    /// <summary>
    /// Responds to project-context-changed messages by rebuilding the directory tree.
    /// <para>响应工程上下文变更消息，重建目录树。</para>
    /// </summary>
    /// <param name="recipient">The message recipient. <para>消息接收者。</para></param>
    /// <param name="message">The project-context-changed message. <para>工程上下文变更消息。</para></param>
    private void OnProjectContextChanged(object recipient, ProjectContextChangedMessage message) => Refresh();

    /// <summary>
    /// Rebuilds the directory tree rooted at the current solution root; shows an empty tree without
    /// throwing when no project is open or the directory does not exist. Also restarts the file-system watcher.
    /// <para>重建目录树：以当前解决方案根目录为根节点；未打开工程或目录不存在时显示空树，不抛出异常。
    /// 重建同时重启文件系统监听。</para>
    /// </summary>
    public void Refresh()
    {
        var svc = ProjectContextService.Instance;
        if (svc.RootDirectory is not null && Directory.Exists(svc.RootDirectory))
        {

            ExplorerNode.ProjectFolderPaths.Clear();
            foreach (var sp in svc.SubProjects)
            {
                ExplorerNode.ProjectFolderPaths.Add(sp.RootPath);
            }

            if (TreeViewContent.FirstOrDefault() is { } existing
                && string.Equals(existing.Path, svc.RootDirectory, OperatingSystem.IsWindows()
                    ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                ApplyFileSystemChanges();
                return;
            }

            TreeViewContent.Clear();

            AddRoot(svc.RootDirectory, isProjectFolder: true);

            if (TreeViewContent.FirstOrDefault() is { IsDirectory: true } root)
                root.EnsureChildrenLoaded();
            LogService.Instance.Write(LogLevel.Info, "Explorer",
                $"Rebuilt the project tree for '{svc.RootDirectory}': roots={TreeViewContent.Count}, sub-projects={svc.SubProjects.Count}");
        }
        else
        {
            if (_openedFolder is not null && TreeViewContent.Count == 1 && ReferenceEquals(TreeViewContent[0], _openedFolder))
            {
                ApplyFileSystemChanges();
                RestartWatcher(svc);
                return;
            }
            TreeViewContent.Clear();
        }
        if (_openedFolder is not null && !TreeViewContent.Any(node => string.Equals(node.Path, _openedFolder.Path,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
            TreeViewContent.Add(_openedFolder);
        if (SelectedNode is not null && !TreeViewContent.Any(root => IsUnderRoot(SelectedNode.Path, root.Path)))
            SelectedNode = null;
        RestartWatcher(svc);
    }

    private static bool IsUnderRoot(string path, string root)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(path, root, comparison)
            || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, comparison);
    }

    private void AddRoot(string? directory, bool isProjectFolder = false)
    {
        if (directory is not null && Directory.Exists(directory))
        {
            TreeViewContent.Add(new ExplorerNode(directory, isDirectory: true, isProjectFolder: isProjectFolder));
        }
    }

    /// <summary>
    /// Restarts the file-system watcher on the project root (covering <c>images/</c>,
    /// <c>output/</c> etc.) with recursive subdirectories; stops watching when no project is open.
    /// <para>重启文件系统监听：监听工程根目录下所有变更（<c>images/</c>、<c>output/</c> 等），
    /// 递归包含子目录；未打开工程时停止监听。</para>
    /// </summary>
    private void RestartWatcher(ProjectContextService svc)
    {
        if (_watcher is not null)
        {
            _watcher.Changed -= OnFileSystemChanged;
            _watcher.Created -= OnFileSystemChanged;
            _watcher.Deleted -= OnFileSystemChanged;
            _watcher.Renamed -= OnFileSystemChanged;
            _watcher.Dispose();
            _watcher = null;
        }

        if (!svc.IsProjectOpen || string.IsNullOrEmpty(svc.RootDirectory))
        {
            return;
        }

        try
        {
            _watcher = new FileSystemWatcher(svc.RootDirectory);
            ConfigureWatcher(_watcher, includeChanged: true);
        }
        catch (Exception)
        {

        }
    }

    /// <summary>Shares watcher setup while retaining the two roots and their existing event subscriptions.</summary>
    private void ConfigureWatcher(FileSystemWatcher watcher, bool includeChanged)
    {
        watcher.IncludeSubdirectories = true;
        watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName;
        if (includeChanged) watcher.Changed += OnFileSystemChanged;
        watcher.Created += OnFileSystemChanged;
        watcher.Deleted += OnFileSystemChanged;
        watcher.Renamed += OnFileSystemChanged;
        watcher.EnableRaisingEvents = true;
    }

    private void OnFileSystemChanged(object sender, FileSystemEventArgs e)
    {

        if (_disposed) return;
        try { _fsDebounceTimer.Change(400, Timeout.Infinite); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Applies file-system changes on the UI thread: re-scans loaded directory nodes while
    /// preserving their expansion state.
    /// <para>在 UI 线程应用文件系统变更：对已加载的目录节点重新扫描，保持展开状态。</para>
    /// </summary>
    private void ApplyFileSystemChanges()
    {
        if (_disposed) return;
        foreach (var root in TreeViewContent)
        {
            root.RefreshDescendants();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _watcher?.Dispose();
        _folderWatcher?.Dispose();
        _fsDebounceTimer.Dispose();
        WeakReferenceMessenger.Default.UnregisterAll(this);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Explorer tree node representing a file or directory; directory children are loaded lazily on the first expansion.
/// <para>资源管理器树节点，表示一个文件或目录；目录节点的子节点在首次展开时按需扫描加载。</para>
/// </summary>
public sealed partial class ExplorerNode : ObservableObject
{
    /// <summary>目录展开状态。 Whether the directory is expanded.</summary>
    [ObservableProperty] private bool _isExpanded;

    private bool _childrenLoaded;

    /// <summary>
    /// Cancels the previous child scan when a newer scan for the same directory starts.
    /// <para>同一目录开始新一轮扫描时取消上一轮扫描。</para>
    /// </summary>
    private CancellationTokenSource? _childrenRefresh;

    /// <summary>
    /// Set of project folder paths (populated by ProjectExplorerViewModel on refresh), used to auto-mark lazily-loaded children.
    /// <para>项目文件夹路径集合（由 ProjectExplorerViewModel 在刷新时填充），用于懒加载子节点时自动标记。</para>
    /// </summary>
    internal static HashSet<string> ProjectFolderPaths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets whether this node is a project folder (a sub-project or the solution root; double-clicking opens
    /// its project config file instead of expanding).
    /// <para>获取是否为项目文件夹（子项目或解决方案根，双击时打开其项目配置文件而非展开目录）。</para>
    /// </summary>
    public bool IsProjectFolder { get; }

    /// <summary>
    /// Gets or sets the display name of the node.
    /// <para>获取或设置节点显示名称。</para>
    /// </summary>
    [ObservableProperty] private string _name;

    /// <summary>
    /// Gets the full file-system path of the node.
    /// <para>获取节点的完整文件系统路径。</para>
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets whether this node is a directory.
    /// <para>获取是否为目录节点。</para>
    /// </summary>
    public bool IsDirectory { get; }

    /// <summary>Gets the existing unpack configuration without parsing editable text. Uses the single-location rule: the consolidated metadata location when a project is open, the local file otherwise.<para>获取已有的解包配置路径（按单一位置规则：有项目时使用统一元数据位置，无项目时使用本地文件），不解析可编辑的文本。</para></summary>
    public string? RepackConfigurationPath
    {
        get
        {
            if (!IsDirectory || IsPlaceholder) return null;
            try
            {

                var resolved = Firmware.Core.Repacking.RepackMetadata.ResolveActualMetadataPath(Path,
                    ProjectContextService.Instance.CaptureMetadataContext(Path));
                if (resolved is not null && File.Exists(resolved)) return resolved;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {

            }

            return null;
        }
    }

    /// <summary>
    /// Gets whether this node is a placeholder child (keeps the expander arrow visible for not-yet-expanded directories).
    /// <para>获取是否为占位子节点（用于让尚未展开的目录显示展开箭头）。</para>
    /// </summary>
    public bool IsPlaceholder { get; }

    /// <summary>
    /// Gets whether this node is an accepted format-conversion input; gates the explorer's "convert format"
    /// context-menu entry. The decision belongs to <see cref="ImageInputService"/>, not to the icon catalog:
    /// the glyph family and the conversion scope answer different questions.
    /// <para>获取该节点是否为可接受的格式转换输入，用作资源管理器右键「格式转换」入口的显示条件。
    /// 判定归 <see cref="ImageInputService"/> 所有而非图标目录：字形家族与转换范围回答的是两个不同问题。</para>
    /// </summary>
    public bool SupportsFormatConversion => !IsDirectory && !IsPlaceholder &&
        ImageInputService.SupportsFormatConversion(Path);

    /// <summary>
    /// Gets whether this file carries a picture suffix; gates the explorer's direct "view image" entry.
    /// The check is extension-only so binding a tree row never reads the file system.
    /// <para>获取该文件是否带图片后缀，用作资源管理器右键「查看图片」入口的显示条件。
    /// 判定只看扩展名，绑定树节点时不会访问文件系统。</para>
    /// </summary>
    public bool IsImageFile => !IsDirectory && !IsPlaceholder &&
        Services.Images.ImageFileCatalog.HasImageExtension(Path);

    /// <summary>
    /// Gets whether this node looks like a logo or splash partition image; gates the explorer's
    /// "open logo partition" entry. The check is name-only so binding a tree row never reads the file.
    /// <para>获取该节点是否像 Logo 或 splash 分区镜像，用作资源管理器右键「打开 Logo 分区」入口的显示条件。
    /// 判定只看名称，绑定树节点时不会读取文件。</para>
    /// </summary>
    public bool IsLogoPartition => !IsDirectory && !IsPlaceholder &&
        Services.Firmware.LogoPartitionCatalog.IsLogoFileName(Path);

    /// <summary>
    /// Gets whether the right-clicked node may export a Super source configuration.
    /// <para>获取右键节点是否允许导出 Super 源配置。</para>
    /// </summary>
    [ObservableProperty] private bool _canExportSuperConfig;

    /// <summary>
    /// Gets whether the right-clicked node may export a Payload source configuration.
    /// <para>获取右键节点是否允许导出 Payload 源配置。</para>
    /// </summary>
    [ObservableProperty] private bool _canExportPayloadConfig;

    /// <summary>
    /// Recomputes the source-configuration export gates for this node. Directories qualify only when they
    /// are sub-projects carrying the matching container metadata; files qualify only when their format probe
    /// identifies a Super or Payload container. Called on right-click so bindings never probe the file system
    /// while the tree is being populated.
    /// <para>重新计算该节点的源配置导出门控：目录只有携带对应容器元数据的子项目才符合；
    /// 文件只有格式探测识别为 Super 或 Payload 容器才符合。在右键时调用，避免填充树时访问文件系统。</para>
    /// </summary>
    internal void RefreshContainerConfigGates()
    {
        if (IsPlaceholder)
        {
            CanExportSuperConfig = false;
            CanExportPayloadConfig = false;
            return;
        }

        CanExportSuperConfig = CanExportContainerConfig("super");
        CanExportPayloadConfig = CanExportContainerConfig("payload");
    }

    private bool CanExportContainerConfig(string kind)
    {
        if (IsDirectory) return SourceContainerMetadataService.HasConfig(Path, kind);
        try
        {
            var format = ImageInputService.ProbeFormat(Path);
            return kind == "super" ? format == ImageFormatKind.Super : format == ImageFormatKind.Payload;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Gets the collection of child nodes, populated on the directory's first expansion.
    /// <para>获取子节点集合，在目录首次展开时填充。</para>
    /// </summary>
    public ObservableCollection<ExplorerNode> Children { get; } = [];

    /// <summary>
    /// Creates an explorer node; directory nodes pre-insert a placeholder child so the expander arrow stays visible.
    /// <para>创建资源管理器节点；目录节点会预置一个占位子节点以显示展开箭头。</para>
    /// </summary>
    /// <param name="path">The node path. <para>节点路径。</para></param>
    /// <param name="isDirectory">Whether the node is a directory. <para>是否为目录。</para></param>
    /// <param name="isPlaceholder">Whether the node is a placeholder. <para>是否为占位节点。</para></param>
    /// <param name="isProjectFolder">Whether the node is a project folder. <para>是否为项目文件夹。</para></param>
    public ExplorerNode(string path, bool isDirectory, bool isPlaceholder = false, bool isProjectFolder = false)
    {
        Path = path;
        IsDirectory = isDirectory;
        IsPlaceholder = isPlaceholder;
        IsProjectFolder = isProjectFolder;
        _name = isPlaceholder ? string.Empty : GetDisplayName(path);
        if (isDirectory && !isPlaceholder)
        {
            Children.Add(new ExplorerNode(string.Empty, isDirectory: false, isPlaceholder: true));
        }
    }

    /// <summary>
    /// Starts the one-time child scan on the directory's first expansion; the scan runs on a worker thread and
    /// applies the discovered children in one batch.
    /// <para>首次展开目录时启动唯一一次子节点扫描；扫描在工作线程执行，发现的子节点一次性批量应用。</para>
    /// </summary>
    public void EnsureChildrenLoaded()
    {
        if (_childrenLoaded || !IsDirectory || IsPlaceholder)
        {
            return;
        }

        RefreshChildren();
    }

    /// <summary>
    /// Loads the directory's children when needed and returns a task that completes after the discovered children
    /// are applied; an already loaded directory, a file or a placeholder completes immediately.
    /// <para>按需加载目录子节点，并返回发现的子节点应用完成后完成的任务；已加载目录、文件或占位节点会立即完成。</para>
    /// </summary>
    /// <returns>The in-flight load, or a completed task. <para>进行中的加载任务，或已完成的任务。</para></returns>
    internal async Task EnsureChildrenLoadedAsync()
    {
        if (_childrenLoaded || !IsDirectory || IsPlaceholder)
        {
            return;
        }

        await RefreshChildrenAsync(marshalToUi: Avalonia.Application.Current is not null).ConfigureAwait(true);

        // A newer scan for the same directory may have cancelled this one; retry once so a caller that awaits
        // this method always observes applied children instead of a placeholder-only row.
        // 同一目录的新扫描可能取消了本次扫描；此处重试一次，使等待本方法的调用方总能观察到已应用的子节点，
        // 而不是只剩占位子节点的行。
        if (!_childrenLoaded && !IsPlaceholder && IsDirectory)
        {
            await RefreshChildrenAsync(marshalToUi: Avalonia.Application.Current is not null).ConfigureAwait(true);
        }
    }

    internal void RefreshChildren()
    {
        if (!IsDirectory)
        {
            return;
        }

        if (Avalonia.Application.Current is not null)
        {
            _ = RefreshChildrenAsync(marshalToUi: true);
            return;
        }

        RefreshChildrenAsync(marshalToUi: false).GetAwaiter().GetResult();
    }

    private async Task RefreshChildrenAsync(bool marshalToUi)
    {
        _childrenRefresh?.Cancel();
        _childrenRefresh?.Dispose();
        var cancellation = new CancellationTokenSource();
        _childrenRefresh = cancellation;
        var token = cancellation.Token;
        var projectFolders = ProjectFolderPaths.ToArray();

        try
        {
            var discovered = await Task.Run(() => EnumerateChildren(projectFolders, token), token)
                .ConfigureAwait(false);
            if (token.IsCancellationRequested)
            {
                return;
            }

            if (marshalToUi)
            {
                await Avalonia.Threading.Dispatcher.UIThread
                    .InvokeAsync(() => ApplyChildren(discovered, token));
                return;
            }

            ApplyChildren(discovered, token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "Explorer",
                $"Scanning '{Path}' failed; the folder stays collapsed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_childrenRefresh, cancellation))
            {
                _childrenRefresh = null;
            }
        }
    }

    private List<DiscoveredChild> EnumerateChildren(string[] projectFolders, CancellationToken cancellationToken)
    {
        var projectFolderSet = new HashSet<string>(projectFolders, StringComparer.OrdinalIgnoreCase);
        List<DiscoveredChild> discovered = [];
        foreach (var directory in Directory.EnumerateDirectories(Path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            discovered.Add(new DiscoveredChild(directory, IsDirectory: true,
                IsProjectFolder: projectFolderSet.Contains(directory)));
        }

        foreach (var file in Directory.EnumerateFiles(Path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var extension = System.IO.Path.GetExtension(file);
            if (string.Equals(extension, ".uotan", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(extension, ".uotanfw", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            discovered.Add(new DiscoveredChild(file, IsDirectory: false, IsProjectFolder: false));
        }

        return discovered;
    }

    private void ApplyChildren(List<DiscoveredChild> discovered, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            var previous = Children.Where(child => !child.IsPlaceholder).ToDictionary(child => child.Path, comparer);
            var desired = new List<ExplorerNode>(discovered.Count);
            foreach (var child in discovered)
            {
                desired.Add(previous.TryGetValue(child.Path, out var existing)
                    && existing.IsDirectory == child.IsDirectory
                    && existing.IsProjectFolder == child.IsProjectFolder
                    ? existing
                    : new ExplorerNode(child.Path, child.IsDirectory, isProjectFolder: child.IsProjectFolder));
            }

            var retained = desired.ToHashSet();
            for (var i = Children.Count - 1; i >= 0; i--)
            {
                if (!retained.Contains(Children[i]))
                {
                    Children.RemoveAt(i);
                }
            }

            for (var i = 0; i < desired.Count; i++)
            {
                if (i < Children.Count && ReferenceEquals(Children[i], desired[i]))
                {
                    continue;
                }

                var index = Children.IndexOf(desired[i]);
                if (index >= 0)
                {
                    Children.Move(index, i);
                }
                else
                {
                    Children.Insert(i, desired[i]);
                }
            }

            _childrenLoaded = true;
            LogService.Instance.Write(LogLevel.Debug, "Explorer",
                $"Loaded {desired.Count} child(ren) under '{Path}' ({desired.Count(child => child.IsDirectory)} folder(s), {desired.Count(child => !child.IsDirectory)} file(s)).");
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Warn, "Explorer",
                $"Applying the children of '{Path}' failed; the folder stays collapsed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private readonly record struct DiscoveredChild(string Path, bool IsDirectory, bool IsProjectFolder);

    /// <summary>
    /// Re-scans children of directories that have already been loaded (syncing after external file
    /// changes); not-yet-expanded directories stay lazy. Recursively refreshes expanded descendants
    /// so the tree mirrors the disk content.
    /// <para>对已加载的目录节点重新扫描子节点（外部文件变更后同步）；未展开的目录保持惰性。
    /// 递归刷新已展开的后代目录，使树结构跟上磁盘内容。</para>
    /// </summary>
    public void RefreshDescendants()
    {
        if (!IsDirectory || !_childrenLoaded)
        {
            return;
        }

        RefreshChildren();

        foreach (var child in Children.ToArray())
        {
            child.RefreshDescendants();
        }
    }

    private static string GetDisplayName(string path)
    {
        var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(name) ? path : name;
    }
}