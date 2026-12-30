using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Firmware.Formats.AllwinnerCardImage;
using UotanStudio.Firmware.Formats.AllwinnerImageWty;
using UotanStudio.Paths;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Ui;
using UotanStudio.UiAbstractions;

namespace UotanStudio.ViewModels.Flash;

/// <summary>
/// Allwinner page actions: status readout, the FEL-to-FES service switch driven by a
/// first-stage loader and a service payload, and the package-driven FES flash and partition read-back the
/// shared action buttons run against an IMAGEWTY package loaded into the main grid.
/// <para>全志页面动作：状态读取、由一级加载器与服务负载驱动的 FEL 到 FES 切换，以及通用动作按钮
/// 对已载入主网格的 IMAGEWTY 包执行的 FES 烧录与分区回读。</para>
/// </summary>
public sealed partial class FlashViewModel
{
    private const int SunxiStatusTimeoutMs = 5000;

    private const long SunxiSectorSize = 512;

    /// <summary>Status line of the Sunxi section; the identity readout and every operation write it.
    /// <para>全志分类的状态行；身份读取与每个操作都会写入。</para></summary>
    [ObservableProperty]
    private string _sunxiStatusText = string.Empty;

    private bool _sunxiPackage;

    private (string Key, SunxiDeviceStatus Status)? _sunxiStatusCache;

    /// <summary>Selected erase mode index: full erase, partition erase, no erase or keep user data.
    /// <para>所选擦除模式索引：整片擦除、分区擦除、不擦除或保留用户数据。</para></summary>
    [ObservableProperty]
    private int _sunxiFlashModeIndex = 2;

    internal SunxiToolMode SunxiCompletion => RebootAfterFlash ? SunxiToolMode.Reboot : SunxiToolMode.PowerOff;

    private bool _sunxiIsFes;

    internal readonly record struct SunxiBootFiles(string Fes1, string Uboot, string? Dtb, string? SysConfig,
        string? BoardConfig);

    internal static string? SunxiBootCommand(string? command) => command?.Trim().ToUpperInvariant() switch
    {
        "FSE1" or "FES1" => "FES1",
        "UBOOT" => "UBOOT",
        "DTB" => "DTB",
        "SYS_CONFIG" or "SYSCONFIG" => "SYS_CONFIG",
        "BOARD_CONFIG" or "BOARDCONFIG" => "BOARD_CONFIG",
        _ => null
    };

    internal static SunxiBootFiles? ResolveSunxiBootFiles(IEnumerable<FlashPartitionEntry> rows)
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.IsScriptStep || SunxiBootCommand(row.Command) is not { } command)
            {
                continue;
            }

            if (!files.TryAdd(command, row.FilePath) || !File.Exists(row.FilePath))
            {
                return null;
            }
        }

        return files.TryGetValue("FES1", out var fes1) && files.TryGetValue("UBOOT", out var uboot)
            ? new SunxiBootFiles(fes1, uboot, files.GetValueOrDefault("DTB"), files.GetValueOrDefault("SYS_CONFIG"),
                files.GetValueOrDefault("BOARD_CONFIG"))
            : null;
    }

    private bool IsSunxiFel => SelectedDevice is { Protocol: DeviceProtocolKind.Sunxi } device &&
        _sunxiStatusCache is { } cached && cached.Key == device.Key && !cached.Status.IsFes;

    private void UpdateSunxiBootButton()
    {
        if (_surface is not null && SelectedDevice?.Protocol == DeviceProtocolKind.Sunxi)
        {
            SetControlEnabled("LoadBootButton", !_busy && CanSendBootLoader);
        }
    }

    /// <summary>
    /// The Allwinner pane retains the package options only.
    /// <para>全志侧栏只保留整包烧录选项。</para>
    /// </summary>
    private void RegisterSunxiControlGates()
    {
        RegisterGate("SunxiExpander", FlashControlGate.SectionHeader("SunxiExpander"));
        RegisterGate("SunxiPane", FlashControlGate.Section("SunxiPane", FlashDeviceMode.Sunxi, busyDisabled: true));
    }

    /// <summary>
    /// Queries the selected endpoint once and publishes the identity, mode, mode hint and — in FES mode — the
    /// storage answers. The mode also updates the device badge and the device status table, because discovery
    /// cannot tell FEL from FES. A cached answer for the same device key republishes without another handshake;
    /// the refresh button forces a fresh query.
    /// <para>查询一次所选端点并发布身份、模式、模式提示，以及 FES 模式下的存储应答。模式同时更新设备徽章与设备状态表，
    /// 因为发现阶段无法区分 FEL 与 FES。同一设备键的缓存应答直接重发而无需再次握手；刷新按钮强制重新查询。</para>
    /// </summary>
    internal async void RefreshSunxiDeviceStatus()
    {
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Sunxi } device)
        {
            SunxiStatusText = string.Empty;
            _sunxiIsFes = false;
            _sunxiStatusCache = null;
            RefreshDeviceUiGate();
            return;
        }

        if (_sunxiStatusCache is { } cached && string.Equals(cached.Key, device.Key, StringComparison.Ordinal))
        {
            ApplySunxiStatus(cached.Status);
            return;
        }

        var language = _localizer;
        var epoch = BeginDeviceStatusRefresh();
        try
        {
            using var timeout = new CancellationTokenSource(SunxiStatusTimeoutMs);
            var status = await Task.Run(() => App.DeviceMonitor.QuerySunxiStatusAsync(device, timeout.Token)
                .GetAwaiter().GetResult(), timeout.Token).ConfigureAwait(true);
            if (SelectedDevice?.Key != device.Key || epoch != _rkStatusRefreshEpoch)
            {
                return;
            }

            _sunxiStatusCache = (device.Key, status);
            ApplySunxiStatus(status);
        }
        catch (OperationCanceledException)
        {
            SunxiStatusText = language.GetString("Flash_SunxiStatusTimeout");
            _sunxiIsFes = false;
            _sunxiStatusCache = null;
            RefreshDeviceUiGate();
        }
        catch (Exception exception)
        {
            SunxiStatusText = language.GetString("Flash_SunxiStatusFailed") + " " + exception.Message;
            _sunxiIsFes = false;
            _sunxiStatusCache = null;
            RefreshDeviceUiGate();
        }
    }

    /// <summary>
    /// Runs the FEL-to-FES switch after the typed confirmation: clears the DRAM parameter area, runs the first-stage
    /// loader, uploads the service payload and waits for the re-enumerated device to answer the FES handshake.
    /// <para>在输入确认短语后执行 FEL 到 FES 切换：清空 DRAM 参数区、运行一级加载器、上传服务负载，并等待重枚举
    /// 设备应答 FES 握手。</para>
    /// </summary>
    private async Task SendSunxiBootAsync()
    {
        if (_busy || _confirming) return;
        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Sunxi } device) return;
        if (TopLevel.GetTopLevel(Surface) is not Window owner) return;
        if (!IsSunxiFel || ResolveSunxiBootFiles(Partitions) is not { } files)
        {
            return;
        }

        var language = _localizer;
        bool confirmed;
        _confirming = true;
        try
        {
            confirmed = await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
            {
                TabTitle = language.GetString("Flash_Sunxi"),
                Title = language.GetString("Flash_SunxiBootFes"),
                Detail = language.GetString("Flash_SunxiBootConfirmDetail"),
                ConfirmWord = "FES",
                DeviceIdentifier = _deviceViewModel?.SelectedDevice?.ConfirmationIdentity
            }).ConfigureAwait(true);
        }
        finally
        {
            _confirming = false;
        }

        if (!confirmed || SelectedDevice?.Key != device.Key || !IsSunxiFel || ResolveSunxiBootFiles(Partitions) != files)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _deviceViewModel?.BeginSelectionHold();
        try
        {
            var token = cancellation.Token;
            var fes1 = await ReadSunxiBootFileAsync(files.Fes1, token).ConfigureAwait(true);
            var images = new SunxiServiceImages(
                await ReadSunxiBootFileAsync(files.Uboot, token).ConfigureAwait(true),
                await ReadSunxiBootFileAsync(files.Dtb, token).ConfigureAwait(true),
                await ReadSunxiBootFileAsync(files.SysConfig, token).ConfigureAwait(true),
                await ReadSunxiBootFileAsync(files.BoardConfig, token).ConfigureAwait(true));
            var progress = new Progress<SunxiFlashProgress>(report =>
            {
                SunxiStatusText = report.Phase switch
                {
                    "fes1" => language.GetString("Flash_SunxiPhaseFes1"),
                    "service" => language.GetString("Flash_SunxiPhaseService"),
                    _ => language.GetString("Flash_SunxiPhaseStatus"),
                };
                if (report is { BytesCompleted: { } done, BytesTotal: { } total } && total > 0)
                {
                    ReportBusyTransfer(done, total);
                }
            });
            var status = await App.DeviceMonitor.RunSunxiBootServiceAsync(device, fes1, images, progress,
                cancellation.Token).ConfigureAwait(true);
            _sunxiStatusCache = (device.Key, status);
            ApplySunxiStatus(status);
            AppendLog(language.GetString("Flash_SunxiBootDone"));
            await App.DeviceMonitor.ForceRefreshAsync().ConfigureAwait(true);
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
        }
    }

    /// <summary>
    /// Reports whether the file is an Allwinner image the Sunxi plan can drive, so the shared package loader hands
    /// it to that plan instead of the single-image fallback. Both shapes count: a plaintext <c>IMAGEWTY</c> vendor
    /// package and an SD-card image, which the format registry recognizes from its MBR, GPT and <c>eGON.BT0</c>
    /// markers. The decision comes from the registered handlers rather than from a bare-magic test, so a new
    /// Allwinner container shape only has to be registered once.
    /// <para>判断文件是否为全志计划可驱动的全志镜像，使通用包加载器把它交给该计划而不是单镜像回退。两种形态都算：
    /// 明文 <c>IMAGEWTY</c> 厂商包与 SD 卡镜像，后者由格式注册表依据 MBR、GPT 与 <c>eGON.BT0</c> 标记识别。
    /// 判定来自已注册处理器而非裸魔数判断，因此新增一种全志容器形态只需注册一次。</para>
    /// </summary>
    /// <param name="path">Candidate image. <para>候选镜像。</para></param>
    /// <param name="cancellationToken">Cancels the header read. <para>取消头部读取。</para></param>
    /// <returns><see langword="true"/> when the registry routes the file to either Allwinner handler.
    /// <para>注册表把该文件路由到任一全志处理器时为 <see langword="true"/>。</para></returns>
    private static async Task<bool> IsSunxiImageFileAsync(string path, CancellationToken cancellationToken)
    {
        var header = new byte[8];
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var read = await stream.ReadAsync(header, cancellationToken).ConfigureAwait(false);
            if (read == header.Length && AllwinnerImageWtyReader.HasPlainMagic(header))
            {
                return true;
            }
        }

        return await Task.Run(() =>
        {
            Firmware.Application.Formats.FirmwareFormatRegistry.RegisterAll();
            return Core.FormatDetector.Detect(path) is
                Firmware.Formats.AllwinnerCardImage.SunxiCardImageFormatHandler;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Loads an IMAGEWTY package into the main grid: the plan's table, partition payloads and boot variants become
    /// rows — partitions stay tickable for a partial flash, the table and boot variants stay display-only script
    /// rows — and the shared flash action later reads the package from the shared package path.
    /// <para>把 IMAGEWTY 包装进主网格：计划的表、分区负载与引导变体成为行——分区保持可勾选以支持部分刷入，表与
    /// 引导变体保持仅展示的脚本行——通用烧录动作随后从页面级包路径读取该包。</para>
    /// </summary>
    private async Task ApplySunxiPackageAsync(string path, CancellationToken cancellation)
    {
        using var plan = await Task.Run(() => SunxiFlashPlan.Load(path, cancellation), cancellation)
            .ConfigureAwait(true);
        if (path != _loadedPath)
        {
            return;
        }

        _sunxiPackage = true;
        Partitions.Apply(0, BuildSunxiPlanRows(plan));
        AppendLog($"{plan.Steps.Count(step => step.Kind == SunxiFlashStepKind.Partition)} " +
            _localizer.GetString("Flash_ImagesLoaded"));
    }

    /// <summary>
    /// Builds one grid row per plan step: partition steps stay tickable for a partial flash, the table and boot
    /// variants become display-only script rows, and every row carries its offset and payload size.
    /// <para>按计划步骤逐条构建网格行：分区步骤保持可勾选以支持部分刷入，表与引导变体成为仅展示的脚本行，
    /// 每行都携带偏移与负载大小。</para>
    /// </summary>
    private static List<FlashPartitionEntry> BuildSunxiPlanRows(SunxiFlashPlan plan)
    {
        List<FlashPartitionEntry> rows = [];
        foreach (var step in plan.Steps)
        {
            rows.Add(new FlashPartitionEntry
            {
                IsScriptStep = step.Kind != SunxiFlashStepKind.Partition,
                PackageTarget = FlashTarget.Allwinner,
                Name = step.Name,
                Offset = FormatByteSize(step.FirstSector * SunxiSectorSize),
                Size = FormatByteSize(step.ByteCount),
                AcceptsFile = false
            });
        }

        return rows;
    }

    /// <summary>
    /// Runs a confirmed IMAGEWTY package. Partition mode writes only checked partitions without updating the
    /// MBR or boot images. KeepData preserves the MBR and user storage but may update boot components.
    /// <para>确认后执行 IMAGEWTY 烧录。指定分区模式只写入勾选分区，不更新 MBR 或引导镜像。
    /// 保数据模式保留 MBR 和用户存储，但可能更新引导组件。</para>
    /// </summary>
    internal async Task RunSunxiFlashAsync()
    {
        if (_busy || _confirming)
        {
            return;
        }

        if (SelectedDevice is not { Protocol: DeviceProtocolKind.Sunxi } device)
        {
            return;
        }

        if (TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        if (!_sunxiPackage || !string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            AppendLog(_localizer.GetString("Flash_PackageChanged"));
            return;
        }

        if (!_sunxiIsFes)
        {
            AppendLog(_localizer.GetString("Flash_SunxiFlashNeedsFes"));
            return;
        }

        var language = _localizer;
        var partitions = Partitions.Where(row => row.IsSelected && row.Name.Length > 0 && !row.IsScriptStep && IsWritableEntry(row))
            .Select(row => row.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (partitions.Length == 0)
        {
            AppendLog(language.GetString("Flash_NoPartitionSelected"));
            return;
        }

        var package = PackagePath;
        var options = BuildSunxiFlashOptions(partitions);
        bool confirmed;
        _confirming = true;
        try
        {
            confirmed = await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
            {
                TabTitle = language.GetString("Flash_Sunxi"),
                Title = language.GetString("Flash_SunxiFlash"),
                Detail = options.Mode == SunxiFlashMode.FullErase
                    ? language.GetString("Flash_SunxiFullWarning")
                    : language.GetString("Flash_SunxiFlashConfirmDetail"),
                ConfirmWord = "FLASH",
                DeviceIdentifier = _deviceViewModel?.SelectedDevice?.ConfirmationIdentity
            }).ConfigureAwait(true);
        }
        finally
        {
            _confirming = false;
        }

        if (!confirmed || SelectedDevice?.Key != device.Key || PackagePath != package || _loadedPath != package) return;

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        _deviceViewModel?.BeginSelectionHold();
        string? assembledImage = null;
        try
        {
            var progress = new Progress<SunxiFlashProgress>(report =>
            {
                SunxiStatusText = FormatSunxiFlashProgress(report, language);
                if (report is { BytesCompleted: { } done, BytesTotal: { } total })
                {
                    ReportBusyTransfer(done, total);
                }
            });

            var imagePath = PackagePath;
            if (Directory.Exists(imagePath))
            {
                SunxiStatusText = language.GetString("Flash_SunxiAssembling");
                assembledImage = Path.Combine(PathRoots.TempRoot,
                    $"uotan-sunxi-flash-{Guid.NewGuid():N}.img");
                var assemblyProgress = new Progress<SunxiCardAssemblyProgress>(report =>
                {
                    if (report is { BytesCompleted: { } done, BytesTotal: { } total } && total > 0)
                    {
                        ReportBusyTransfer(done, total);
                    }
                });
                var assemblyTarget = assembledImage;
                await Task.Run(() => SunxiCardAssembler.Assemble(PackagePath, assemblyTarget,
                    capacityBytes: null, progress: assemblyProgress, cancellation.Token),
                    cancellation.Token).ConfigureAwait(true);
                imagePath = assembledImage;
            }

            await App.DeviceMonitor.FlashSunxiAsync(device, imagePath, options, progress,
                cancellation.Token).ConfigureAwait(true);
            SunxiStatusText = language.GetString("Flash_SunxiFlashDone");
            AppendLog(language.GetString("Flash_SunxiFlashDone"));
            await App.DeviceMonitor.ForceRefreshAsync().ConfigureAwait(true);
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
            _sunxiStatusCache = null;
            DeleteAssembledImage(assembledImage);
            RefreshSunxiDeviceStatus();
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Removes the card image assembled for a directory flash, so a completed or failed run leaves nothing behind.
    /// <para>删除为目录烧录组装出的卡镜像，使完成或失败都不留残留文件。</para>
    /// </summary>
    /// <param name="path">Temporary image path, or <see langword="null"/> when nothing was assembled.
    /// <para>临时镜像路径；未组装任何内容时为 <see langword="null"/>。</para></param>
    private static void DeleteAssembledImage(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Reads the selected endpoint's identity for the shared read-info action: the answers fill the device status
    /// table, the Sunxi status line and the mode hint, and the mode refreshes the device manager badge.
    /// <para>为通用读取信息动作读取所选端点的身份：应答填入设备状态表、全志状态行与模式提示，模式同时刷新设备
    /// 管理器徽章。</para>
    /// </summary>
    internal async Task RefreshSunxiDeviceTableAsync(DetectedDevice device)
    {
        var language = _localizer;
        var epoch = BeginDeviceStatusRefresh();
        try
        {
            using var timeout = new CancellationTokenSource(SunxiStatusTimeoutMs);
            var status = await Task.Run(() => App.DeviceMonitor.QuerySunxiStatusAsync(device, timeout.Token)
                .GetAwaiter().GetResult(), timeout.Token).ConfigureAwait(true);
            if (SelectedDevice?.Key != device.Key || epoch != _rkStatusRefreshEpoch)
            {
                return;
            }

            _sunxiStatusCache = (device.Key, status);
            ApplySunxiStatus(status);
        }
        catch (OperationCanceledException)
        {
            PublishSunxiTableFailure(device.Key, language.GetString("Flash_SunxiStatusTimeout"));
        }
        catch (Exception exception)
        {
            PublishSunxiTableFailure(device.Key,
                language.GetString("Flash_SunxiStatusFailed") + " " + exception.Message);
        }
    }

    /// <summary>
    /// Reads the ticked partition rows back into a chosen directory: the sector mapping comes from the loaded
    /// IMAGEWTY package's plan when one is loaded, otherwise from the vendor MBR the FES endpoint reports; rows
    /// the mapping does not name are skipped with a log line.
    /// <para>把勾选的分区行回读到所选目录：已加载 IMAGEWTY 包时扇区映射来自包计划，否则来自 FES 端点上报的
    /// 厂商 MBR；映射没有点名的行经日志跳过。</para>
    /// </summary>
    private async Task RunSunxiReadbackAsync()
    {
        if (_busy || _confirming ||
            SelectedDevice is not { Protocol: DeviceProtocolKind.Sunxi } device ||
            TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        if (!_sunxiIsFes)
        {
            AppendLog(_localizer.GetString("Flash_SunxiReadbackNeedsFes"));
            return;
        }

        var selected = Partitions.Where(row => row.IsSelected && row.Name.Length > 0 && !row.IsScriptStep && IsWritableEntry(row)).ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        var language = _localizer;
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = language.GetString("Flash_ReadbackSelected"),
            AllowMultiple = false
        }).ConfigureAwait(true);
        if (_busy || _confirming || folders.Count != 1 ||
            folders[0].TryGetLocalPath() is not { } destination)
        {
            return;
        }

        Dictionary<string, (uint Sector, long Bytes)> mapping;
        try
        {
            mapping = await ResolveSunxiPartitionMapAsync(device).ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            AppendError(exception);
            return;
        }

        List<SunxiPartitionReadRequest> requests = [];
        List<FlashPartitionEntry> mapped = [];
        foreach (var row in selected)
        {
            if (!mapping.TryGetValue(row.Name, out var range))
            {
                row.State = FlashRowState.Skipped;
                continue;
            }

            mapped.Add(row);
            requests.Add(new SunxiPartitionReadRequest(row.Name, range.Sector, range.Bytes,
                Path.Combine(destination, $"{row.Name}.img")));
        }

        if (requests.Count == 0)
        {
            AppendLog(language.GetString("Flash_SunxiReadbackNoMapping"));
            return;
        }

        SetRowsQueued(mapped);
        for (var index = 0; index < mapped.Count; index++)
        {
            mapped[index].TransferBytes = requests[index].ByteCount;
        }

        using var cancellation = new CancellationTokenSource();
        _flashCancellation = cancellation;
        SetBusy(true);
        try
        {
            var progress = new Progress<SunxiFlashProgress>(report =>
            {
                var row = mapped.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, report.Target, StringComparison.OrdinalIgnoreCase));
                if (row is null || report is not { BytesCompleted: { } done, BytesTotal: { } total } || total <= 0)
                {
                    return;
                }

                if (row.State is not FlashRowState.Running)
                {
                    SetRowRunning(row, "Flash_Status_Flashing");
                }

                row.TransferBytes = total;
                row.TransferredBytes = done;
                var percent = (int)Math.Clamp(done * 100d / total, 0d, 100d);
                if (percent != row.Percent)
                {
                    row.Percent = percent;
                }

                UpdateOverall();
            });
            await App.DeviceMonitor.ReadSunxiPartitionsAsync(device, requests, progress,
                cancellation.Token).ConfigureAwait(true);
            foreach (var row in mapped)
            {
                SetRowFinished(row, success: true);
            }

            foreach (var request in requests)
            {
                AppendLog(string.Format(CultureInfo.InvariantCulture,
                    language.GetString("Flash_SunxiReadbackDone"), request.Name, request.DestinationPath));
            }
        }
        catch (OperationCanceledException)
        {
            MarkUnfinishedSkipped();
            AppendLog(language.GetString("Flash_Canceled"));
        }
        catch (Exception exception)
        {
            AppendError(exception);
            foreach (var row in mapped.Where(row => row.State == FlashRowState.Running))
            {
                SetRowFinished(row, success: false);
            }
        }
        finally
        {
            MarkUnfinishedSkipped();
            UpdateOverall();
            SetBusy(false);
            _flashCancellation = null;
            UpdateEdlButton();
        }
    }

    /// <summary>
    /// Resolves the partition-to-sector mapping the read-back and the table read use: the loaded package's plan
    /// when the grid rows came from it, otherwise the vendor MBR the FES endpoint reports.
    /// <para>解析回读与分区表读取使用的分区到扇区映射：网格行来自已加载包时用包计划，否则用 FES 端点上报的
    /// 厂商 MBR。</para>
    /// </summary>
    private async Task<Dictionary<string, (uint Sector, long Bytes)>> ResolveSunxiPartitionMapAsync(
        DetectedDevice device)
    {
        if (_sunxiPackage && string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            using var plan = await Task.Run(() => SunxiFlashPlan.Load(PackagePath)).ConfigureAwait(true);
            return plan.Steps
                .Where(step => step.Kind == SunxiFlashStepKind.Partition)
                .GroupBy(step => step.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => (group.First().FirstSector, group.First().ByteCount),
                    StringComparer.OrdinalIgnoreCase);
        }

        var table = await App.DeviceMonitor.ReadSunxiMbrAsync(device).ConfigureAwait(true);
        var parsed = SunxiMbrTable.Parse(table);
        return parsed.Partitions
            .Where(partition => partition.SectorCount > 0)
            .GroupBy(partition => partition.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key,
                group => ((uint)group.First().FirstSector,
                    (long)(group.First().SectorCount * (ulong)SunxiSectorSize)),
                StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the selected endpoint's partition table into the main grid: the loaded IMAGEWTY package's plan
    /// describes what a partial flash writes, and a FES endpoint without a package contributes the vendor MBR
    /// read off its own storage.
    /// <para>把所选端点的分区表读入主网格：已加载的 IMAGEWTY 包计划描述部分刷入会写入的内容；没有包的 FES
    /// 端点贡献从其自身存储读出的厂商 MBR。</para>
    /// </summary>
    private async Task RunSunxiPartitionTableAsync(DetectedDevice device)
    {
        var language = _localizer;
        if (_sunxiPackage && string.Equals(PackagePath, _loadedPath, StringComparison.Ordinal))
        {
            using var cancellation = new CancellationTokenSource();
            _flashCancellation = cancellation;
            SetBusy(true);
            try
            {
                using var plan = await Task.Run(() => SunxiFlashPlan.Load(PackagePath, cancellation.Token),
                    cancellation.Token).ConfigureAwait(true);
                if (SelectedDevice?.Key != device.Key)
                {
                    return;
                }

                var planRows = BuildSunxiPlanRows(plan)
                    .Where(row => !row.IsScriptStep)
                    .ToList();
                Partitions.Apply(0, planRows);
                AppendLog($"{planRows.Count} {language.GetString("Flash_PartitionsLoaded")}");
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
            }

            return;
        }

        if (!_sunxiIsFes)
        {
            AppendLog(language.GetString("Flash_SunxiTableNeedsSource"));
            return;
        }

        using var readCancellation = new CancellationTokenSource();
        _flashCancellation = readCancellation;
        SetBusy(true);
        try
        {
            var table = await App.DeviceMonitor.ReadSunxiMbrAsync(device, readCancellation.Token)
                .ConfigureAwait(true);
            var parsed = SunxiMbrTable.Parse(table);
            var rows = parsed.Partitions
                .Where(partition => partition.SectorCount > 0)
                .Select(partition => new FlashPartitionEntry
                {
                    PackageTarget = FlashTarget.Allwinner,
                    Name = partition.Name,
                    Offset = FormatByteSize(partition.FirstSector * SunxiSectorSize),
                    Size = FormatByteSize((long)partition.SectorCount * SunxiSectorSize),
                    AcceptsFile = false
                })
                .ToList();
            if (rows.Count == 0)
            {
                AppendLog(language.GetString("Flash_PartitionTableUnavailable"));
                return;
            }

            ResetLoadedPackageState();
            Partitions.Apply(0, rows);
            AppendLog($"{rows.Count} {language.GetString("Flash_PartitionsLoaded")}");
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
        }
    }

    private static async Task<byte[]> ReadSunxiBootFileAsync(string? path, CancellationToken token)
    {
        if (path is null)
        {
            return [];
        }

        const int maxBytes = 64 * 1024 * 1024;
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var length = stream.Length;
        if (length is <= 0 or > maxBytes)
        {
            throw new InvalidDataException("Sunxi service image must contain between 1 byte and 64 MiB.");
        }

        var bytes = new byte[(int)length];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }

    private SunxiFlashOptions BuildSunxiFlashOptions(IReadOnlyList<string> partitions)
    {
        var mode = SunxiFlashModeIndex switch
        {
            1 => SunxiFlashMode.PartitionErase,
            2 => SunxiFlashMode.Partition,
            3 => SunxiFlashMode.KeepData,
            0 => SunxiFlashMode.FullErase,
            _ => SunxiFlashMode.Partition
        };
        return new SunxiFlashOptions
        {
            FlashConfirmation = SunxiFlashOptions.RequiredConfirmation,
            Mode = mode,
            Partitions = partitions,
            CompletionMode = SunxiCompletion
        };
    }

    private static string FormatSunxiFlashProgress(SunxiFlashProgress report, ILocalizer language)
    {
        var phase = report.Phase switch
        {
            "erase" => language.GetString("Flash_SunxiPhaseErase"),
            "download" => language.GetString("Flash_SunxiPhaseDownload"),
            "verify" => language.GetString("Flash_SunxiPhaseVerify"),
            "skip" => language.GetString("Flash_SunxiPhaseSkip"),
            "tool" => language.GetString("Flash_SunxiPhaseTool"),
            "done" => language.GetString("Flash_SunxiPhaseDone"),
            _ => language.GetString("Flash_SunxiPhaseDownload")
        };
        var target = report.Target ?? string.Empty;
        if (report.BytesCompleted is { } completed && report.BytesTotal is { } total && total > 0)
        {
            return string.Format(language.GetString("Flash_SunxiFlashProgress"), phase, target,
                completed * 100 / total);
        }

        return string.Format(language.GetString("Flash_SunxiFlashProgressNoPercent"), phase, target);
    }

    /// <summary>
    /// Publishes one status read: the status line and mode hint in the Sunxi section, the device status table,
    /// the mode into the device manager badge and the refreshed gates, because the FES answer opens the shared
    /// flash and read-back actions.
    /// <para>发布一次状态读取：全志区的状态行与模式提示、设备状态表、设备管理器徽章中的模式以及刷新后的门控，
    /// 因为 FES 应答会打开通用烧录与回读动作。</para>
    /// </summary>
    private void ApplySunxiStatus(SunxiDeviceStatus status)
    {
        var language = _localizer;
        SunxiStatusText = BuildSunxiStatusLine(status, language);
        _sunxiIsFes = status.IsFes;
        ReplaceDeviceStatus(SelectedDevice?.Key, BuildSunxiStatusRows(status, language));
        if (_deviceViewModel?.SelectedDevice is { } info)
        {
            info.SunxiMode = status.IsFes ? "FES" : "FEL";
        }

        RefreshDeviceUiGate();
    }

    /// <summary>Publishes a failed table read: the failure lands in the status line, the hint reports the mode
    /// is unknown and the rows stay empty. <para>发布一次失败的表格读取：失败写入状态行，提示行报告模式未知，
    /// 状态行保持为空。</para></summary>
    private void PublishSunxiTableFailure(string? deviceKey, string message)
    {
        _sunxiStatusCache = null;
        SunxiStatusText = message;
        _sunxiIsFes = false;
        ReplaceDeviceStatus(deviceKey, []);
        RefreshDeviceUiGate();
    }

    private static string BuildSunxiStatusLine(SunxiDeviceStatus status, ILocalizer language)
    {
        var mode = status.IsFes
            ? language.GetString("Flash_SunxiModeFes")
            : language.GetString("Flash_SunxiModeFel");
        List<string> parts = [
            status.ChipName,
            mode,
            $"FW 0x{status.Identity.Firmware:X}"
        ];
        if (status.IsFes)
        {
            parts.Add(string.Format(language.GetString("Flash_SunxiStorageFormat"), status.StorageType ?? 0));
            if (status.CapacityBytes is { } capacity)
            {
                parts.Add(FormatByteSize(capacity));
            }

            if (status.SecureWord is { } secure)
            {
                parts.Add(string.Format(language.GetString("Flash_SunxiSecureFormat"), secure));
            }
        }

        return string.Join(" · ", parts);
    }

    private static List<FlashDeviceStatusEntry> BuildSunxiStatusRows(SunxiDeviceStatus status, ILocalizer language)
    {
        List<FlashDeviceStatusEntry> rows =
        [
            new()
            {
                Key = FlashDeviceStatusRowKeys.SunxiInfo,
                Name = language.GetString("Flash_SunxiInfo_Chip"),
                Value = status.ChipName
            },
            new()
            {
                Key = FlashDeviceStatusRowKeys.SunxiInfo,
                Name = language.GetString("Flash_SunxiInfo_Mode"),
                Value = language.GetString(status.IsFes ? "Flash_SunxiModeFes" : "Flash_SunxiModeFel")
            },
            new()
            {
                Key = FlashDeviceStatusRowKeys.SunxiInfo,
                Name = language.GetString("Flash_SunxiInfo_SoCId"),
                Value = $"0x{status.Identity.Id:X8}"
            },
            new()
            {
                Key = FlashDeviceStatusRowKeys.SunxiInfo,
                Name = language.GetString("Flash_SunxiInfo_Firmware"),
                Value = $"0x{status.Identity.Firmware:X}"
            },
        ];
        if (status.IsFes)
        {
            rows.Add(new FlashDeviceStatusEntry
            {
                Key = FlashDeviceStatusRowKeys.SunxiInfo,
                Name = language.GetString("Flash_SunxiInfo_StorageType"),
                Value = $"0x{status.StorageType ?? 0:X}"
            });
            if (status.CapacityBytes is { } capacity)
            {
                rows.Add(new FlashDeviceStatusEntry
                {
                    Key = FlashDeviceStatusRowKeys.SunxiInfo,
                    Name = language.GetString("Flash_SunxiInfo_Capacity"),
                    Value = FormatByteSize(capacity)
                });
            }

            if (status.SecureWord is { } secure)
            {
                rows.Add(new FlashDeviceStatusEntry
                {
                    Key = FlashDeviceStatusRowKeys.SunxiInfo,
                    Name = language.GetString("Flash_SunxiInfo_SecureWord"),
                    Value = $"0x{secure:X}"
                });
            }
        }

        return rows;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}