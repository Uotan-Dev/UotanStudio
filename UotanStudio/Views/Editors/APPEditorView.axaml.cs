using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using UotanStudio.Services;
using UotanStudio.Services.Ui;
using UotanStudio.Services.Ui.Projects;
using UotanStudio.ViewModels.Editors;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.Views.Editors;

/// <summary>
/// Application info editor view: the main view shows the app icon, package name, version, platform
/// metadata and permission details for APK and HarmonyOS packages.
/// <para>应用信息编辑器视图：主视图展示 APK 与 HarmonyOS 包的应用图标、包名、版本、平台信息与权限等详细信息。</para>
/// </summary>
public partial class APPEditorView : UserControl
{
    /// <summary>
    /// Creates the application package editor view and initializes its components.
    /// <para>创建应用包编辑器视图并初始化组件。</para>
    /// </summary>
    public APPEditorView()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private DeviceViewModel? _deviceViewModel;

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _deviceViewModel = DeviceViewModel.EnsureInstance();
        _deviceViewModel.PropertyChanged += OnDevicePropertyChanged;
        (DataContext as APPEditorViewModel)?.RefreshInstallAvailability();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_deviceViewModel is not null)
        {
            _deviceViewModel.PropertyChanged -= OnDevicePropertyChanged;
            _deviceViewModel = null;
        }
    }

    private void OnDevicePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceViewModel.SelectedDevice)
            or nameof(DeviceViewModel.HasDevices)
            or nameof(DeviceViewModel.HasSelectedDevice))
        {
            (DataContext as APPEditorViewModel)?.RefreshInstallAvailability();
        }
    }

    private async void OnExtractClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        try
        {
            await vm.ExtractToContainingDirectoryAsync();
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Extract"),
                Path.GetDirectoryName(Path.GetFullPath(vm.FilePath!)) ?? string.Empty,
                Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Extract"),
                UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private async void OnViewClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || string.IsNullOrWhiteSpace(vm.FilePath))
        {
            return;
        }

        var workspace = ProjectOperationsService.Instance.WorkspaceVM;
        if (workspace is not null)
        {
            await workspace.OpenFileSystemAsync(vm.FilePath);
            return;
        }

        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_View"),
                LanguageService.Instance.GetString("Apk_WorkspaceUnavailable"), Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || TopLevel.GetTopLevel(this) is not Window owner || !vm.CanInstall)
        {
            return;
        }

        try
        {
            var result = await vm.InstallToSelectedDeviceAsync();
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Install"),
                result.Summary, result.Success ? Ursa.Controls.MessageBoxIcon.Information : Ursa.Controls.MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Install"),
                UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private async void OnSignClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var window = new Shell.APPSigningWindow(vm);
        await ModalOverlayProvider.Current.ShowAsync<object>(window, new ModalOverlayOptions { Owner = owner });
    }

    private async void OnHapSignClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || TopLevel.GetTopLevel(this) is not Window owner || !vm.CanSignHap)
        {
            return;
        }

        try
        {
            var outcome = await vm.SignHapForSelectedDeviceAsync();
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Sign"),
                outcome.PackagePath, Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Sign"),
                UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private async void OnHapInstallClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not APPEditorViewModel vm || TopLevel.GetTopLevel(this) is not Window owner || !vm.CanInstallHap)
        {
            return;
        }

        try
        {
            var result = await vm.InstallHapToSelectedDeviceAsync();
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Install"),
                result, Ursa.Controls.MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            await DialogService.ShowAsync(owner, LanguageService.Instance.GetString("Apk_Install"),
                UserError.Describe(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }

}