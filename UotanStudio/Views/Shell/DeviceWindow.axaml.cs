using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using UotanStudio.Services;
using UotanStudio.ViewModels.Shell.Devices;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Standalone device manager window: the device list, the connection and remote-pairing toolbar and the detail
/// cards, bound to the global device panel singleton to display and manage USB/ADB/Fastboot devices.
/// <para>设备管理器独立窗口：设备列表、连接与远程配对工具栏、详情卡片，绑定全局设备面板单例以展示与管理
/// USB/ADB/Fastboot 设备。</para>
/// </summary>
public partial class DeviceWindow : Window
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DeviceWindow"/> class.
    /// <para>初始化 <see cref="DeviceWindow"/> 类的新实例。</para>
    /// </summary>
    public DeviceWindow()
    {
        InitializeComponent();
        DataContext = DeviceViewModel.EnsureInstance();
        LayoutUpdated += OnToolbarLayoutUpdated;
    }

    private void OnToolbarLayoutUpdated(object? sender, EventArgs e)
    {
        var pairingWidth = RemotePairingCodeBox.IsVisible ? 100 : 0;
        var qrWidth = QrPairingButton.IsVisible ? 36 : 0;
        var minimumRemoteWidth = 276 + pairingWidth + qrWidth;
        var preferredRemoteWidth = 364 + pairingWidth + qrWidth;
        const double spacing = 16;
        var available = DeviceToolbarScrollViewer.Bounds.Width;
        if (available <= 0)
        {
            return;
        }
        var actionsWidth = DeviceActionsPanel.Children
            .Where(control => control.IsVisible)
            .Sum(control => control.DesiredSize.Width);
        var toolbarWidth = Math.Max(available, actionsWidth + spacing + minimumRemoteWidth);
        var remoteWidth = Math.Min(preferredRemoteWidth, toolbarWidth - actionsWidth - spacing);
        if (double.IsNaN(DeviceToolbarGrid.Width) || Math.Abs(DeviceToolbarGrid.Width - toolbarWidth) > 0.5)
        {
            DeviceToolbarGrid.Width = toolbarWidth;
        }
        if (Math.Abs(RemoteConnectionPanel.Width - remoteWidth) > 0.5)
        {
            RemoteConnectionPanel.Width = remoteWidth;
        }
    }

    private void OnHdcOperationMenuClick(object? sender, RoutedEventArgs e)
    {
        if (SelectMenuDevice(sender) is not null && DataContext is DeviceViewModel vm
            && sender is MenuItem { CommandParameter: string operation }
            && vm.HdcOperationCommand.CanExecute(operation))
            vm.HdcOperationCommand.Execute(operation);
    }

    /// <summary>
    /// Gets the device behind a context-menu item and selects it in the view model.
    /// <para>取出右键菜单项对应的设备并在视图模型中选中它。</para>
    /// </summary>
    private DeviceInfo? SelectMenuDevice(object? sender)
    {
        if (sender is not MenuItem { DataContext: DeviceInfo device })
        {
            return null;
        }

        if (DataContext is DeviceViewModel vm)
        {
            vm.SelectedDevice = device;
        }

        return device;
    }

    /// <summary>Connect the device from the context menu. <para>连接右键菜单设备。</para></summary>
    private void OnConnectMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.ConnectCommand, null);

    /// <summary>Disconnect the device from the context menu. <para>断开右键菜单设备。</para></summary>
    private void OnDisconnectMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.DisconnectCommand, null);

    /// <summary>Reboot the context-menu device to the given mode. <para>将右键菜单设备重启到指定模式。</para></summary>
    private void OnRebootMenuClick(object? sender, RoutedEventArgs e)
    {
        if (SelectMenuDevice(sender) is not null && DataContext is DeviceViewModel vm
            && sender is MenuItem { CommandParameter: string mode })
        {
            if (vm.RebootCommand.CanExecute(mode)) vm.RebootCommand.Execute(mode);
        }
    }

    /// <summary>Open an ADB shell for the context-menu device. <para>为右键菜单设备打开 ADB Shell。</para></summary>
    private void OnOpenAdbShellMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.OpenAdbShellCommand, null);

    /// <summary>Read Fastboot info for the context-menu device. <para>读取右键菜单 Fastboot 设备信息。</para></summary>
    private void OnFastbootReadInfoMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.FastbootReadInfoCommand, null);

    /// <summary>Quick-flash the context-menu device (boot partition). <para>对右键菜单设备执行快速刷写（boot 分区）。</para></summary>
    private void OnQuickFlashMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.QuickFlashCommand, "boot");

    /// <summary>Back up the context-menu Fastboot device's boot partition. <para>备份右键菜单 Fastboot 设备的 boot 分区。</para></summary>
    private void OnBackupMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.BackupPartitionCommand, "boot");

    /// <summary>Restore the context-menu Fastboot device's boot partition. <para>还原右键菜单 Fastboot 设备的 boot 分区。</para></summary>
    private void OnRestoreMenuClick(object? sender, RoutedEventArgs e)
        => ExecuteForMenuDevice(sender, static vm => vm.RestorePartitionCommand, "boot");

    private void ExecuteForMenuDevice(object? sender,
        Func<DeviceViewModel, System.Windows.Input.ICommand> getCommand, object? parameter)
    {
        if (SelectMenuDevice(sender) is null || DataContext is not DeviceViewModel vm) return;
        var command = getCommand(vm);
        if (command.CanExecute(parameter)) command.Execute(parameter);
    }

    /// <summary>
    /// Lets the user pick the default Amlogic boot package and stores it through the view model, so the choice is
    /// persisted with the other Amlogic preferences. A cancelled dialog or a provider that reports no local path
    /// leaves the stored value untouched.
    /// <para>让用户选择 Amlogic 默认引导包并经视图模型保存，使该选择与其它 Amlogic 偏好一并持久化。对话框被取消或
    /// 提供方给不出本地路径时保持已存取值不变。</para>
    /// </summary>
    /// <param name="sender">The browse button. <para>浏览按钮。</para></param>
    /// <param name="e">The click arguments. <para>点击事件参数。</para></param>
    private async void OnSelectAmlogicBootPackageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DeviceViewModel viewModel)
        {
            return;
        }

        try
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            {
                return;
            }

            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                Title = LanguageService.Instance.GetString("Device_AmlogicBootPackage"),
                FileTypeFilter =
                [
                    new FilePickerFileType("Amlogic boot package")
                    {
                        Patterns = ["*.img", "*.bin", "*.aml", "*.zip"],
                    },
                ],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is { Length: > 0 } path)
            {
                viewModel.SetAmlogicBootPackagePath(path);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogService.Instance.Write(LogLevel.Error, "DeviceManager",
                $"Choosing the Amlogic boot package failed: {ex.Message}");
        }
    }
}