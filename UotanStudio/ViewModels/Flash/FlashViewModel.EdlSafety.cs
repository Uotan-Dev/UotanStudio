using Avalonia.Controls;
using Avalonia.Threading;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.Services.Ui;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    internal static bool TrySelectBundleLabels(IReadOnlyList<(string Label, bool Selected)> rows, out string[]? labels)
    {
        labels = null;
        if (!rows.Any(row => row.Selected))
        {
            return false;
        }

        if (rows.All(row => row.Selected))
        {
            return true;
        }

        var selected = rows.Where(row => row.Selected).Select(row => row.Label).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (selected.Any(string.IsNullOrWhiteSpace) || rows.Any(row => !row.Selected && selected.Contains(row.Label)))
        {
            return false;
        }

        labels = [.. selected];
        return true;
    }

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