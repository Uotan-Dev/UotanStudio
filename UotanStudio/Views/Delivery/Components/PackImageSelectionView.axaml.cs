using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using UotanStudio.Firmware.OtaDelta.Dat;
using UotanStudio.Services;
using UotanStudio.Services.Delivery;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;

namespace UotanStudio.Views.Delivery.Components;

/// <summary>Shared delivery image picker; reads file sizes and holds local selections. <para>交付表单共用的镜像选择列表，读取文件大小并维护本地选择。</para></summary>
public partial class PackImageSelectionView : UserControl
{
    private readonly List<PackImageGroup> _groups = [];
    private readonly List<(PackImageGroup Project, PackImageGroup Original)> _projectOriginals = [];
    private readonly PackImageGroup _emptyGroup = new(string.Empty, []);
    private CancellationTokenSource? _load;
    private string? _solutionPath;
    private bool _attached;
    private bool _loading;
    private bool _picking;
    private int _page;
    private int _pageSize = 3;
    private int _externalGroupNumber;
    private bool _selectionNotificationPending;

    /// <summary>Whether to include original images. <para>是否显示原包镜像。</para></summary>
    [GeneratedStyledProperty]
    public partial bool ShowOriginals { get; set; }

    /// <summary>Whether to show an empty list when no image groups exist. <para>没有镜像分组时是否显示一个空列表。</para></summary>
    [GeneratedStyledProperty]
    public partial bool ShowEmptyList { get; set; }
    /// <summary>Whether files are being loaded or picked. <para>是否正在加载或选择文件。</para></summary>
    public bool IsBusy => _loading || _picking;
    /// <summary>Loading or file-picker state changed. <para>加载及文件选择状态发生变化。</para></summary>
    public event EventHandler? StateChanged;
    /// <summary>Selected images changed, including select-all, originals and project refresh. <para>所选镜像集合更新，包括全选、原包开关及项目刷新。</para></summary>
    public event EventHandler? SelectedImagesChanged;

    internal event EventHandler? LayoutChanged;
    internal bool ImagesOnRight => LayoutToggle.IsChecked == true;
    internal string? DeliveryDirectory { get; set; }

    private void OnLayoutToggleChanged(object? sender, RoutedEventArgs e) => LayoutChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Initializes the virtualized image lists. <para>初始化虚拟化镜像列表。</para></summary>
    public PackImageSelectionView()
    {
        InitializeComponent();
        ShowOriginalBox.IsCheckedChanged += (_, _) => ShowOriginals = ShowOriginalBox.IsChecked == true;
        ImageColumns.SizeChanged += (_, _) => UpdatePageSize();
        RenderGroups();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShowOriginalsProperty)
        {
            ShowOriginalBox.IsChecked = ShowOriginals;
            ApplyGroupOptions();
            UpdatePageSize();
            RenderGroups();
            QueueSelectionNotification();
        }
        else if (change.Property == ShowEmptyListProperty)
            RenderGroups();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        _ = RefreshAsync();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        _load?.Cancel();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Refreshes image paths, preserving selections for existing images. <para>刷新当前项目的镜像路径，保留仍存在的镜像选择。</para></summary>
    public async Task RefreshAsync()
    {
        if (!_attached) return;
        _load?.Cancel();
        using var request = new CancellationTokenSource();
        _load = request;
        var token = request.Token;
        var context = ProjectContextService.Instance;
        var solutionPath = context.CurrentSolutionPath;
        var projects = context.SubProjects.ToArray();
        if (_solutionPath != solutionPath)
        {
            _solutionPath = solutionPath;
            foreach (var group in _groups) ReleaseGroup(group);
            foreach (var (_, original) in _projectOriginals) ReleaseGroup(original);
            _projectOriginals.Clear();
            _groups.Clear();
            _page = 0;
            _externalGroupNumber = 0;
            RenderGroups();
        }
        _loading = true;
        LoadError.IsVisible = false;
        UpdateActions();
        try
        {
            var externalEntries = _groups.Where(group => group.IsExternal).SelectMany(group => group.Entries).ToArray();
            var deliveryDir = DeliveryDirectory;
            var discovered = await Task.Run(() => (Projects: projects.Select(project =>
            {

                if (token.IsCancellationRequested) return default;
                return (project.Name, Output: EnumerateImages(project.OutputDir, token),
                    Original: EnumerateImages(project.ImagesDir, token), DynamicPartitions: DeliveryDynamicPartitions.Read(project.RootPath));
            }).ToArray(),
                DeliveryOutputs: !string.IsNullOrWhiteSpace(deliveryDir) && Directory.Exists(deliveryDir)
                    ? EnumerateImages(deliveryDir, token, SearchOption.AllDirectories) : [],
                External: externalEntries.Select(entry => PackImageFileInfo.Read(entry.FilePath)).ToArray()), token);
            if (!_attached || token.IsCancellationRequested) return;
            var previous = _groups.Where(group => !group.IsExternal).ToArray();
            var entries = previous.SelectMany(group => group.Entries)
                .Concat(_projectOriginals.SelectMany(pair => pair.Original.Entries))
                .GroupBy(entry => entry.FilePath, PathComparer).ToDictionary(group => group.Key, group => group.First(), PathComparer);
            foreach (var group in previous) { _groups.Remove(group); ReleaseGroup(group); }
            foreach (var (_, original) in _projectOriginals) ReleaseGroup(original);
            _projectOriginals.Clear();
            var index = 0;
            foreach (var project in discovered.Projects)
            {
                var projectGroup = ObserveGroup(new PackImageGroup(project.Name,
                    project.Output.Select(path => GetEntry(path, false)))
                { DynamicPartitions = project.DynamicPartitions });
                _groups.Insert(index++, projectGroup);
                if (project.Original.Length > 0)
                {
                    var originalName = string.Format(LanguageService.Instance.GetString("PackDialog_OriginalGroup"), project.Name);
                    var originalGroup = new PackImageGroup(originalName,
                        project.Original.Select(path => GetEntry(path, true)))
                    { DynamicPartitions = project.DynamicPartitions, IsOriginalGroup = true };
                    _projectOriginals.Add((projectGroup, originalGroup));
                }
            }
            var existingPaths = _groups.SelectMany(group => group.FilePaths).ToHashSet(PathComparer);
            var deliveryOutputs = discovered.DeliveryOutputs.Where(info => !existingPaths.Contains(info.FilePath)).ToArray();
            if (deliveryOutputs.Length > 0)
            {
                var takenNames = _groups.SelectMany(group => group.Entries).Select(entry => entry.Name).ToHashSet(PathComparer);
                var label = LanguageService.Instance.GetString("PackDialog_DeliveryOutputsSource");
                _groups.Insert(index++, ObserveGroup(new PackImageGroup(LanguageService.Instance.GetString("PackDialog_DeliveryOutputs"),
                    deliveryOutputs.Select(info =>
                    {
                        var fileName = Path.GetFileName(info.FilePath);
                        var entry = entries.TryGetValue(info.FilePath, out var previousEntry)
                            ? previousEntry
                            : new PackImageEntry(info.FilePath, sourceLabel: takenNames.Contains(fileName) ? label : null);
                        entry.UpdateFileInfo(info);
                        return entry;
                    }))
                { IsDeliveryOutputs = true }));
            }
            for (var externalIndex = 0; externalIndex < externalEntries.Length; externalIndex++)
                externalEntries[externalIndex].UpdateFileInfo(discovered.External[externalIndex]);
            ApplyGroupOptions();
            UpdatePageSize();
            RenderGroups();

            PackImageEntry GetEntry(PackImageFileInfo info, bool original)
            {
                var entry = entries.TryGetValue(info.FilePath, out var previousEntry) && previousEntry.IsOriginal == original
                    ? previousEntry : new PackImageEntry(info.FilePath, original);
                entry.UpdateFileInfo(info);
                return entry;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_attached && !token.IsCancellationRequested)
            {
                LoadError.Text = UserError.DescribeInner(ex);
                LoadError.IsVisible = true;
            }
        }
        finally
        {
            if (ReferenceEquals(_load, request))
            {
                _load = null;
                _loading = false;
                UpdateActions();
            }
        }
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static bool IsSupportedImagePath(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is
            ".img" or ".bin" or ".raw" or ".simg" or ".sparse" or ".ext4" or ".erofs" or ".f2fs"
            or ".dat" or ".br" or ".zst" or ".dtb" or ".dtbo"
        || DatFileSet.IsTransferList(path);

    internal static PackImageFileInfo[] EnumerateImages(string directory, CancellationToken token,
        SearchOption searchOption = SearchOption.TopDirectoryOnly)
    {
        if (!Directory.Exists(directory)) return [];

        return [.. Directory.EnumerateFiles(directory, "*", searchOption).TakeWhile(_ => !token.IsCancellationRequested)
            .Where(IsSupportedImagePath)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(PackImageFileInfo.Read)];
    }

    private void ApplyGroupOptions()
    {
        foreach (var (project, original) in _projectOriginals)
        {
            if (ShowOriginals)
            {
                if (_groups.Contains(original)) continue;
                var projectIndex = _groups.IndexOf(project);
                if (projectIndex >= 0) _groups.Insert(projectIndex + 1, ObserveGroup(original));
            }
            else if (_groups.Remove(original))
                original.SelectionChanged -= OnGroupSelectionChanged;
        }
    }

    private void UpdatePageSize()
    {
        if (ImageColumns is null) return;
        var available = ImageColumns.Bounds.Width - 52;
        var size = Math.Clamp((int)((available + 10) / 260), 1, 6);
        if (size == _pageSize) return;
        var first = _page * _pageSize;
        _pageSize = size;
        _page = first / size;
        RenderGroups();
    }

    private void RenderGroups()
    {
        _page = Math.Clamp(_page, 0, Math.Max(0, (_groups.Count - 1) / _pageSize));
        ImageGroupsHost.Children.Clear();
        ImageGroupsHost.ColumnDefinitions.Clear();
        var template = (IDataTemplate)Resources["PackImageGroupTemplate"]!;
        IEnumerable<PackImageGroup> visibleGroups = _groups.Count == 0 && ShowEmptyList
            ? [_emptyGroup] : _groups.Skip(_page * _pageSize).Take(_pageSize);
        foreach (var group in visibleGroups)
        {
            var column = ImageGroupsHost.ColumnDefinitions.Count;
            ImageGroupsHost.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var content = new ContentControl
            {
                Content = group,
                ContentTemplate = template,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch
            };
            Grid.SetColumn(content, column);
            ImageGroupsHost.Children.Add(content);
        }
        ImageGroupsHost.IsVisible = _groups.Count > 0 || ShowEmptyList;
        ImageColumns.ColumnDefinitions[0].Width = ImageGroupsHost.IsVisible ? GridLength.Star : GridLength.Auto;
        GroupPager.IsVisible = _groups.Count > _pageSize;
        PreviousPageButton.IsEnabled = _page > 0;
        NextPageButton.IsEnabled = (_page + 1) * _pageSize < _groups.Count;
        PageLabel.Text = $"{_page + 1} / {Math.Max(1, (_groups.Count + _pageSize - 1) / _pageSize)}";
        UpdateActions();
    }

    private void UpdateActions()
    {
        AddImagesButton.IsVisible = true;
        AddImagesButton.IsEnabled = !IsBusy;
        StateChanged?.Invoke(this, EventArgs.Empty);
        QueueSelectionNotification();
    }

    private PackImageGroup ObserveGroup(PackImageGroup group)
    {
        group.SelectionChanged += OnGroupSelectionChanged;
        return group;
    }

    private void ReleaseGroup(PackImageGroup group)
    {
        group.SelectionChanged -= OnGroupSelectionChanged;
        group.Dispose();
    }

    private void OnGroupSelectionChanged(object? sender, EventArgs e) => QueueSelectionNotification();

    private void QueueSelectionNotification()
    {
        if (_selectionNotificationPending) return;
        _selectionNotificationPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _selectionNotificationPending = false;
            if (_attached) SelectedImagesChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnPreviousPageClick(object? sender, RoutedEventArgs e) { _page--; RenderGroups(); }
    private void OnNextPageClick(object? sender, RoutedEventArgs e) { _page++; RenderGroups(); }

    private async void OnAddImagesClick(object? sender, RoutedEventArgs e)
    {
        if (IsBusy || TopLevel.GetTopLevel(this) is not { StorageProvider.CanOpen: true } owner) return;
        _picking = true;
        var solutionPath = ProjectContextService.Instance.CurrentSolutionPath;
        UpdateActions();
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = LanguageService.Instance.GetString("PackDialog_AddImages"),
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType(LanguageService.Instance.GetString("NewProject_ImageFiles"))
                    { Patterns = ["*.img", "*.bin", "*.raw", "*.simg", "*.sparse", "*.ext4", "*.erofs", "*.f2fs", "*.dat", "*.br", "*.transfer.list", "*.zst", "*.dtb", "*.dtbo"] },
                    FilePickerFileTypes.All
                ]
            });
            if (!_attached || solutionPath != ProjectContextService.Instance.CurrentSolutionPath) return;
            var existing = _groups.SelectMany(group => group.FilePaths).ToHashSet(PathComparer);
            var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>()
                .Distinct(PathComparer).Where(path => !existing.Contains(path)).ToArray();
            if (paths.Length == 0) return;
            var fileInfo = await Task.Run(() => paths.Select(PackImageFileInfo.Read).ToArray());
            if (!_attached || solutionPath != ProjectContextService.Instance.CurrentSolutionPath) return;
            var name = string.Format(LanguageService.Instance.GetString("PackDialog_ExtraImages"), ++_externalGroupNumber);
            _groups.Add(ObserveGroup(new PackImageGroup(name, fileInfo.Select(info =>
            {
                var entry = new PackImageEntry(info.FilePath);
                entry.UpdateFileInfo(info);
                return entry;
            }), isExternal: true)));
            ApplyGroupOptions();
            UpdatePageSize();
            _page = (_groups.Count - 1) / _pageSize;
            RenderGroups();
        }
        catch (Exception ex)
        {
            if (_attached && owner is Window window)
                await DialogService.ShowAsync(window, LanguageService.Instance.GetString("NewProject_PickerFailed"), UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
        finally { _picking = false; UpdateActions(); }
    }

    private void OnRemoveImageGroupClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: PackImageGroup { IsExternal: true } group }) return;
        _groups.Remove(group);
        ReleaseGroup(group);
        UpdatePageSize();
        RenderGroups();
    }

    internal void SetAssignedPaths(IEnumerable<string> assigned, IEnumerable<string>? readOnlyPaths = null)
    {
        var paths = assigned.ToHashSet(PathComparer);
        var readOnly = readOnlyPaths?.ToHashSet(PathComparer);
        foreach (var entry in _groups.SelectMany(g => g.Entries))
        {
            entry.IsSelectionReadOnly = readOnly?.Contains(entry.FilePath) == true;
            entry.IsSelected = paths.Contains(entry.FilePath);
        }
    }

    internal void RestoreAssignedSources(IEnumerable<string> assigned, IEnumerable<string>? readOnlyPaths = null)
    {
        var paths = assigned.Distinct(PathComparer).ToArray();
        var pathSet = paths.ToHashSet(PathComparer);
        if (!ShowOriginals && _projectOriginals.Any(pair => pair.Original.FilePaths.Any(pathSet.Contains)))
            ShowOriginals = true;
        var existing = _groups.SelectMany(g => g.FilePaths).ToHashSet(PathComparer);
        var missing = paths.Where(p => !existing.Contains(p)).ToArray();
        if (missing.Length > 0)
        {
            var name = string.Format(LanguageService.Instance.GetString("PackDialog_ExtraImages"), ++_externalGroupNumber);
            _groups.Add(ObserveGroup(new PackImageGroup(name, missing.Select(path =>
            {
                var entry = new PackImageEntry(path);
                entry.UpdateFileInfo(PackImageFileInfo.Read(path));
                return entry;
            }), isExternal: true)));
            ApplyGroupOptions(); UpdatePageSize(); RenderGroups();
        }
        SetAssignedPaths(paths, readOnlyPaths);
    }

    /// <summary><para>移除上一次交付生成镜像分组，随后把本次导出的镜像作为独立分组加入。</para>
    /// Removes the previous delivery-outputs group, then adds this export's images as its own group.</summary>
    internal void AddDeliveryOutputs(IEnumerable<string> filePaths)
    {
        var outputImages = filePaths.Where(IsSupportedImagePath).Distinct(PathComparer).ToArray();
        if (outputImages.Length == 0) return;

        var allPaths = !string.IsNullOrWhiteSpace(DeliveryDirectory) && Directory.Exists(DeliveryDirectory)
            ? outputImages.Concat(EnumerateImages(DeliveryDirectory, CancellationToken.None, SearchOption.AllDirectories)
                .Select(info => info.FilePath)).Distinct(PathComparer).ToArray()
            : outputImages;

        var existing = _groups.Where(group => !group.IsDeliveryOutputs)
            .SelectMany(group => group.FilePaths).ToHashSet(PathComparer);
        var added = allPaths.Where(path => !existing.Contains(path)).ToArray();
        if (added.Length == 0) return;

        var previous = _groups.FirstOrDefault(group => group.IsDeliveryOutputs);
        var previousEntries = previous?.Entries.ToDictionary(entry => entry.FilePath, PathComparer);
        if (previous is not null) { _groups.Remove(previous); ReleaseGroup(previous); }

        var takenNames = _groups.SelectMany(group => group.Entries).Select(entry => entry.Name).ToHashSet(PathComparer);
        var label = LanguageService.Instance.GetString("PackDialog_DeliveryOutputsSource");
        _groups.Add(ObserveGroup(new PackImageGroup(LanguageService.Instance.GetString("PackDialog_DeliveryOutputs"),
            added.Select(path =>
            {
                var fileName = Path.GetFileName(path);
                var entry = previousEntries is not null && previousEntries.TryGetValue(path, out var prevEntry)
                    ? prevEntry
                    : new PackImageEntry(path, sourceLabel: takenNames.Contains(fileName) ? label : null);
                entry.UpdateFileInfo(PackImageFileInfo.Read(path));
                return entry;
            }))
        { IsDeliveryOutputs = true }));
        ApplyGroupOptions();
        UpdatePageSize();
        _page = (_groups.Count - 1) / _pageSize;
        RenderGroups();
    }

    /// <summary><para>按登记路径整体重建节点工作流产物分组；路径为空时移除该分组。</para>
    /// Rebuilds the node-outputs group from the recorded paths; removes the group when the list is empty.</summary>
    internal void AddNodeArtifacts(IEnumerable<string> filePaths)
    {
        var previous = _groups.FirstOrDefault(group => group.IsNodeOutputs);
        if (previous is not null) { _groups.Remove(previous); ReleaseGroup(previous); }
        var paths = filePaths.Where(IsSupportedImagePath).Distinct(PathComparer).ToArray();
        var existing = _groups.SelectMany(group => group.FilePaths).ToHashSet(PathComparer);
        var added = paths.Where(path => !existing.Contains(path)).ToArray();
        if (added.Length == 0) { ApplyGroupOptions(); return; }
        var takenNames = _groups.SelectMany(group => group.Entries).Select(entry => entry.Name).ToHashSet(PathComparer);
        var label = LanguageService.Instance.GetString("PackDialog_NodeOutputsSource");
        _groups.Add(ObserveGroup(new PackImageGroup(LanguageService.Instance.GetString("PackDialog_NodeOutputs"),
            added.Select(path =>
            {
                var fileName = Path.GetFileName(path);
                var entry = new PackImageEntry(path, sourceLabel: takenNames.Contains(fileName) ? label : null);
                entry.UpdateFileInfo(PackImageFileInfo.Read(path));
                return entry;
            }), isExternal: true)
        { IsNodeOutputs = true }));
        ApplyGroupOptions();
        UpdatePageSize();
        _page = (_groups.Count - 1) / _pageSize;
        RenderGroups();
    }

    internal PackImageSelection[] GetSelectedImages() => [.. _groups.SelectMany(group =>
        group.Entries.Where(image => image.IsSelected).Select(image => new PackImageSelection(group.Name, image.FilePath)
        { SizeBytes = image.SizeBytes, DynamicPartitions = group.DynamicPartitions }))];
}