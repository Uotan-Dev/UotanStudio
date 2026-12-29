using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Comm.Protocols.Adb.Pairing;
using UotanStudio.Comm.Routing;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;

namespace UotanStudio.ViewModels.Shell.Devices;

public partial class DeviceViewModel
{
    internal static IWindowService Windows { get; set; } = NullWindowService.Instance;

    private CancellationTokenSource? _connectionCancellation;

    public string RemoteAddress
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                NotifyRemoteAddressChanged();
            }
        }
    } = string.Empty;

    /// <summary>
    /// Gets or sets the manually entered ADB pairing code; when it is present, the remote address is the
    /// pairing <c>ip:port</c> shown by the phone and the connect command pairs before connecting.
    /// <para>获取或设置手动输入的 ADB 配对码；填写后，远程地址即手机显示的配对 <c>ip:port</c>，
    /// 连接命令会先完成配对再连接。</para>
    /// </summary>
    public string RemotePairingCode
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(HasPairingCode));
                NotifyRemoteAddressChanged();
            }
        }
    } = string.Empty;

    /// <summary>
    /// Gets whether the remote panel will pair with the entered code before connecting.
    /// <para>获取远程面板是否会在连接前使用已输入的配对码完成配对。</para>
    /// </summary>
    public bool HasPairingCode => IsRemoteAdb && !string.IsNullOrWhiteSpace(RemotePairingCode);

    /// <summary>
    /// Gets whether the selected remote protocol supports ADB pairing controls.
    /// <para>获取当前远程协议是否支持 ADB 配对控件。</para>
    /// </summary>
    public bool IsRemoteAdb => RemoteProtocolIndex == 0;

    public int RemoteProtocolIndex
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                NotifyRemoteAddressChanged();
                OnPropertyChanged(nameof(IsRemoteAdb));
                OnPropertyChanged(nameof(HasPairingCode));
                OpenQrPairingCommand.NotifyCanExecuteChanged();
            }
        }
    }

    private DeviceProtocolKind RemoteProtocol => RemoteProtocolIndex switch
    {
        0 => DeviceProtocolKind.Adb,
        1 => DeviceProtocolKind.Hdc,
        2 => DeviceProtocolKind.Fastboot,
        3 => DeviceProtocolKind.Fastboot,
        _ => (DeviceProtocolKind)(-1)
    };

    private DeviceTransportKind RemoteProtocolTransport => RemoteProtocolIndex == 3
        ? DeviceTransportKind.Udp
        : DeviceTransportKind.Tcp;

    public bool HasInvalidRemoteAddress => !string.IsNullOrEmpty(RemoteAddress) &&
        (!DeviceMonitorService.TryNormalizeNetworkAddress(RemoteProtocol, RemoteAddress, out _,
             RemoteProtocolTransport) ||
         (HasPairingCode && !DeviceMonitorService.TryNormalizePairingEndpoint(RemoteAddress, out _, out _)));

    public bool IsConnectionBusy
    {
        get;
        private set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanManageSelectedConnection));
                OnPropertyChanged(nameof(IsDeviceOperationBusy));
                ConnectCommand.NotifyCanExecuteChanged();
                DisconnectCommand.NotifyCanExecuteChanged();
                ConnectRemoteCommand.NotifyCanExecuteChanged();
                OpenQrPairingCommand.NotifyCanExecuteChanged();
                CancelConnectionCommand.NotifyCanExecuteChanged();
                foreach (var device in Devices)
                {
                    device.NotifyConnectionAvailabilityChanged();
                }
            }
        }
    }

    /// <summary>
    /// Gets whether device discovery or a connection operation is active.
    /// <para>获取设备扫描或连接操作是否正在进行。</para>
    /// </summary>
    public bool IsDeviceOperationBusy => IsRefreshing || IsConnectionBusy;

    public bool CanManageSelectedConnection => !IsConnectionBusy && SelectedDevice?.CanManageConnection == true;

    private bool CanConnectRemote() => !IsConnectionBusy && !string.IsNullOrWhiteSpace(RemoteAddress);

    private void NotifyRemoteAddressChanged()
    {
        OnPropertyChanged(nameof(HasInvalidRemoteAddress));
        ConnectRemoteCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanConnectRemote))]
    private async Task ConnectRemoteAsync()
    {
        if (!CanConnectRemote())
        {
            return;
        }
        if (!DeviceMonitorService.TryNormalizeNetworkAddress(RemoteProtocol, RemoteAddress, out var address,
                RemoteProtocolTransport) ||
            (HasPairingCode && !DeviceMonitorService.TryNormalizePairingEndpoint(RemoteAddress, out _, out _)))
        {
            await _showDeviceError(_localizer.GetString("Device_RemoteInvalidAddress"));
            return;
        }
        await ChangeNetworkConnectionAsync(RemoteProtocol, address, null, RemoteProtocolTransport,
            RemotePairingCode);
    }

    /// <summary>
    /// Opens the QR wireless pairing window; pairing and remote connections are mutually
    /// exclusive, so the entry is disabled while busy.
    /// <para>打开扫码无线配对窗口；配对流程与远程连接互斥，忙碌时禁用入口。</para>
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenQrPairing))]
    private async Task OpenQrPairingAsync()
    {
        if (!CanOpenQrPairing())
        {
            return;
        }
        if (!Windows.HasOwnerWindow)
        {
            return;
        }
        IsConnectionBusy = true;
        try
        {
            await Windows.ShowQrPairingAsync();
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Error, "DeviceManager", $"Open QR pairing failed: {ex.Message}");
            await _showDeviceError(UserError.DescribeInner(ex));
        }
        finally
        {
            IsConnectionBusy = false;
        }
    }

    private bool CanOpenQrPairing() => IsRemoteAdb && !IsConnectionBusy;

    [RelayCommand(CanExecute = nameof(CanManageSelectedConnection))]
    private async Task ConnectAsync()
    {
        if (!CanManageSelectedConnection || SelectedDevice is not { } device)
        {
            return;
        }
        await ChangeNetworkConnectionAsync(device.Protocol, device.Serial, null, device.Device.Transport);
    }

    [RelayCommand(CanExecute = nameof(CanManageSelectedConnection))]
    private async Task DisconnectAsync()
    {
        if (!CanManageSelectedConnection || SelectedDevice is not { } device)
        {
            return;
        }
        await ChangeNetworkConnectionAsync(device.Protocol, device.Serial, device.Device, device.Device.Transport);
    }

    [RelayCommand(CanExecute = nameof(IsConnectionBusy))]
    private void CancelConnection() => _connectionCancellation?.Cancel();

    private static async Task ExecuteNetworkConnectionAsync(DeviceProtocolKind protocol, string address,
        DetectedDevice? disconnect, DeviceTransportKind transport, CancellationToken cancellationToken)
    {
        if (disconnect is null)
        {
            await App.DeviceMonitor.ConnectNetworkDeviceAsync(protocol, address, cancellationToken, transport);
        }
        else if (protocol == DeviceProtocolKind.Hdc)
        {
            await App.DeviceMonitor.HdcDisconnectAsync(disconnect, cancellationToken);
        }
        else if (protocol == DeviceProtocolKind.Fastboot)
        {
            await App.DeviceMonitor.DisconnectFastbootAsync(disconnect, cancellationToken);
        }
        else
        {
            await App.DeviceMonitor.DisconnectAdbAsync(disconnect, cancellationToken);
        }
    }

    private async Task ChangeNetworkConnectionAsync(DeviceProtocolKind protocol, string address,
        DetectedDevice? disconnect, DeviceTransportKind transport = DeviceTransportKind.Tcp,
        string? pairingCode = null)
    {
        var pairing = disconnect is null && protocol == DeviceProtocolKind.Adb &&
            !string.IsNullOrWhiteSpace(pairingCode);
        using var cancellation = new CancellationTokenSource();
        _connectionCancellation = cancellation;
        IsConnectionBusy = true;
        var operation = pairing ? "Pair" : disconnect is null ? "Connect" : "Disconnect";
        var refreshedAfterChange = false;
        try
        {
            var connectedAddress = address;
            if (pairing)
            {
                connectedAddress = await _pairWithCode(address, pairingCode!, null, cancellation.Token)
                    .ConfigureAwait(true);
                RemoteAddress = connectedAddress;
                RemotePairingCode = string.Empty;
            }
            else
            {
                await _changeNetworkConnection(protocol, address, disconnect, transport, cancellation.Token);
            }
            if (_monitorDevices)
            {
                if (_refreshTask is { IsCompleted: false })
                {
                    await _refreshTask.WaitAsync(cancellation.Token);
                }
                await App.DeviceMonitor.ForceRefreshAsync();
                await RefreshDevicesAsync().WaitAsync(cancellation.Token);
                refreshedAfterChange = true;
            }
            if (disconnect is null)
            {
                var connected = Devices.FirstOrDefault(entry => entry.Connections.Any(
                    endpoint => endpoint.Protocol == protocol && endpoint.Serial == connectedAddress &&
                        endpoint.Transport == transport));
                if (connected is not null)
                {
                    connected.SelectedConnection = connected.Connections.First(
                        endpoint => endpoint.Protocol == protocol && endpoint.Serial == connectedAddress &&
                            endpoint.Transport == transport);
                    SelectedDevice = connected;
                }
            }
            _log.Write(LogLevel.Info, "DeviceManager", $"{operation} {protocol} {connectedAddress}: OK");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            _log.Write(LogLevel.Info, "DeviceManager", $"{operation} {protocol} {address}: canceled");
        }
        catch (AdbQrPairingConnectPortException ex) when (pairing)
        {
            RemotePairingCode = string.Empty;
            if (ex.SuggestedPort != 0)
            {
                RemoteAddress = DebugBridgeNetworkAddress.FormatEndpoint(ex.Host, ex.SuggestedPort);
            }
            await _showDeviceError(string.Format(_localizer.GetString("Device_RemotePairingPortNeeded"), address));
            _log.Write(LogLevel.Warn, "DeviceManager",
                $"{operation} {protocol} {address}: paired, but no secure connect port was confirmed: {ex.Message}");
        }
        catch (Exception ex)
        {
            await _showDeviceError(pairing
                ? string.Format(_localizer.GetString("Device_RemotePairingFailed"), address, UserError.DescribeInner(ex))
                : string.Format(_localizer.GetString("Device_RemoteFailed"), address) + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager", $"{operation} {protocol} {address}: {ex.Message}");
        }
        finally
        {
            _connectionCancellation = null;
            IsConnectionBusy = false;
            if (_monitorDevices && !refreshedAfterChange)
            {
                await App.DeviceMonitor.ForceRefreshAsync();
            }
        }
    }

    private async Task ShowDeviceErrorAsync(string message)
    {
        var owner = DialogService.GetOwnerWindow();
        if (owner is not null)
        {
            await DialogService.ShowAsync(owner, _localizer.GetString("Menu_DeviceManager"), message,
                Ursa.Controls.MessageBoxIcon.Error);
        }
    }

    private static async Task<string> DefaultPairWithCodeAsync(string address, string pairingCode,
        IProgress<WirelessPairingProgress>? progress, CancellationToken cancellationToken)
    {
        var outcome = await App.DeviceMonitor.PairWithCodeAsync(address, pairingCode, progress, cancellationToken)
            .ConfigureAwait(true);
        return outcome.Address;
    }

    /// <summary>Whether the active endpoint supports this reboot destination.
    /// <para>当前端点是否支持此重启目标。</para></summary>
    public bool CanRebootTo(string? mode) => SelectedDevice?.SupportsReboot(mode) == true;

    public bool CanRebootToFastbootd => CanRebootTo("fastbootd");
    public bool CanRebootToSystem => CanRebootTo("system");
    public bool CanRebootToBootloader => CanRebootTo("bootloader");
    public bool CanRebootToRecovery => CanRebootTo("recovery");
    public bool CanRebootToEdl => CanRebootTo("edl");
    public bool CanPowerOffEdl => CanRebootTo("poweroff");

    /// <summary>Confirms a device-specific reboot or power-off operation.
    /// <para>确认当前设备的重启或关机操作。</para></summary>
    [RelayCommand(CanExecute = nameof(CanRebootTo))]
    private async Task RebootAsync(string? mode)
    {
        var device = SelectedDevice;
        if (device == null || string.IsNullOrEmpty(mode) || !CanRebootTo(mode))
        {
            return;
        }

        var modeDisplayName = mode switch
        {
            "system" => _localizer.GetString("Device_ModeSystem"),
            "bootloader" => _localizer.GetString("Device_ModeBootloader"),
            "fastbootd" => _localizer.GetString("Device_ModeFastbootd"),
            "recovery" => _localizer.GetString("Device_ModeRecovery"),
            "edl" => _localizer.GetString("Device_ModeEdl"),
            "poweroff" => _localizer.GetString("Device_ModePowerOff"),
            _ => mode
        };

        var owner = DialogService.GetOwnerWindow();
        if (owner is null)
        {
            return;
        }

        var endpoint = device.Device;
        bool StillSelected() => SelectedDevice?.Device is { } current && current.Protocol == endpoint.Protocol &&
            current.Key == endpoint.Key && current.PhysicalId == endpoint.PhysicalId && current.Serial == endpoint.Serial &&
            CanRebootTo(mode);

        var controlTarget = (endpoint.Protocol, mode) switch
        {
            (DeviceProtocolKind.Edl, "recovery") => EdlRebootTarget.Recovery,
            (DeviceProtocolKind.Edl, "fastbootd") => EdlRebootTarget.Fastbootd,
            _ => (EdlRebootTarget?)null
        };
        if (controlTarget is null)
        {
            var confirmed = await DialogService.ConfirmAsync(owner,
                _localizer.GetString("Device_RebootConfirmTitle"),
                string.Format(_localizer.GetString("Device_RebootConfirmMessage"), modeDisplayName) + $"\n{device.Serial}");
            if (!confirmed || !StillSelected())
            {
                return;
            }
        }

        async Task<bool> ConfirmMiscAsync(int lun, long start, long last) =>
            await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (!StillSelected())
                {
                    return false;
                }

                var confirmed = await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
                {
                    TabTitle = _localizer.GetString("Menu_DeviceManager"),
                    Title = _localizer.GetString("Device_RebootConfirmTitle"),
                    Detail = string.Format(_localizer.GetString("Device_EdlMiscConfirm"), device.ConfirmationIdentity,
                        modeDisplayName, lun, start, last, EdlModeSwitchPlanner.ControlImageBytes),
                    ConfirmWord = "MISC",
                    DeviceIdentifier = device.ConfirmationIdentity
                });
                return confirmed && StillSelected();
            });

        var previousStatus = StatusText;
        StatusText = $"{_localizer.GetString("Device_Reboot")} {endpoint.Serial} -> {mode}...";
        try
        {
            var result = controlTarget is { } target
                ? await App.DeviceMonitor.RebootEdlWithControlAsync(endpoint, target, ConfirmMiscAsync).ConfigureAwait(true)
                : await App.DeviceMonitor.RebootAsync(endpoint, mode).ConfigureAwait(true);
            if (result is not { } ok)
            {
                StatusText = previousStatus;
                return;
            }

            StatusText = ok
                ? $"{_localizer.GetString("Device_Reboot")} {endpoint.Serial} -> {mode} OK"
                : $"{_localizer.GetString("Device_Reboot")} {endpoint.Serial} -> {mode} FAIL";
            if (!ok)
            {
                await _showDeviceError(controlTarget is null ? StatusText : _localizer.GetString("Device_EdlMiscUnsafe"));
            }
            _log.Write(ok ? LogLevel.Info : LogLevel.Error, "DeviceManager",
                $"Reboot {endpoint.Serial} -> {mode}: {(ok ? "OK" : "FAIL")}");
        }
        catch (Exception ex)
        {
            StatusText = $"{_localizer.GetString("Device_Reboot")} {endpoint.Serial} -> {mode} {_localizer.GetString("UserError_Failed")}";
            await _showDeviceError(StatusText + "\n" + UserError.DescribeInner(ex));
            _log.Write(LogLevel.Error, "DeviceManager",
                $"Reboot {endpoint.Serial} -> {mode} failed: {ex.Message}");
        }
    }

}