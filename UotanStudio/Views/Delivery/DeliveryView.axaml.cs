using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Messages;
using UotanStudio.Pipeline.Delivery;
using UotanStudio.Services;
using UotanStudio.Services.Firmware;
using UotanStudio.Services.Projects;
using UotanStudio.Services.Ui;
using UotanStudio.Workflow.Execution;

namespace UotanStudio.Views.Delivery;

/// <summary>Coordinates the existing delivery form, plan persistence and file output. <para>ROM 交付页面，协调原有表单方案保存和文件输出。</para></summary>
public partial class DeliveryView : UserControl
{
    private const double MinimumSidebarWidth = 268;
    private const double MinimumContentWidth = 260;
    private bool _updatingOptions;
    private bool _attached;
    private string? _solutionPath;
    private string? _appliedSourceSettings;
    private List<DeliveryGroup> _deliveryGroups = [];
    private bool? _stacked;
    private double _defaultSidebarWidth = MinimumSidebarWidth;
    private double? _customSidebarWidth;
    private ColumnDefinition? _sidebarColumn;
    private bool _updatingSidebarWidth;
    private double _stackedRatio = 0.4;
    private bool? _outputDirectoryStacked;
    private bool _pickingOutput;
    private bool _pickingPayloadFile;
    private bool _pickingProjectConfig;
    private ColumnDefinitions? _rightImagesColumns;
    private double _bottomImagesHeightRatio = 0.6;
    private double _rightImagesHeightRatio = 0.6;
    private string _deviceTypeMemory = "VAB";
    private bool _sparseBeforeZip;
    private bool _promptingSlotSuffix;

    /// <summary>Initializes delivery options and shared SUPER settings. <para>初始化交付配置与共用 SUPER 设置。</para></summary>
    public DeliveryView() : this(new Services.Keys.KeyLibraryService()) { }

    internal DeliveryView(Services.Keys.KeyLibraryService keyLibrary)
    {
        _payloadKeyLibrary = keyLibrary;
        InitializeComponent();
        DirectOutputBox.IsCheckedChanged += OnOutputOptionChanged;
        PackSuperBox.IsCheckedChanged += OnOutputOptionChanged;
        PackPayloadBox.IsCheckedChanged += OnOutputOptionChanged;
        UseProjectSuperSettingsBox.IsCheckedChanged += (_, _) =>
        {
            if (UseProjectSuperSettingsBox.IsChecked != true) _appliedSourceSettings = null;
            UpdateProjectSuperSelector();
        };
        SuperVabBox.IsCheckedChanged += OnSuperDeviceTypeChanged;
        SuperAbBox.IsCheckedChanged += OnSuperDeviceTypeChanged;
        SuperSettingsProjectBox.SelectionChanged += (_, _) => UpdateProjectSuperSelector();
        SuperAOnlyBox.IsCheckedChanged += OnSuperDeviceTypeChanged;
        ImageSelection.SelectedImagesChanged += (_, _) => UpdateCompositionImages();
        ImageSelection.LayoutChanged += (_, _) => UpdateImagesLayout();
        NodeArtifactRegistry.Changed += OnNodeArtifactsChanged;
        UpdateNodeArtifacts();
        Composition.Changed += (_, _) => UpdateSidebarLock();
        DeliveryContent.SizeChanged += (_, _) => UpdateImagesColumnMinimums();
        foreach (var option in OutputOptions.Children)
            option.SizeChanged += OnOutputOptionSizeChanged;
        SizeChanged += (_, _) => UpdateResponsiveLayout();
        UpdateProjectDefaults();
        UpdatePackingFields();
        InitializeDelivery();
        UpdateSidebarLock();
    }

    private void UpdateSidebarLock()
    {
        var running = Composition.Model.IsRunning;
        SidebarForm.IsEnabled = !running;
        ImageSelection.IsEnabled = !running;
        // While a container is confirmed, only the fields that drive the container stay locked;
        // output directory, archive name and ZIP signing remain editable because the next output
        // run re-captures them without touching the confirmed container.
        // 容器确认后仅锁定决定容器的字段；输出目录、压缩包名与 ZIP 签名仍可编辑，
        // 下一次输出会重新捕获它们而不影响已确认的容器。
        var confirmed = Composition.IsCompositionConfirmed;
        OutputOptions.IsEnabled = !confirmed;
        ProjectSettingsSelector.IsEnabled = !confirmed;
        SuperSettings.IsEnabled = !confirmed;
        PayloadSettings.IsEnabled = !confirmed;
    }

    private void OnOutputOptionChanged(object? sender, RoutedEventArgs e)
    {
        if (_updatingOptions) return;
        _updatingOptions = true;
        try
        {
            if (ReferenceEquals(sender, PackSuperBox) && PackSuperBox.IsChecked == true)
            {
                PackPayloadBox.IsChecked = false;
                SuperDeviceNameBox.Text = "super";
            }
            else if (ReferenceEquals(sender, PackPayloadBox) && PackPayloadBox.IsChecked == true)
            {
                PackSuperBox.IsChecked = false;
                SuperDeviceNameBox.Text = "payload.bin";
            }
            UpdatePackingFields();
        }
        finally { _updatingOptions = false; }
    }

    private void UpdatePackingFields()
    {
        var packSuper = PackSuperBox.IsChecked == true;
        var packPayload = PackPayloadBox.IsChecked == true;

        SettingsDivider.IsVisible = packSuper || packPayload || DirectOutputBox.IsChecked == true;
        ProjectSettingsSelector.IsVisible = packSuper || packPayload;
        SuperSettings.IsVisible = packSuper || packPayload;
        SuperFormatOptions.IsVisible = packSuper;
        SuperMetadataSizeField.IsVisible = packSuper;
        SuperBlockSizeField.IsVisible = packSuper || packPayload;
        SuperMetadataSlotsField.IsVisible = packSuper;
        SuperImageOptions.IsVisible = packSuper;
        PayloadSettings.IsVisible = packPayload;
        ZipSigningSettings.IsVisible = DirectOutputBox.IsChecked == true;
        SuperDeviceNameBox.IsReadOnly = packPayload;
        if (packPayload) SuperDeviceNameBox.Text = "payload.bin";
        UseProjectSuperSettingsBox.Classes.Set("payload", packPayload);
        UpdateSuperProjectChoices(ProjectContextService.Instance, resetSelection: false);
        UpdateDeviceTypeOptions();
        var modeChanged = Composition.SetOutputOptions(DirectOutputBox.IsChecked == true, packSuper, packPayload);
        if (modeChanged && !_restoringDelivery) ImageSelection.SetAssignedPaths([]);
        UpdateCompositionImages();
        UpdateSidebarLock();
    }

    private void UpdateDeviceTypeOptions()
    {
        SuperAbBox.IsVisible = PackSuperBox.IsChecked != true;
        SuperAOnlyBox.IsVisible = PackPayloadBox.IsChecked != true;
        // Restore the author's last explicit device-type choice when its radio becomes visible again
        // instead of silently flipping a hidden selection to VAB.
        // 该设备类型再次可见时恢复作者上一次的显式选择，而不是把被隐藏的勾选静默翻回 VAB。
        if (SuperVabBox.IsChecked != true && SuperAbBox.IsChecked != true && SuperAOnlyBox.IsChecked != true)
        {
            if (_deviceTypeMemory == "AB" && SuperAbBox.IsVisible) SuperAbBox.IsChecked = true;
            else if (_deviceTypeMemory == "AOnly" && SuperAOnlyBox.IsVisible) SuperAOnlyBox.IsChecked = true;
            else SuperVabBox.IsChecked = true;
        }

        Composition.IsAOnly = PackSuperBox.IsChecked == true
            && SuperAOnlyBox.IsChecked == true
            && SuperVabBox.IsChecked != true
            && SuperAbBox.IsChecked != true;
        UpdateSuperFormatOptions();
    }

    private void UpdateSuperFormatOptions()
    {
        var zipOutput = DirectOutputBox.IsChecked == true;
        if (zipOutput)
        {
            // Remember the author's SPARSE choice; organized ZIP output always carries a RAW super
            // because the Recovery dd installer reads no sparse header.
            // 记住作者的 SPARSE 选择；组织式 ZIP 输出的 Super 固定为 RAW，因为 dd 安装器不识别 sparse 头。
            if (SuperSparseBox.IsChecked == true) _sparseBeforeZip = true;
            SuperRawBox.IsChecked = true;
            SuperSparseBox.IsChecked = false;
        }
        else if (_sparseBeforeZip && SuperRawBox.IsChecked == true && SuperSparseBox.IsEnabled)
        {
            _sparseBeforeZip = false;
            SuperSparseBox.IsChecked = true;
        }
        SuperSparseBox.IsEnabled = !zipOutput;
        Composition.OutputView.SetTxtScriptBlockedByZstd(PackSuperBox.IsChecked == true && SuperZstdBox.IsChecked == true);
    }

    private void OnNodeArtifactsChanged(object? sender, EventArgs e)
    {

        Dispatcher.UIThread.Post(UpdateNodeArtifacts);
    }

    private void UpdateNodeArtifacts()
    {
        ImageSelection.AddNodeArtifacts(NodeArtifactRegistry.PublishedPaths);
    }

    private void UpdateCompositionImages()
    {
        if (_restoringDelivery) return;
        var previous = Composition.Model.Container.ToHashSet();
        Composition.SetImages(ImageSelection.GetSelectedImages());
        var addedRows = Composition.Model.Container.Where(row => !previous.Contains(row)).ToArray();
        ApplyPayloadSuperMembership(addedRows);
        if (PackPayloadBox.IsChecked == true
            && addedRows.Any(row => ViewModels.Delivery.DeliveryViewModel.HasSlotSuffix(row.PartitionName)))
            _ = HandlePayloadSlotSuffixesAsync(addedRows);
    }

    private void ApplyPayloadSuperMembership(IEnumerable<ViewModels.Delivery.DeliveryImage> rows)
    {
        if (UseProjectSuperSettingsBox.IsChecked != true || PackPayloadBox.IsChecked != true) return;
        var members = _deliveryGroups.SelectMany(g => g.Partitions).ToHashSet(StringComparer.Ordinal);
        foreach (var row in rows)
            row.IncludeInSuper = members.Contains(row.PartitionName);
    }

    private async Task HandlePayloadSlotSuffixesAsync(ViewModels.Delivery.DeliveryImage[] addedRows)
    {
        if (_promptingSlotSuffix || !_attached || TopLevel.GetTopLevel(this) is not Window owner) return;
        _promptingSlotSuffix = true;
        try
        {
            var language = LanguageService.Instance;
            var title = language.GetString("Delivery_PayloadImageList");
            if (!await DialogService.ConfirmYesNoAsync(owner, title,
                    language.GetString("Delivery_StripSlotPrompt"),
                    language.GetString("Explorer_Yes"), language.GetString("Explorer_No")))
                return;
            if (!_attached || _restoringDelivery || PackPayloadBox.IsChecked != true) return;

            var duplicates = Composition.Model.StripPayloadSlotSuffixes(addedRows);
            ApplyPayloadSuperMembership(addedRows.Where(Composition.Model.Container.Contains));
            QueueDeliveryChange();
            if (duplicates.Count > 0 && _attached && TopLevel.GetTopLevel(this) is Window currentOwner)
            {
                await DialogService.ShowAsync(currentOwner, title,
                    string.Format(language.GetString("Delivery_DuplicatePartitionWarning"), string.Join(", ", duplicates)),
                    Ursa.Controls.MessageBoxIcon.Warning);
            }
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Delivery", $"Payload slot suffix handling failed: {ex.Message}");
        }
        finally { _promptingSlotSuffix = false; }
    }

    private void UpdateImagesLayout()
    {
        var onRight = ImageSelection.ImagesOnRight;

        const double gapBeforeDivider = 6;
        const double gapAfterDivider = 5;
        var rows = DeliveryContent.RowDefinitions;
        var heightRatio = rows[0].Height.Value / (rows[0].Height.Value + rows[2].Height.Value);
        if (onRight)
        {
            _bottomImagesHeightRatio = heightRatio;
            var editorBounds = Composition.GetInlineEditorBounds(DeliveryContent);
            var availableWidth = Math.Max(0, DeliveryContent.Bounds.Width - 1);
            var minimum = Math.Min(220, availableWidth / 2);
            var centerWidth = Math.Clamp(editorBounds?.X - gapAfterDivider - 1 ?? availableWidth / 2,
                minimum, availableWidth - minimum);
            var rightInset = editorBounds is { } editor ? Math.Max(0, DeliveryContent.Bounds.Width - editor.Right) : 12;
            _rightImagesColumns =
            [
                new ColumnDefinition(new GridLength(centerWidth, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(1)),
                new ColumnDefinition(new GridLength(availableWidth - centerWidth, GridUnitType.Star))
            ];
            DeliveryContent.ColumnDefinitions = _rightImagesColumns;
            UpperArea.Padding = new Thickness(12, 12, gapBeforeDivider, 12);
            ImageSelection.Margin = new Thickness(gapAfterDivider, 12, rightInset, 12);
        }
        else
        {
            _rightImagesHeightRatio = heightRatio;
            DeliveryContent.ColumnDefinitions = new ColumnDefinitions("*");
            UpperArea.Padding = new Thickness(12);
            ImageSelection.Margin = new Thickness(12);
        }
        var restoredHeightRatio = onRight ? _rightImagesHeightRatio : _bottomImagesHeightRatio;
        rows[0].Height = new GridLength(restoredHeightRatio, GridUnitType.Star);
        rows[2].Height = new GridLength(1 - restoredHeightRatio, GridUnitType.Star);
        Grid.SetColumn(ImageSelection, onRight ? 2 : 0);
        Grid.SetRow(ImageSelection, onRight ? 0 : 2);
        Grid.SetRowSpan(ImageSelection, onRight ? 3 : 1);
        LowerEditorHost.IsVisible = onRight;
        RightImagesDivider.IsVisible = onRight;
        RightImagesSplitter.IsVisible = onRight;
        Composition.SetEditorHost(onRight ? LowerEditorHost : null);
        UpdateImagesColumnMinimums();
    }

    private void UpdateImagesColumnMinimums()
    {
        if (!ImageSelection.ImagesOnRight || _rightImagesColumns is null) return;
        var minimum = Math.Min(220, Math.Max(0, (DeliveryContent.Bounds.Width - 1) / 2));
        _rightImagesColumns[0].MinWidth = minimum;
        _rightImagesColumns[2].MinWidth = minimum;
    }

    private void UpdateProjectDefaults()
    {
        var context = ProjectContextService.Instance;
        UpdateSuperProjectChoices(context, _solutionPath != context.CurrentSolutionPath);
        if (_solutionPath == context.CurrentSolutionPath) return;
        _solutionPath = context.CurrentSolutionPath;
        _deviceTypeMemory = "VAB";
        _sparseBeforeZip = false;
        Composition.Reset();

        OutputDirectoryBox.Text = context.SubProjects.FirstOrDefault() is { } sp
            ? sp.DeliveryDirectory
            : string.Empty;
        ZipArchiveNameBox.Text = context.SolutionName ?? string.Empty;
        DirectOutputBox.IsChecked = true;
        PackSuperBox.IsChecked = false;
        PackPayloadBox.IsChecked = false;
        ImageSelection.ShowOriginals = false;
        UseProjectSuperSettingsBox.IsChecked = false;
        SuperVabBox.IsChecked = true;
        SuperAOnlyBox.IsChecked = false;
        SuperDeviceNameBox.Text = "super";
        SuperMetadataSizeBox.Text = "65536";
        SuperBlockSizeBox.Text = "4096";
        SuperMetadataSlotsBox.Text = "3";
        GenerateSuperEmptyBox.IsChecked = false;
        PayloadVersionBox.Text = "2";
        PayloadMinorVersionBox.Text = "0";
        PayloadBuildFingerprintBox.Text = string.Empty;
        PayloadIncrementalBox.Text = string.Empty;
        PayloadSdkLevelBox.Text = string.Empty;
        DynamicPartitionsFileBox.Text = string.Empty;
        _legacyPayloadSignatureFile = "";
        _payloadSigningFingerprint = "";
        _payloadSigningIdentityPath = "";
        _zipSigningIdentityPath = "";
        _zipSigningCertificatePath = "";
        PayloadPostinstallBox.Text = string.Empty;
        PayloadTimestampBox.Text = "0"; PayloadSecurityPatchBox.Text = "";
        SuperZstdBox.IsChecked = false; SuperZstdChunkedBox.IsChecked = false; _deliveryGroups = [];
    }

    private void OnSuperDeviceTypeChanged(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true } radio)
        {
            SuperMetadataSlotsBox.Text = ReferenceEquals(sender, SuperVabBox) ? "3" : "2";

            _deviceTypeMemory = radio.Name switch
            {
                nameof(SuperAbBox) => "AB",
                nameof(SuperAOnlyBox) => "AOnly",
                _ => "VAB"
            };
            Composition.IsAOnly = PackSuperBox.IsChecked == true && ReferenceEquals(sender, SuperAOnlyBox);
        }
    }

    private void UpdateProjectSuperSelector()
    {
        var source = ResolveSourceSettings();
        if (source is null && UseProjectSuperSettingsBox.IsChecked == true)
        {

            UseProjectSuperSettingsBox.IsChecked = false;
            _ = ShowDeliveryMessageAsync(LanguageService.Instance.GetString("Delivery_NoProjectSourceSettings"), false);
            return;
        }

        if (source is { } chosen) ApplySourceSettings(chosen.RootPath, chosen.Settings);

        var settings = source?.Settings;
        var applied = settings is not null;
        var drivesSuperGeometry = settings is { Kind: "super" };
        var drivesPayloadMetadata = settings is { Kind: "payload" };
        var sourceGroupName = applied ? SourceGroupName(settings!) : "";
        SuperSettingsProjectBox.IsEnabled = applied;

        SuperFormatOptions.IsEnabled = !(drivesSuperGeometry && DirectOutputBox.IsChecked != true);
        SuperDeviceTypeOptions.IsEnabled = settings is not { DeviceType: "VAB" or "AB" or "AOnly" };
        SuperDeviceNameField.IsEnabled = !drivesPayloadMetadata && settings is not { DeviceName.Length: > 0 };
        SuperBlockSizeField.IsEnabled = !applied;
        SuperMetadataSizeField.IsEnabled = !drivesSuperGeometry;
        SuperSizeField.IsEnabled = !(drivesSuperGeometry && settings is { Size: > 0 });
        SuperGroupNameField.IsEnabled = sourceGroupName.Length == 0;
        SuperMetadataSlotsField.IsEnabled = !drivesSuperGeometry;
        PayloadTimestampBox.IsEnabled = !drivesPayloadMetadata;
        PayloadSecurityPatchBox.IsEnabled = !drivesPayloadMetadata;

        PayloadVersionBox.IsEnabled = true;
        PayloadMinorVersionBox.IsEnabled = !drivesPayloadMetadata;
        PayloadBuildFingerprintBox.IsEnabled = !drivesPayloadMetadata;
        PayloadIncrementalBox.IsEnabled = !drivesPayloadMetadata;
        PayloadSdkLevelBox.IsEnabled = !drivesPayloadMetadata;
    }

    private (string RootPath, DeliverySourceContainerSettings Settings)? ResolveSourceSettings()
    {
        if (UseProjectSuperSettingsBox.IsChecked != true) return null;
        if (SuperSettingsProjectBox.SelectedItem is not string name) return null;
        if (ProjectContextService.Instance.SubProjects.FirstOrDefault(project => project.Name == name)?.RootPath
            is not { } root) return null;
        if (ReadSourceSettings(root) is not { } settings) return null;

        return settings.Kind == (PackPayloadBox.IsChecked == true ? "payload" : "super") ? (root, settings) : null;
    }

    private static string SourceGroupName(DeliverySourceContainerSettings settings) =>
        settings.GroupNames.FirstOrDefault(name => name != "default") ?? settings.GroupNames.FirstOrDefault() ?? "";

    private DeliverySourceContainerSettings? ReadSourceSettings(string root)
    {
        try { return SourceContainerMetadataService.Read(root, PackPayloadBox.IsChecked == true ? "payload" : "super"); }
        catch (Exception ex)
        {
            // Probe failures are the expected way to learn a sub-project has no delivery metadata;
            // only report them when the author actually engages the project-settings option.
            // 探测失败是「子项目没有交付元数据」的正常路径，仅在作者真正启用工程设置时记录。
            if (UseProjectSuperSettingsBox.IsChecked == true)
                LogService.Instance.Write(LogLevel.Warn, "Delivery", ex.Message);
            return null;
        }
    }

    private void UpdateSuperProjectChoices(ProjectContextService context, bool resetSelection)
    {
        var selected = resetSelection ? null : SuperSettingsProjectBox.SelectedItem as string;
        var names = context.SubProjects.Where(project => ReadSourceSettings(project.RootPath) is not null)
            .Select(project => project.Name).ToArray();
        if (SuperSettingsProjectBox.ItemsSource is not string[] previous || !previous.SequenceEqual(names))
            SuperSettingsProjectBox.ItemsSource = names;
        SuperSettingsProjectBox.SelectedItem = names.FirstOrDefault(name => name == selected)
            ?? names.FirstOrDefault(name => name == context.ActiveSubProject?.Name) ?? names.FirstOrDefault();
        UpdateProjectSuperSelector();
    }

    private void ApplySourceSettings(string root, DeliverySourceContainerSettings settings)
    {
        var sourcePath = SourceContainerMetadataService.GetPath(root, settings.Kind);

        var identity = sourcePath + "|" + File.GetLastWriteTimeUtc(sourcePath).Ticks + "|" +
            (DirectOutputBox.IsChecked == true ? "zip" : "dir");
        if (_appliedSourceSettings == identity) return;
        try
        {
            var groups = DeliveryGroups.FromSource(settings);
            _deliveryGroups = groups;
            if (settings.Kind == "payload")
            {
                var members = groups.SelectMany(g => g.Partitions).ToHashSet(StringComparer.Ordinal);
                foreach (var row in Composition.Model.Container) row.IncludeInSuper = members.Contains(row.PartitionName);
            }
        }
        catch (Exception ex) { UseProjectSuperSettingsBox.IsChecked = false; _ = ShowDeliveryMessageAsync(UserError.Describe(ex), true); return; }
        _appliedSourceSettings = identity;
        SuperVabBox.IsChecked = settings.DeviceType == "VAB";
        SuperAbBox.IsChecked = settings.DeviceType == "AB";
        SuperAOnlyBox.IsChecked = settings.DeviceType == "AOnly";

        var groupName = SourceGroupName(settings);
        if (groupName.Length > 0) SuperGroupNameBox.Text = groupName;
        if (settings.Kind == "super")
        {
            SuperRawBox.IsChecked = settings.Storage == "RAW";
            SuperSparseBox.IsChecked = settings.Storage == "SPARSE";
            if (settings.Size > 0) SuperSizeBox.Text = settings.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SuperMetadataSlotsBox.Text = settings.MetadataSlots.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SuperMetadataSizeBox.Text = settings.MetadataMaxSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SuperBlockSizeBox.Text = settings.BlockSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(settings.DeviceName)) SuperDeviceNameBox.Text = settings.DeviceName;
        }
        else
        {
            PayloadVersionBox.Text = "2";
            PayloadMinorVersionBox.Text = settings.MinorVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
            SuperBlockSizeBox.Text = settings.BlockSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PayloadTimestampBox.Text = settings.MaxTimestamp.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PayloadSecurityPatchBox.Text = settings.SecurityPatchLevel;
            PayloadBuildFingerprintBox.Text = settings.BuildFingerprint;
            PayloadIncrementalBox.Text = settings.Incremental;
            PayloadSdkLevelBox.Text = settings.SdkLevel == 0 ? "" : settings.SdkLevel.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        UpdateDeviceTypeOptions();
    }

    private void OnOutputDirectoryRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (OutputDirectoryRow.Bounds.Width <= 0) return;
        var stacked = OutputDirectoryRow.Bounds.Width < 300;
        if (_outputDirectoryStacked == stacked) return;
        _outputDirectoryStacked = stacked;
        OutputDirectoryRow.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "*,8,Auto");
        OutputDirectoryRow.RowDefinitions = new RowDefinitions(stacked ? "Auto,8,Auto" : "Auto");
        Grid.SetColumn(BrowseOutputButton, stacked ? 0 : 2);
        Grid.SetRow(BrowseOutputButton, stacked ? 2 : 0);
    }

    private async void OnBrowseOutputClick(object? sender, RoutedEventArgs e)
    {
        if (_pickingOutput || TopLevel.GetTopLevel(this) is not { StorageProvider.CanPickFolder: true } owner) return;
        var solutionPath = ProjectContextService.Instance.CurrentSolutionPath;
        _pickingOutput = true;
        BrowseOutputButton.IsEnabled = false;
        try
        {
            var currentPath = OutputDirectoryBox.Text?.Trim();
            using var startFolder = Directory.Exists(currentPath)
                ? await owner.StorageProvider.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(currentPath!))) : null;
            var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = LanguageService.Instance.GetString("PackDialog_BrowseOutput"),
                AllowMultiple = false,
                SuggestedStartLocation = startFolder
            });
            using var selectedFolder = folders.FirstOrDefault();
            if (_attached && solutionPath == ProjectContextService.Instance.CurrentSolutionPath &&
                selectedFolder?.TryGetLocalPath() is { } path)
                OutputDirectoryBox.Text = path;
        }
        catch (Exception ex)
        {
            if (_attached && owner is Window window)
                await DialogService.ShowAsync(window, LanguageService.Instance.GetString("NewProject_PickerFailed"),
                    UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
        finally
        {
            _pickingOutput = false;
            BrowseOutputButton.IsEnabled = true;
        }
    }

    private void OnPayloadFileRowSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is not Grid row || row.Bounds.Width <= 0 || row.Children[1] is not Button button) return;
        var stacked = row.Bounds.Width < 300;
        if (stacked == (row.ColumnDefinitions.Count == 1)) return;
        row.ColumnDefinitions = new ColumnDefinitions(stacked ? "*" : "*,8,Auto");
        row.RowDefinitions = new RowDefinitions(stacked ? "Auto,8,Auto" : "Auto");
        Grid.SetColumn(button, stacked ? 0 : 2);
        Grid.SetRow(button, stacked ? 2 : 0);
    }

    private async void OnImportProjectConfigClick(object? sender, RoutedEventArgs e)
    {
        var context = ProjectContextService.Instance;
        if (_pickingProjectConfig || !context.IsProjectOpen || context.ActiveSubProject?.RootPath is not { } root
            || TopLevel.GetTopLevel(this) is not Window owner || !owner.StorageProvider.CanOpen)
        {
            return;
        }

        var expectedKind = PackPayloadBox.IsChecked == true ? "payload" : "super";
        var language = LanguageService.Instance;
        _pickingProjectConfig = true;
        ImportProjectConfigButton.IsEnabled = false;
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = language.GetString("Delivery_ImportConfig"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }, FilePickerFileTypes.All]
            });
            var configPath = files.FirstOrDefault()?.TryGetLocalPath();
            if (configPath is null) return;

            var settings = SourceContainerMetadataService.ReadConfigFile(configPath);
            if (settings is null || settings.Kind != expectedKind)
            {
                await DialogService.ShowAsync(owner, language.GetString("Delivery_ImportConfig"),
                    string.Format(language.GetString("Delivery_ConfigKindMismatch"),
                        settings?.Kind ?? "unknown", expectedKind), Ursa.Controls.MessageBoxIcon.Warning);
                return;
            }

            await SourceContainerMetadataService.ImportAsync(configPath, root, expectedKind);
            _appliedSourceSettings = null;
            UpdateSuperProjectChoices(context, resetSelection: true);
            UseProjectSuperSettingsBox.IsChecked = true;
            await DialogService.ShowAsync(owner, language.GetString("Delivery_ImportConfig"),
                string.Format(language.GetString("Delivery_ConfigImported"), expectedKind),
                Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            LogService.Instance.Write(LogLevel.Error, "Delivery", $"Import config failed: {ex.Message}");
            await DialogService.ShowAsync(owner, language.GetString("Delivery_ImportConfig"),
                UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
        finally
        {
            _pickingProjectConfig = false;
            ImportProjectConfigButton.IsEnabled = true;
        }
    }

    private async void OnBrowsePayloadFileClick(object? sender, RoutedEventArgs e)
    {
        if (_pickingPayloadFile || TopLevel.GetTopLevel(this) is not { StorageProvider.CanOpen: true } owner) return;
        var editor = ReferenceEquals(sender, BrowseDynamicPartitionsButton) ? DynamicPartitionsFileBox
            : ReferenceEquals(sender, BrowsePayloadPostinstallButton) ? PayloadPostinstallBox : null;
        if (editor is null) return;
        var solutionPath = ProjectContextService.Instance.CurrentSolutionPath;
        _pickingPayloadFile = true;
        SetPayloadFileButtonsEnabled(false);
        try
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = LanguageService.Instance.GetString("Delivery_SelectFile"),
                AllowMultiple = false,
                FileTypeFilter = [FilePickerFileTypes.All]
            });
            using var selectedFile = files.FirstOrDefault();
            if (_attached && solutionPath == ProjectContextService.Instance.CurrentSolutionPath &&
                selectedFile?.TryGetLocalPath() is { } path)
                editor.Text = path;
        }
        catch (Exception ex)
        {
            if (_attached && owner is Window window)
                await DialogService.ShowAsync(window, LanguageService.Instance.GetString("NewProject_PickerFailed"),
                    UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
        finally
        {
            _pickingPayloadFile = false;
            SetPayloadFileButtonsEnabled(true);
        }
    }

    private void SetPayloadFileButtonsEnabled(bool enabled)
    {
        BrowseDynamicPartitionsButton.IsEnabled = enabled;
        BrowsePayloadPostinstallButton.IsEnabled = enabled;
    }

    /// <summary>Refreshes images on entry, retaining the current project's form choices. <para>进入交付页面时刷新项目镜像，并保留当前项目的表单选择。</para></summary>
    public void Refresh()
    {
        _ = RefreshDeliveryAsync();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        WeakReferenceMessenger.Default.Register<DeliveryView, ProjectContextChangedMessage>(this, static (view, _) =>
            Dispatcher.UIThread.Post(() => { if (view._attached) view.Refresh(); }));
        WeakReferenceMessenger.Default.Register<DeliveryView, LanguageStateChangedMessage>(this, static (view, _) =>
            Dispatcher.UIThread.Post(() => { if (view._attached) view.RefreshImageLanguage(); }));
        RefreshImageLanguage();
        _ = RefreshDeliveryAsync();
        UpdateResponsiveLayout();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _deliverySaveTimer.Stop();
        _ = SaveDeliveryAsync(false);
        _attached = false;
        WeakReferenceMessenger.Default.Unregister<ProjectContextChangedMessage>(this);
        WeakReferenceMessenger.Default.Unregister<LanguageStateChangedMessage>(this);
        base.OnDetachedFromVisualTree(e);
    }

    private void RefreshImageLanguage()
    {
        foreach (var image in Composition.Model.Container.Concat(Composition.Model.Output)) image.RefreshLanguage();
    }

    private void OnOutputOptionSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (OutputOptions.Children.Any(option => option.DesiredSize.Width <= 0)) return;
        var width = Math.Max(MinimumSidebarWidth, Math.Ceiling(
            OutputOptions.Children.Sum(option => option.DesiredSize.Width) +
            OutputOptions.ItemSpacing * (OutputOptions.Children.Count - 1) +
            SidebarForm.Margin.Left + SidebarForm.Margin.Right + Sidebar.Padding.Left + Sidebar.Padding.Right));
        if (Math.Abs(width - _defaultSidebarWidth) < 0.5) return;
        _defaultSidebarWidth = width;
        UpdateResponsiveLayout();
    }

    private void OnSidebarColumnChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {

        if (!_updatingSidebarWidth && e.Property == ColumnDefinition.WidthProperty && _sidebarColumn is { } column)
            _customSidebarWidth = column.Width.Value;
    }

    private void UpdateSidebarWidth()
    {
        if (_sidebarColumn is not { } column) return;
        _updatingSidebarWidth = true;
        try
        {
            column.MaxWidth = Math.Max(MinimumSidebarWidth, Bounds.Width - 1 - MinimumContentWidth);
            column.Width = new GridLength(_customSidebarWidth ?? _defaultSidebarWidth);
        }
        finally { _updatingSidebarWidth = false; }
    }

    private void UpdateResponsiveLayout()
    {
        if (Bounds.Width <= 0) return;
        var stacked = Bounds.Width < Math.Max(640, _defaultSidebarWidth + 1 + MinimumContentWidth);
        if (_stacked == stacked)
        {
            if (!stacked) UpdateSidebarWidth();
            return;
        }

        if (_stacked == true)
            _stackedRatio = DeliveryLayout.RowDefinitions[0].Height.Value /
                (DeliveryLayout.RowDefinitions[0].Height.Value + DeliveryLayout.RowDefinitions[2].Height.Value);
        if (_sidebarColumn is not null)
            _sidebarColumn.PropertyChanged -= OnSidebarColumnChanged;
        _sidebarColumn = null;
        _stacked = stacked;
        SidebarTopDivider.Margin = stacked ? default : new Thickness(0, 0, 6, 0);
        SidebarDivider.Classes.Set("vertical", !stacked);
        SidebarDivider.Classes.Set("horizontal", stacked);
        SidebarSplitter.Classes.Set("vertical", !stacked);
        SidebarSplitter.Classes.Set("horizontal", stacked);
        if (stacked)
        {
            DeliveryLayout.ColumnDefinitions = new ColumnDefinitions("*");
            DeliveryLayout.RowDefinitions =
            [
                new RowDefinition(new GridLength(_stackedRatio, GridUnitType.Star)) { MinHeight = 120 },
                new RowDefinition(new GridLength(1)),
                new RowDefinition(new GridLength(1 - _stackedRatio, GridUnitType.Star)) { MinHeight = 240 }
            ];
            Grid.SetColumn(SidebarDivider, 0);
            Grid.SetRow(SidebarDivider, 1);
            Grid.SetColumn(SidebarSplitter, 0);
            Grid.SetRow(SidebarSplitter, 1);
            Grid.SetColumn(DeliveryContent, 0);
            Grid.SetRow(DeliveryContent, 2);
        }
        else
        {
            _sidebarColumn = new ColumnDefinition(new GridLength(_customSidebarWidth ?? _defaultSidebarWidth))
            { MinWidth = MinimumSidebarWidth };
            DeliveryLayout.ColumnDefinitions =
            [
                _sidebarColumn,
                new ColumnDefinition(new GridLength(1)),
                new ColumnDefinition(GridLength.Star) { MinWidth = MinimumContentWidth }
            ];
            _sidebarColumn.PropertyChanged += OnSidebarColumnChanged;
            UpdateSidebarWidth();
            DeliveryLayout.RowDefinitions = new RowDefinitions("*");
            Grid.SetColumn(SidebarDivider, 1);
            Grid.SetRow(SidebarDivider, 0);
            Grid.SetColumn(SidebarSplitter, 1);
            Grid.SetRow(SidebarSplitter, 0);
            Grid.SetColumn(DeliveryContent, 2);
            Grid.SetRow(DeliveryContent, 0);
        }
    }
}