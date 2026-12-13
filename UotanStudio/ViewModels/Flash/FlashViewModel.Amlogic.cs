using System.ComponentModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Logging;
using UotanStudio.UiAbstractions;

namespace UotanStudio.ViewModels.Flash;

/// <summary>
/// AMLogic page actions: the status readout, the ampack container the pane loads, the flash-package plan it publishes,
/// the option state the write reads and the write run itself. The plan is read by <see cref="AmlogicFlashPackage"/> and
/// executed through the device monitor's Amlogic session, so the view model owns no container parsing and no device I/O.
/// <para>晶晨页面动作：状态读取、面板加载的 ampack 容器、由其发布的烧录包计划、写入读取的选项状态，以及写入运行本身。计划由
/// <see cref="AmlogicFlashPackage"/> 读取并经设备监视器的晶晨会话执行，因此视图模型既不解析容器也不直接读写设备。</para>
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
    /// endpoint republishes it without another handshake; the refresh action clears it.
    /// <para>所选端点最近一次应答的状态，按设备键保存，使重新选中同一端点时直接重发而无需再次握手；刷新动作会清除它。</para></summary>
    private (string Key, AmlogicDeviceStatus Status)? _amlogicStatusCache;

    /// <summary>Rows whose selection feeds the plan summary; kept so a replaced plan unsubscribes cleanly.
    /// <para>其勾选参与计划汇总的行；保留它们以便计划被替换时干净退订。</para></summary>
    private readonly List<FlashPartitionEntry> _amlogicPlanRows = [];

    /// <summary>Guards the selection changes this page makes itself while publishing the select-all state.
    /// <para>在发布全选状态期间，保护本页面自身做出的勾选变更。</para></summary>
    private bool _updatingAmlogicSelectAll;

    /// <summary>The container path the pane shows; empty until a container is chosen.
    /// <para>面板显示的容器路径；选择容器前为空。</para></summary>
    [ObservableProperty]
    private string _amlogicPackagePath = string.Empty;

    /// <summary>Status line of the Amlogic section; the identity read and every operation write it.
    /// <para>晶晨分类的状态行；身份读取与每个操作都会写入。</para></summary>
    [ObservableProperty]
    private string _amlogicStatusText = string.Empty;

    /// <summary>One-line summary of the loaded container: payload count, header version, alignment and length.
    /// <para>已加载容器的一行摘要：负载数量、头部版本、对齐与长度。</para></summary>
    [ObservableProperty]
    private string _amlogicPackageSummary = string.Empty;

    /// <summary>Selection summary of the plan: chosen entries out of the total, with the estimated payload size.
    /// <para>计划的勾选汇总：已选条目数与总数，以及预估负载大小。</para></summary>
    [ObservableProperty]
    private string _amlogicPlanSummary = string.Empty;

    /// <summary>Select-all state of the plan list. <para>计划列表的全选状态。</para></summary>
    [ObservableProperty]
    private bool _isAmlogicSelectAllChecked;

    /// <summary>Whether the write erases the storage before the chosen partitions are written.
    /// <para>写入所选分区之前是否擦除存储。</para></summary>
    [ObservableProperty]
    private bool _amlogicEraseBeforeFlash;

    /// <summary>Whether the write verifies every written partition against its SHA-1 record.
    /// <para>写入是否按 SHA-1 记录校验每个已写分区。</para></summary>
    [ObservableProperty]
    private bool _amlogicVerifyAfterFlash = true;

    /// <summary>Whether the device reboots once the write finished; cleared to power it off instead.
    /// <para>写入完成后设备是否重启；取消时改为关机。</para></summary>
    [ObservableProperty]
    private bool _amlogicRebootAfterFlash = true;

    /// <summary>The flash-package plan rows published from the loaded container, in container order.
    /// <para>由已加载容器发布的烧录包计划行，按容器顺序排列。</para></summary>
    public LogEntryCollection<FlashPartitionEntry> AmlogicPlanEntries { get; } = [];

    /// <summary>Whether a container plan is loaded, which is what the write itself needs.
    /// <para>是否已加载容器计划，即写入自身所需的条件。</para></summary>
    internal bool HasAmlogicPlan => _amlogicPackage is not null;

    /// <summary>
    /// Amlogic section: the pane and the two device actions answer only on an AMLogic endpoint, while the package
    /// picker, the plan list and the option check boxes work on page state and carry only the busy condition.
    /// <para>晶晨分类：面板与两个设备动作只在晶晨端点上应答；包选择、计划列表与选项复选框作用于页面状态，只持有忙碌条件。</para>
    /// </summary>
    private void RegisterAmlogicControlGates()
    {
        RegisterGate("AmlogicExpander", FlashControlGate.SectionHeader("AmlogicExpander"));
        RegisterGate("AmlogicPane", FlashControlGate.Section("AmlogicPane", FlashDeviceMode.Amlogic, busyDisabled: true));
        RegisterGate("AmlogicRefreshStatusButton",
            FlashControlGate.Amlogic("AmlogicRefreshStatusButton", busyDisabled: true));
        RegisterGate("AmlogicStartFlashButton",
            FlashControlGate.AmlogicPlan("AmlogicStartFlashButton", busyDisabled: true));
        RegisterGate("AmlogicChoosePackageButton", FlashControlGate.BusyOnly("AmlogicChoosePackageButton"));
        RegisterGate("AmlogicSelectAllBox", FlashControlGate.BusyOnly("AmlogicSelectAllBox"));
        RegisterGate("AmlogicEraseBox", FlashControlGate.BusyOnly("AmlogicEraseBox"));
        RegisterGate("AmlogicVerifyBox", FlashControlGate.BusyOnly("AmlogicVerifyBox"));
        RegisterGate("AmlogicRebootBox", FlashControlGate.BusyOnly("AmlogicRebootBox"));
    }

    /// <summary>
    /// Queries the selected endpoint once and publishes its stage, USB identity shape, identify tuple and chip id. A
    /// cached answer for the same device key republishes without another handshake; the refresh action clears it.
    /// <para>查询一次所选端点并发布其阶段、USB 身份形态、身份元组与芯片 ID。同一设备键的缓存应答直接重发而无需再次握手；
    /// 刷新动作会将其清除。</para>
    /// </summary>
    internal async void RefreshAmlogicDeviceStatus()
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Amlogic } device)
        {
            AmlogicStatusText = string.Empty;
            _amlogicStatusCache = null;
            RefreshDeviceUiGate();
            return;
        }

        if (_amlogicStatusCache is { } cached && string.Equals(cached.Key, device.Key, StringComparison.Ordinal))
        {
            ApplyAmlogicStatus(cached.Status);
            return;
        }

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
            AmlogicStatusText = language.GetString("Flash_AmlogicStatusTimeout");
            _amlogicStatusCache = null;
            RefreshDeviceUiGate();
        }
        catch (Exception exception)
        {
            AmlogicStatusText = language.GetString("Flash_AmlogicStatusFailed") + " " + exception.Message;
            _amlogicStatusCache = null;
            RefreshDeviceUiGate();
        }
    }

    /// <summary>
    /// Re-reads the selected endpoint's status on the user's request, discarding the cached answer first so the device
    /// is asked again. <para>按用户请求重新读取所选端点状态，先丢弃缓存应答，使设备被再次询问。</para>
    /// </summary>
    /// <param name="sender">Event source. <para>事件来源。</para></param>
    /// <param name="e">Event arguments. <para>事件参数。</para></param>
    internal void OnAmlogicRefreshStatusClick(object? sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        _amlogicStatusCache = null;
        RefreshAmlogicDeviceStatus();
    }

    /// <summary>Publishes one status read: the section status line, the device status table group and the refreshed
    /// gates. <para>发布一次状态读取：分类状态行、设备状态表分组与刷新后的门控。</para></summary>
    /// <param name="status">The status the endpoint answered. <para>端点应答的状态。</para></param>
    private void ApplyAmlogicStatus(AmlogicDeviceStatus status)
    {
        var language = _localizer;
        AmlogicStatusText = BuildAmlogicStatusLine(status, language);
        ReplaceDeviceStatus(SelectedDevice?.Key, BuildAmlogicStatusRows(status, language));
        RefreshDeviceUiGate();
    }

    private static string BuildAmlogicStatusLine(AmlogicDeviceStatus status, ILocalizer language)
    {
        List<string> parts =
        [
            language.GetString(status.Stage switch
            {
                AmlogicBootStage.BootRom => "Flash_AmlogicStageBootRom",
                AmlogicBootStage.Spl => "Flash_AmlogicStageSpl",
                AmlogicBootStage.V2Burning => "Flash_AmlogicStageBurning",
                _ => "Flash_AmlogicStageUnknown",
            }),
            language.GetString(status.UsbMode == AmlogicUsbMode.WorldCup
                ? "Flash_AmlogicUsbWorldCup"
                : "Flash_AmlogicUsbAdnl"),
            status.VersionText,
        ];
        if (status.ChipId is { Length: > 0 } chipId)
        {
            parts.Add(chipId);
        }

        if (status.RequiresPassword)
        {
            parts.Add(language.GetString("Flash_AmlogicPasswordProtected"));
        }

        return string.Join(" \u00b7 ", parts);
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
    /// Runs the loaded plan against the selected endpoint. The button itself is the confirmation: the run states the
    /// entry count and the erase choice in the log, then writes the ticked partitions through the monitor's Amlogic
    /// session with the confirmation phrase the protocol requires. Nothing starts while the container is being loaded.
    /// <para>对所选端点执行已加载的计划。开始按钮本身即确认：运行先在日志中说明条目数与擦除选择，再以协议要求的确认短语经
    /// 监视器的晶晨会话写入勾选的分区。加载容器期间不会启动任何写入。</para>
    /// </summary>
    /// <param name="sender">Event source. <para>事件来源。</para></param>
    /// <param name="e">Event arguments. <para>事件参数。</para></param>
    internal async void OnAmlogicStartFlashClick(object? sender, RoutedEventArgs e)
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

        var partitions = AmlogicPlanEntries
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
                EraseStorage = AmlogicEraseBeforeFlash,
                Partitions = partitions,
                VerifyAfter = AmlogicVerifyAfterFlash,
                CompletionAction = AmlogicRebootAfterFlash ? AmlogicRebootMode.Reboot : AmlogicRebootMode.PowerOff,
            };
            var reportedStage = string.Empty;
            var progress = new Progress<AmlogicFlashProgress>(report =>
            {
                AmlogicStatusText = FormatAmlogicProgress(report, language);
                OverallText = AmlogicStatusText;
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

            await App.DeviceMonitor.RunAmlogicAsync(device,
                async (session, lease, token) =>
                {
                    await session.FlashAsync(plan, options, progress, token).ConfigureAwait(false);
                    return true;
                },
                cancellation.Token).ConfigureAwait(true);
            completed = true;
            IsOverallIndeterminate = false;
            OverallPercent = 100d;
            var doneText = string.Format(CultureInfo.CurrentCulture,
                language.GetString("Flash_AmlogicFlashDone"), partitions.Length);
            AmlogicStatusText = doneText;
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
    /// Chooses an AMLogic <c>ampack</c> container and loads it through the page's package path, so the pane and the
    /// package bar always name the same source and the shared package loader decides which plan owns it.
    /// <para>选择 AMLogic <c>ampack</c> 容器并经页面级包路径加载，使面板与包栏始终指向同一来源，并由通用包加载器决定
    /// 由哪个计划拥有它。</para>
    /// </summary>
    /// <param name="sender">Event source. <para>事件来源。</para></param>
    /// <param name="e">Event arguments. <para>事件参数。</para></param>
    internal async void OnAmlogicChoosePackageClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirming)
        {
            return;
        }

        var path = await PickAmlogicPackageAsync().ConfigureAwait(true);
        if (path.Length == 0 || _busy || _confirming)
        {
            return;
        }

        PackagePath = path;
        await LoadPackageAsync(path).ConfigureAwait(true);
    }

    /// <summary>Reports whether the file is an AMLogic container the pane's plan can drive, so the shared package
    /// loader hands it to that plan instead of the single-image fallback.
    /// <para>判断文件是否为晶晨计划可驱动的 AMLogic 容器，使通用包加载器把它交给该计划而不是单镜像回退。</para>
    /// </summary>
    /// <param name="path">Candidate container. <para>候选容器。</para></param>
    /// <param name="cancellationToken">Cancels the header probe. <para>取消头部探测。</para></param>
    /// <returns><see langword="true"/> when the registered handler accepts the file as an AMLogic container.
    /// <para>已注册处理器把该文件接受为 AMLogic 容器时为 <see langword="true"/>。</para></returns>
    private static async Task<bool> IsAmlogicPackageFileAsync(string path, CancellationToken cancellationToken) =>
        await Task.Run(() => AmlogicFlashPackage.IsPackage(path), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reads the container into the plan the pane shows: its payload entries become tickable rows, the header facts
    /// become the summary and a container the reader rejects reports a readable failure instead of an empty plan.
    /// <para>把容器读入面板展示的计划：其负载条目成为可勾选的行，头部事实成为摘要，读取器拒绝的容器报告可读失败而不是空计划。</para>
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
        AppendLog(string.Format(CultureInfo.CurrentCulture, language.GetString("Flash_AmlogicPackageLoaded"),
            package.Entries.Count));
    }

    /// <summary>Publishes one read container into the pane: the summary line, the plan rows and the write
    /// availability. <para>把一次读取的容器发布到面板：摘要行、计划行，以及写入的可用性。</para></summary>
    /// <param name="package">The container the plan was read from. <para>计划所读取的容器。</para></param>
    private void ApplyAmlogicPackage(AmlogicFlashPackage package)
    {
        _amlogicPackage = package;
        _amlogicLoadedPath = _loadedPath;
        AmlogicPackagePath = package.SourcePath;
        AmlogicPackageSummary = BuildAmlogicPackageSummary(package, _localizer);
        PublishAmlogicPlanRows(package);
        RefreshDeviceUiGate();
        Field<Expander>("AmlogicExpander").IsExpanded = true;
    }

    /// <summary>
    /// Rebuilds the plan list from the container entries: every row keeps the page's own row type, a backup entry stays
    /// display-only because a run reuses another entry's data instead of writing it, and the detail line states the
    /// reported type, offset and verification coverage.
    /// <para>从容器条目重建计划列表：每行沿用页面自身的行类型；备份条目保持仅展示，因为运行会复用其他条目的数据而不是写入它；
    /// 细节行说明报告的类型、偏移与校验覆盖。</para>
    /// </summary>
    /// <param name="package">The container the plan was read from. <para>计划所读取的容器。</para></param>
    private void PublishAmlogicPlanRows(AmlogicFlashPackage package)
    {
        UnsubscribeAmlogicPlanRows();
        var language = _localizer;
        var backupLabel = language.GetString("Flash_AmlogicBackupRecord");
        var verifyLabel = language.GetString("Flash_AmlogicVerifyRecord");
        List<FlashPartitionEntry> rows = new(package.Entries.Count);
        foreach (var entry in package.Entries)
        {
            var row = new FlashPartitionEntry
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
                IsSelected = true
            };
            row.PropertyChanged += OnAmlogicPlanRowChanged;
            _amlogicPlanRows.Add(row);
            rows.Add(row);
        }

        AmlogicPlanEntries.Replace(rows);
        UpdateAmlogicPlanSummary();
    }

    private void UnsubscribeAmlogicPlanRows()
    {
        foreach (var row in _amlogicPlanRows)
        {
            row.PropertyChanged -= OnAmlogicPlanRowChanged;
        }

        _amlogicPlanRows.Clear();
    }

    private void OnAmlogicPlanRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlashPartitionEntry.IsSelected))
        {
            UpdateAmlogicPlanSummary();
        }
    }

    partial void OnIsAmlogicSelectAllCheckedChanged(bool value)
    {
        if (_updatingAmlogicSelectAll)
        {
            return;
        }

        _updatingAmlogicSelectAll = true;
        try
        {
            foreach (var row in AmlogicPlanEntries)
            {
                if (FlashPartitionEntry.TakesSelectAll(row))
                {
                    row.IsSelected = value;
                }
            }
        }
        finally
        {
            _updatingAmlogicSelectAll = false;
        }

        UpdateAmlogicPlanSummary();
    }

    /// <summary>
    /// Republishes the plan count and the estimated payload size of the chosen entries; an empty selection falls back
    /// to the container length, which is the upper bound of a whole-container write.
    /// <para>重新发布计划数量与已选条目的预估负载大小；一项未选时回退到容器长度，即整包写入的上界。</para>
    /// </summary>
    private void UpdateAmlogicPlanSummary()
    {
        var language = _localizer;
        var selectable = AmlogicPlanEntries.Where(FlashPartitionEntry.TakesSelectAll).ToArray();
        _updatingAmlogicSelectAll = true;
        try
        {
            IsAmlogicSelectAllChecked = selectable.Length > 0 && selectable.All(row => row.IsSelected);
        }
        finally
        {
            _updatingAmlogicSelectAll = false;
        }

        if (AmlogicPlanEntries.Count == 0)
        {
            AmlogicPlanSummary = language.GetString("Flash_AmlogicPlanEmpty");
            return;
        }

        var selected = 0;
        var bytes = 0L;
        foreach (var row in AmlogicPlanEntries)
        {
            if (!FlashPartitionEntry.TakesSelectAll(row) || !row.IsSelected)
            {
                continue;
            }

            selected++;
            bytes += row.SizeBytes;
        }

        var estimate = bytes > 0
            ? FormatByteSize(bytes)
            : _amlogicPackage is { ContainerBytes: > 0 } package
                ? FormatByteSize(package.ContainerBytes)
                : string.Empty;
        AmlogicPlanSummary = string.Format(CultureInfo.CurrentCulture,
            language.GetString("Flash_AmlogicPlanSummary"), selected, AmlogicPlanEntries.Count, estimate);
    }

    /// <summary>
    /// Drops the plan, its rows and every summary the pane shows, so a container the reader rejected or a reset page
    /// never keeps describing a plan that is no longer loaded.
    /// <para>清除计划、其行以及面板展示的每个摘要，使读取器拒绝的容器或已重置的页面绝不会继续描述不再加载的计划。</para>
    /// </summary>
    private void ClearAmlogicPlan()
    {
        UnsubscribeAmlogicPlanRows();
        AmlogicPlanEntries.Clear();
        _amlogicPackage = null;
        _amlogicLoadedPath = string.Empty;
        AmlogicPackagePath = string.Empty;
        AmlogicPackageSummary = string.Empty;
        AmlogicPlanSummary = _localizer.GetString("Flash_AmlogicPlanEmpty");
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

    private async Task<string> PickAmlogicPackageAsync()
    {
        if (TopLevel.GetTopLevel(Surface) is not { } topLevel)
        {
            return string.Empty;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = _localizer.GetString("Flash_AmlogicChoosePackage"),
            AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.All]
        });
        return files.Count == 1 && files[0].TryGetLocalPath() is { } path && File.Exists(path)
            ? path
            : string.Empty;
    }
}