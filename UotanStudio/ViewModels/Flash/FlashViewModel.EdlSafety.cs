using Avalonia.Controls;
using Avalonia.Threading;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Ui;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private bool IsCurrentEdlTarget(DetectedDevice device) =>
        SelectedDevice is { Protocol: DeviceProtocolKind.Edl } current && current.Key == device.Key &&
        current.PhysicalId == device.PhysicalId && current.Serial == device.Serial;

    private async Task<bool> ConfirmEdlActionAsync(DetectedDevice device, string titleKey, string detail,
        string? word = null)
    {
        if (_confirming || TopLevel.GetTopLevel(Surface) is not Window owner || !IsCurrentEdlTarget(device))
        {
            return false;
        }

        _confirming = true;
        try
        {
            var title = _localizer.GetString(titleKey);
            var accepted = word is null
                ? await DialogService.ConfirmAsync(owner, title, detail)
                : await DialogService.ConfirmDangerousAsync(owner, new DangerousConfirmRequest
                {
                    TabTitle = _localizer.GetString("Flash_Edl"),
                    Title = title,
                    Detail = detail,
                    ConfirmWord = word,
                    DeviceIdentifier = device.DisplayName
                });
            return accepted && IsCurrentEdlTarget(device);
        }
        finally
        {
            _confirming = false;
        }
    }

    private async Task<EdlBootloaderControlResult?> ConfirmAndWriteEdlMiscAsync(DetectedDevice device,
        EdlSession session, int lun, string targetLabel, EdlRebootTarget target, byte[] image, CancellationToken token)
    {
        var firehose = session.Firehose ?? throw new InvalidOperationException("Firehose was not initialized.");
        var (snapshot, entry) = await EdlMaintenanceOperations.ResolvePartitionSnapshotAsync(firehose, "misc", lun, token)
            .ConfigureAwait(false);
        const int length = EdlModeSwitchPlanner.ControlImageBytes;
        var size = snapshot.Geometry.SectorSize;
        if (snapshot.Geometry.PhysicalPartitionNumber != lun || entry.ByteLength < length || length % size != 0)
        {
            return null;
        }

        var start = checked((long)entry.FirstLba);
        var count = length / size;
        var last = checked(start + count - 1);
        var approved = await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            var detail = _localizer.GetString("Flash_EdlMiscConfirm", device.DisplayName, lun, start, last, length, targetLabel);
            return lun == SelectedEdlLun && await ConfirmEdlActionAsync(device, "Flash_EdlRebootTarget", detail, "MISC")
                && lun == SelectedEdlLun;
        });
        if (!approved)
        {
            throw new OperationCanceledException(token);
        }

        var existing = new byte[length];
        using var output = new MemoryStream(existing, writable: true);
        var read = await firehose.ReadPartitionToStreamAsync(output, start, count, "misc", lun,
            cancellationToken: token).ConfigureAwait(false);
        if (!read.DeviceAcknowledged || output.Position != length ||
            !EdlModeSwitchPlanner.TryApplyControlFields(image, target, existing))
        {
            return null;
        }

        return await EdlMaintenanceOperations.WriteBootloaderControlAndResetAsync(session, existing, lun, token, snapshot)
            .ConfigureAwait(false);
    }

    internal static bool IsEdlHazardAllowed(FlashBundleHazard hazard, EdlBundleTuning policy)
    {
        if (hazard.Kind == FlashBundleItemKind.UfsProvision)
        {
            return hazard.Geometry is null && hazard.Count == 0 && hazard.Start == 0;
        }

        if (hazard.Geometry is not { } geometry || hazard.Start < 0 || hazard.Count <= 0 ||
            hazard.Start > geometry.SectorCount - hazard.Count ||
            (hazard.Count == geometry.SectorCount && !(policy.ConfirmManifestWipe && policy.AllowEntireStorageWipe)))
        {
            return false;
        }

        return hazard.Kind switch
        {
            FlashBundleItemKind.Erase => !hazard.Leading,
            FlashBundleItemKind.Wipe when hazard.Leading => hazard.Start == 0 && hazard.Count == policy.WipeFirstSectors,
            FlashBundleItemKind.Wipe => policy.ConfirmManifestWipe,
            _ => false
        };
    }

    private async Task<bool> ConfirmEdlPackageAsync(Window owner, DetectedDevice device, string folder,
        EdlBundleTuning policy, IReadOnlyList<FlashBundleHazard> hazards, CancellationToken token)
    {
        return await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            bool Current() => !token.IsCancellationRequested && IsCurrentEdlTarget(device) &&
                _loadedPath == folder && PackagePath == folder && TopLevel.GetTopLevel(Surface) == owner;

            if (!Current())
            {
                return false;
            }

            if (hazards.Any(hazard => !IsEdlHazardAllowed(hazard, policy)))
            {
                AppendLog(_localizer.GetString("Flash_EdlHazardDenied"));
                return false;
            }

            foreach (var page in hazards.Chunk(4))
            {
                var details = string.Join(Environment.NewLine, page.Select(DescribeEdlHazard));
                if (!Current() || !await ConfirmEdlActionAsync(device, "Flash_EdlHazardTitle", details,
                        WipeConfirmation.RequiredPhrase))
                {
                    return false;
                }
            }

            foreach (var hazard in hazards.Where(item => item.Count == item.Geometry?.SectorCount))
            {
                var detail = _localizer.GetString("Flash_EdlHazardAll") + Environment.NewLine + DescribeEdlHazard(hazard);
                if (!Current() || !await ConfirmEdlActionAsync(device, "Flash_EdlHazardTitle", detail, "WIPE ALL"))
                {
                    return false;
                }
            }

            return Current();
        });
    }

    private string DescribeEdlHazard(FlashBundleHazard hazard)
    {
        var name = _localizer.GetString("Flash_EdlHazardManifest", hazard.Manifest);
        if (hazard.Geometry is not { } geometry)
        {
            return name + ": " + _localizer.GetString("Flash_EdlHazardUfs");
        }

        var action = _localizer.GetString(hazard.Leading ? "Flash_EdlHazardLeading"
            : hazard.Kind == FlashBundleItemKind.Erase ? "Flash_EdlHazardErase" : "Flash_EdlHazardWipe");
        var last = checked(hazard.Start + hazard.Count - 1);
        var text = _localizer.GetString("Flash_EdlRangeDetail", name + " / " + action, geometry.PhysicalPartitionNumber,
            hazard.Start, last, checked(geometry.SectorSize * hazard.Count));
        var gptSectors = 1 + (16384 + geometry.SectorSize - 1) / geometry.SectorSize;
        return hazard.Start <= gptSectors || last >= geometry.SectorCount - gptSectors
            ? text + " " + _localizer.GetString("Flash_EdlHazardGpt") : text;
    }
}