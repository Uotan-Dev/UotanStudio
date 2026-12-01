using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.Input;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Firmware.HarmonyMeta.Hap;
using UotanStudio.Services;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Harmony;
using UotanStudio.Services.Ui;

namespace UotanStudio.ViewModels.Shell.Devices;

public partial class DeviceViewModel
{
    /// <remarks>
    /// The whole detail pass shares one direct session. Each additional direct session costs a USB interface
    /// open, a stale-block drain and a fresh daemon handshake, and measured on a real target that came to
    /// roughly 260 ms per command against about 80 ms when the command reused an open session.
    /// <para>整轮详情查询共用一个直连会话。每多开一个直连会话都要付出 USB 接口打开、陈旧块排空与全新
    /// 守护进程握手的代价；在真机上实测约为每条命令 260 ms，而复用已打开会话的命令约为 80 ms。</para>
    /// An interface another host owns is a property of the target, not of the refresh: it is recorded once
    /// here instead of failing the whole device list and repeating the same failed open per command.
    /// <para>被其他主机占用的接口是目标设备的属性，而不是刷新流程的问题：在此处记录一次即可，
    /// 不让整个设备列表失败，也不在每条命令上重复同样的失败打开。</para>
    /// Stable parameters are cached per physical device; a cached key skips its command entirely and its
    /// value fills the device entry directly.
    /// <para>稳定参数按物理设备缓存；命中缓存的键完全跳过其命令，值直接填入设备条目。</para>
    /// One unusable command must not blank the rest of the pass; the warning names it so a target whose
    /// hidumper or df is missing is distinguishable in the log.
    /// <para>单条不可用命令不得清空整轮其余结果；警告会点名该命令，使 hidumper 或 df 缺失的目标
    /// 在日志中可被区分。</para>
    /// </remarks>
    private async Task EnrichHdcInfoAsync(DeviceInfo device)
    {
        var endpoint = device.Device;
        var monitor = App.DeviceMonitor;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;

        // The route decision, the direct session open and every shell command reach the device or the local
        // server over sockets and USB, and opening a direct session also re-enumerates the USB tree. None of
        // that may run on the UI thread: the device list refresh is dispatched from the UI dispatcher, so
        // doing it here made the whole window freeze for seconds whenever the route probe or the interface
        // open had to wait — which is exactly what an Android target on the bus makes more likely.
        // 路由判定、直连会话打开与每条 shell 命令都会经套接字或 USB 触及设备或本机 server，打开直连会话还会
        // 重新枚举 USB 树。这些都不能在 UI 线程上执行：设备列表刷新由 UI 调度器派发，放在这里会让整个窗口
        // 冻结数秒——而总线上插着 Android 设备时，路由探测与接口打开恰恰更容易等待。
        HdcSessionHandle? lease = null;
        HdcSession? session = null;
        HdcServerClient? serverClient = null;
        var useServer = await Task.Run(() => DeviceMonitorService.UseHdcServerFor(device.Device), token)
            .ConfigureAwait(true);
        if (!useServer)
        {
            var openedLease = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var opened = await Task.Run(() => monitor.OpenHdcLease(device.Device), token).ConfigureAwait(true);
                if (opened is { } value)
                {
                    lease = value.Lease;
                    session = value.Session;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.Write(LogLevel.Warn, "DeviceManager",
                    $"HDC direct session for {device.Serial} could not be opened: {ex.GetType().Name}: {ex.Message}");
            }

            openedLease.Stop();
            if (session is null)
            {
                _log.Write(LogLevel.Debug, "DeviceManager",
                    $"HDC detail for {device.Serial} was skipped after {openedLease.ElapsedMilliseconds} ms without a direct session.");
                return;
            }

            _log.Write(LogLevel.Debug, "DeviceManager",
                $"HDC direct session for {device.Serial} opened in {openedLease.ElapsedMilliseconds} ms.");
        }

        if (session is null && useServer)
        {
            serverClient = new HdcServerClient(
                UotanStudio.Comm.DeviceCommunicationConfiguration.ServerHost, HdcServerClient.DefaultServerPort);
        }

        var detailWatch = System.Diagnostics.Stopwatch.StartNew();
        var queryCount = 0;
        var cacheEndpoint = device.Device.Endpoint;
        var cached = cacheEndpoint is null ? null : monitor.CachedDeviceProperties(cacheEndpoint);
        var fresh = new Dictionary<string, string>(StringComparer.Ordinal);
        var serverTargetUnavailable = false;

        async Task<string> Run(string command)
        {
            queryCount++;
            if (serverTargetUnavailable)
            {
                throw new IOException("The HDC server target is no longer available.");
            }
            if (session is not null)
            {
                return await HdcDeviceService.ShellOnSessionAsync(session, command, token);
            }

            if (serverClient is not null)
            {
                return await HdcDeviceService.ShellOnClientAsync(serverClient, device.Device, command, token);
            }

            return await monitor.HdcShellAsync(device.Device, command, token);
        }

        try
        {
            async Task Parameter(string name, string cacheKey, Action<string> apply)
            {
                if (serverTargetUnavailable)
                {
                    apply("--");
                    return;
                }

                if (cached is not null && cached.TryGetValue(cacheKey, out var cachedValue))
                {
                    apply(cachedValue);
                    return;
                }

                string value;
                try
                {
                    value = (await Run("param get " + HdcDeviceServices.QuoteShellArgument(name)).ConfigureAwait(true)).Trim();
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (IsHdcTargetUnavailable(ex))
                    {
                        serverTargetUnavailable = true;
                        _log.Write(LogLevel.Warn, "DeviceManager",
                            $"HDC target {device.Serial} became unavailable while reading parameter '{name}': {ex.Message}");
                    }
                    else
                    {
                        _log.Write(LogLevel.Warn, "DeviceManager",
                            $"HDC parameter '{name}' for {device.Serial} failed: {ex.GetType().Name}: {ex.Message}");
                    }

                    value = "--";
                }

                if (value != "--")
                {
                    fresh[cacheKey] = value;
                }

                apply(value);
            }

            async Task Optional(string command, Action<string> apply)
            {
                if (serverTargetUnavailable)
                {
                    return;
                }

                string text;
                try
                {
                    text = await Run(command).ConfigureAwait(true);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    if (IsHdcTargetUnavailable(ex))
                    {
                        serverTargetUnavailable = true;
                        _log.Write(LogLevel.Warn, "DeviceManager",
                            $"HDC target {device.Serial} became unavailable while running detail command '{command}': {ex.Message}");
                    }
                    else
                    {
                        _log.Write(LogLevel.Warn, "DeviceManager",
                            $"HDC detail command '{command}' for {device.Serial} failed: {ex.GetType().Name}: {ex.Message}");
                    }

                    return;
                }

                apply(text);
            }

            if (!ReferenceEquals(device.Device, endpoint))
            {
                return;
            }

            await Parameter("const.product.brand", "hdc:brand", value => device.Brand = value);
            await Parameter("const.product.model", "hdc:model", value => device.Model = value);
            await Parameter("const.product.name", "hdc:codename", value => device.CodeName = value);
            await Parameter("const.ohos.fullname", "hdc:systemversion", value => device.SystemVersion = value);
            await Parameter("const.ohos.apiversion", "hdc:sdk", value => device.SdkVersion = value);
            await Parameter("const.product.cpu.abilist", "hdc:cpuabi", value => device.CpuAbi = value);
            await Parameter("const.product.software.version", "hdc:compile", value => device.CompileVersion = value);
            if (cached is not null && cached.TryGetValue("hdc:kernel", out var kernel))
            {
                device.Kernel = kernel;
            }
            else
            {
                await Optional("uname -r", text =>
                {
                    device.Kernel = text.Trim();
                    fresh["hdc:kernel"] = device.Kernel;
                });
            }
            if (cached is not null
                && cached.TryGetValue("hdc:cpucode", out var cpuCode)
                && cached.TryGetValue("hdc:boardid", out var boardId)
                && cached.TryGetValue("hdc:bl", out var blStatus)
                && cached.TryGetValue("hdc:slot", out var slot))
            {
                device.CpuCode = cpuCode;
                device.BoardId = boardId;
                device.BlStatus = blStatus;
                device.Slot = slot;
            }
            else
            {
                await Optional("hidumper -c base", text =>
                {
                    var details = DevicePropertyReader.ParseHarmonyBootDetails(text, _localizer.GetString);
                    device.CpuCode = details.SocPlatform;
                    device.BoardId = details.BoardId;
                    device.BlStatus = details.LockState;
                    device.Slot = details.Slot;
                    if (details.SocPlatform != "--")
                    {
                        fresh["hdc:cpucode"] = details.SocPlatform;
                    }

                    if (details.BoardId != "--")
                    {
                        fresh["hdc:boardid"] = details.BoardId;
                    }

                    if (details.LockState != "--")
                    {
                        fresh["hdc:bl"] = details.LockState;
                    }

                    if (details.Slot != "--")
                    {
                        fresh["hdc:slot"] = details.Slot;
                    }
                });
            }

            await Optional("hidumper -s DisplayManagerService -a '-a'", text =>
            {
                device.Resolution = DevicePropertyReader.ParseHarmonyResolution(text);
                device.Density = DevicePropertyReader.ParseHarmonyDensity(text);
            });
            await Optional("hidumper -s BatteryService -a '-i'", text =>
            {
                var (level, description) = DevicePropertyReader.ParseHarmonyBattery(text);
                device.BatteryLevel = level;
                device.BatteryText = description;
            });
            await Optional("uptime", text =>
            {
                var powerOn = DevicePropertyReader.FormatUptime(text, _localizer.GetString);
                if (powerOn == "--")
                {
                    _log.Write(LogLevel.Warn, "DeviceManager",
                        $"HDC uptime for {device.Serial} could not be parsed: '{text.Trim()}'");
                }

                device.PowerOnTime = powerOn;
            });
            await Optional("cat /proc/meminfo", text =>
            {
                var (level, description) = DevicePropertyReader.ParseMem(text);
                device.MemLevel = level;
                device.MemText = description;
            });
            await Optional("df -k /data 2>/dev/null || df -k /storage/emulated 2>/dev/null || df -k /sdcard 2>/dev/null", text =>
            {
                var (level, description) = DevicePropertyReader.ParseDisk(text);
                device.DiskLevel = level;
                device.DiskText = description;
            });
        }
        catch (Exception ex)
        {
            _log.Write(LogLevel.Debug, "DeviceManager", $"HDC details unavailable: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(device.Device, endpoint) && cacheEndpoint is not null && fresh.Count > 0)
            {
                monitor.CacheDeviceProperties(cacheEndpoint, fresh);
            }

            if (ReferenceEquals(device.Device, endpoint))
            {
                MarkSelectedEndpointEnriched(device);
            }

            detailWatch.Stop();
            _log.Write(LogLevel.Info, "DeviceManager",
                $"HDC detail for {device.Serial}: {queryCount} query(ies) in {detailWatch.ElapsedMilliseconds} ms "
                + $"over {(session is null ? "the server route" : "one shared direct session")}.");
            // Returning a direct-route lease tears the USB session down; that teardown must not run on the
            // UI thread either, or the freeze simply moves to the end of the pass.
            // 归还直连路由的租约会拆掉 USB 会话；这段清理同样不能跑在 UI 线程，否则冻结只是挪到了本轮末尾。
            var releasedLease = lease;
            var releasedServer = serverClient;
            lease = null;
            serverClient = null;
            await Task.Run(() =>
            {
                releasedLease?.Dispose();
                releasedServer?.Dispose();
            }).ConfigureAwait(true);
        }
    }

    private static bool IsHdcTargetUnavailable(Exception exception)
    {
        var message = exception.ToString();
        return message.Contains("E001005", StringComparison.OrdinalIgnoreCase)
            || message.Contains("need connect-key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Device not found or connected", StringComparison.OrdinalIgnoreCase);
    }

    private bool CanHdcOperation() => SelectedDevice?.IsHdc == true;

    [RelayCommand(CanExecute = nameof(CanHdcOperation), IncludeCancelCommand = true)]
    private async Task HdcOperationAsync(string operation, CancellationToken cancellationToken)
    {
        var device = SelectedDevice;
        var owner = DialogService.GetOwnerWindow();
        if (device?.IsHdc != true || owner is null) return;
        var language = _localizer;
        var title = language.GetString("Device_Hdc" + operation);
        var monitor = App.DeviceMonitor;
        try
        {
            string result;
            if (operation is "Send" or "Install")
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = title,
                    AllowMultiple = false,
                    FileTypeFilter = operation == "Install"
                        ? [new FilePickerFileType("HarmonyOS") { Patterns = ["*.hap", "*.hsp", "*.app"] }]
                        : [FilePickerFileTypes.All]
                });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path is null) return;
                var remote = operation == "Send"
                    ? await DialogService.InputAsync(owner, language.GetString("Device_HdcRemotePath"), "/data/local/tmp/" + Path.GetFileName(path))
                    : null;
                if (operation == "Send" && remote is null) return;
                if (operation == "Install" && Path.GetExtension(path) is ".hap" or ".hsp"
                    && !HapInspector.IsSigned(path))
                {
                    var signTitle = language.GetString("Agc_SignConfirmTitle");
                    if (await DialogService.ConfirmAsync(owner, signTitle, language.GetString("Agc_SignConfirmMessage")))
                    {
                        var signing = new HapSigningService();
                        var progress = new Progress<string>(step =>
                        {
                            StatusText = $"{signTitle}: {step}";
                        });
                        path = (await signing.EnsureSignedAsync(path, device.Device, progress, cancellationToken)
                            .ConfigureAwait(true)).PackagePath;
                    }
                }

                if (!await DialogService.ConfirmAsync(owner, title, $"{device.Serial}\n{path}\n{remote}")) return;
                result = operation == "Install" ? await monitor.HdcInstallAsync(device.Device, path, cancellationToken)
                    : await monitor.HdcSendFileAsync(device.Device, path, remote!, cancellationToken);
            }
            else if (operation == "Receive")
            {
                var remote = await DialogService.InputAsync(owner, language.GetString("Device_HdcRemotePath"));
                if (remote is null) return;
                var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                { Title = title, SuggestedFileName = Path.GetFileName(remote) });
                var path = file?.TryGetLocalPath();
                if (path is null) return;
                result = await monitor.HdcReceiveFileAsync(device.Device, remote, path, cancellationToken);
            }
            else if (operation == "Uninstall")
            {
                var bundle = await DialogService.InputAsync(owner, language.GetString("Device_HdcBundleName"));
                if (bundle is null) return;
                if (!await DialogService.ConfirmAsync(owner, title, $"{device.Serial}\n{bundle}")) return;
                result = await monitor.HdcUninstallAsync(device.Device, bundle, cancellationToken);
            }
            else throw new NotSupportedException(operation);
            var displayResult = operation is "Install" or "Uninstall"
                ? HdcDeviceService.LocalizeApplicationResult(result, operation == "Uninstall")
                : result.Trim();
            StatusText = $"{title}: {displayResult}";
            _log.Write(LogLevel.Info, "DeviceManager", StatusText);
        }
        catch (OperationCanceledException) { StatusText = language.GetString("Device_HdcCancelled"); }
        catch (Exception ex)
        {
            StatusText = $"{title}: {UserError.DescribeInner(ex)}";
            _log.Write(LogLevel.Error, "DeviceManager", StatusText);
            await DialogService.ShowAsync(owner, title, UserError.DescribeInner(ex), Ursa.Controls.MessageBoxIcon.Error);
        }
    }
}