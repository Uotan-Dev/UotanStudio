using System.Text;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Shell.Devices;

public partial class DeviceViewModel
{
    /// <summary>
    /// Per-variable bound for the optional fastboot info readout so an ignored variable cannot block
    /// the command for the session's full response timeout.
    /// <para>可选 fastboot 信息读取的单变量时限，使被忽略的变量无法让命令阻塞整个会话响应超时。</para>
    /// </summary>
    private const int FastbootVariableQueryTimeoutMs = 1000;

    /// <summary>
    /// Whether an ADB shell can be opened for the selected device (ADB-mode devices only).
    /// <para>是否可打开选中设备的 ADB Shell（仅 ADB 模式设备）。</para>
    /// </summary>
    public bool CanOpenAdbShell => SelectedDevice?.Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc;

    /// <summary>
    /// Whether the selected Fastboot device's partition/getvar info can be read.
    /// <para>是否可读取选中设备的 Fastboot 分区/getvar 信息（仅 Fastboot 模式设备）。</para>
    /// </summary>
    public bool CanFastbootReadInfo => SelectedDevice?.Protocol == DeviceProtocolKind.Fastboot;

    /// <summary>
    /// Whether quick flash is available for the selected device (ADB/Fastboot/EDL/RKDL).
    /// <para>是否可对选中设备执行快速刷写（ADB/Fastboot/EDL/RKDL 均支持）。</para>
    /// </summary>
    public bool CanQuickFlash => SelectedDevice?.Protocol is DeviceProtocolKind.Adb
        or DeviceProtocolKind.Fastboot
        or DeviceProtocolKind.Edl
        or DeviceProtocolKind.Rkdl;

    /// <summary>
    /// Whether partition backup/restore is available for the selected device
    /// (Fastboot / EDL mode devices).
    /// <para>是否可对选中设备执行分区备份/还原（Fastboot / EDL 模式设备）。</para>
    /// </summary>
    public bool CanBackupRestore => SelectedDevice?.Protocol is DeviceProtocolKind.Fastboot or DeviceProtocolKind.Edl;

    /// <summary>
    /// Whether scrcpy mirroring can start for the selected device (requires the ADB protocol).
    /// <para>是否可对选中设备开启 scrcpy 投屏（需要 ADB 协议设备）。</para>
    /// </summary>
    public bool CanScreenMirror => SelectedDevice?.Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc;

    /// <summary>
    /// Whether device file browsing can be opened (ADB or HDC).
    /// <para>是否可打开设备文件浏览（ADB 或 HDC）。</para>
    /// </summary>
    public bool CanOpenDeviceFiles => SelectedDevice?.Protocol is DeviceProtocolKind.Adb or DeviceProtocolKind.Hdc;


    /// <summary>
    /// Starts mirroring for the selected device: scrcpy for ADB, ohscrcpy for HDC. Opens the
    /// workspace mirror document and sends the request message.
    /// <para>对选中的设备开启投屏：ADB 经 scrcpy，HDC 经 ohscrcpy。打开工作区投屏文档并发送请求消息。</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanScreenMirror))]
    private void ScreenMirror()
    {
        var device = SelectedDevice;
        if (device is null)
        {
            return;
        }

        WeakReferenceMessenger.Default.Send(new OpenScreenMirrorRequestMessage { Serial = device.Serial });
    }

    /// <summary>
    /// Opens the selected device's file system in the multi-column browser.
    /// <para>在多列文件浏览器中打开选中的设备文件系统。</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenDeviceFiles))]
    private void OpenDeviceFiles()
    {
        var device = SelectedDevice;
        if (device is null)
        {
            return;
        }

        WeakReferenceMessenger.Default.Send(new OpenCompareRequestMessage
        {
            Device = device.Device
        });
    }


    /// <summary>
    /// Opens the selected device's interactive shell in the managed terminal dock.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenAdbShell))]
    private async Task OpenAdbShellAsync()
    {
        var device = SelectedDevice;
        if (device is null)
        {
            return;
        }

        try
        {
            await Task.Run(() => App.DeviceMonitor.RequireInteractiveShellTarget(device.Device)).ConfigureAwait(true);
            App.DeviceMonitor.RegisterInteractiveShell(device.Device);
            StatusText = $"{_localizer.GetString("Device_OpenAdbShell")} {device.Serial} OK";
            _log.Write(LogLevel.Info, "DeviceManager", $"Open {device.Mode} shell for {device.Serial}.");
        }
        catch (Exception ex)
        {
            StatusText = $"{_localizer.GetString("Device_OpenAdbShell")} {device.Serial} {_localizer.GetString("UserError_Failed")}";
            await _showDeviceError(StatusText + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager", $"Open {device.Mode} shell for {device.Serial} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads partition/getvar variables from the selected Fastboot device (product, secure, slot,
    /// boot partition size, etc.) into the status bar and the unified log.
    /// <para>读取选中 Fastboot 设备的分区/getvar 变量（product、secure、slot、boot 分区大小等），
    /// 结果写入状态栏与统一日志。</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanFastbootReadInfo))]
    private async Task FastbootReadInfoAsync()
    {
        var device = SelectedDevice;
        if (device is null)
        {
            return;
        }

        StatusText = $"{_localizer.GetString("Device_FastbootReadInfo")} {device.Serial}...";
        try
        {
            var sb = new StringBuilder();
            await Task.Run(() =>
            {
                App.DeviceMonitor.RunFastboot(device.Device, fb =>
                {
                    foreach (var name in new[] { "product", "version-bootloader", "variant", "secure", "unlocked", "current-slot", "is-userspace", "partition-type:boot", "partition-size:boot" })
                    {
                        try
                        {
                            sb.AppendLine($"{name}={fb.GetVariable(name, useCache: false, timeoutMs: FastbootVariableQueryTimeoutMs)}");
                        }
                        catch
                        {
                            sb.AppendLine($"{name}=--");
                        }
                    }
                });
            }).ConfigureAwait(true);

            StatusText = $"{_localizer.GetString("Device_FastbootReadInfo")} {device.Serial} OK";
            _log.Write(LogLevel.Info, "DeviceManager", $"Fastboot getvar {device.Serial}:\n{sb.ToString().TrimEnd()}");
        }
        catch (Exception ex)
        {
            StatusText = $"{_localizer.GetString("Device_FastbootReadInfo")} {device.Serial} {_localizer.GetString("UserError_Failed")}";
            await _showDeviceError(StatusText + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager", $"Fastboot read info {device.Serial} failed: {ex.Message}");
        }
    }
}