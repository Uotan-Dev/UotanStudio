using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Projects;
using UotanStudio.Services.WindowsImage;

namespace UotanStudio.ViewModels.Workspace;

/// <summary>
/// Failure categories reported by the Windows image directory tree browser.
/// <para>Windows 镜像目录树浏览器上报的失败类别。</para>
/// </summary>
public enum WindowsImageTreeErrorKind
{
    /// <summary>No error.<para>无错误。</para></summary>
    None,

    /// <summary>The image path is invalid.<para>镜像路径无效。</para></summary>
    InvalidPath,

    /// <summary>The image filesystem is not supported.<para>镜像文件系统不受支持。</para></summary>
    Unsupported,

    /// <summary>The image could not be read.<para>无法读取镜像。</para></summary>
    Io,

    /// <summary>The operation was cancelled.<para>操作已取消。</para></summary>
    Cancelled,

    /// <summary>A browsing limit was exceeded.<para>超出浏览上限。</para></summary>
    LimitExceeded,

    /// <summary>An unexpected browsing failure occurred.<para>发生意外的浏览失败。</para></summary>
    Unknown,
}

/// <summary>
/// Directory tree view model hosted by the existing image workspace panel. It follows the selected
/// image, builds nodes lazily, tracks expansion and selection, and keeps bounded cancellation and error
/// state for untrusted images.
/// <para>承载于现有镜像工作区面板的目录树视图模型：跟随选中的镜像、按需构建节点、记录展开与选中状态，
/// 并为不可信镜像维护有界读取、取消与错误状态。</para>
/// </summary>
public sealed partial class WindowsImageTreeViewModel : Tool, IDisposable
{
    /// <summary>Stable dock and workspace panel key for the tree tool.<para>目录树工具的稳定停靠与工作区面板键。</para></summary>
    public const string PanelKey = "WindowsImageTree";

    private readonly Func<string, CancellationToken, Task<IWindowsImageTreeSource>> _openSource;
    private readonly Dictionary<string, WindowsImageTreeNodeViewModel> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _observesImageSelection;
    private CancellationTokenSource? _loadCts;
    private IWindowsImageTreeSource? _source;
    private bool _disposed;

    /// <summary>
    /// Creates a tree browser that does not observe the shared image selection; intended for isolated tests.
    /// <para>创建不监听共享镜像选中项的目录树浏览器，供隔离测试使用。</para>
    /// </summary>
    public WindowsImageTreeViewModel() : this(null, observeImageSelection: false)
    {
    }

    /// <summary>
    /// Creates a tree browser, optionally following the image panel selection through the shared messenger.
    /// <para>创建目录树浏览器；可选是否经共享消息总线跟随镜像面板选中项。</para>
    /// </summary>
    /// <param name="observeImageSelection">Whether to follow <see cref="ImageSelectionChangedMessage"/>. <para>是否跟随 <see cref="ImageSelectionChangedMessage"/>。</para></param>
    public WindowsImageTreeViewModel(bool observeImageSelection) : this(null, observeImageSelection)
    {
    }

    /// <summary>
    /// Creates a tree browser with an injected source opener.
    /// <para>使用注入的数据源打开器创建目录树浏览器。</para>
    /// </summary>
    /// <param name="openSource">Opens a source for an image path; null selects the real format detector. <para>按镜像路径打开数据源；为 null 时使用真实格式探测器。</para></param>
    /// <param name="observeImageSelection">Whether to follow the shared image selection. <para>是否跟随共享镜像选中项。</para></param>
    public WindowsImageTreeViewModel(
        Func<string, CancellationToken, Task<IWindowsImageTreeSource>>? openSource,
        bool observeImageSelection)
    {
        _openSource = openSource ?? WindowsImageTreeSourceFactory.OpenAsync;
        _observesImageSelection = observeImageSelection;
        RefreshCommand = new AsyncRelayCommand(token => RefreshAsync(token));
        CancelCommand = new RelayCommand(Cancel);
        CollapseAllCommand = new RelayCommand(CollapseAll);
        if (observeImageSelection)
        {
            WeakReferenceMessenger.Default.Register<WindowsImageTreeViewModel, ImageSelectionChangedMessage>(
                this, static (browser, message) => browser.OnImageSelectionChanged(message));
        }
    }

    /// <summary>Gets the root nodes of the current image.<para>获取当前镜像的根节点。</para></summary>
    public ObservableCollection<WindowsImageTreeNodeViewModel> Roots { get; } = [];

    /// <summary>Gets the command that reopens and rebuilds the current image tree.<para>获取重新打开并重建当前镜像树的命令。</para></summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Gets the command that cancels the active load.<para>获取取消当前加载的命令。</para></summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Gets the command that collapses every expanded node.<para>获取折叠所有已展开节点的命令。</para></summary>
    public IRelayCommand CollapseAllCommand { get; }

    /// <summary>Gets the canonical path of the selected node, or the root when nothing is selected.<para>获取选中节点的规范化路径；未选中时返回根目录。</para></summary>
    public string SelectedPath => SelectedNode?.Path ?? WindowsImageTreePath.Root;

    /// <summary>Gets whether an error is currently reported.<para>获取当前是否上报了错误。</para></summary>
    public bool HasError => ErrorMessageKey is not null;

    /// <summary>Gets the localized error text; the English diagnostic stays in the log.<para>获取本地化错误文本；英文诊断只写入日志。</para></summary>
    public string? ErrorMessage => ErrorMessageKey is null ? null : LanguageService.Instance.GetString(ErrorMessageKey);

    /// <summary>Gets the failure category of the active error.<para>获取当前错误的失败类别。</para></summary>
    public WindowsImageTreeErrorKind ErrorKind { get; private set; }

    /// <summary>Gets or sets whether the tree is loading nodes.<para>获取或设置目录树是否正在加载节点。</para></summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Gets or sets the locale key of the active error.<para>获取或设置当前错误的语言资源键。</para></summary>
    [ObservableProperty]
    private string? _errorMessageKey;

    /// <summary>Gets or sets the image file currently browsed.<para>获取或设置当前浏览的镜像文件。</para></summary>
    [ObservableProperty]
    private string? _imagePath;

    /// <summary>Gets or sets the number of materialized nodes.<para>获取或设置已物化的节点数。</para></summary>
    [ObservableProperty]
    private int _loadedEntryCount;

    /// <summary>Gets or sets the selected tree node.<para>获取或设置选中的树节点。</para></summary>
    [ObservableProperty]
    private WindowsImageTreeNodeViewModel? _selectedNode;

    partial void OnErrorMessageKeyChanged(string? value)
    {
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
    }

    partial void OnSelectedNodeChanged(WindowsImageTreeNodeViewModel? value)
        => OnPropertyChanged(nameof(SelectedPath));

    /// <summary>
    /// Opens an image and builds its root plus first directory level.
    /// <para>打开镜像并构建根节点与首层目录。</para>
    /// </summary>
    /// <param name="imagePath">The image file path. <para>镜像文件路径。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>A task that completes when the first level is loaded. <para>首层加载完成时完成的任务。</para></returns>
    public async Task LoadAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ObjectDisposedException.ThrowIf(_disposed, this);
        CancelActiveLoad();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = cts;
        if (_source is not null)
        {
            await _source.DisposeAsync();
            _source = null;
        }

        ResetTree();
        ImagePath = imagePath;
        IsLoading = true;
        try
        {
            var source = await _openSource(imagePath, cts.Token);
            _source = source;
            var root = RegisterNode(WindowsImageTreePath.Root, Path.GetFileName(imagePath),
                isDirectory: true, length: 0, depth: 0);
            Roots.Add(root);
            await LoadChildrenAsync(root, cts.Token);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            SetError(WindowsImageTreeErrorKind.Cancelled, "WindowsImageTree_Cancelled");
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or DirectoryNotFoundException)
        {
            SetError(WindowsImageTreeErrorKind.InvalidPath, "WindowsImageTree_InvalidPath");
            LogService.Instance.Write(LogLevel.Warn, "WindowsImageTree", $"Invalid image path: {ex.Message}");
        }
        catch (InvalidDataException ex)
        {
            SetError(WindowsImageTreeErrorKind.Unsupported, "WindowsImageTree_Unsupported");
            LogService.Instance.Write(LogLevel.Warn, "WindowsImageTree", $"Unsupported image: {ex.Message}");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase))
        {
            SetError(WindowsImageTreeErrorKind.LimitExceeded, "WindowsImageTree_LimitExceeded");
            LogService.Instance.Write(LogLevel.Warn, "WindowsImageTree", $"Browsing limit reached: {ex.Message}");
        }
        catch (Exception ex)
        {
            SetError(WindowsImageTreeErrorKind.Io, "WindowsImageTree_ErrorIo");
            LogService.Instance.Write(LogLevel.Error, "WindowsImageTree", $"Load failed: {ex}");
        }
        finally
        {
            IsLoading = false;
            if (ReferenceEquals(_loadCts, cts))
            {
                _loadCts = null;
                cts.Dispose();
            }
        }
    }

    /// <summary>
    /// Loads the children of a directory node on first expansion; repeated calls are no-ops.
    /// <para>首次展开时加载目录节点的子节点；重复调用不产生额外操作。</para>
    /// </summary>
    /// <param name="node">The directory node to expand. <para>要展开的目录节点。</para></param>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>A task that completes when the children are loaded. <para>子节点加载完成时完成的任务。</para></returns>
    public async Task ExpandAsync(WindowsImageTreeNodeViewModel node, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(node);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!node.IsDirectory || node.ChildrenLoaded || node.IsChildrenLoading)
        {
            return;
        }

        try
        {
            await LoadChildrenAsync(node, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            SetError(WindowsImageTreeErrorKind.Cancelled, "WindowsImageTree_Cancelled");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase))
        {
            SetError(WindowsImageTreeErrorKind.LimitExceeded, "WindowsImageTree_LimitExceeded");
            LogService.Instance.Write(LogLevel.Warn, "WindowsImageTree", $"Browsing limit reached: {ex.Message}");
        }
        catch (Exception ex)
        {
            SetError(WindowsImageTreeErrorKind.Io, "WindowsImageTree_ErrorIo");
            LogService.Instance.Write(LogLevel.Error, "WindowsImageTree", $"Expand failed: {ex}");
        }
    }

    /// <summary>Sets or clears the selected node.<para>设置或清空选中的节点。</para></summary>
    /// <param name="node">The node to select; null clears the selection. <para>要选中的节点；null 清空选中。</para></param>
    public void Select(WindowsImageTreeNodeViewModel? node) => SelectedNode = node;

    /// <summary>
    /// Resolves an image-relative path to a node that has already been materialized.
    /// <para>把映像相对路径解析为已物化的节点。</para>
    /// </summary>
    /// <param name="path">The path to resolve. <para>待解析的路径。</para></param>
    /// <returns>The node, or <see langword="null"/> when missing or invalid. <para>节点；不存在或路径无效时为 <see langword="null"/>。</para></returns>
    public WindowsImageTreeNodeViewModel? ResolvePath(string path)
    {
        if (!WindowsImageTreePath.TryValidate(path, out var canonical))
        {
            return null;
        }

        return _nodes.TryGetValue(canonical, out var node) ? node : null;
    }

    /// <summary>Expands every directory node already in the tree.<para>展开树中已有的全部目录节点。</para></summary>
    public void ExpandAll()
    {
        foreach (var node in _nodes.Values)
        {
            if (node.IsDirectory)
            {
                node.IsExpanded = true;
            }
        }
    }

    /// <summary>Collapses every node without discarding loaded children.<para>折叠所有节点但不丢弃已加载的子节点。</para></summary>
    public void CollapseAll()
    {
        foreach (var node in _nodes.Values)
        {
            node.IsExpanded = false;
        }
    }

    /// <summary>Cancels the active load or expansion.<para>取消当前加载或展开。</para></summary>
    public void Cancel() => _loadCts?.Cancel();

    /// <summary>Reopens the current image, when one is selected.<para>已选中镜像时重新打开当前镜像。</para></summary>
    /// <param name="cancellationToken">The cancellation token. <para>取消令牌。</para></param>
    /// <returns>A task that completes when the refresh finishes. <para>刷新完成时完成的任务。</para></returns>
    public Task RefreshAsync(CancellationToken cancellationToken = default)
        => ImagePath is { Length: > 0 } path ? LoadAsync(path, cancellationToken) : Task.CompletedTask;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_observesImageSelection)
        {
            WeakReferenceMessenger.Default.UnregisterAll(this);
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        foreach (var node in _nodes.Values)
        {
            node.PropertyChanged -= OnNodePropertyChanged;
        }

        _nodes.Clear();
        Roots.Clear();
        if (_source is not null)
        {
            _ = _source.DisposeAsync().AsTask();
            _source = null;
        }
    }

    private void OnImageSelectionChanged(ImageSelectionChangedMessage message)
    {
        var relative = message.Image?.RelativePath;
        var absolute = string.IsNullOrEmpty(relative) ? null : ProjectContextService.Instance.ResolvePath(relative);
        if (string.IsNullOrEmpty(absolute))
        {
            ResetTree();
            ImagePath = null;
            return;
        }

        _ = LoadAsync(absolute!);
    }

    private void OnNodePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WindowsImageTreeNodeViewModel.IsExpanded)
            && sender is WindowsImageTreeNodeViewModel { IsExpanded: true } node)
        {
            _ = ExpandAsync(node);
        }
    }

    private async Task LoadChildrenAsync(WindowsImageTreeNodeViewModel node, CancellationToken cancellationToken)
    {
        if (_source is null || node.ChildrenLoaded || node.IsChildrenLoading)
        {
            return;
        }

        node.IsChildrenLoading = true;
        try
        {
            await foreach (var entry in _source.EnumerateAsync(node.Path, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_nodes.Count >= WindowsImageTreeLimits.MaxNodes)
                {
                    throw new InvalidOperationException("The directory tree exceeds the safe node limit.");
                }

                var child = RegisterNode(entry.Path, entry.Name, entry.IsDirectory, entry.Length,
                    WindowsImageTreePath.GetDepth(entry.Path));
                InsertSorted(node.Children, child);
            }

            node.ChildrenLoaded = true;
            LoadedEntryCount = _nodes.Count;
        }
        finally
        {
            node.IsChildrenLoading = false;
        }
    }

    private WindowsImageTreeNodeViewModel RegisterNode(string path, string name, bool isDirectory, long length, int depth)
    {
        var node = new WindowsImageTreeNodeViewModel(path, name, isDirectory, length, depth);
        node.PropertyChanged += OnNodePropertyChanged;
        _nodes[path] = node;
        return node;
    }

    private void ResetTree()
    {
        foreach (var node in _nodes.Values)
        {
            node.PropertyChanged -= OnNodePropertyChanged;
        }

        _nodes.Clear();
        Roots.Clear();
        SelectedNode = null;
        LoadedEntryCount = 0;
        ErrorKind = WindowsImageTreeErrorKind.None;
        ErrorMessageKey = null;
        ImagePath = null;
    }

    private void SetError(WindowsImageTreeErrorKind kind, string localeKey)
    {
        ErrorKind = kind;
        ErrorMessageKey = localeKey;
    }

    private void CancelActiveLoad()
    {
        var previous = _loadCts;
        if (previous is null)
        {
            return;
        }

        previous.Cancel();
        previous.Dispose();
    }

    private static void InsertSorted(ObservableCollection<WindowsImageTreeNodeViewModel> children,
        WindowsImageTreeNodeViewModel node)
    {
        var index = 0;
        while (index < children.Count && CompareNodes(children[index], node) <= 0)
        {
            index++;
        }

        children.Insert(index, node);
    }

    private static int CompareNodes(WindowsImageTreeNodeViewModel left, WindowsImageTreeNodeViewModel right)
    {
        if (left.IsDirectory != right.IsDirectory)
        {
            return left.IsDirectory ? -1 : 1;
        }

        return string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);
    }
}