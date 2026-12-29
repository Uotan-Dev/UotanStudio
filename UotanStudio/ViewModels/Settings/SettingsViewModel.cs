using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Mcp;
using UotanStudio.Messages;
using UotanStudio.Models;
using UotanStudio.Services;
using UotanStudio.Services.Mcp;
using UotanStudio.Services.Ui;
using UotanStudio.Services.Workspace;

namespace UotanStudio.ViewModels.Settings;

/// <summary>
/// Settings view model, managing general settings, workspace settings, flash settings, and node editor settings.
/// <para>设置视图模型，管理应用程序的通用设置、工作区设置、烧录设置和节点编辑器设置。</para>
/// </summary>
public partial class SettingsViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// Shared, in-memory AI settings.
    /// <para>共用的内存 AI 设置。</para>
    /// </summary>
    public AiSettingsViewModel Ai { get; } = new();

    /// <summary>
    /// Optional file extensions recognized by Project Explorer that can be associated with UotanStudio.
    /// <para>项目资源管理器可自动识别、并可在设置中勾选关联的文件扩展名集合。</para>
    /// </summary>
    public ObservableCollection<FileAssociationItem> FileAssociationItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileAssociationSortLabel))]
    private bool _sortFileAssociationsAlphabetically;

    /// <summary>
    /// Gets the localized label for the file-association sort toggle button.
    /// <para>获取关联文件格式排序切换按钮的本地化文本。</para>
    /// </summary>
    public string FileAssociationSortLabel => LanguageService.Instance.GetString(
        SortFileAssociationsAlphabetically ? "Settings_FileAssociationSortByName" : "Settings_FileAssociationSortByCategory");

    partial void OnSortFileAssociationsAlphabeticallyChanged(bool value) => RefreshFileAssociationOrder();

    [RelayCommand]
    private void ToggleFileAssociationSort() =>
        SortFileAssociationsAlphabetically = !SortFileAssociationsAlphabetically;

    /// <summary>
    /// Applies the selected file associations, offering elevation when required, and reports the outcome in a dialog.
    /// <para>应用选中的文件关联，在需要时提供提权，并通过弹窗报告结果。</para>
    /// </summary>
    [RelayCommand]
    private async Task SaveFileAssociationSettingsAsync()
    {
        SaveSettings();

        var selected = FileAssociationItems.Where(item => item.IsSelected).Select(item => item.Extension).ToArray();

        var result = await Task.Run(() => FileAssociationService.RegisterDetailed(selected));
        if (result.Status == FileAssociationStatus.ElevationRequired)
        {
            result = await Task.Run(() => FileAssociationElevationRunner.Run(selected));
        }

        ShowFileAssociationResult(result);
    }

    /// <summary>
    /// Shows the outcome of applying file associations, including the concrete failure reason.
    /// <para>显示应用文件关联的结果，包含具体失败原因。</para>
    /// </summary>
    /// <param name="result">The registration outcome.<para>注册结果。</para></param>
    private void ShowFileAssociationResult(FileAssociationResult result)
    {
        var owner = DialogService.GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var language = LanguageService.Instance;
        var (titleKey, icon) = result.Status switch
        {
            FileAssociationStatus.Succeeded =>
                ("Settings_FileAssociationApplySucceeded", Ursa.Controls.MessageBoxIcon.Information),
            FileAssociationStatus.ElevationRequired =>
                ("Settings_FileAssociationApplyElevation", Ursa.Controls.MessageBoxIcon.Warning),
            _ => ("Settings_FileAssociationApplyFailed", Ursa.Controls.MessageBoxIcon.Error),
        };
        var detail = result.Status == FileAssociationStatus.Succeeded
            ? string.Format(language.GetString("Settings_FileAssociationApplySucceededDetail"), result.AssociationCount)
            : result.Message;
        _ = DialogService.ShowAsync(owner, language.GetString(titleKey), detail, icon);
    }

    private void RefreshFileAssociationOrder()
    {
        if (FileAssociationItems.Count == 0)
        {
            return;
        }

        var selected = new HashSet<string>(
            FileAssociationItems.Where(item => item.IsSelected).Select(item => item.Extension),
            StringComparer.OrdinalIgnoreCase);

        PopulateFileAssociationItems(selected);
    }

    private void PopulateFileAssociationItems(HashSet<string> selected)
    {
        IEnumerable<string> ordered = SortFileAssociationsAlphabetically
            ? FileAssociationService.RecognizedExtensions.OrderBy(ext => ext, StringComparer.OrdinalIgnoreCase)
            : FileAssociationService.RecognizedExtensions;

        FileAssociationItems.Clear();
        foreach (var extension in ordered)
        {
            FileAssociationItems.Add(new FileAssociationItem(
                extension,
                selected.Contains(extension),
                _ => DebouncedSaveSettings()));
        }
    }

    private AppSettings _appSettings;

    private readonly LocalizedOptionSet _routeModeOptions =
        new("Settings_RouteModeAuto", "Settings_RouteModeServerOnly", "Settings_RouteModeDirectOnly",
            "Settings_RouteModeStartupFrozen");

    private bool _normalizingBottomBarDisplay;


    /// <summary>
    /// Gets the debug-bridge route choices shown by the route-mode combo box.
    /// <para>获取路由模式下拉框显示的调试桥路由选项。</para>
    /// </summary>
    /// <value>The localized options in mode order. <para>按模式顺序排列的本地化选项。</para></value>
    public IReadOnlyList<LocalizedOption> RouteModeOptions => _routeModeOptions.Options;

    /// <summary>
    /// Gets or sets the persisted debug-bridge route mode. The running process keeps the mode it
    /// started with, so a change is saved and a restart prompt is shown instead of applying it live.
    /// <para>获取或设置持久化的调试桥路由模式。运行中的进程保持启动时使用的模式，因此修改只会保存并弹出
    /// 重启提示，不会立即生效。</para>
    /// </summary>
    public int DeviceRouteModeIndex
    {
        get => (int)_appSettings.DeviceCommunication.RouteMode;
        set
        {
            if (value is < 0 or > 3 || DeviceRouteModeIndex == value)
            {
                return;
            }

            _appSettings.DeviceCommunication = _appSettings.DeviceCommunication with
            {
                RouteMode = (Comm.Routing.DebugBridgeRouteMode)value
            };
            OnPropertyChanged();
            DebouncedSaveSettings();
            Avalonia.Threading.Dispatcher.UIThread.Post(ShowRouteModeRestartPrompt);
        }
    }

    private void ShowRouteModeRestartPrompt()
    {
        var owner = DialogService.GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var language = LanguageService.Instance;
        _ = DialogService.ShowAsync(owner,
            language.GetString("Settings_RouteModeRestartTitle"),
            language.GetString("Settings_RouteModeRestartMessage"),
            Ursa.Controls.MessageBoxIcon.Warning);
    }


    private bool _stoppingServer;
    private string _adbServerActionKey = "Settings_ServerActionNone";
    private string? _adbServerActionError;
    private string _hdcServerActionKey = "Settings_ServerActionNone";
    private string? _hdcServerActionError;
    private CancellationTokenSource? _adbServerActionCts;
    private CancellationTokenSource? _hdcServerActionCts;

    /// <summary>Localized result of the explicit ADB server stop action, rendered to the left of its button.
    /// <para>显式停止 ADB 服务器操作的本地化结果，显示在对应停止按钮左侧。</para>
    /// </summary>
    public string AdbServerActionStatus => FormatServerActionStatus(_adbServerActionKey, _adbServerActionError);

    /// <summary>Localized result of the explicit HDC server stop action, rendered to the left of its button.
    /// <para>显式停止 HDC 服务器操作的本地化结果，显示在对应停止按钮左侧。</para>
    /// </summary>
    public string HdcServerActionStatus => FormatServerActionStatus(_hdcServerActionKey, _hdcServerActionError);

    private static string FormatServerActionStatus(string key, string? error)
        => key == "Settings_ServerActionNone"
            ? string.Empty
            : error is null
                ? LanguageService.Instance.GetString(key)
                : string.Format(LanguageService.Instance.GetString(key), error);

    private bool CanStopServer() => !_stoppingServer;

    [RelayCommand(CanExecute = nameof(CanStopServer))]
    private Task StopAdbServerAsync(CancellationToken cancellationToken)
        => StopServerAsync(ServerStopTarget.Adb, App.DeviceMonitor.StopAdbServerAsync, cancellationToken);

    [RelayCommand(CanExecute = nameof(CanStopServer))]
    private Task StopHdcServerAsync(CancellationToken cancellationToken)
        => StopServerAsync(ServerStopTarget.Hdc, App.DeviceMonitor.StopHdcServerAsync, cancellationToken);

    private static readonly TimeSpan ServerActionStatusLifetime = TimeSpan.FromSeconds(10);

    private enum ServerStopTarget
    {
        Adb,
        Hdc
    }

    private async Task StopServerAsync(
        ServerStopTarget target, Func<CancellationToken, Task> stop, CancellationToken cancellationToken)
    {
        _stoppingServer = true;
        StopAdbServerCommand.NotifyCanExecuteChanged();
        StopHdcServerCommand.NotifyCanExecuteChanged();
        SetServerActionStatus(target, "Settings_ServerStopping", null);
        try
        {
            await stop(cancellationToken);
            SetServerActionStatus(target, "Settings_ServerStopped", null);
        }
        catch (Exception ex)
        {
            SetServerActionStatus(target, "Settings_ServerStopFailed", UserError.Describe(ex));
        }
        finally
        {
            await RefreshCommunicationStatusAsync(CancellationToken.None);
            _stoppingServer = false;
            StopAdbServerCommand.NotifyCanExecuteChanged();
            StopHdcServerCommand.NotifyCanExecuteChanged();
        }

        ScheduleServerActionStatusClear(target);
    }

    private void SetServerActionStatus(ServerStopTarget target, string key, string? error)
    {
        if (target == ServerStopTarget.Adb)
        {
            _adbServerActionKey = key;
            _adbServerActionError = error;
            OnPropertyChanged(nameof(AdbServerActionStatus));
        }
        else
        {
            _hdcServerActionKey = key;
            _hdcServerActionError = error;
            OnPropertyChanged(nameof(HdcServerActionStatus));
        }
    }

    private void ScheduleServerActionStatusClear(ServerStopTarget target)
    {
        var previous = target == ServerStopTarget.Adb ? _adbServerActionCts : _hdcServerActionCts;
        previous?.Cancel();
        previous?.Dispose();

        var cts = new CancellationTokenSource();
        if (target == ServerStopTarget.Adb)
        {
            _adbServerActionCts = cts;
        }
        else
        {
            _hdcServerActionCts = cts;
        }

        _ = ClearServerActionStatusAfterDelayAsync(target, cts.Token);
    }

    private async Task ClearServerActionStatusAfterDelayAsync(ServerStopTarget target, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(ServerActionStatusLifetime, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            SetServerActionStatus(target, "Settings_ServerActionNone", null);
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => SetServerActionStatus(target, "Settings_ServerActionNone", null));
        }
    }

    private string _adbServerStatusKey = "Settings_ServerUnchecked";
    private string _hdcServerStatusKey = "Settings_ServerUnchecked";

    /// <summary>Localized result of the latest ADB endpoint probe.
    /// <para>最近一次 ADB 端点探测的本地化结果。</para>
    /// </summary>
    public string AdbServerStatus => LanguageService.Instance.GetString(_adbServerStatusKey);

    /// <summary>Localized result of the latest HDC endpoint probe.
    /// <para>最近一次 HDC 端点探测的本地化结果。</para>
    /// </summary>
    public string HdcServerStatus => LanguageService.Instance.GetString(_hdcServerStatusKey);

    [RelayCommand]
    private async Task RefreshCommunicationStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            var adb = Task.Run(
                () => ProbeServerStatusAsync(Comm.DeviceCommunicationConfiguration.ProbeAdbServerAsync, cancellationToken),
                cancellationToken);
            var hdc = Task.Run(
                () => ProbeServerStatusAsync(Comm.DeviceCommunicationConfiguration.ProbeHdcServerAsync, cancellationToken),
                cancellationToken);
            await Task.WhenAll(adb, hdc);
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _adbServerStatusKey = await adb;
            _hdcServerStatusKey = await hdc;
            OnPropertyChanged(nameof(AdbServerStatus));
            OnPropertyChanged(nameof(HdcServerStatus));
            OnPropertyChanged(nameof(FileAssociationSortLabel));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private static async Task<string> ProbeServerStatusAsync(Func<CancellationToken, Task<bool>> probe, CancellationToken cancellationToken)
    {
        try
        {
            return await probe(cancellationToken) ? "Settings_ServerListening" : "Settings_ServerAbsent";
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return "Settings_ServerUnknown";
        }
    }

    /// <summary>Gets or sets the comma-separated partitions skipped by default during readback.
    /// <para>获取或设置回读时默认跳过的逗号分隔分区列表。</para>
    /// </summary>
    [ObservableProperty]
    private string _readbackSkipPartitions = FlashProtocolCatalog.DefaultReadbackSkipPartitions;

    /// <summary>Whether to show advanced flashing settings.<para>是否显示烧录高级设置。</para></summary>
    [ObservableProperty]
    private bool _flashExpertMode;

    partial void OnFlashExpertModeChanged(bool value) => DebouncedSaveSettings();

    partial void OnReadbackSkipPartitionsChanged(string value)
    {
        if (!_loading)
        {
            DebouncedSaveSettings();
        }
    }

    /// <summary>Maximum concurrent firmware workers, applied to newly started operations.
    /// <para>固件并发工作线程上限，仅作用于新启动的操作。</para>
    /// </summary>
    public int FirmwareParallelism
    {
        get => _appSettings.FirmwareParallelism;
        set
        {
            var workers = Math.Clamp(value, 1, Core.FirmwareParallelism.MaximumWorkers);
            if (_appSettings.FirmwareParallelism == workers) return;
            _appSettings.FirmwareParallelism = workers;
            Core.FirmwareParallelism.Workers = workers;
            OnPropertyChanged();
            DebouncedSaveSettings();
        }
    }

    private CancellationTokenSource? _saveCts;
    private bool _disposed;
    private bool _loading;

    /// <summary>
    /// Gets the list of available languages, dynamically retrieved from the language service.
    /// <para>获取可用语言列表，从语言服务动态获取。</para>
    /// </summary>
    public ObservableCollection<LanguageInfo> Languages { get; }

    /// <summary>
    /// Gets the list of available theme modes.
    /// <para>获取可用主题模式列表。</para>
    /// </summary>
    public List<ThemeMode> Themes { get; } =
        [ThemeMode.System, ThemeMode.Light, ThemeMode.Dark];

    /// <summary>
    /// Gets the ordered flash protocol display preferences shown in the flash settings section.
    /// <para>获取烧录设置区域显示的有序烧录协议偏好。</para>
    /// </summary>
    public ObservableCollection<DisplayPreferenceItem> FlashProtocolDisplayItems { get; } = [];

    /// <summary>
    /// Gets the ordered bottom navigation display preferences.
    /// <para>获取有序的底栏导航显示偏好。</para>
    /// </summary>
    public ObservableCollection<DisplayPreferenceItem> BottomBarDisplayItems { get; } = [];

    /// <summary>
    /// Gets the MCP server connection list (data source for the MCP settings section).
    /// <para>获取 MCP 服务器连接列表（MCP 设置区块数据源）。</para>
    /// </summary>
    public ObservableCollection<McpClientServerConfig> McpServers { get; } = [];

    /// <summary>
    /// Gets the MCP transport kind list (data source for the transport combo box).
    /// <para>获取 MCP 传输类型列表（传输下拉框数据源）。</para>
    /// </summary>
    public IReadOnlyList<McpTransportKind> McpTransportKinds { get; } = Enum.GetValues<McpTransportKind>();

    /// <summary>
    /// Gets or sets whether to expose this application's firmware capabilities as an MCP server.
    /// <para>获取或设置是否把本应用的固件能力暴露为 MCP 服务器。</para>
    /// </summary>
    public bool McpExposeEnabled
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Gets or sets whether a preserved EROFS rebuild searches the compression estimates captured at extraction
    /// for the smallest image.
    /// <para>获取或设置 EROFS 受保留重建是否在解包时采集的压缩估算之间搜索最小镜像。</para>
    /// </summary>
    public bool ErofsRebuildOptimization
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                FileSystem.Erofs.Builder.ErofsBuildDefaults.RebuildOptimization = value;
                DebouncedSaveSettings();
            }
        }
    }

    /// <summary>
    /// Gets or sets the MCP server exposure port (clamped to the valid port range).
    /// <para>获取或设置 MCP 服务器暴露端口（限制在有效端口范围内）。</para>
    /// </summary>
    public int McpExposePort
    {
        get;
        set => SetProperty(ref field, Math.Clamp(value, 1, 65535));
    } = AppSettings.DefaultMcpExposePort;

    /// <summary>
    /// Gets or sets the filesystem root the embedded MCP server confines client paths to; empty means unrestricted.
    /// <para>获取或设置内嵌 MCP 服务器的文件沙箱根目录；空字符串表示不限制根目录。</para>
    /// </summary>
    public string McpExposeRootDirectory
    {
        get;
        set => SetProperty(ref field, value?.Trim() ?? string.Empty);
    } = string.Empty;

    /// <summary>
    /// Gets or sets whether the embedded MCP server exposes the flashing, wiping and reboot tools (off by default).
    /// <para>获取或设置内嵌 MCP 服务器是否暴露刷写、擦除、重启类工具（默认关闭）。</para>
    /// </summary>
    public bool McpExposeAllowFlash
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>
    /// Picks the sandbox root directory for the embedded MCP server; keeps the current value when the platform
    /// has no folder picker or the user cancels.
    /// <para>选择内嵌 MCP 服务器的沙箱根目录；平台没有目录选择器或用户取消时保持原值。</para>
    /// </summary>
    [RelayCommand]
    private async Task BrowseMcpRootAsync()
    {
        if (TopLevelExtensions.GetTopLevel() is not { StorageProvider.CanPickFolder: true } topLevel)
        {
            return;
        }

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = LanguageService.Instance.GetString("Settings_McpExposeRootPick"),
            AllowMultiple = false
        });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { Length: > 0 } path)
        {
            McpExposeRootDirectory = path;
        }
    }

    /// <summary>
    /// Gets the language preview text, dynamically updated based on the current language.
    /// <para>获取语言预览文本，根据当前语言动态更新。</para>
    /// </summary>
    public string LanguagePreviewText => LanguageService.Instance.GetString("Settings_LanguagePreviewText");

    /// <summary>
    /// Gets or sets the selected language information.
    /// <para>获取或设置选中的语言信息。</para>
    /// </summary>
    public LanguageInfo SelectedLanguage
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _loading)
            {
                return;
            }

            ApplyLanguageInfo(value);
            OnPropertyChanged(nameof(LanguagePreviewText));
            DebouncedSaveSettings();
        }
    } = LanguageInfo.SystemLanguage;

    /// <summary>
    /// Gets or sets the selected theme mode.
    /// <para>获取或设置选中的主题模式。</para>
    /// </summary>
    public ThemeMode SelectedThemeMode
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || _loading)
            {
                return;
            }

            OnPropertyChanged(nameof(IsLightTheme));
            OnPropertyChanged(nameof(IsDarkTheme));
            OnPropertyChanged(nameof(IsSystemTheme));
            WeakReferenceMessenger.Default.Send(new ThemeChangedMessage(value));
            DebouncedSaveSettings();
        }
    }

    /// <summary>
    /// Gets or sets whether the light theme is selected (for RadioButton binding).
    /// <para>获取或设置是否为浅色主题（用于 RadioButton 绑定）。</para>
    /// </summary>
    public bool IsLightTheme
    {
        get => SelectedThemeMode == ThemeMode.Light;
        set
        {
            if (value && SelectedThemeMode != ThemeMode.Light)
            {
                SelectedThemeMode = ThemeMode.Light;
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the dark theme is selected (for RadioButton binding).
    /// <para>获取或设置是否为深色主题（用于 RadioButton 绑定）。</para>
    /// </summary>
    public bool IsDarkTheme
    {
        get => SelectedThemeMode == ThemeMode.Dark;
        set
        {
            if (value && SelectedThemeMode != ThemeMode.Dark)
            {
                SelectedThemeMode = ThemeMode.Dark;
            }
        }
    }

    /// <summary>
    /// Gets or sets whether to follow the system theme (for RadioButton binding).
    /// <para>获取或设置是否跟随系统主题（用于 RadioButton 绑定）。</para>
    /// </summary>
    public bool IsSystemTheme
    {
        get => SelectedThemeMode == ThemeMode.System;
        set
        {
            if (value && SelectedThemeMode != ThemeMode.System)
            {
                SelectedThemeMode = ThemeMode.System;
            }
        }
    }

    /// <summary>
    /// Gets or sets whether auto-save is enabled.
    /// <para>获取或设置是否启用自动保存。</para>
    /// </summary>
    public bool AutoSave
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                DebouncedSaveSettings();
            }
        }
    }

    /// <summary>
    /// Gets or sets whether the next start requests the Vulkan rendering backend ahead of the platform default.
    /// The running process keeps the backend it started with, so a change is saved and a restart prompt is shown.
    /// <para>获取或设置下次启动是否优先请求 Vulkan 渲染后端。运行中的进程保持启动时使用的后端，因此修改只会保存并弹出重启提示。</para>
    /// </summary>
    public bool ForceVulkanRenderingBackend
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                _appSettings.ForceVulkanRenderingBackend = value;
                DebouncedSaveSettings();
                if (!_loading)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(ShowVulkanRestartPrompt);
                }
            }
        }
    }

    /// <summary>
    /// Prompts that the saved Vulkan preference takes effect only after the process restarts.
    /// <para>提示已保存的 Vulkan 偏好仅在进程重启后生效。</para>
    /// </summary>
    private void ShowVulkanRestartPrompt()
    {
        var owner = DialogService.GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var language = LanguageService.Instance;
        _ = DialogService.ShowAsync(owner,
            language.GetString("Settings_ForceVulkanRestartTitle"),
            language.GetString("Settings_ForceVulkanRestartMessage"),
            Ursa.Controls.MessageBoxIcon.Warning);
    }

    /// <summary>
    /// Gets or sets whether debug mode is enabled (when on, logs show Trace/Debug level diagnostic details).
    /// <para>获取或设置是否启用调试模式（开启后日志显示 Trace/Debug 级别详细诊断信息）。</para>
    /// </summary>
    public bool DebugMode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                LogService.Instance.ApplyDebugMode(value);
                DebouncedSaveSettings();
            }
        }
    }

    /// <summary>
    /// Gets or sets whether UotanStudio checks for updates automatically on startup.
    /// <para>获取或设置是否在启动时自动检查更新。</para>
    /// </summary>
    public bool AutoCheckUpdates
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                DebouncedSaveSettings();
            }
        }
    }

    /// <summary>
    /// Initializes the settings view model, loading settings from the persistence service and initializing all properties.
    /// <para>初始化设置视图模型，从持久化服务加载设置并初始化所有属性。</para>
    /// </summary>
    public SettingsViewModel() : this(SettingsPersistenceService.Instance.LoadSettings(), applyLanguage: true)
    {
    }

    internal SettingsViewModel(AppSettings settings, bool applyLanguage)
    {
        _appSettings = settings;

        Languages = new ObservableCollection<LanguageInfo>(LanguageService.Instance.AvailableLanguages);

        InitializeFromAppSettings(_appSettings, applyLanguage);

        RefreshHardwareAccelerationOptions();
        _ = RefreshToolboxAsync();

        LanguageService.Instance.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>
    /// Initializes all property values from an <see cref="AppSettings"/> instance.
    /// <para>从 <see cref="AppSettings"/> 实例初始化所有属性值。</para>
    /// </summary>
    /// <param name="settings">
    /// The application settings instance to load from.
    /// <para>要加载的应用程序设置实例。</para>
    /// </param>
    /// <param name="applyLanguage">Whether the loaded language still needs to be applied. <para>是否需要应用已加载的语言。</para></param>
    private void InitializeFromAppSettings(AppSettings settings, bool applyLanguage = true)
    {
        _loading = true;
        try
        {
            Core.FirmwareParallelism.Workers = settings.FirmwareParallelism;
            FileSystem.Erofs.Builder.ErofsBuildDefaults.RebuildOptimization = settings.ErofsRebuildOptimization;

            ErofsRebuildOptimization = settings.ErofsRebuildOptimization;
            SelectedLanguage = string.IsNullOrEmpty(settings.CultureName)
                ? LanguageInfo.SystemLanguage
                : LanguageService.Instance.AvailableLanguages.FirstOrDefault(l => l.CultureName == settings.CultureName)
                  ?? new LanguageInfo(settings.CultureName, settings.CultureName, settings.CultureName);
            SelectedThemeMode = settings.ThemeMode;
            AutoSave = settings.AutoSave;
            DebugMode = settings.DebugMode;
            AutoCheckUpdates = settings.AutoCheckUpdates;
            FlashExpertMode = settings.FlashExpertMode;
            ReadbackSkipPartitions = settings.FlashReadbackSkipPartitions;

            FlashProtocolDisplayItems.Clear();
            foreach (var preference in FlashProtocolCatalog.Normalize(settings.FlashProtocolDisplay))
            {
                FlashProtocolDisplayItems.Add(new DisplayPreferenceItem(
                    preference.Key,
                    FlashProtocolCatalog.GetTitleKey(preference.Key),
                    "Settings_ProtocolVisible",
                    preference.Visible,
                    _ => DebouncedSaveSettings(),
                    MoveFlashProtocol));
            }

            BottomBarDisplayItems.Clear();
            foreach (var preference in BottomBarCatalog.Normalize(settings.BottomBarDisplay))
            {
                BottomBarDisplayItems.Add(new DisplayPreferenceItem(
                    preference.Key,
                    BottomBarCatalog.GetTitleKey(preference.Key),
                    "Settings_BottomBarVisible",
                    preference.Visible,
                    OnBottomBarVisibilityChanged,
                    MoveBottomBar));
            }

            RefreshBottomBarVisibilityLocks();

            var associatedSet = new HashSet<string>(
                settings.AssociatedFileExtensions,
                StringComparer.OrdinalIgnoreCase);
            PopulateFileAssociationItems(associatedSet);

            ForceVulkanRenderingBackend = settings.ForceVulkanRenderingBackend;

            LogService.Instance.ApplyDebugMode(settings.DebugMode);

            if (applyLanguage)
            {
                ApplyLanguageInfo(SelectedLanguage);
            }

            McpServers.Clear();
            foreach (var server in settings.McpServers)
            {
                McpServers.Add(new McpClientServerConfig
                {
                    Name = server.Name,
                    Transport = server.Transport,
                    Command = server.Command,
                    Arguments = server.Arguments,
                    Url = server.Url,
                    Enabled = server.Enabled
                });
            }

            McpExposeEnabled = settings.McpExposeEnabled;
            McpExposePort = settings.McpExposePort is > 0 and <= 65535 ? settings.McpExposePort : AppSettings.DefaultMcpExposePort;
            McpExposeRootDirectory = settings.McpExposeRootDirectory?.Trim() ?? string.Empty;
            McpExposeAllowFlash = settings.McpExposeAllowFlash;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// Applies the language setting based on the language information.
    /// <para>根据语言信息应用语言设置。</para>
    /// </summary>
    /// <param name="languageInfo">
    /// The language information.
    /// <para>语言信息。</para>
    /// </param>
    private void ApplyLanguageInfo(LanguageInfo languageInfo)
    {
        if (languageInfo.IsSystemLanguage)
        {
            LanguageService.Instance.InitializeFromSystemLanguage();
        }
        else if (!string.IsNullOrEmpty(languageInfo.CultureName))
        {
            LanguageService.Instance.ApplyLanguage(languageInfo.CultureName);
        }
    }

    /// <summary>
    /// Saves settings with a debounced strategy, persisting after 500ms of no changes.
    /// <para>使用防抖策略延迟保存设置，在 500 毫秒无变更后执行持久化。</para>
    /// </summary>
    private void DebouncedSaveSettings()
    {
        if (_loading)
        {
            return;
        }

        var oldCts = _saveCts;
        _saveCts = new CancellationTokenSource();
        oldCts?.Cancel();
        oldCts?.Dispose();

        _ = DebouncedSaveSettingsAsync(_saveCts.Token);
    }

    /// <summary>
    /// Async implementation of debounced save, waiting for the specified duration before saving.
    /// <para>防抖保存的异步实现，等待指定时间后执行保存。</para>
    /// </summary>
    /// <param name="cancellationToken">
    /// Cancellation token to cancel this save operation.
    /// <para>用于取消本次保存操作的取消令牌。</para>
    /// </param>
    private async Task DebouncedSaveSettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(500, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        SaveSettings();
    }

    /// <summary>
    /// Syncs current property values to <see cref="AppSettings"/> and saves via the persistence service, then shows a toast notification.
    /// <para>将当前属性值同步到 <see cref="AppSettings"/> 并通过持久化服务保存，同时显示 Toast 通知。</para>
    /// </summary>
    private void SaveSettings()
    {
        _appSettings.CultureName = SelectedLanguage.IsSystemLanguage ? string.Empty : SelectedLanguage.CultureName;
        _appSettings.ThemeMode = SelectedThemeMode;
        _appSettings.AutoSave = AutoSave;
        _appSettings.DebugMode = DebugMode;
        _appSettings.AutoCheckUpdates = AutoCheckUpdates;
        _appSettings.ErofsRebuildOptimization = ErofsRebuildOptimization;
        _appSettings.FlashExpertMode = FlashExpertMode;
        _appSettings.FlashReadbackSkipPartitions = ReadbackSkipPartitions;
        _appSettings.FlashProtocolDisplay = [.. FlashProtocolDisplayItems.Select(item => item.ToPreference())];
        _appSettings.BottomBarDisplay = [.. BottomBarDisplayItems.Select(item => item.ToPreference())];
        _appSettings.ForceVulkanRenderingBackend = ForceVulkanRenderingBackend;

        var latest = SettingsPersistenceService.Instance.LoadSettings();
        _appSettings.RecentProjects = latest.RecentProjects;
        _appSettings.FavoriteNodeTypes = latest.FavoriteNodeTypes;
        _appSettings.ExpandedNodeCategories = latest.ExpandedNodeCategories;
        _appSettings.PairedNetworkTargets = latest.PairedNetworkTargets;
        _appSettings.MainWindowPlacement = latest.MainWindowPlacement;
        _appSettings.ExpandedFlashSections = latest.ExpandedFlashSections;

        _appSettings.McpServers = [.. McpServers];
        _appSettings.McpExposeEnabled = McpExposeEnabled;
        _appSettings.McpExposePort = McpExposePort;
        _appSettings.McpExposeRootDirectory = McpExposeRootDirectory;
        _appSettings.McpExposeAllowFlash = McpExposeAllowFlash;
        _appSettings.AssociatedFileExtensions = [.. FileAssociationItems.Where(item => item.IsSelected).Select(item => item.Extension)];

        var saved = SettingsPersistenceService.Instance.TrySaveSettings(_appSettings, out var error);
        WeakReferenceMessenger.Default.Send(new SettingsSaveCompletedMessage(saved, error));

        if (saved)
        {
            McpExposureService.Instance.Apply(McpExposeEnabled, McpExposePort, McpExposeRootDirectory, McpExposeAllowFlash);
            McpClientConnectionService.Instance.Apply(McpServers);
        }
    }

    internal void FlushPendingSave()
    {
        if (_saveCts is null) return;
        _saveCts.Cancel();
        SaveSettings();
    }

    /// <summary>
    /// Listens to language service change events and updates language-related properties.
    /// <para>监听语言服务变更事件，更新语言相关属性。</para>
    /// </summary>
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(LanguagePreviewText));
        OnPropertyChanged(nameof(AdbServerActionStatus));
        OnPropertyChanged(nameof(HdcServerActionStatus));
        OnPropertyChanged(nameof(AdbServerStatus));
        OnPropertyChanged(nameof(HdcServerStatus));
        OnPropertyChanged(nameof(FileAssociationSortLabel));
        foreach (var item in FlashProtocolDisplayItems.Concat(BottomBarDisplayItems))
        {
            item.RefreshLocalizedText();
        }
        RefreshToolboxLocalizedState();
        foreach (var member in DevelopmentMembers.All)
        {
            member.RefreshLocalizedText();
        }
        foreach (var link in FriendlyLinks.All)
        {
            link.RefreshLocalizedText();
        }
    }

    /// <summary>
    /// Keeps at least one bottom-bar item visible and persists the updated preference list.
    /// <para>确保至少保留一个可见底栏项，并持久化更新后的偏好。</para>
    /// </summary>
    /// <param name="changed">The item whose visibility changed.<para>可见性发生变化的项。</para></param>
    private void OnBottomBarVisibilityChanged(DisplayPreferenceItem changed)
    {
        if (_loading || _normalizingBottomBarDisplay)
        {
            return;
        }

        if (!changed.IsVisible && !BottomBarDisplayItems.Any(item => item.IsVisible))
        {
            _normalizingBottomBarDisplay = true;
            try
            {
                changed.IsVisible = true;
            }
            finally
            {
                _normalizingBottomBarDisplay = false;
            }
        }

        RefreshBottomBarVisibilityLocks();
        DebouncedSaveSettings();
    }

    private void RefreshBottomBarVisibilityLocks()
    {
        var visibleItems = BottomBarDisplayItems.Where(item => item.IsVisible).ToArray();
        var lastVisible = visibleItems.Length == 1 ? visibleItems[0] : null;
        foreach (var item in BottomBarDisplayItems)
        {
            item.CanChangeVisibility = !ReferenceEquals(item, lastVisible);
        }
    }

    private void MoveBottomBar(DisplayPreferenceItem item, int offset) =>
        MoveDisplayPreference(BottomBarDisplayItems, item, offset);

    private void MoveFlashProtocol(DisplayPreferenceItem item, int offset) =>
        MoveDisplayPreference(FlashProtocolDisplayItems, item, offset);

    private void MoveDisplayPreference(
        ObservableCollection<DisplayPreferenceItem> items,
        DisplayPreferenceItem? item,
        int offset)
    {
        if (item is null)
        {
            return;
        }

        var current = items.IndexOf(item);
        var target = current + offset;
        if (current < 0 || target < 0 || target >= items.Count)
        {
            return;
        }

        items.Move(current, target);
        DebouncedSaveSettings();
    }

    /// <summary>
    /// Switches to the workspace and opens the packing settings panel in the left tool dock.
    /// <para>切换到工作区，并在左侧工具停靠区打开打包设置面板。</para>
    /// </summary>
    [RelayCommand]
    private void OpenPackingSettings()
    {
        WeakReferenceMessenger.Default.Send(new NavigateToTabMessage(NavigationTarget.Workspace));
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () => WorkspacePanelService.Instance.Show(WorkspacePanelService.ProjectSetting),
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Adds a default MCP server config (HTTP transport).
    /// <para>添加一条默认的 MCP 服务器配置（HTTP 传输）。</para>
    /// </summary>
    [RelayCommand]
    private void AddMcpServer()
    {
        var index = McpServers.Count + 1;
        McpServers.Add(new McpClientServerConfig
        {
            Name = $"MCP Server {index}",
            Transport = McpTransportKind.Http,
            Url = "http://localhost:8080/mcp",
            Enabled = true
        });
    }

    /// <summary>
    /// Removes the given MCP server config.
    /// <para>删除指定的 MCP 服务器配置。</para>
    /// </summary>
    /// <param name="server">The server config to remove. <para>要删除的服务器配置。</para></param>
    [RelayCommand]
    private void RemoveMcpServer(McpClientServerConfig? server)
    {
        if (server is not null)
        {
            McpServers.Remove(server);
        }
    }

    /// <summary>
    /// Saves the MCP settings: writes the connection list plus the exposure toggle, port, sandbox root and
    /// flash gate into the application settings and persists them; a successful save immediately starts,
    /// re-targets or stops the embedded MCP server per the new configuration.
    /// <para>保存 MCP 设置：把连接列表与暴露开关、端口、沙箱根目录、刷写门控写入应用设置并持久化；保存成功后
    /// 立即按新配置启动、换配置或停止内嵌 MCP 服务器。</para>
    /// </summary>
    [RelayCommand]
    private void SaveMcpSettings() => SaveSettings();

    /// <summary>
    /// Resets all settings to default values, reloads them, and notifies of theme changes.
    /// <para>重置所有设置为默认值，重新加载并通知主题变更。</para>
    /// </summary>
    [RelayCommand]
    private void ResetToDefaults()
    {
        Ai.Reset();
        _appSettings = SettingsPersistenceService.Instance.ResetToDefaults();

        _loading = true;
        try
        {
            Languages.Clear();
            foreach (var lang in LanguageService.Instance.AvailableLanguages)
            {
                Languages.Add(lang);
            }
        }
        finally
        {
            _loading = false;
        }

        InitializeFromAppSettings(_appSettings);
        RefreshHardwareAccelerationOptions();
        _ = RefreshToolboxAsync();
        McpExposureService.Instance.Apply(McpExposeEnabled, McpExposePort, McpExposeRootDirectory, McpExposeAllowFlash);

        OnPropertyChanged(string.Empty);
        WeakReferenceMessenger.Default.Send(new ThemeChangedMessage(SelectedThemeMode));
    }

    /// <summary>
    /// Releases all resources, including cancellation token sources and event subscriptions.
    /// <para>释放所有资源，包括取消令牌源和事件订阅。</para>
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Core method for releasing resources.
    /// <para>释放资源的核心方法。</para>
    /// </summary>
    /// <param name="disposing">
    /// Whether to release managed resources.
    /// <para>是否释放托管资源。</para>
    /// </param>
    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        if (disposing)
        {
            _saveCts?.Cancel();
            _saveCts?.Dispose();
            _adbServerActionCts?.Cancel();
            _adbServerActionCts?.Dispose();
            _adbServerActionCts = null;
            _hdcServerActionCts?.Cancel();
            _hdcServerActionCts?.Dispose();
            _hdcServerActionCts = null;
            LanguageService.Instance.LanguageChanged -= OnLanguageChanged;
        }

        _disposed = true;
    }
}

/// <summary>
/// Represents an optional file extension item that can be associated with UotanStudio in settings.
/// <para>表示设置页中可勾选关联到 UotanStudio 的文件扩展名条目。</para>
/// </summary>
public partial class FileAssociationItem : ObservableObject
{
    private readonly Action<FileAssociationItem> _onChanged;

    /// <summary>
    /// Initializes a new file association item.
    /// <para>初始化文件关联扩展名条目。</para>
    /// </summary>
    /// <param name="extension">The file extension starting with a dot.<para>以点号开头的文件扩展名。</para></param>
    /// <param name="isSelected">Whether the extension is currently associated.<para>当前是否已勾选关联。</para></param>
    /// <param name="onChanged">Callback invoked when selection changes.<para>勾选状态变化时的回调。</para></param>
    public FileAssociationItem(string extension, bool isSelected, Action<FileAssociationItem> onChanged)
    {
        Extension = extension;
        _isSelected = isSelected;
        _onChanged = onChanged;
    }

    /// <summary>
    /// Gets the file extension (e.g., <c>.img</c>).
    /// <para>获取文件扩展名（例如 <c>.img</c>）。</para>
    /// </summary>
    public string Extension { get; }

    [ObservableProperty]
    private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => _onChanged(this);
}