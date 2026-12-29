using Avalonia.Controls;
using Avalonia.Platform.Storage;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Ui;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private enum MtkIoTAction { Info, Read, Write }

    private async Task RunMtkIoTAsync(MtkIoTAction action)
    {
        if (_busy || _confirming || TopLevel.GetTopLevel(Surface) is not Window owner)
        {
            return;
        }

        var package = action == MtkIoTAction.Info ? null : _mtkResolution;
        if (action != MtkIoTAction.Info && (package is null || PackagePath != _loadedPath))
        {
            return;
        }
        if (!TryReadMtkSelection(out var device, out var kind, package?.StorageLabel)
            || device?.MtkIdentity is not { } identity || kind != MtkXFlashStorageKind.Nor)
        {
            return;
        }

        var rows = Partitions.Where(row => package is not null && row.IsSelected && IsWritableEntry(row) && _mtkPartitions.ContainsKey(row)
            && (action != MtkIoTAction.Write || _mtkRows.ContainsKey(row))).ToArray();
        var loader = _mtkLoaderPath;
        var verify = VerifyAfterFlash;
        var write = action == MtkIoTAction.Write;
        var title = _localizer.GetString(action switch
        {
            MtkIoTAction.Info => "Flash_ReadInfo",
            MtkIoTAction.Read => "Flash_MtkReadback",
            _ => "Flash_MtkFlash"
        });
        bool Current() => MtkSelectionStillCurrent(device, MtkDaProtocol.LegacyIoT, kind)
            && _mtkLoaderPath == loader && device.MtkIdentity == identity
            && (package is null || (ReferenceEquals(package, _mtkResolution) && PackagePath == _loadedPath
                && rows.All(row => row.IsSelected && Partitions.Contains(row))));

        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var started = false;
        _confirming = true;
        try
        {
            string? folder = null;
            if (action == MtkIoTAction.Read)
            {
                var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = title,
                    AllowMultiple = false
                });
                if (folders.Count != 1 || (folder = folders[0].TryGetLocalPath()) is null)
                {
                    return;
                }
            }
            if (_busy || !Current())
            {
                return;
            }
            using var plan = package is null ? null : MtkIoTNorPlan.Prepare(package, identity.HardwareCode,
                rows.Select(row => _mtkPartitions[row]).ToArray(), folder);
            var target = $"{device.DisplayName} · 0x{identity.HardwareCode:X4} · {Path.GetFileName(loader)}";
            var ranges = plan is null ? string.Empty : string.Join(Environment.NewLine,
                plan.Steps.Select(s => $"{s.Name} · 0x{s.Offset:X8} + {s.Length} B · {Path.GetFileName(s.Path)}"));
            var confirmed = await DialogService.ConfirmAsync(owner, title,
                $"{target}\n{_localizer.GetString("Flash_MtkIoTConfirm")}\n{ranges}");
            if (!confirmed || _busy || !Current())
            {
                return;
            }
            _confirming = false;
            _flashCancellation = cancellation;
            started = true;
            SetBusy(true);
            SetRowsQueued(rows);
            var epoch = BeginDeviceStatusRefresh();
            var startup = await BuildMtkAutoStartupAsync(kind, token);
            if (!Current())
            {
                throw new OperationCanceledException(token);
            }
            await RunMatchedMtkAsync(device, startup, async session =>
            {
                if (session.State != MtkSessionState.LegacyIoTStorageReady)
                {
                    await MtkBootstrap.MatchLegacyIoTAsync(session, startup, confirmed, token);
                }
                if (session.LegacyIoTStorage is not { } storage || storage.HardwareCode != identity.HardwareCode
                    || session.LegacyIoTLoaderSha256 != startup.Profile.Sha256Hex || !Current())
                {
                    throw new InvalidOperationException("The active IoT agent, selected loader or target changed.");
                }
                if (epoch == _rkStatusRefreshEpoch)
                {
                    List<FlashDeviceStatusEntry> status =
                    [
                        MtkStatusRow(_localizer, "Flash_MtkProtocol", "Legacy (IoT)"),
                        MtkStatusRow(_localizer, "Flash_MtkIoTCapacity", $"{storage.CapacityBytes} B"),
                        MtkStatusRow(_localizer, "Flash_MtkIoTFlashId", $"0x{storage.FlashId:X4}")
                    ];
                    if (storage.BaseAddress is { } address)
                    {
                        status.Add(MtkStatusRow(_localizer, "Flash_MtkIoTBase", $"0x{address:X8}"));
                    }
                    ReplaceDeviceStatus(device.Key, status);
                }
                if (plan is null)
                {
                    return true;
                }
                plan.ValidateCapacity(storage.CapacityBytes);
                var authorizeWrite = false;
                if (write)
                {
                    var summary = string.Format(_localizer.GetString("Flash_MtkPlanPreview"),
                        rows.Length, plan.Steps.Sum(s => s.Length) / 1048576d);
                    authorizeWrite = await DialogService.ConfirmAsync(owner, title,
                        $"{target}\nNOR · {storage.CapacityBytes} B\n{summary}\n{ranges}");
                    if (!authorizeWrite)
                    {
                        AppendLog(_localizer.GetString("Flash_Canceled"));
                        return false;
                    }
                }
                for (var i = 0; i < rows.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (!Current())
                    {
                        throw new OperationCanceledException(token);
                    }
                    var row = rows[i];
                    var step = plan.Steps[i];
                    SetRowRunning(row, "Flash_Status_Flashing");
                    row.TransferBytes = step.Length;
                    var progress = new Progress<long>(value =>
                    {
                        if (row.State != FlashRowState.Running || _flashCancellation != cancellation)
                        {
                            return;
                        }
                        row.TransferredBytes = value;
                        row.Percent = (int)Math.Clamp(value * 100 / step.Length, 0, 100);
                        if (write && verify && value == step.Length)
                        {
                            row.StatusText = _localizer.GetString("Flash_Status_Verifying");
                        }
                        UpdateOverall();
                    });
                    await MtkIoTNorPlan.ExecuteStepAsync(session, step, authorizeWrite, verify, progress, token);
                    row.TransferredBytes = step.Length;
                    SetRowFinished(row, true);
                    AppendLog(step.Path);
                }
                return true;
            }, token);
        }
        catch (OperationCanceledException)
        {
            AppendLog(_localizer.GetString("Flash_Canceled"));
        }
        catch (Exception ex)
        {
            AppendError(ex);
            foreach (var row in rows.Where(r => r.State == FlashRowState.Running))
            {
                SetRowFinished(row, false);
            }
        }
        finally
        {
            _confirming = false;
            if (started)
            {
                _flashCancellation = null;
                MarkUnfinishedSkipped();
                SetBusy(false);
                UpdateEdlButton();
            }
        }
    }
}