using System.Globalization;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;

namespace UotanStudio.ViewModels.Flash;

/// <summary>
/// AMLogic page actions: the status readout published to the shared device status table, the ampack container the
/// shared package loader routes to this section, the grid rows it publishes, the option state the write reads and the
/// write run itself. The plan is read by <see cref="AmlogicFlashPackage"/> and executed through the device monitor's
/// Amlogic session, so the view model owns no container parsing and no device I/O.
/// <para>晶晨页面动作：发布到通用设备状态表的状态读取、通用包加载器路由到本分类的 ampack 容器、其发布的分区网格行、
/// 写入读取的选项状态以及写入运行本身。计划由 <see cref="AmlogicFlashPackage"/> 读取并经设备监视器的晶晨会话执行，
/// 因此视图模型既不解析容器也不直接读写设备。</para>
/// </summary>
public sealed partial class FlashViewModel
{
    /// <summary>Cooperative bound for one Amlogic status query, matching the page's other identity reads.
    /// <para>单次晶晨状态查询的协作式时限，与页面其它身份读取一致。</para></summary>
    private const int AmlogicStatusTimeoutMs = 5000;

    /// <summary>The plan read from the loaded container, or <see langword="null"/> while none is loaded.
    /// <para>已加载容器所读出的计划；未加载时为 <see langword="null"/>。</para></summary>
    private AmlogicFlashPackage? _amlogicPackage;

    /// <summary>Page package path the loaded plan was read from, compared before a run so a path edited after the
    /// load never writes the previous container's plan.
    /// <para>已加载计划的来源页面包路径；运行前比对，使加载后被改过的路径绝不会写入上一个容器的计划。</para></summary>
    private string _amlogicLoadedPath = string.Empty;

    /// <summary>Status the selected endpoint answered most recently, kept per device key so re-selecting the same
    /// endpoint republishes it without another handshake; the shared read action clears it.
    /// <para>所选端点最近一次应答的状态，按设备键保存，使重新选中同一端点时直接重发而无需再次握手；通用读取动作会清除它。</para></summary>
    private (string Key, AmlogicDeviceStatus Status)? _amlogicStatusCache;

    /// <summary>Whether the write erases the storage before the chosen partitions are written.
    /// <para>写入所选分区之前是否擦除存储。</para></summary>
    [ObservableProperty]
    private bool _amlogicEraseBeforeFlash;

    /// <summary>Whether a container plan is loaded, which is what the shared flash action needs.
    /// <para>是否已加载容器计划，即通用烧录动作所需的条件。</para></summary>
    internal bool HasAmlogicPlan => _amlogicPackage is not null;

    /// <summary>
    /// Amlogic section: the pane answers only on an AMLogic endpoint while the three option check boxes stay page
    /// state that carries only the busy condition; the device read, package loader, grid and flash run are the shared
    /// controls above the section.
    /// <para>晶晨分类：面板只在晶晨端点上应答，三个选项复选框仍是只持有忙碌条件的页面状态；设备读取、包加载、分区列表与
    /// 烧录运行都使用分类上方的通用控件。</para>
    /// </summary>
    private void RegisterAmlogicControlGates()
    {
        RegisterGate("AmlogicExpander", FlashControlGate.SectionHeader("AmlogicExpander"));
        RegisterGate("AmlogicPane", FlashControlGate.Section("AmlogicPane", FlashDeviceMode.Amlogic, busyDisabled: true));
        RegisterGate("AmlogicEraseBox", FlashControlGate.BusyOnly("AmlogicEraseBox"));
    }

    /// <summary>
    /// Queries the selected endpoint once and publishes its stage, USB identity shape, identify tuple and chip id into
    /// the shared device status table. A cached answer for the same device key republishes without another handshake.
    /// <para>查询一次所选端点并把其阶段、USB 身份形态、身份元组与芯片 ID 发布到通用设备状态表。同一设备键的缓存应答
    /// 直接重发而无需再次握手。</para>
    /// </summary>
    internal async void RefreshAmlogicDeviceStatus()
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Amlogic } device)
        {
            _amlogicStatusCache = null;
            RefreshDeviceUiGate();
            return;
        }

        if (_amlogicStatusCache is { } cached && string.Equals(cached.Key, device.Key, StringComparison.Ordinal))
        {
            ApplyAmlogicStatus(cached.Status);
            return;
        }

        await QueryAmlogicStatusAsync(device).ConfigureAwait(true);
    }

    /// <summary>
    /// Reads the selected endpoint's burning status for the shared read-device-info action, discarding any cached
    /// answer first so the device is asked again and the shared status table describes this read.
    /// <para>为通用读取设备信息动作读取所选端点的烧录状态，先丢弃缓存应答使设备被再次询问，并让通用状态表描述本次读取。</para>
    /// </summary>
    /// <param name="device">The selected AMLogic endpoint. <para>所选晶晨端点。</para></param>
    internal async Task RefreshAmlogicDeviceTableAsync(DetectedDevice device)
    {
        _amlogicStatusCache = null;
        await QueryAmlogicStatusAsync(device).ConfigureAwait(true);
    }

    /// <summary>
    /// Queries one Amlogic endpoint and publishes its status rows or, on failure, logs the reason and clears the table
    /// so it never keeps describing an earlier read. A stale answer resolves against the generation it started with.
    /// <para>查询一个晶晨端点并发布其状态行；失败时记录原因并清空状态表，使其绝不继续描述更早的读取。过期应答按起始世代号丢弃。</para>
    /// </summary>
    /// <param name="device">The endpoint to query. <para>要查询的端点。</para></param>
    private async Task QueryAmlogicStatusAsync(DetectedDevice device)
    {
        var language = _localizer;
        var epoch = BeginDeviceStatusRefresh();
        try
        {
            using var timeout = new CancellationTokenSource(AmlogicStatusTimeoutMs);
            var status = await Task.Run(() => App.DeviceMonitor.QueryAmlogicStatusAsync(device, timeout.Token),
                timeout.Token).ConfigureAwait(true);
            if (SelectedDevice?.Key != device.Key || epoch != _rkStatusRefreshEpoch)
            {
                return;
            }

            _amlogicStatusCache = (device.Key, status);
            ApplyAmlogicStatus(status);
        }
        catch (OperationCanceledException)
        {
            if (SelectedDevice?.Key != device.Key || epoch != _rkStatusRefreshEpoch)
            {
                return;
            }

            _amlogicStatusCache = null;
            AppendLog(language.GetString("Flash_AmlogicStatusTimeout"));
            PublishAmlogicStatusFailure(device.Key);
        }
        catch (Exception exception)
        {
            if (SelectedDevice?.Key != device.Key || epoch != _rkStatusRefreshEpoch)
            {
                return;
            }

            _amlogicStatusCache = null;
            AppendLog(language.GetString("Flash_AmlogicStatusFailed") + " " + exception.Message);
            PublishAmlogicStatusFailure(device.Key);
        }
    }

    /// <summary>Publishes one status read into the shared device status table and refreshes the gates.
    /// <para>把一次状态读取发布到通用设备状态表并刷新门控。</para></summary>
    /// <param name="status">The status the endpoint answered. <para>端点应答的状态。</para></param>
    private void ApplyAmlogicStatus(AmlogicDeviceStatus status)
    {
        ReplaceDeviceStatus(SelectedDevice?.Key, BuildAmlogicStatusRows(status, _localizer));
        RefreshDeviceUiGate();
    }

    /// <summary>Drops the cached answer and clears the rows of a failed read, so the table reports no stale facts.
    /// <para>丢弃缓存应答并清空失败读取的行，使状态表不保留过期事实。</para></summary>
    /// <param name="deviceKey">Key of the device the failed read described. <para>失败读取所描述设备的键。</para></param>
    private void PublishAmlogicStatusFailure(string deviceKey)
    {
        ReplaceDeviceStatus(deviceKey, []);
        RefreshDeviceUiGate();
    }

    private static List<FlashDeviceStatusEntry> BuildAmlogicStatusRows(AmlogicDeviceStatus status, ILocalizer language)
    {
        List<FlashDeviceStatusEntry> rows =
        [
            new()
            {
                Key = FlashDeviceStatusRowKeys.AmlogicInfo,
                Name = language.GetString("Flash_AmlogicInfo_Stage"),
                Value = language.GetString(status.Stage switch
                {
                    AmlogicBootStage.BootRom => "Flash_AmlogicStageBootRom",
                    AmlogicBootStage.Spl => "Flash_AmlogicStageSpl",
                    AmlogicBootStage.V2Burning => "Flash_AmlogicStageBurning",
                    _ => "Flash_AmlogicStageUnknown",
                }),
            },
            new()
            {
                Key = FlashDeviceStatusRowKeys.AmlogicInfo,
                Name = language.GetString("Flash_AmlogicInfo_UsbMode"),
                Value = language.GetString(status.UsbMode == AmlogicUsbMode.WorldCup
                    ? "Flash_AmlogicUsbWorldCup"
                    : "Flash_AmlogicUsbAdnl"),
            },
            new()
            {
                Key = FlashDeviceStatusRowKeys.AmlogicInfo,
                Name = language.GetString("Flash_AmlogicInfo_Version"),
                Value = status.VersionText,
            },
        ];
        if (status.ChipId is { Length: > 0 } chipId)
        {
            rows.Add(new FlashDeviceStatusEntry
            {
                Key = FlashDeviceStatusRowKeys.AmlogicInfo,
                Name = language.GetString("Flash_AmlogicInfo_Chip"),
                Value = chipId,
            });
        }

        if (status.RequiresPassword)
        {
            rows.Add(new FlashDeviceStatusEntry
            {
                Key = FlashDeviceStatusRowKeys.AmlogicInfo,
                Name = language.GetString("Flash_AmlogicInfo_Password"),
                Value = language.GetString("Flash_AmlogicPasswordYes"),
            });
        }

        return rows;
    }

    /// <summary>
    /// Runs the loaded plan against the selected endpoint through the shared flash action. The action itself is the
    /// confirmation: the run states the entry count and the erase choice in the log, then writes the ticked partitions
    /// through the monitor's Amlogic session with the confirmation phrase the protocol requires. Nothing starts while
    /// the container is being loaded.
    /// <para>经通用烧录动作对所选端点执行已加载的计划。动作本身即确认：运行先在日志中说明条目数与擦除选择，再以协议要求的
    /// 确认短语经监视器的晶晨会话写入勾选的分区。加载容器期间不会启动任何写入。</para>
    /// </summary>
    internal async Task RunAmlogicFlashAsync()
    {
        if (_busy || _confirming)
        {
            return;
        }

        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Amlogic } device)
        {
            return;
        }

        var language = _localizer;
        if (_amlogicPackage is null ||
            !string.Equals(_loadedPath, _amlogicLoadedPath, StringComparison.Ordinal))
        {
            AppendLog(language.GetString("Flash_AmlogicStartNeedsPackage"));
            return;
        }

        var partitions = Partitions
            .Where(row => FlashPartitionEntry.TakesSelectAll(row) && row.IsSelected && row.Name.Length > 0)
            .Select(row => row.Name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (partitions.Length == 0)
        {
            AppendLog(language.GetString("Flash_AmlogicStartNeedsSelection"));
            return;
        }

        AppendLog(string.Format(CultureInfo.CurrentCulture, language.GetString("Flash_AmlogicStartScope"),
            partitions.Length,
            language.GetString(AmlogicEraseBeforeFlash ? "Flash_AmlogicEraseOn" : "Flash_AmlogicEraseOff")));

        var planPath = _amlogicPackage.SourcePath;
        var erase = AmlogicEraseBeforeFlash;
        var verify = VerifyAfterFlash;
        var reboot = RebootRequested;
        if (erase)
        {
            if (TopLevel.GetTopLevel(Surface) is not Window owner) return;
            _confirming = true;
            try
            {
                if (!await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
                {
                    TabTitle = language.GetString("Flash_Amlogic"),
                    Title = language.GetString("Flash_AmlogicErase"),
                    Detail = language.GetString("Flash_AmlogicEraseWarning"),
                    ConfirmWord = "WIPE",
                    DeviceIdentifier = device.DisplayName
                }).ConfigureAwait(true)) return;
            }
            finally
            {
                _confirming = false;
            }

            if (device.Key != SelectedDevice?.Key || _amlogicPackage?.SourcePath != planPath) return;
        }
        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _deviceViewModel?.BeginSelectionHold();
        var completed = false;
        try
        {
            var plan = await Task.Run(() => AmlogicFlashPlan.LoadAsync(planPath, cancellation.Token),
                cancellation.Token).ConfigureAwait(true);
            var options = new AmlogicFlashOptions
            {
                FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation,
                Mode = AmlogicFlashMode.Partition,
                EraseStorage = erase,
                Partitions = partitions,
                VerifyAfter = verify,
                CompletionAction = reboot ? AmlogicRebootMode.Reboot : AmlogicRebootMode.PowerOff,
            };
            var reportedStage = string.Empty;
            var progress = new Progress<AmlogicFlashProgress>(report =>
            {
                OverallText = FormatAmlogicProgress(report, language);
                if (report.TotalBytes > 0)
                {
                    IsOverallIndeterminate = false;
                    OverallPercent = Math.Clamp(report.CompletedBytes * 100d / report.TotalBytes, 0d, 100d);
                    ReportBusyTransfer(report.CompletedBytes, report.TotalBytes);
                }
                else
                {
                    IsOverallIndeterminate = true;
                }

                if (!string.Equals(reportedStage, report.Stage, StringComparison.Ordinal))
                {
                    reportedStage = report.Stage;
                    if (report.Detail.Length > 0)
                    {
                        AppendLog(report.Detail);
                    }
                }
            });

            await App.DeviceMonitor.FlashAmlogicAsync(device, plan, options, progress, cancellation.Token)
                .ConfigureAwait(true);
            completed = true;
            IsOverallIndeterminate = false;
            OverallPercent = 100d;
            var doneText = string.Format(CultureInfo.CurrentCulture,
                language.GetString("Flash_AmlogicFlashDone"), partitions.Length);
            OverallText = doneText;
            AppendLog(doneText);
        }
        catch (OperationCanceledException)
        {
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception exception)
        {
            AppendError(exception);
        }
        finally
        {
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
            if (completed)
            {
                _amlogicStatusCache = null;
                await App.DeviceMonitor.ForceRefreshAsync().ConfigureAwait(true);
                RefreshAmlogicDeviceStatus();
            }
        }
    }

    /// <summary>
    /// Reports whether the file is an AMLogic container the shared package loader routes to this section instead of
    /// the single-image fallback.
    /// <para>判断文件是否为通用包加载器路由到本分类而不是单镜像回退的 AMLogic 容器。</para>
    /// </summary>
    /// <param name="path">Candidate container. <para>候选容器。</para></param>
    /// <param name="cancellationToken">Cancels the header probe. <para>取消头部探测。</para></param>
    /// <returns><see langword="true"/> when the registered handler accepts the file as an AMLogic container.
    /// <para>已注册处理器把该文件接受为 AMLogic 容器时为 <see langword="true"/>。</para></returns>
    private static async Task<bool> IsAmlogicPackageFileAsync(string path, CancellationToken cancellationToken) =>
        await Task.Run(() => AmlogicFlashPackage.IsPackage(path), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads an AMLogic <c>ampack</c> container the shared package loader routed to this section into the plan the
    /// shared partition grid shows: its payload entries become grid rows, the header facts are logged, and a container
    /// the reader rejects reports a readable failure instead of an empty plan.
    /// <para>把通用包加载器路由到本分类的 AMLogic <c>ampack</c> 容器读入通用分区网格展示的计划：其负载条目成为网格行，
    /// 头部事实写入日志，读取器拒绝的容器报告可读失败而不是空计划。</para>
    /// </summary>
    /// <param name="path">The container the page loaded. <para>页面加载的容器。</para></param>
    /// <param name="cancellationToken">Cancels the container read. <para>取消容器读取。</para></param>
    internal async Task ApplyAmlogicPackageAsync(string path, CancellationToken cancellationToken)
    {
        var language = _localizer;
        AmlogicFlashPackage package;
        try
        {
            package = await Task.Run(() => AmlogicFlashPackage.LoadAsync(path, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AppendLog(string.Format(CultureInfo.CurrentCulture,
                language.GetString("Flash_AmlogicPackageInvalid"), Path.GetFileName(path), exception.Message));
            ClearAmlogicPlan();
            return;
        }

        if (!string.Equals(path, _loadedPath, StringComparison.Ordinal))
        {
            return;
        }

        ApplyAmlogicPackage(package);
        AppendLog(BuildAmlogicPackageSummary(package, language));
    }

    /// <summary>Publishes one read container into the shared grid: the plan rows and the write availability.
    /// <para>把一次读取的容器发布到通用网格：计划行以及写入的可用性。</para></summary>
    /// <param name="package">The container the plan was read from. <para>计划所读取的容器。</para></param>
    private void ApplyAmlogicPackage(AmlogicFlashPackage package)
    {
        _amlogicPackage = package;
        _amlogicLoadedPath = _loadedPath;
        PublishAmlogicPlanRows(package);
        RefreshDeviceUiGate();
        Field<Expander>("AmlogicExpander").IsExpanded = true;
    }

    /// <summary>
    /// Rebuilds the shared grid from the container entries: every row keeps the page's own row type, a backup entry
    /// stays display-only because a run reuses another entry's data instead of writing it, and the detail column states
    /// the reported type, offset and verification coverage.
    /// <para>从容器条目重建通用网格：每行沿用页面自身的行类型；备份条目保持仅展示，因为运行会复用其他条目的数据而不是写入它；
    /// 状态列说明报告的类型、偏移与校验覆盖。</para>
    /// </summary>
    /// <param name="package">The container the plan was read from. <para>计划所读取的容器。</para></param>
    private void PublishAmlogicPlanRows(AmlogicFlashPackage package)
    {
        var language = _localizer;
        var backupLabel = language.GetString("Flash_AmlogicBackupRecord");
        var verifyLabel = language.GetString("Flash_AmlogicVerifyRecord");
        List<FlashPartitionEntry> rows = new(package.Entries.Count);
        foreach (var entry in package.Entries)
        {
            rows.Add(new FlashPartitionEntry
            {
                Name = entry.SubType,
                Command = entry.MainType,
                FileName = entry.EntryName,
                Offset = $"0x{entry.Offset:X}",
                Size = FormatByteSize(entry.Size),
                SizeBytes = entry.Size,
                StatusText = entry.IsBackup ? backupLabel : entry.HasVerifyRecord ? verifyLabel : string.Empty,
                AcceptsFile = false,
                IsScriptStep = entry.IsBackup,
                IsSelected = !entry.IsBackup
            });
        }

        Partitions.Replace(rows);
    }

    /// <summary>
    /// Drops the plan state the shared grid rows were loaded from, so a container the reader rejected or a reset page
    /// never keeps describing a plan that is no longer loaded.
    /// <para>清除通用网格行所读取的计划状态，使读取器拒绝的容器或已重置的页面绝不会继续描述不再加载的计划。</para>
    /// </summary>
    private void ClearAmlogicPlan()
    {
        _amlogicPackage = null;
        _amlogicLoadedPath = string.Empty;
        RefreshDeviceUiGate();
    }

    private static string BuildAmlogicPackageSummary(AmlogicFlashPackage package, ILocalizer language) =>
        string.Format(CultureInfo.CurrentCulture, language.GetString("Flash_AmlogicPackageSummary"),
            package.Entries.Count, AmlogicFlashPackage.DescribeVersion(package), package.Alignment,
            FormatByteSize(package.ContainerBytes));

    private static string FormatAmlogicProgress(AmlogicFlashProgress report, ILocalizer language)
    {
        var phase = report.Stage switch
        {
            "identify" => language.GetString("Flash_AmlogicPhaseIdentify"),
            "romboot" => language.GetString("Flash_AmlogicPhaseRomboot"),
            "load" => language.GetString("Flash_AmlogicPhaseLoad"),
            "erase" => language.GetString("Flash_AmlogicPhaseErase"),
            "download" => language.GetString("Flash_AmlogicPhaseDownload"),
            "verify" => language.GetString("Flash_AmlogicPhaseVerify"),
            "complete" => language.GetString("Flash_AmlogicPhaseComplete"),
            "skip" => language.GetString("Flash_AmlogicPhaseSkip"),
            "done" => language.GetString("Flash_AmlogicPhaseDone"),
            _ => language.GetString("Flash_AmlogicPhaseDownload"),
        };
        if (report.TotalBytes > 0)
        {
            var percent = (int)Math.Clamp(report.CompletedBytes * 100d / report.TotalBytes, 0d, 100d);
            return string.Format(CultureInfo.CurrentCulture, language.GetString("Flash_AmlogicProgress"), phase, percent);
        }

        return phase;
    }
}