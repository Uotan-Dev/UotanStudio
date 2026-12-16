using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Pipeline.Delivery;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;

namespace UotanStudio.Views.Shell;

/// <summary>
/// New project form; holds local selections, outputs <see cref="Result"/> on create so the caller
/// creates the project and runs unpacking. The location shows the combined full directory
/// (<c>base/name</c>) synced with the name; a single super / payload.bin / update.bin / zip selection triggers a
/// background structure analysis whose partitions/images join the selectable list.
/// <para>新建项目配置窗口；维护表单与文件选择，通过 <see cref="CreateAsync"/> 等待调用方完成创建和解包后关闭。
/// 操作期间保留模态窗口并显示进度。位置显示组合后的完整目录（<c>基础目录/名称</c>）并随名称联动；
/// 单个 super / payload.bin / update.bin / zip 选中时在后台分析内部结构并把分区/镜像条目加入勾选列表。</para>
/// </summary>
public partial class NewProjectWindow : Window, INewProjectDialog
{
    private const double ImageRowHeight = 28;
    private const double MinimumImageColumnWidth = 240;
    private const int MaximumImageColumns = 3;
    private NewProjectImageEntry[] _images = [];
    private int _imageColumnCount;
    private bool _updatingSelection;
    private bool _updatingLocation;
    private string _baseDirectory;
    private int _analysisGeneration;
    private ContainerKind _containerKind;
    private string? _containerPath;
    private bool _isAnalyzing;
    private bool _isCreating;
    private CancellationTokenSource? _creationCancellation;
    private IReadOnlyList<ContainerEntry> _containerEntries = [];
    private string? _remoteUrl;
    private NewProjectImageEntry[]? _initialImages;

    /// <summary>Queries available bytes; replaceable by window validation without filling a real disk.</summary>
    internal Func<string, long> AvailableSpace { get; set; } = DiskSpaceEstimator.GetFreeBytes;

    /// <summary>Runs creation while the modal form displays progress.
    /// <para>在模态表单显示进度的同时执行创建。</para>
    /// </summary>
    public Func<NewProjectFormResult, Task>? CreateAsync { get; set; }
    public Func<NewProjectFormResult, CancellationToken, Task>? CreateWithCancellationAsync { get; set; }

    /// <summary>
    /// Shows the form modally against the active owner window; a no-op when no owner is available.
    /// <para>相对活动所有者窗口以模态方式显示表单；没有所有者窗口时不做任何操作。</para>
    /// </summary>
    /// <returns>A task that completes when the modal form closes. <para>模态表单关闭后完成的任务。</para></returns>
    public Task ShowDialogAsync() => ModalOverlayProvider.Current.ShowAsync<object>(
        this, new ModalOverlayOptions { Owner = DialogService.GetOwnerWindow() });

    /// <inheritdoc />
    public void SetInitialImages(IReadOnlyList<string> paths)
    {
        var entries = paths.Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(path => new NewProjectImageEntry(path)).ToArray();
        if (entries.Length == 0) return;

        _initialImages = entries;
        if (IsVisible) ApplyInitialImages();
        else Opened += OnApplyInitialImages;
    }

    private void OnApplyInitialImages(object? sender, EventArgs e)
    {
        Opened -= OnApplyInitialImages;
        Dispatcher.UIThread.Post(ApplyInitialImages, DispatcherPriority.Loaded);
    }

    private void ApplyInitialImages()
    {
        if (_initialImages is not { Length: > 0 } entries) return;
        _initialImages = null;
        SetImages(entries);
    }

    /// <summary><para>滑动窗口计量器：统计速度与剩余时间。</para>
    /// Sliding-window meter for the speed and remaining-time statistics.</summary>
    private readonly ProgressMeter _meter = new();

    /// <summary><para>转圈下方的分组负载：批次序号、阶段文本、速度与剩余时间。</para>
    /// Grouped payload shown under the spinner: batch position, stage text, speed and remaining time.</summary>
    private readonly BusyMessageModel _busy = new();

    private int _progressGeneration;

    /// <summary>Updates operation status on the UI thread.
    /// <para>在 UI 线程更新操作状态。</para>
    /// </summary>
    public void ReportProgress(string status, double? percent = null, (long Processed, long Total)? bytes = null,
        BusyMessageModel? groups = null, int index = 0, int total = 0)
    {
        if (bytes is { Total: > 0 } measured) percent = measured.Processed * 100.0 / measured.Total;
        percent = percent is { } value && double.IsFinite(value) && value >= 0 ? Math.Clamp(value, 0, 100) : null;
        OperationProgress.IsVisible = true;
        OperationProgress.IsIndeterminate = percent is null;
        OperationProgress.Value = percent ?? 0;
        MainBusyContainer.IsLoading = true;
        UpdateBusyGroups(status, bytes, groups, index, total);
    }

    /// <summary>Rebuilds the spinner groups, preferring a caller-composed payload over local composition.
    /// <para>重建转圈分组；调用方已合成时优先使用其负载，否则本地合成。</para>
    /// </summary>
    private void UpdateBusyGroups(string status, (long Processed, long Total)? bytes, BusyMessageModel? groups,
        int index, int total)
    {
        if (bytes is { } sample) _meter.Report(sample.Processed, sample.Total);
        if (groups is not null) _busy.CopyFrom(groups);
        else _busy.Update(status, _meter, index, total);
    }

    /// <summary>Clears samples and the spinner groups on stage transitions. <para>阶段切换时清空样本与转圈分组。</para></summary>
    public void ResetProgressStats()
    {
        _progressGeneration++;
        _meter.Reset();
        _busy.Clear();
    }

    /// <summary>Hides the busy overlay together with the progress bar once an operation ends.
    /// <para>操作结束时连同进度条一起隐藏忙碌遮罩。</para>
    /// </summary>
    private void StopBusy()
    {
        MainBusyContainer.IsLoading = false;
        OperationProgress.IsVisible = false;
        _busy.Clear();
    }

    /// <summary>Begins one byte-counted stage; late callbacks from earlier stages are discarded.
    /// <para>开始一个按字节计数的阶段；前一阶段的迟到回调会被丢弃。</para>
    /// </summary>
    public IProgress<(long Processed, long Total)> BeginByteProgress(string status)
    {
        ResetProgressStats();
        ReportProgress(status);
        var generation = _progressGeneration;
        return new StageProgress(sample =>
        {
            if (generation == _progressGeneration) ReportProgress(status, bytes: sample);
        });
    }

    private sealed class StageProgress(Action<(long Processed, long Total)> report) : IProgress<(long Processed, long Total)>
    {
        private readonly Lock _gate = new();
        private (long Processed, long Total) _latest;
        private bool _queued;

        public void Report((long Processed, long Total) value)
        {
            lock (_gate)
            {
                _latest = value;
                if (_queued) return;
                _queued = true;
            }
            Dispatcher.UIThread.Post(() =>
            {
                (long Processed, long Total) sample;
                lock (_gate) { sample = _latest; _queued = false; }
                report(sample);
            });
        }
    }

    /// <summary>Form result; stays null on cancel/close. <para>表单提交结果；取消或关闭时保持为空。</para></summary>
    public NewProjectFormResult? Result { get; private set; }

    /// <summary>
    /// Parameterless constructor (recognized by the XAML runtime loader): equivalent to Solution
    /// mode with the default projects root.
    /// <para>无参构造（供 XAML 运行时加载器识别）：等价于 Solution 模式 + 默认项目根目录。</para>
    /// </summary>
    public NewProjectWindow() : this(NewProjectWindowMode.Solution, null, null)
    {
    }

    /// <summary>Initializes the form: the location defaults to <c>&lt;baseDirectory&gt;/&lt;default name&gt;</c>, where the default name is the first free NewProjectN under the base directory (names in <paramref name="reservedNames"/> count as taken too).
    /// <para>初始化新建表单：位置默认 <c>&lt;baseDirectory&gt;/&lt;默认名&gt;</c>， 默认名为基础目录下第一个空闲的 NewProjectN（<paramref name="reservedNames"/> 亦视为占用）。</para></summary>
    /// <param name="mode">Semantic mode of the form.<para>表单语义模式。</para></param>
    /// <param name="baseDirectory">Default base directory; null uses the default projects root
    /// (<c>Services.AppPaths.DefaultProjectsRoot</c>, under the user's Documents folder).
    /// <para>默认基础目录；null 时使用默认项目根目录（<c>Services.AppPaths.DefaultProjectsRoot</c>，位于用户文档目录下）。</para></param>
    /// <param name="reservedNames"> <para>额外视为占用的名称（如现有子项目名）。</para>Additional taken names (e.g.
    /// existing sub-projects). </param>
    public NewProjectWindow(
        NewProjectWindowMode mode,
        string? baseDirectory,
        IEnumerable<string>? reservedNames)
    {
        InitializeComponent();
        MainBusyContainer.LoadingMessage = _busy;

        Title = LanguageService.Instance.GetString(mode == NewProjectWindowMode.Solution
            ? "Menu_NewSolution"
            : "Explorer_NewEmptySubProject");

        Closed += (_, _) => ResetProgressStats();
        Mode = mode;
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Services.AppPaths.DefaultProjectsRoot
            : baseDirectory!;
        ReservedNames = reservedNames?.ToArray() ?? [];

        ImageList.SizeChanged += (_, _) => UpdateImageColumns();
        SelectAllBox.IsCheckedChanged += OnSelectAllChanged;
        UnpackFullyBox.IsCheckedChanged += (_, _) =>
        {
            if (UnpackFullyBox.IsChecked == true) UnpackImagesBox.IsChecked = true;
            UpdateMergeOption();
        };
        UnpackImagesBox.IsCheckedChanged += (_, _) =>
        {
            if (UnpackImagesBox.IsChecked != true) UnpackFullyBox.IsChecked = false;
            UpdateMergeOption();
        };

        ProjectNameBox.TextChanging += OnProjectNameChanged;
        ProjectLocationBox.TextChanging += OnLocationTextChanged;
        Opened += (_, _) => ProjectNameBox.Focus();
        Closing += (_, e) => e.Cancel = _isCreating;
        Closed += (_, _) => { _analysisGeneration++; DetachImageHandlers(); };

        ProjectNameBox.Text = NewProjectDirectoryHelper.GetNextDefaultName(_baseDirectory, ReservedNames);
        UpdateLocationText();
        UpdateCreateEnabled();
    }

    /// <summary>Semantic mode of the form. <para>表单语义模式。</para></summary>
    public NewProjectWindowMode Mode { get; }

    /// <summary>Names treated as taken when probing the default name. <para>默认名探测时额外视为占用的名称。</para></summary>
    private string[] ReservedNames { get; }

    private async void OnBrowseLocationClick(object? sender, RoutedEventArgs e)
    {
        if (!StorageProvider.CanPickFolder) return;
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = LanguageService.Instance.GetString("NewProject_BrowseLocation"),
                AllowMultiple = false
            });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            {

                _baseDirectory = path;
                UpdateLocationText();
            }
        }
        catch (Exception ex)
        {
            await ShowPickerErrorAsync(ex);
        }
    }

    private async void OnBrowseImagesClick(object? sender, RoutedEventArgs e)
    {
        if (!StorageProvider.CanOpen) return;
        ImagePicker.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = LanguageService.Instance.GetString("NewProject_BrowseImages"),
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new FilePickerFileType(LanguageService.Instance.GetString("NewProject_ImageFiles"))
                    {
                        Patterns = BuildImagePatterns()
                    },
                    FilePickerFileTypes.All
                ]
            });
            if (files.Count == 0) return;
            var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>()
                .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray();
            if (IsVisible) SetImages([.. paths.Select(path => new NewProjectImageEntry(path))]);
        }
        catch (Exception ex)
        {
            await ShowPickerErrorAsync(ex);
        }
        finally
        {
            ImagePicker.IsEnabled = true;
        }
    }

    private Task ShowPickerErrorAsync(Exception exception) => IsVisible
        ? DialogService.ShowAsync(this, LanguageService.Instance.GetString("NewProject_PickerFailed"),
            UserError.Describe(exception), Ursa.Controls.MessageBoxIcon.Error)
        : Task.CompletedTask;

    /// <summary>
    /// Builds the image picker patterns from the registered format handlers, keeping the dialog in step with the
    /// format registry instead of maintaining a second extension list; the legacy names stay as a fallback for
    /// formats that declare no extension.
    /// <para>从已注册格式处理器构建镜像选择器模式，使对话框与格式注册表同步，而不是维护第二份扩展名列表；
    /// 无扩展名的格式保留原有名称作为回退。</para>
    /// </summary>
    /// <returns>Pattern strings, each prefixed with <c>*.</c>. <para>模式字符串，均以 <c>*.</c> 为前缀。</para></returns>
    internal static string[] BuildImagePatterns()
    {
        FirmwareFormatRegistry.RegisterAll();
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "img", "zip", "bin", "raw", "ext4", "erofs", "f2fs", "dat", "br", "super", "app", "simg", "sparse"
        };
        foreach (var extension in FirmwareFormatRegistry.ClaimedExtensions)
        {
            extensions.Add(extension);
        }

        return [.. extensions.Order(StringComparer.OrdinalIgnoreCase).Select(extension => "*." + extension)];
    }

    private async void OnGetRomClick(object? sender, RoutedEventArgs e)
    {
        var address = ImagePathsBox.Text?.Trim();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            await DialogService.ShowAsync(this, LanguageService.Instance.GetString("NewProject_GetRom"),
                LanguageService.Instance.GetString("NewProject_RemoteUrlRequired"), Ursa.Controls.MessageBoxIcon.Warning);
            return;
        }

        ImagePicker.IsEnabled = false;
        _isAnalyzing = true;
        UpdateCreateEnabled();
        MainBusyContainer.IsLoading = true;
        ResetProgressStats();
        ReportProgress(LanguageService.Instance.GetString("NewProject_Analyzing"));
        var generation = ++_analysisGeneration;
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
            var analysis = await new RemoteRomService(client).AnalyzeAsync(uri.ToString());
            if (generation != _analysisGeneration || !IsVisible) return;
            LogService.Instance.Write(LogLevel.Info, "Images",
                $"Detected remote {analysis.Kind} container with {analysis.Entries.Count} entries.");
            foreach (var entry in analysis.Entries)
            {
                LogService.Instance.Write(LogLevel.Info, "Images",
                    $"Remote container metadata: {entry.Name}, format={entry.InnerFormat ?? "unknown"}, size={entry.SizeBytes} bytes, payload={entry.FromPayload}.");
            }
            _remoteUrl = analysis.Url.ToString();
            _containerKind = analysis.Kind;
            _containerPath = null;
            _containerEntries = analysis.Entries;
            DetachImageHandlers();
            List<NewProjectImageEntry> entries = [new(uri.ToString(), "remote", isRemoteSource: true)];
            entries.AddRange(analysis.Entries.Select(entry => new NewProjectImageEntry(entry.Name, entry.Format,
                analysis.Url.ToString(), entry.FromPayload, entry.Name, entry.PayloadMemberPath)));
            _images = [.. entries];
            foreach (var image in _images) image.PropertyChanged += OnImageSelectionChanged;
            _imageColumnCount = 0;
            UpdateImageColumns();
            ImageListPanel.IsVisible = true;
            ClearImagesButton.IsVisible = true;
            UpdateSelectAll();
            ImagePathsBox.Text = analysis.Url.ToString();
            ToolTip.SetTip(ImagePathsBox, analysis.Url.ToString());
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Images",
                $"Remote container analysis failed: {ex.Message}");
            _remoteUrl = null;
            _containerKind = ContainerKind.None;
            _containerEntries = [];
            await ShowPickerErrorAsync(ex);
        }
        finally
        {
            if (generation == _analysisGeneration)
            {
                _isAnalyzing = false;
                UpdateCreateEnabled();
                StopBusy();
            }
            ImagePicker.IsEnabled = true;
        }
    }

    /// <summary>
    /// Sets list entries and refreshes columns; when exactly one plain file is present, its container
    /// structure is analyzed in the background and, on success, the list is rebuilt with grouped
    /// entries (a previous in-flight analysis is cancelled by generation).
    /// <para>设置列表条目并刷新列布局；恰好一个普通文件时在后台分析容器结构，
    /// 分析成功后以分组条目重建列表（取消前一次未完成的分析）。</para>
    /// </summary>
    private async void SetImages(NewProjectImageEntry[] images)
    {
        DetachImageHandlers();
        _images = images;
        foreach (var image in images) image.PropertyChanged += OnImageSelectionChanged;
        _imageColumnCount = 0;
        UpdateImageColumns();
        ImagePathsBox.Text = string.Join("; ", images.Select(image => image.FilePath ?? image.Name));
        ToolTip.SetTip(ImagePathsBox, ImagePathsBox.Text);
        ImageListPanel.IsVisible = images.Length > 0;
        ClearImagesButton.IsVisible = images.Length > 0;
        UpdateSelectAll();

        _containerKind = ContainerKind.None;
        _containerPath = null;
        _containerEntries = [];
        _remoteUrl = null;
        var generation = ++_analysisGeneration;
        var single = images.FirstOrDefault(image => image.FilePath is not null)?.FilePath;
        _isAnalyzing = single is not null;
        UpdateCreateEnabled();
        if (_isAnalyzing) MainBusyContainer.IsLoading = true;
        else StopBusy();
        if (single is null) return;
        ResetProgressStats();
        ReportProgress(LanguageService.Instance.GetString("NewProject_Analyzing"));
        LogService.Instance.Write(LogLevel.Info, "Images",
            $"Analyzing firmware container: {Path.GetFileName(single)}");
        try
        {
            var structure = await Task.Run(() => ContainerStructureAnalyzer.Analyze(single));
            if (generation != _analysisGeneration || !IsVisible) return;
            if (structure.Kind == ContainerKind.None)
            {
                LogService.Instance.Write(LogLevel.Warn, "Images",
                    $"No supported container structure found in {Path.GetFileName(single)}.");
            }
            else
            {
                LogService.Instance.Write(LogLevel.Info, "Images",
                    $"Detected {structure.Kind} container with {structure.Entries.Count} entries.");
                if (structure.IsTruncated)
                {
                    LogService.Instance.Write(LogLevel.Warn, "Images",
                        $"Container entry list was truncated to the maximum for {Path.GetFileName(single)}.");
                }
                foreach (var entry in structure.Entries)
                {
                    LogService.Instance.Write(LogLevel.Info, "Images",
                        $"Container metadata: {entry.Name}, format={entry.InnerFormat ?? "unknown"}, size={entry.SizeBytes} bytes, payload={entry.FromPayload}.");
                }
                var extraPlain = images
                    .Where(image => image.FilePath is not null
                        && !string.Equals(image.FilePath, single, StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                ApplyContainerStructure(single, structure, extraPlain);
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Images",
                $"Container analysis failed for {Path.GetFileName(single)}: {ex.Message}");
            if (generation == _analysisGeneration && IsVisible) await ShowPickerErrorAsync(ex);
        }
        finally
        {
            if (generation == _analysisGeneration)
            {
                _isAnalyzing = false;
                UpdateCreateEnabled();
                StopBusy();
            }
        }
    }

    /// <summary>
    /// Rebuilds the adaptive columns with an original-file copy option and selectable inner entries.
    /// <para>以原包复制选项和内部条目重建列表，复用自适应多列布局。</para>
    /// </summary>
    private void ApplyContainerStructure(string containerPath, ContainerStructure structure,
        IReadOnlyList<NewProjectImageEntry>? extraPlain = null)
    {
        DetachImageHandlers();
        _containerKind = structure.Kind;
        _containerPath = containerPath;
        _containerEntries = structure.Entries;
        var duplicateZipNames = structure.Kind == ContainerKind.Zip
            ? structure.Entries.Where(entry => !entry.FromPayload)
                .GroupBy(entry => Path.GetFileName(entry.Name.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        List<NewProjectImageEntry> entries = [new(containerPath, ContainerFormatLabel(structure))];
        entries.AddRange(structure.Entries.Select(entry =>
        {
            var fileName = Path.GetFileName(entry.Name.Replace('\\', '/'));
            var displayName = structure.Kind == ContainerKind.Zip && !entry.FromPayload && !duplicateZipNames.Contains(fileName)
                ? fileName : entry.Name;
            return new NewProjectImageEntry(entry.Name, EntryFormatLabel(entry), containerPath, entry.FromPayload, displayName, entry.PayloadMemberPath);
        }));
        if (extraPlain is { Count: > 0 })
        {
            entries.AddRange(extraPlain);
        }
        _images = [.. entries];
        foreach (var image in _images) image.PropertyChanged += OnImageSelectionChanged;
        _imageColumnCount = 0;
        UpdateImageColumns();
        UpdateSelectAll();
    }

    /// <summary>Format text shown on the container row; update.bin keeps its dotted package name and a vendor
    /// or archive container shows its own short label.
    /// <para>容器行显示的格式文本；update.bin 保留带点的包名，厂商或归档容器显示自身短标签。</para></summary>
    /// <param name="structure">Analyzed container structure. <para>已分析的容器结构。</para></param>
    /// <returns>The format column text. <para>格式列文本。</para></returns>
    private static string ContainerFormatLabel(ContainerStructure structure) => structure.Kind switch
    {
        ContainerKind.UpdateBin => "update.bin",
        ContainerKind.Vendor => structure.VendorLabel ?? "container",
        _ => structure.Kind.ToString().ToLowerInvariant()
    };

    /// <summary>
    /// Format text shown on an inner entry row: the probed content type when one was identified, falling back
    /// to the format the analyzer reported for the entry.
    /// <para>内部条目行显示的格式文本：识别出内容类型时用探测结果，否则回退到分析器为该条目上报的格式。</para>
    /// </summary>
    /// <param name="entry">Inner container entry. <para>容器内部条目。</para></param>
    /// <returns>The format column text. <para>格式列文本。</para></returns>
    private static string EntryFormatLabel(ContainerEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.InnerFormat))
        {
            return entry.Format;
        }

        return string.Equals(entry.InnerFormat, entry.Format, StringComparison.OrdinalIgnoreCase)
            ? entry.Format
            : $"{entry.Format} · {entry.InnerFormat}";
    }

    /// <summary>
    /// Splits selected container entries into ZIP members (only for ZIP containers) and partition-style names
    /// (super/payload/update.bin, or payload partitions inside a ZIP). Plain file rows travel through
    /// <see cref="NewProjectFormResult.SelectedImagePaths"/> and are ignored here.
    /// <para>把选中的容器条目拆成 ZIP 成员（仅 ZIP 容器）与分区式名称（super/payload/update.bin，或 ZIP 内 payload 分区）。
    /// 普通文件行由 <see cref="NewProjectFormResult.SelectedImagePaths"/> 承载，不在此处理。</para>
    /// </summary>
    /// <param name="selected">Selected rows from the form list. <para>表单列表中选中的行。</para></param>
    /// <param name="kind">Analyzed container kind. <para>已分析的容器类型。</para></param>
    /// <returns>ZIP member paths and partition/component names. <para>ZIP 成员路径与分区/组件名。</para></returns>
    internal static (string[] ZipMembers, string[] Partitions) SplitSelectedEntries(
        IEnumerable<NewProjectImageEntry> selected, ContainerKind kind)
    {
        var inner = selected.Where(image => image.FilePath is null).ToArray();
        return (
            [.. inner.Where(image => !image.FromPayload && kind == ContainerKind.Zip).Select(image => image.Name)],
            [.. inner.Where(image => kind != ContainerKind.Zip || image.FromPayload).Select(image => image.Name)]);
    }

    /// <summary>Localized group-header label. <para>分组头的本地化标题。</para></summary>
    private static string GroupLabelFor(ContainerKind kind, string containerPath)
    {
        var name = Path.GetFileName(containerPath);
        return kind switch
        {
            ContainerKind.Super => string.Format(LanguageService.Instance.GetString("NewProject_GroupSuperPartitions"), name),
            ContainerKind.Payload => string.Format(LanguageService.Instance.GetString("NewProject_GroupPayloadPartitions"), name),
            ContainerKind.Zip => string.Format(LanguageService.Instance.GetString("NewProject_GroupZipImages"), name),
            ContainerKind.Vendor => string.Format(LanguageService.Instance.GetString("NewProject_GroupVendorEntries"), name),
            _ => name
        };
    }

    private void UpdateImageColumns()
    {

        var rowsPerColumn = Math.Max(1, (int)Math.Floor(ImageList.Bounds.Height / ImageRowHeight));
        var widthLimit = Math.Clamp((int)(ImageList.Bounds.Width / MinimumImageColumnWidth), 1, MaximumImageColumns);
        var requiredColumns = (int)Math.Ceiling((double)_images.Length / rowsPerColumn);
        var columns = Math.Clamp(requiredColumns, 1, widthLimit);
        if (columns == _imageColumnCount) return;
        _imageColumnCount = columns;
        ImageHeaders.ItemsSource = Enumerable.Range(0, columns).ToArray();
        ImageList.ItemsSource = _images.Chunk(columns).Select(entries => new NewProjectImageRow(entries, columns)).ToArray();
    }

    private void DetachImageHandlers()
    {
        foreach (var image in _images) image.PropertyChanged -= OnImageSelectionChanged;
    }

    private void OnSelectAllChanged(object? sender, RoutedEventArgs e)
    {
        if (_updatingSelection) return;
        _updatingSelection = true;
        foreach (var image in _images) image.IsSelected = SelectAllBox.IsChecked == true;
        _updatingSelection = false;
        UpdateMergeOption();
    }

    private void OnImageSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_updatingSelection && e.PropertyName == nameof(NewProjectImageEntry.IsSelected)) UpdateSelectAll();
    }

    private void UpdateSelectAll()
    {
        _updatingSelection = true;
        SelectAllBox.IsChecked = _images.Where(image => image.IsSelectable).All(image => image.IsSelected);
        _updatingSelection = false;
        UpdateMergeOption();
    }

    /// <summary>
    /// Refreshes the visibility of the merge-my-partitions option: shown only when both unpack options
    /// are checked and the selected entries pair a system partition (a slot suffix such as system_a
    /// still names it) with at least one my_ prefixed partition of the same slot; a broken condition
    /// hides the option and resets its check state.
    /// <para>刷新「合并my_分区到system」选项的可见性：仅在勾选两个解包选项、且勾选条目里
    /// system 分区（可带槽位后缀）与至少一个同槽位的 my_ 前缀分区成对出现时显示；
    /// 条件破坏时隐藏并重置勾选。</para>
    /// </summary>
    private void UpdateMergeOption()
    {
        var partitionNames = _images.Where(image => image.IsSelectable && image.IsSelected)
            .Select(image => MyPartitionMergePlanner.DerivePartitionName(image.Name,
                _containerKind is ContainerKind.Super or ContainerKind.Payload || image.FromPayload))
            .OfType<string>();
        var offered = MyPartitionMergePlanner.ShouldOffer(
            UnpackImagesBox.IsChecked == true, UnpackFullyBox.IsChecked == true, partitionNames);
        MergeMyPartitionsBox.IsVisible = offered;
        if (!offered) MergeMyPartitionsBox.IsChecked = false;
    }

    private void OnClearImagesClick(object? sender, RoutedEventArgs e)
    {
        _analysisGeneration++;
        SetImages([]);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_isCreating)
        {
            _creationCancellation?.Cancel();
            CancelButton.Content = LanguageService.Instance.GetString("Common_Cancelling");
            CancelButton.IsEnabled = false;
            return;
        }
        Close();
    }

    /// <summary>
    /// Name changes always re-sync the location as base directory + current name.
    /// <para>名称变化时始终联动位置后缀（基础目录 + 当前名称）。</para>
    /// </summary>
    private void OnProjectNameChanged(object? sender, TextChangingEventArgs e)
    {
        UpdateCreateEnabled();
        UpdateLocationText();
    }

    private void OnLocationTextChanged(object? sender, TextChangingEventArgs e)
    {
        if (_updatingLocation) return;

        var name = ProjectNameBox.Text?.Trim();
        if (ProjectLocationBox.Text is { Length: > 0 } text)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var currentName = name ?? string.Empty;
            var strip = currentName.Length > 0
                && (text.EndsWith(Path.DirectorySeparatorChar + currentName, comparison)
                    || (Path.AltDirectorySeparatorChar != Path.DirectorySeparatorChar
                        && text.EndsWith(Path.AltDirectorySeparatorChar + currentName, comparison)));
            _baseDirectory = strip ? text[..^currentName.Length] : text;
        }
        UpdateCreateEnabled();
    }

    /// <summary>Refreshes the location display from base directory + current name. <para>按基础目录 + 当前名称刷新位置显示。</para></summary>
    private void UpdateLocationText()
    {
        var name = ProjectNameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _updatingLocation = true;
        try
        {
            ProjectLocationBox.Text = Path.Combine(_baseDirectory, name);
        }
        finally
        {
            _updatingLocation = false;
        }
    }

    private async void OnCreateClick(object? sender, RoutedEventArgs e)
    {

        if (_isAnalyzing || _isCreating || !IsFormValid()) return;

        var selected = _images.Where(image => image.IsSelectable && image.IsSelected).ToArray();
        var containerPath = _containerPath;
        var kind = _containerKind;
        var (zipMembers, partitions) = SplitSelectedEntries(selected, kind);
        Result = new NewProjectFormResult(
            ProjectNameBox.Text?.Trim() ?? string.Empty,
            ProjectLocationBox.Text?.Trim() ?? string.Empty,
            kind,
            containerPath,
            [.. selected.Where(image => image.FilePath is not null).Select(image => image.FilePath!)],
            zipMembers,
            partitions,
            UnpackImagesBox.IsChecked == true,
            UnpackFullyBox.IsChecked == true,
            selected.Any(image => image.FilePath == containerPath || image.IsRemoteSource),
            _remoteUrl,
            MergeMyPartitionsBox.IsChecked == true);
        _isCreating = true;
        UpdateCreateEnabled();
        _creationCancellation = new CancellationTokenSource();
        FormContent.IsEnabled = false;
        CancelButton.IsEnabled = true;
        MainBusyContainer.IsLoading = true;
        ResetProgressStats();
        ReportProgress(LanguageService.Instance.GetString("NewProject_CheckingSpace"));
        try
        {
            if (!await ConfirmCreationSpaceAsync(Result))
            {
                Result = null;
                StopBusy();
                return;
            }
            ReportProgress(LanguageService.Instance.GetString("NewProject_Creating"));
            if (CreateWithCancellationAsync is not null) await CreateWithCancellationAsync(Result, _creationCancellation.Token);
            else if (CreateAsync is not null) await CreateAsync(Result);
            ResetProgressStats();
            _isCreating = false;
            Close();
        }
        catch (Exception ex)
        {
            if (ex is OperationCanceledException || _creationCancellation?.IsCancellationRequested == true)
            {
                Result = null;
                ResetProgressStats();
                Close();
                return;
            }
            Result = null;
            _isCreating = false;
            CancelButton.IsEnabled = true;
            CancelButton.Content = LanguageService.Instance.GetString("Editor_Cancel");
            ResetProgressStats();
            var detail = ProjectCreationErrorText(ex);
            ReportProgress(detail, 0);
            await DialogService.ShowAsync(this, LanguageService.Instance.GetString("NewProject_CreateFailed"),
                detail, Ursa.Controls.MessageBoxIcon.Error);
        }
        finally
        {
            _isCreating = false;
            FormContent.IsEnabled = true;
            UpdateCreateEnabled();
            CancelButton.IsEnabled = true;
            CancelButton.Content = LanguageService.Instance.GetString("Editor_Cancel");
            _creationCancellation?.Dispose();
            _creationCancellation = null;
            StopBusy();
        }
    }

    private static string ProjectCreationErrorText(Exception exception) => exception is UserFacingSummaryException
        ? exception.Message
        : UserError.Describe(exception);

    private async Task<bool> ConfirmCreationSpaceAsync(NewProjectFormResult form)
    {
        var plainImages = form.ContainerKind == ContainerKind.None;
        var copyPaths = plainImages ? form.SelectedImagePaths
            : form.CopyOriginal && form.ContainerPath is not null ? [form.ContainerPath] : [];
        var selected = form.UnpackImages ? _containerEntries.Where(entry =>
            (entry.FromPayload || form.ContainerKind != ContainerKind.Zip
                ? form.SelectedPartitions : form.SelectedZipMembers).Contains(entry.Name, StringComparer.Ordinal)).ToArray() : [];
        var payloadZip = form.UnpackImages && form.ContainerKind == ContainerKind.Zip
            && form.SelectedPartitions.Length > 0 ? form.ContainerPath : null;
        var shortages = await Task.Run(() =>
        {
            var estimate = ProjectCreationSpaceEstimator.Estimate(copyPaths, selected,
                plainImages && form.UnpackImages, form.UnpackImages && form.UnpackFully, payloadZip);
            return ProjectCreationSpaceEstimator.FindShortages(form.Location, estimate, AvailableSpace);
        });
        if (shortages.Count == 0) return true;
        var language = LanguageService.Instance;
        var details = string.Join(Environment.NewLine + Environment.NewLine, shortages.Select(shortage =>
            string.Format(language.GetString("NewProject_SpaceDetails"), shortage.Directory,
                ProgressMeter.FormatSize(shortage.AvailableBytes), ProgressMeter.FormatSize(shortage.RequiredBytes))));
        return await DialogService.ConfirmAsync(this, language.GetString("NewProject_SpaceTitle"),
            string.Format(language.GetString("NewProject_SpaceWarning"), details),
            language.GetString("NewProject_SpaceContinue"), language.GetString("NewProject_SpaceCancel"));
    }

    /// <summary>
    /// Refreshes the Create button state: submitting is allowed only when both the name and the location are
    /// valid, so an incomplete form disables the button instead of showing inline error text.
    /// <para>刷新「创建」按钮的可用性：只有名称与位置都合法时才允许提交，未填写完整时直接禁用按钮，
    /// 不再在输入框下方用红字提示。</para>
    /// </summary>
    private void UpdateCreateEnabled() => CreateButton.IsEnabled = IsFormValid();

    /// <summary>
    /// Whether the form can be submitted: the name is non-empty, valid and not taken; the location is
    /// non-empty and points at a missing or empty directory.
    /// <para>表单是否可提交：名称非空且合法、未被占用，位置非空且目录不存在或为空。</para>
    /// </summary>
    private bool IsFormValid()
    {
        if (_isAnalyzing || _isCreating) return false;
        var name = ProjectNameBox.Text?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..") return false;
        if (name.AsSpan().ContainsAny(PathSearchValues.InvalidFileName) || name.IndexOfAny(['/', '\\']) >= 0) return false;
        if (ReservedNames.Contains(name, StringComparer.OrdinalIgnoreCase)) return false;
        return ProjectLocationBox.Text is { } location
            && !string.IsNullOrWhiteSpace(location)
            && NewProjectDirectoryHelper.IsDirectoryEmptyOrMissing(location);
    }
}

/// <summary>
/// New-project list entry: a plain image file, a container inner entry, or a group header.
/// <para>新建项目列表条目：普通镜像文件、容器内部条目或分组头。</para>
/// </summary>
internal sealed partial class NewProjectImageEntry : ObservableObject
{
    /// <summary>Group-header row (not selectable). <para>分组头行（不可勾选）。</para></summary>
    public static NewProjectImageEntry GroupHeader(string label) => new(label, isGroupHeader: true);

    /// <summary>Plain image-file entry. <para>普通镜像文件条目。</para></summary>
    public NewProjectImageEntry(string filePath, string format = "—", bool isRemoteSource = false)
    {
        FilePath = filePath;
        Name = Path.GetFileName(filePath);
        DisplayName = Name;
        ContainerPath = filePath;
        Format = format;
        IsRemoteSource = isRemoteSource;
    }

    /// <summary>Container inner entry (partition name or ZIP path). <para>容器内部条目（分区名或 ZIP 内路径）。</para></summary>
    public NewProjectImageEntry(string innerName, string format, string containerPath, bool fromPayload, string? displayName = null, string? payloadMemberPath = null)
    {
        FilePath = null;
        Name = innerName;
        DisplayName = displayName ?? innerName;
        ContainerPath = containerPath;
        Format = format;
        FromPayload = fromPayload;
        PayloadMemberPath = payloadMemberPath;
    }

    private NewProjectImageEntry(string label, bool isGroupHeader)
    {
        FilePath = null;
        Name = label;
        DisplayName = label;
        ContainerPath = string.Empty;
        Format = string.Empty;
        IsGroupHeader = isGroupHeader;
    }

    /// <summary>Full path of a plain image; null for inner entries and group headers. <para>普通镜像的完整路径；内部条目与分组头为 null。</para></summary>
    public string? FilePath { get; }

    /// <summary>Entry identity; ZIP members retain their full archive paths for extraction. <para>条目标识：ZIP 条目始终保留完整内部路径用于提取。</para></summary>
    public string Name { get; }

    /// <summary>ZIP filename, expanded to the full member path when filenames collide. <para>ZIP 条目默认显示文件名，重名时显示完整内部路径。</para></summary>
    public string DisplayName { get; }

    /// <summary>Owning container path (used for tooltips). <para>所属容器路径（悬停提示用）。</para></summary>
    public string ContainerPath { get; }

    /// <summary>Format column text. <para>格式列显示文本。</para></summary>
    public string Format { get; }

    /// <summary>Whether the entry is a payload partition (distinguishes ZIP members in zip mode). <para>是否来自 payload 的分区（ZIP 模式下区分 ZIP 成员与 payload 分区）。</para></summary>
    public bool FromPayload { get; }

    /// <summary>Whether this row represents the complete remote source package.
    /// <para>该行是否表示完整的远程源包。</para>
    /// </summary>
    public bool IsRemoteSource { get; }

    /// <summary>Whether this is a group-header row. <para>是否分组头行。</para></summary>
    public bool IsGroupHeader { get; }

    /// <summary>Whether the entry is selectable (group headers are not). <para>是否可勾选（分组头不可）。</para></summary>
    public bool IsSelectable => !IsGroupHeader;

    /// <summary>Tooltip: full path for plain files, container path for inner entries. <para>悬停提示：普通文件显示完整路径，内部条目显示容器路径。</para></summary>
    public string Tip => FilePath ?? ContainerPath + "!/" + (PayloadMemberPath is null ? "" : PayloadMemberPath + "!/") + Name;

    /// <summary>Containing Payload member path for the full nested location tooltip.
    /// <para>用于完整嵌套位置提示的所属 Payload 成员路径。</para>
    /// </summary>
    public string? PayloadMemberPath { get; }

    [ObservableProperty]
    private bool _isSelected = true;

    /// <inheritdoc />
    partial void OnIsSelectedChanged(bool value)
    {

        if (IsGroupHeader && value)
        {
            _isSelected = false;
        }
    }
}

internal sealed record NewProjectImageRow(NewProjectImageEntry[] Images, int ColumnCount);