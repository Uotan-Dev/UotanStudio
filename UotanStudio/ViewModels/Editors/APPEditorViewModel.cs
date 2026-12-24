using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Archive;
using UotanStudio.Firmware.Formats.Apk;
using UotanStudio.Firmware.Formats.Cpio;
using UotanStudio.Firmware.Formats.Hap;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Harmony;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.ViewModels.Editors;

/// <summary>
/// Application info editor view model: hosts the metadata extracted by <see cref="ApkParser"/> or
/// <see cref="HapParser"/> (package name/version/SDK/permissions/device support/icon), with the main view
/// showing the icon and all details.
/// <para>应用信息编辑器视图模型：承载 <see cref="ApkParser"/> 或 <see cref="HapParser"/> 提取的元数据
/// （包名/版本/SDK/权限/设备支持/图标），主视图展示图标与全部详细信息。</para>
/// </summary>
public partial class APPEditorViewModel : Document, ITool
{
    /// <summary>
    /// The localized title of the busy/loading label.
    /// <para>加载中提示文案的本地化标题。</para>
    /// </summary>
    public static string BusyLabel => LanguageService.Instance.GetString("Dock_Apk_Busy");

    /// <summary>
    /// Whether the background analysis is running (drives the busy indicator animation).
    /// <para>是否正在后台分析（联动忙碌指示动画）。</para>
    /// </summary>
    [ObservableProperty] private bool _isBusy;

    /// <summary>
    /// The file path of the document.
    /// <para>文档对应的文件路径。</para>
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignApkCommand))]
    private string? _filePath;

    /// <summary>
    /// The analysis error text; empty means no error.
    /// <para>分析错误文本；为空表示无错误。</para>
    /// </summary>
    [ObservableProperty] private string _compileError = string.Empty;

    /// <summary>
    /// The localized file-size display text (status bar / overview).
    /// <para>文件大小显示文本（状态栏/概览）。</para>
    /// </summary>
    [ObservableProperty] private string _sizeDisplay = string.Empty;

    /// <summary>
    /// The application package name.
    /// <para>应用包名。</para>
    /// </summary>
    [ObservableProperty] private string _packageName = string.Empty;

    [ObservableProperty] private string _applicationName = string.Empty;

    /// <summary>
    /// The version name.
    /// <para>版本名（versionName）。</para>
    /// </summary>
    [ObservableProperty] private string _versionName = string.Empty;

    /// <summary>
    /// The version-code text.
    /// <para>版本号文本（versionCode）。</para>
    /// </summary>
    [ObservableProperty] private string _versionCodeDisplay = string.Empty;

    [ObservableProperty] private string _versionDisplay = string.Empty;

    /// <summary>
    /// The SDK info text (min/target/compile).
    /// <para>SDK 信息文本（min/target/compile）。</para>
    /// </summary>
    [ObservableProperty] private string _sdkDisplay = string.Empty;

    [ObservableProperty] private string _targetSystemDisplay = "-";

    [ObservableProperty] private string _minimumSystemDisplay = "-";

    [ObservableProperty] private string _signingStateDisplay = "-";

    [ObservableProperty] private string _hardeningStateDisplay = "-";

    /// <summary>Whether the loaded document is a HarmonyOS HAP/HSP/APP package.<para>当前文档是否为 HarmonyOS HAP/HSP/APP 包。</para></summary>
    [ObservableProperty] private bool _isHarmonyApplication;

    /// <summary>Whether the loaded document is an Android APK and supports APK-only actions.<para>当前文档是否为 Android APK，并支持 APK 专属操作。</para></summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignApkCommand))]
    private bool _isAndroidApplication = true;

    /// <summary>HarmonyOS ability and extension-ability summary.<para>HarmonyOS Ability 与 ExtensionAbility 摘要。</para></summary>
    [ObservableProperty] private string _harmonyAbilitiesDisplay = string.Empty;

    /// <summary>HarmonyOS bundle type and compile SDK summary.<para>HarmonyOS 包类型与编译 SDK 摘要。</para></summary>
    [ObservableProperty] private string _harmonyDetailsDisplay = string.Empty;

    /// <summary>
    /// The ABI list text.
    /// <para>ABI 列表文本。</para>
    /// </summary>
    [ObservableProperty] private string _abiDisplay = string.Empty;

    /// <summary>
    /// The permission list (shown line by line in the main view).
    /// <para>权限列表（主视图逐行展示）。</para>
    /// </summary>
    [ObservableProperty] private string _permissionsDisplay = string.Empty;

    /// <summary>
    /// The application icon (rendered for PNG/WebP/JPG; placeholder when <c>null</c>).
    /// <para>应用图标（PNG/WebP/JPG 可渲染；矢量/缺失为 <c>null</c> 时显示占位）。</para>
    /// </summary>
    [ObservableProperty] private Bitmap? _iconBitmap;

    /// <summary>
    /// Whether the icon is renderable (otherwise the main view shows a placeholder).
    /// <para>图标是否可渲染（否则主视图显示占位）。</para>
    /// </summary>
    [ObservableProperty] private bool _hasIcon;

    /// <summary>Whether the APK can currently be installed to the selected online ADB device.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignHapCommand))]
    [NotifyCanExecuteChangedFor(nameof(InstallHapCommand))]
    private bool _isInstalling;

    /// <summary>Path of the signed HAP produced by the automatic signing flow. <para>自动签名流程产出的已签名 HAP 路径。</para></summary>
    [ObservableProperty] private string _hapSigningOutputPath = string.Empty;

    /// <summary>
    /// The parsed APK metadata (for the properties panel).
    /// <para>解析后的 APK 元数据（属性面板取值用）。</para>
    /// </summary>
    private ApkInfo? _info;

    /// <summary>
    /// The parsed APK metadata; <c>null</c> when not loaded.
    /// <para>解析后的 APK 元数据；未加载时为 <c>null</c>。</para>
    /// </summary>
    public ApkInfo? Info => _info;

    /// <summary>
    /// The parsed HarmonyOS metadata (for the properties panel).
    /// <para>解析后的 HarmonyOS 元数据（属性面板取值用）。</para>
    /// </summary>
    private HapInfo? _hapInfo;

    /// <summary>
    /// The parsed HarmonyOS metadata; <c>null</c> when an APK is loaded or nothing is loaded.
    /// <para>解析后的 HarmonyOS 元数据；加载 APK 或未加载时为 <c>null</c>。</para>
    /// </summary>
    public HapInfo? HapInfo => _hapInfo;

    /// <summary>
    /// Creates the APK metadata editor view model.
    /// <para>创建 APK 元数据编辑器视图模型。</para>
    /// </summary>
    public APPEditorViewModel()
    {
    }

    /// <summary>Whether the loaded Android package is an Android App Bundle (AAB); install converts it to split APKs.
    /// <para>当前加载的 Android 包是否为 Android App Bundle（AAB）；安装时会转换为 split APK。</para></summary>
    public bool IsAndroidBundle => string.Equals(_info?.FormatName, "Android App Bundle (AAB)", StringComparison.Ordinal)
        || DocumentFormatPolicy.IsAabExtension(Path.GetExtension(FilePath ?? string.Empty));

    /// <summary>
    /// Gets whether the install action has a valid APK and an online selected ADB device.
    /// Fastboot, recovery and bootrom devices cannot receive an APK install command; Android App Bundles install through the
    /// same ADB package-set path after conversion.
    /// <para>获取安装操作是否具备有效 APK 与在线的已选 ADB 设备；Fastboot、recovery 与 bootrom 设备无法接收 APK 安装命令；
    /// Android App Bundle 经同一 ADB 包集合路径转换后安装。</para>
    /// </summary>
    public bool CanInstall => !IsInstalling
        && IsAndroidApplication
        && !string.IsNullOrWhiteSpace(FilePath)
        && File.Exists(FilePath)
        && DeviceViewModel.Instance?.SelectedDevice is { Protocol: DeviceProtocolKind.Adb, State: var state }
        && string.Equals(state, "device", StringComparison.OrdinalIgnoreCase);

    /// <summary>Refreshes the install button state after device selection or connection changes.
    /// <para>设备选择或连接变化后刷新安装按钮状态。</para>
    /// </summary>
    public bool CanSignHap => !IsInstalling
        && IsHarmonyApplication
        && !string.IsNullOrWhiteSpace(FilePath)
        && File.Exists(FilePath)
        && DeviceViewModel.Instance?.SelectedDevice is { IsHdc: true, State: var state }
        && string.Equals(state, "device", StringComparison.OrdinalIgnoreCase);

    public bool CanInstallHap => CanSignHap;

    public void RefreshInstallAvailability()
    {
        OnPropertyChanged(nameof(IsAndroidBundle));
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(CanSignHap));
        OnPropertyChanged(nameof(CanInstallHap));
        SignHapCommand.NotifyCanExecuteChanged();
        InstallHapCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsInstallingChanged(bool value) => RefreshInstallAvailability();

    partial void OnIsAndroidApplicationChanged(bool value) => RefreshInstallAvailability();

    partial void OnIsHarmonyApplicationChanged(bool value) => RefreshInstallAvailability();

    /// <summary>
    /// Extracts every APK entry into the directory containing the APK.
    /// <para>把 APK 内每个条目解压到 APK 所在目录。</para>
    /// </summary>
    public async Task ExtractToContainingDirectoryAsync(CancellationToken cancellationToken = default)
    {
        var path = FilePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new FileNotFoundException("APK file was not found.", path);
        }

        var destination = Path.GetDirectoryName(Path.GetFullPath(path));
        if (string.IsNullOrWhiteSpace(destination))
        {
            throw new InvalidOperationException("The APK has no containing directory.");
        }

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var browser = ArchiveBrowser.Open(path, cancellationToken);
            browser.Extract(".", destination, cancellationToken);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Signs the HAP with cached or AGC-provisioned materials for the selected HDC device.
    /// <para>使用缓存或 AGC 申请的材料为选中的 HDC 设备签署 HAP。</para></summary>
    [RelayCommand(CanExecute = nameof(CanSignHap), IncludeCancelCommand = true)]
    private async Task SignHapAsync(CancellationToken cancellationToken)
    {
        await SignHapForSelectedDeviceAsync(cancellationToken).ConfigureAwait(true);
    }

    /// <summary>Signs when necessary and installs the HAP through HDC.
    /// <para>必要时先签名，再通过 HDC 安装 HAP。</para></summary>
    [RelayCommand(CanExecute = nameof(CanInstallHap), IncludeCancelCommand = true)]
    private async Task InstallHapAsync(CancellationToken cancellationToken)
    {
        await InstallHapToSelectedDeviceAsync(cancellationToken).ConfigureAwait(true);
    }

    public async Task<HapSigningOutcome> SignHapForSelectedDeviceAsync(CancellationToken cancellationToken = default)
    {
        var device = DeviceViewModel.Instance?.SelectedDevice;
        var path = FilePath;
        if (!CanSignHap || device is null || string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("Select an online HDC device before signing the HAP.");
        }

        IsInstalling = true;
        try
        {
            var outcome = await new HapSigningService().EnsureSignedAsync(path, device.Device, null, cancellationToken)
                .ConfigureAwait(false);
            HapSigningOutputPath = outcome.PackagePath;
            SigningStateDisplay = $"{LanguageService.Instance.GetString("Apk_HarmonySignature")} · {outcome.PackagePath}";
            return outcome;
        }
        finally
        {
            IsInstalling = false;
        }
    }

    public async Task<string> InstallHapToSelectedDeviceAsync(CancellationToken cancellationToken = default)
    {
        var device = DeviceViewModel.Instance?.SelectedDevice;
        var path = FilePath;
        if (!CanInstallHap || device is null || string.IsNullOrWhiteSpace(path))
        {
            return "Select an online HDC device before installing the HAP.";
        }

        IsInstalling = true;
        try
        {
            if (!HapInspector.IsSigned(path))
            {
                var outcome = await new HapSigningService().EnsureSignedAsync(path, device.Device, null, cancellationToken)
                    .ConfigureAwait(false);
                path = outcome.PackagePath;
                HapSigningOutputPath = path;
            }

            var result = await App.DeviceMonitor.HdcInstallAsync(device.Device, path, cancellationToken).ConfigureAwait(false);
            return HdcDeviceService.LocalizeApplicationResult(result, uninstall: false);
        }
        finally
        {
            IsInstalling = false;
        }
    }

    public async Task<FlashResult> InstallToSelectedDeviceAsync(CancellationToken cancellationToken = default)
    {
        var device = DeviceViewModel.Instance?.SelectedDevice;
        var path = FilePath;
        if (!CanInstall || device is null || string.IsNullOrWhiteSpace(path))
        {
            return new FlashResult { Success = false, Summary = "Select an online ADB device before installing the APK." };
        }

        IsInstalling = true;
        try
        {
            return await FlashService.Default.FlashImageAsync(
                device, "apk", path, null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            IsInstalling = false;
            RefreshInstallAvailability();
        }
    }

    /// <summary>
    /// Asynchronously analyzes an APK or HarmonyOS application container and populates the metadata display properties.
    /// <para>异步分析 APK 或 HarmonyOS 应用容器并填充元数据展示属性。</para>
    /// </summary>
    /// <param name="path">Application package path.<para>应用包路径。</para></param>
    public async Task LoadAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        FilePath = path;
        IsHarmonyApplication = DocumentFormatPolicy.IsHarmonyApplicationExtension(path);
        IsAndroidApplication = !IsHarmonyApplication;
        SigningOutputPath = IsHarmonyApplication
            ? string.Empty
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, BuildSignedOutputFileName(path));
        Title = Path.GetFileName(path);
        RefreshInstallAvailability();

        IsBusy = true;
        try
        {
            if (IsHarmonyApplication)
            {
                await LoadHapAsync(path).ConfigureAwait(true);
            }
            else
            {
                await LoadAPPAsync(path).ConfigureAwait(true);
            }

            CompileError = string.Empty;
            RefreshInstallAvailability();
        }
        catch (Exception ex)
        {
            CompileError = UserError.Describe(ex, "UserError_AnalyzeFailed", "Application");
            PackageName = string.Empty;
            ApplicationName = string.Empty;
            VersionName = string.Empty;
            VersionDisplay = string.Empty;
            RefreshInstallAvailability();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task LoadAPPAsync(string path)
    {
        var info = await Task.Run(() => AndroidPackageParser.Analyze(path, LanguageService.Instance.CurrentLanguage), default).ConfigureAwait(true);

        _info = info;
        _hapInfo = null;
        PackageName = info.PackageName;
        ApplicationName = string.IsNullOrWhiteSpace(info.ApplicationName) || info.ApplicationName.StartsWith("@", StringComparison.Ordinal)
            ? info.PackageName : info.ApplicationName;
        VersionName = info.VersionName;
        VersionCodeDisplay = info.VersionCode.ToString("N0");
        VersionDisplay = string.IsNullOrWhiteSpace(VersionName)
            ? VersionCodeDisplay
            : string.IsNullOrWhiteSpace(VersionCodeDisplay) ? VersionName : $"{VersionName} ({VersionCodeDisplay})";
        SizeDisplay = FormatFileSize(info.FileSize);
        TargetSystemDisplay = info.TargetSdkVersion > 0 ? info.TargetSdkVersion.ToString() : "-";
        MinimumSystemDisplay = info.MinSdkVersion > 0 ? info.MinSdkVersion.ToString() : "-";
        SdkDisplay = $"min {info.MinSdkVersion} / target {info.TargetSdkVersion} / compile {info.CompileSdkVersion}";
        var verification = await Task.Run(
            () => UotanStudio.Firmware.Formats.Apk.Signing.ApkSignatureVerifier.VerifyPackage(path, default),
            default).ConfigureAwait(true);
        SigningStateDisplay = FormatSignatureVerification(info.SigningSchemes, verification);
        HardeningStateDisplay = info.HardeningProvider is { Length: > 0 } provider
            ? string.Format(LanguageService.Instance.GetString("Apk_HardeningDetected"), provider)
            : LanguageService.Instance.GetString("Apk_HardeningNotDetected");
        AbiDisplay = info.Abis.Count > 0 ? string.Join(", ", info.Abis) : "-";
        PermissionsDisplay = info.Permissions.Count > 0 ? string.Join(Environment.NewLine, info.Permissions) : "-";
        HarmonyAbilitiesDisplay = string.Empty;
        HarmonyDetailsDisplay = string.Empty;

        LoadIcon(info.IconBytes);
    }

    private async Task LoadHapAsync(string path)
    {
        var info = await Task.Run(() => HapParser.Analyze(path, LanguageService.Instance.CurrentLanguage), default).ConfigureAwait(true);

        _hapInfo = info;
        _info = null;
        PackageName = info.PackageName;
        ApplicationName = string.IsNullOrWhiteSpace(info.ApplicationName)
            || info.ApplicationName.StartsWith('$')
            || info.ApplicationName.StartsWith('@')
                ? info.PackageName : info.ApplicationName;
        VersionName = info.VersionName;
        VersionCodeDisplay = info.VersionCode.ToString("N0");
        VersionDisplay = string.IsNullOrWhiteSpace(VersionName)
            ? VersionCodeDisplay
            : string.IsNullOrWhiteSpace(VersionCodeDisplay) ? VersionName : $"{VersionName} ({VersionCodeDisplay})";
        SizeDisplay = FormatFileSize(info.FileSize);
        TargetSystemDisplay = info.TargetApiVersion > 0 ? info.TargetApiVersion.ToString() : "-";
        MinimumSystemDisplay = info.CompatibleApiVersion > 0 ? info.CompatibleApiVersion.ToString() : "-";
        SdkDisplay = info.CompileSdkVersion;
        SigningStateDisplay = FormatHapSignature(info);
        HardeningStateDisplay = string.IsNullOrWhiteSpace(info.Vendor) ? "-" : info.Vendor;
        AbiDisplay = info.DeviceTypes.Count > 0 ? string.Join(", ", info.DeviceTypes) : "-";
        PermissionsDisplay = info.Permissions.Count > 0 ? string.Join(Environment.NewLine, info.Permissions) : "-";
        HarmonyAbilitiesDisplay = FormatHapAbilities(info);
        HarmonyDetailsDisplay = FormatHapDetails(info);

        LoadIcon(info.IconBytes);
    }

    private static string FormatHapSignature(HapInfo info)
    {
        var language = LanguageService.Instance;
        if (!info.IsAppSigned && !info.IsHapSigned)
        {
            return language.GetString("Apk_HarmonyUnsigned");
        }

        var parts = new[]
        {
            info.IsAppSigned ? "APP" : "HAP",
            info.SignatureType,
            info.Issuer,
            info.DeveloperId,
        };
        return Array.TrueForAll(parts, static part => string.IsNullOrWhiteSpace(part))
            ? language.GetString("Apk_HarmonySignature")
            : string.Format(language.GetString("Apk_HarmonySignatureFormat"), parts[0], parts[1], parts[2], parts[3]);
    }

    private static string FormatHapAbilities(HapInfo info)
    {
        var parts = new List<string>();
        if (info.Abilities.Count > 0)
        {
            parts.Add(string.Join(", ", info.Abilities));
        }
        if (info.ExtensionAbilities.Count > 0)
        {
            parts.Add(string.Join(", ", info.ExtensionAbilities));
        }
        return parts.Count > 0 ? string.Join(" | ", parts) : "-";
    }

    private static string FormatHapDetails(HapInfo info)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(info.BundleType))
        {
            parts.Add(info.BundleType);
        }
        if (!string.IsNullOrWhiteSpace(info.CompileSdkVersion))
        {
            parts.Add(info.CompileSdkVersion);
        }
        if (info.EntryCount > 0)
        {
            parts.Add(info.EntryCount.ToString("N0"));
        }
        return parts.Count > 0 ? string.Join(" · ", parts) : "-";
    }

    /// <summary>
    /// Builds the per-scheme verification status line with validity markers from the scheme
    /// presence list and the verification result.
    /// <para>由方案存在列表与验签结果构建带有效性标记的逐方案状态行。</para>
    /// </summary>
    private string FormatSignatureVerification(
        IReadOnlyCollection<string> presentSchemes, UotanStudio.Firmware.Formats.Apk.Signing.ApkSignatureVerification verification)
    {
        string Mark(string scheme, UotanStudio.Firmware.Formats.Apk.Signing.ApkSchemeStatus status) => status switch
        {
            UotanStudio.Firmware.Formats.Apk.Signing.ApkSchemeStatus.Valid => scheme + " ✓",
            UotanStudio.Firmware.Formats.Apk.Signing.ApkSchemeStatus.Invalid => scheme + " ✕",
            UotanStudio.Firmware.Formats.Apk.Signing.ApkSchemeStatus.Unsupported => scheme + " ?",
            _ => presentSchemes.Contains(scheme) ? scheme + " ?" : scheme + " –"
        };
        var text = $"{Mark("v1", verification.V1)}  {Mark("v2", verification.V2)}  {Mark("v3", verification.V3)}";
        if (verification.Problems.Count > 0)
        {
            text += Environment.NewLine + string.Join(Environment.NewLine, verification.Problems.Take(8));
        }
        return text;
    }

    internal static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes:N0} B";
        var value = (double)bytes;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        return $"{value:0.##} {units[index]}";
    }

    /// <summary>
    /// Builds the default signed-output file name, preserving the source package extension for
    /// XAPK, APKS and APKM inputs and using <c>.apk</c> otherwise.
    /// <para>生成默认的已签名输出文件名：XAPK、APKS 与 APKM 保留源包扩展名，其余使用 <c>.apk</c>。</para>
    /// </summary>
    /// <param name="sourcePath">Source package path.<para>源包路径。</para></param>
    /// <returns>The signed file name without a directory.<para>不含目录的已签名文件名。</para></returns>
    internal static string BuildSignedOutputFileName(string? sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return "signed.apk";
        }

        var signedExtension = Path.GetExtension(sourcePath).ToLowerInvariant() switch
        {
            ".xapk" => ".xapk",
            ".apks" => ".apks",
            ".apkm" => ".apkm",
            ".aab" => ".aab",
            _ => ".apk",
        };
        return Path.GetFileNameWithoutExtension(sourcePath) + "-signed" + signedExtension;
    }

    /// <summary>
    /// Creates a bitmap from the icon bytes: PNG/WebP/JPG decode directly; AXML vector
    /// drawables are parsed and rendered; other formats show a placeholder.
    /// <para>从图标字节生成位图：PNG/WebP/JPG 直接解码；AXML vector drawable 解析并渲染；
    /// 其余格式显示占位。</para>
    /// </summary>
    private void LoadIcon(byte[]? bytes)
    {
        IconBitmap = null;
        HasIcon = false;

        if (bytes is null || bytes.Length < 8)
        {
            return;
        }

        var isAxml = bytes[0] == 0x03 && bytes[1] == 0x00 && bytes[2] == 0x08 && bytes[3] == 0x00;
        if (isAxml)
        {
            IconBitmap = RenderVectorIcon(bytes);
            HasIcon = IconBitmap is not null;
            return;
        }

        var isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        var isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        var isWebp = bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F';
        if (!isPng && !isJpeg && !isWebp)
        {
            return;
        }

        try
        {
            using var ms = new MemoryStream(bytes);
            IconBitmap = new Bitmap(ms);
            HasIcon = true;
        }
        catch
        {
        }
    }

    /// <summary>
    /// Parses an AXML vector drawable and renders it to a bitmap; returns <c>null</c> when
    /// parsing or rendering fails.
    /// <para>解析 AXML vector drawable 并渲染为位图；解析或渲染失败时返回 <c>null</c>。</para>
    /// </summary>
    private static Bitmap? RenderVectorIcon(byte[] bytes)
    {
        var vd = VectorDrawableParser.Parse(bytes);
        if (vd is null || vd.Paths.Count == 0)
        {
            return null;
        }

        try
        {
            var width = Math.Max(1, (int)Math.Round(vd.Width));
            var height = Math.Max(1, (int)Math.Round(vd.Height));
            var scaleX = vd.ViewportWidth > 0 ? width / vd.ViewportWidth : 1.0;
            var scaleY = vd.ViewportHeight > 0 ? height / vd.ViewportHeight : 1.0;

            var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            using (var ctx = bitmap.CreateDrawingContext(true))
            {
                using (ctx.PushTransform(Matrix.CreateScale(scaleX, scaleY)))
                {
                    foreach (var path in vd.Paths)
                    {
                        Geometry geometry;
                        try
                        {
                            geometry = Geometry.Parse(path.PathData);
                        }
                        catch
                        {
                            continue;
                        }

                        if (path.FillColor is { } fill)
                        {
                            ctx.DrawGeometry(
                                new SolidColorBrush(Color.FromUInt32(fill), path.FillAlpha),
                                null,
                                geometry);
                        }

                        if (path.StrokeColor is { } stroke && path.StrokeWidth > 0)
                        {
                            ctx.DrawGeometry(
                                null,
                                new Pen(new SolidColorBrush(Color.FromUInt32(stroke), path.StrokeAlpha), path.StrokeWidth),
                                geometry);
                        }
                    }
                }
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Releases the model and view data held by this document (called when the document is closed).
    /// <para>释放文档持有的模型与视图数据（文档关闭时调用）。</para>
    /// </summary>
    public void Cleanup()
    {
        _info = null;
        _hapInfo = null;
        IsHarmonyApplication = false;
        IsAndroidApplication = true;
        IconBitmap = null;
        HasIcon = false;
        PackageName = string.Empty;
        ApplicationName = string.Empty;
        VersionName = string.Empty;
        VersionCodeDisplay = string.Empty;
        VersionDisplay = string.Empty;
        SdkDisplay = string.Empty;
        TargetSystemDisplay = "-";
        MinimumSystemDisplay = "-";
        SigningStateDisplay = "-";
        HardeningStateDisplay = "-";
        AbiDisplay = string.Empty;
        HarmonyAbilitiesDisplay = string.Empty;
        HarmonyDetailsDisplay = string.Empty;
        PermissionsDisplay = string.Empty;
        SizeDisplay = string.Empty;
        CompileError = string.Empty;
        FilePath = null;
        RefreshInstallAvailability();
    }
}