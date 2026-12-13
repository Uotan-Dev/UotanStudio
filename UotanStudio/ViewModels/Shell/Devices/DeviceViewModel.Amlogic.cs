using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Messages;
using UotanStudio.Services;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Shell.Devices;

public partial class DeviceViewModel
{
    /// <summary>Persisted value of "leave the device running after a flash".
    /// <para>「烧录后保持运行」的持久化取值。</para></summary>
    private const string AmlogicPostFlashActionNone = "none";

    /// <summary>Persisted value of "reboot to the system after a flash".
    /// <para>「烧录后重启到系统」的持久化取值。</para></summary>
    private const string AmlogicPostFlashActionReboot = "reboot";

    /// <summary>Persisted value of "power the device off after a flash".
    /// <para>「烧录后关机」的持久化取值。</para></summary>
    private const string AmlogicPostFlashActionPowerOff = "poweroff";

    private bool _amlogicSettingsLoaded;
    private string _amlogicBootPackagePath = string.Empty;
    private string _amlogicPostFlashAction = AmlogicPostFlashActionNone;
    private bool _amlogicVerifyAfterFlash;

    /// <summary>
    /// Whether the selected device offers the Amlogic burning actions. The session is part of this build, so the
    /// entries are enabled for every Amlogic endpoint and a device that cannot answer reports that failure from the
    /// action itself — the entry never becomes a permanently dead control.
    /// <para>选中设备是否提供 Amlogic 烧录动作。烧录会话已随本构建提供，因此每个 Amlogic 端点都启用这些入口；
    /// 无法应答的设备由动作本身报告失败，入口不会变成永久不可用的控件。</para>
    /// </summary>
    public bool CanRunAmlogicActions => SelectedDevice?.IsAmlogic == true;

    /// <summary>Whether the Amlogic status read is offered to the selected device.
    /// <para>选中的设备是否提供 Amlogic 状态读取。</para></summary>
    public bool CanReadAmlogicStatus => CanRunAmlogicActions;

    /// <summary>Whether the Amlogic reboot is offered to the selected device.
    /// <para>选中的设备是否提供 Amlogic 重启。</para></summary>
    public bool CanRebootAmlogic => CanRunAmlogicActions;

    /// <summary>
    /// Reads the burning status of the selected Amlogic endpoint and publishes it into the status line, the device
    /// card and the log: the burning stage, the version tuple, the USB identity shape and, at the boot-ROM stage, the
    /// chip id. The read only performs the identify exchange and the raw chip-id read that stage allows; it writes
    /// nothing and leaves the stage unchanged.
    /// <para>读取选中 Amlogic 端点的烧录状态，并发布到状态行、设备卡片与日志：烧录阶段、版本元组、USB 身份形态，
    /// 以及 boot ROM 阶段的芯片 ID。读取只执行身份交互与该阶段允许的裸芯片 ID 读，不写入任何内容、不改变阶段。</para>
    /// </summary>
    /// <returns>A task completing after the read or its reported failure. <para>读取或其上报的失败之后完成的任务。</para></returns>
    [RelayCommand(CanExecute = nameof(CanReadAmlogicStatus))]
    private async Task ReadAmlogicStatusAsync()
    {
        if (SelectedDevice is not { } device)
        {
            return;
        }

        StatusText = $"{_localizer.GetString("Device_AmlogicReadStatus")} {device.Serial}...";
        try
        {
            using var timeout = new CancellationTokenSource(AmlogicStatusTimeoutMs);
            var status = await Task.Run(() => App.DeviceMonitor.QueryAmlogicStatusAsync(device.Device,
                timeout.Token).GetAwaiter().GetResult(), timeout.Token).ConfigureAwait(true);
            device.SetAmlogicStatus(status);
            PublishAmlogicStatus(device);
            StatusText = $"{_localizer.GetString("Device_AmlogicReadStatus")} {device.Serial}: {DescribeAmlogicStatus(status)}";
            _log.Write(LogLevel.Info, "DeviceManager",
                $"Amlogic status for {device.Serial}: {DescribeAmlogicStatus(status)} (raw {status.Stage}/{status.UsbMode}, "
                + $"version {status.VersionText}, chip {status.ChipId ?? "--"}"
                + $"{(status.RequiresPassword ? ", password protected" : string.Empty)}).");
        }
        catch (Exception ex)
        {
            StatusText = $"{_localizer.GetString("Device_AmlogicReadStatus")} {device.Serial} "
                + $"{_localizer.GetString("UserError_Failed")}";
            await _showDeviceError(StatusText + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager", $"Amlogic status for {device.Serial} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Leaves the burning stage of the selected Amlogic endpoint by rebooting it into the installed system, which is
    /// the completion handshake the vendor tool performs after a flash. The endpoint re-enumerates afterwards, so the
    /// list refreshes instead of keeping the burning row.
    /// <para>通过把选中的 Amlogic 端点重启到已安装系统来离开烧录阶段，这是厂商工具在烧录后执行的完成握手。
    /// 端点随后重新枚举，因此列表刷新而不是保留烧录行。</para>
    /// </summary>
    /// <returns>A task completing after the request or its reported failure. <para>请求或其上报的失败之后完成的任务。</para></returns>
    [RelayCommand(CanExecute = nameof(CanRebootAmlogic))]
    private async Task RebootAmlogicAsync()
    {
        if (SelectedDevice is not { } device)
        {
            return;
        }

        StatusText = $"{_localizer.GetString("Device_AmlogicReboot")} {device.Serial}...";
        try
        {
            await Task.Run(() => App.DeviceMonitor.RebootAmlogicAsync(device.Device)).ConfigureAwait(true);
            StatusText = $"{_localizer.GetString("Device_AmlogicReboot")} {device.Serial} OK";
            _log.Write(LogLevel.Info, "DeviceManager",
                $"Amlogic reboot requested for {device.Serial}; the endpoint leaves the burning stage.");
        }
        catch (Exception ex)
        {
            StatusText = $"{_localizer.GetString("Device_AmlogicReboot")} {device.Serial} "
                + $"{_localizer.GetString("UserError_Failed")}";
            await _showDeviceError(StatusText + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager", $"Amlogic reboot for {device.Serial} failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Publishes the status one Amlogic endpoint just answered, so read-only surfaces (the USB tree) can decorate the
    /// same row without opening the exclusive burning pipe themselves.
    /// <para>发布某个 Amlogic 端点刚刚应答的状态，使只读界面（USB 树）能在不自行打开独占烧录管道的前提下装饰同一行。</para>
    /// </summary>
    /// <param name="device">The device entry the status belongs to. <para>状态所属的设备条目。</para></param>
    private static void PublishAmlogicStatus(DeviceInfo device)
    {
        WeakReferenceMessenger.Default.Send(new AmlogicStatusMessage
        {
            Serial = device.Serial,
            UsbIds = device.UsbIds,
            Stage = device.AmlogicStage,
            VersionText = device.AmlogicVersion,
            UsbMode = device.AmlogicUsbMode,
            ChipId = device.AmlogicChipId,
        });
    }

    /// <summary>
    /// Renders one reported status as the technical tokens the status line shows: UsbMode, stage, version tuple and
    /// the chip id when the stage exposed one. <para>把一次上报状态渲染为状态行显示的技术标记：USB 形态、阶段、
    /// 版本元组，以及阶段暴露芯片 ID 时的芯片 ID。</para>
    /// </summary>
    /// <param name="status">The status the session reported. <para>会话上报的状态。</para></param>
    /// <returns>The status text. <para>状态文本。</para></returns>
    private string DescribeAmlogicStatus(AmlogicDeviceStatus status)
    {
        List<string> parts =
        [
            status.IsWorldCup ? "WorldCup" : "ADNL",
            status.Stage switch
            {
                AmlogicBootStage.BootRom => "BootROM",
                AmlogicBootStage.Spl => "SPL",
                AmlogicBootStage.V2Burning => "V2 Burning",
                _ => "Unknown",
            },
            status.VersionText,
        ];
        if (status.ChipId is { Length: > 0 } chipId)
        {
            parts.Add($"{_localizer.GetString("Device_AmlogicChipId")} {chipId}");
        }

        if (status.RequiresPassword)
        {
            parts.Add(_localizer.GetString("Device_AmlogicPasswordProtected"));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Default Amlogic boot (worldcup) package path the burning page pre-fills; persisted through
    /// <see cref="AppSettings"/> and empty when the user never chose one.
    /// <para>烧录页预填的 Amlogic 默认引导（worldcup）包路径；经 <see cref="AppSettings"/> 持久化，用户未选择时为空。</para>
    /// </summary>
    public string AmlogicBootPackagePath
    {
        get
        {
            EnsureAmlogicSettingsLoaded();
            return _amlogicBootPackagePath;
        }
        set
        {
            EnsureAmlogicSettingsLoaded();
            if (string.Equals(_amlogicBootPackagePath, value, StringComparison.Ordinal))
            {
                return;
            }

            _amlogicBootPackagePath = value ?? string.Empty;
            OnPropertyChanged();
            SaveAmlogicSettings();
        }
    }

    /// <summary>
    /// Index of the persisted post-flash action: 0 leaves the device running, 1 reboots it to the system and 2 powers
    /// it off. The stored value is the stable token, not the number, so a future insert cannot change its meaning.
    /// <para>持久化的烧录后动作序号：0 保持运行、1 重启到系统、2 关机。存储的是稳定标记而不是序号，后续插入选项不会改变其含义。</para>
    /// </summary>
    public int AmlogicPostFlashActionIndex
    {
        get
        {
            EnsureAmlogicSettingsLoaded();
            return _amlogicPostFlashAction switch
            {
                AmlogicPostFlashActionReboot => 1,
                AmlogicPostFlashActionPowerOff => 2,
                _ => 0,
            };
        }
        set
        {
            EnsureAmlogicSettingsLoaded();
            var action = value switch
            {
                1 => AmlogicPostFlashActionReboot,
                2 => AmlogicPostFlashActionPowerOff,
                _ => AmlogicPostFlashActionNone,
            };
            if (string.Equals(_amlogicPostFlashAction, action, StringComparison.Ordinal))
            {
                return;
            }

            _amlogicPostFlashAction = action;
            OnPropertyChanged();
            SaveAmlogicSettings();
        }
    }

    /// <summary>
    /// Whether an Amlogic flash verifies every written block before it reports success; persisted with the other
    /// Amlogic settings.
    /// <para>Amlogic 烧录是否在报告成功之前校验每个已写入的块；与其它 Amlogic 设置一并持久化。</para>
    /// </summary>
    public bool AmlogicVerifyAfterFlash
    {
        get
        {
            EnsureAmlogicSettingsLoaded();
            return _amlogicVerifyAfterFlash;
        }
        set
        {
            EnsureAmlogicSettingsLoaded();
            if (_amlogicVerifyAfterFlash == value)
            {
                return;
            }

            _amlogicVerifyAfterFlash = value;
            OnPropertyChanged();
            SaveAmlogicSettings();
        }
    }

    /// <summary>
    /// Records a boot package path picked in the device window, so the file dialog lives in the view and the value
    /// still goes through the same persisted property.
    /// <para>记录在设备窗口中选到的引导包路径，使文件对话框留在视图层，而取值仍走同一个持久化属性。</para>
    /// </summary>
    /// <param name="path">The picked absolute path; blank clears the stored value.
    /// <para>选中的绝对路径；为空时清除已存取值。</para></param>
    internal void SetAmlogicBootPackagePath(string path) => AmlogicBootPackagePath = path;

    private void EnsureAmlogicSettingsLoaded()
    {
        if (_amlogicSettingsLoaded)
        {
            return;
        }

        _amlogicSettingsLoaded = true;
        var settings = SettingsPersistenceService.Instance.LoadSettings();
        _amlogicBootPackagePath = settings.AmlogicBootPackagePath;
        _amlogicPostFlashAction = settings.AmlogicPostFlashAction switch
        {
            AmlogicPostFlashActionReboot or AmlogicPostFlashActionPowerOff => settings.AmlogicPostFlashAction,
            _ => AmlogicPostFlashActionNone,
        };
        _amlogicVerifyAfterFlash = settings.AmlogicVerifyAfterFlash;
    }

    /// <summary>
    /// Merges the three Amlogic preferences into the settings file on disk, so a save from this panel never
    /// overwrites an unrelated setting written by another window.
    /// <para>把三项 Amlogic 偏好合并进磁盘上的设置文件，使本面板的保存绝不覆盖其它窗口写入的无关设置。</para>
    /// </summary>
    private void SaveAmlogicSettings()
    {
        var settings = SettingsPersistenceService.Instance.LoadSettings();
        settings.AmlogicBootPackagePath = _amlogicBootPackagePath;
        settings.AmlogicPostFlashAction = _amlogicPostFlashAction;
        settings.AmlogicVerifyAfterFlash = _amlogicVerifyAfterFlash;
        SettingsPersistenceService.Instance.SaveSettings(settings);
    }
}