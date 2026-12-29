using Avalonia.Controls;
using CommunityToolkit.Mvvm.Messaging;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Messages;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Flash;

internal enum FlashTarget
{
    Any, Qualcomm, MediaTek, Rockchip, Allwinner, Unisoc, Amlogic, SpacemiT, Fastboot, Conflict
}

public sealed partial class FlashViewModel
{
    private FlashTarget _flashTarget;

    private static HashSet<string> RepeatedEdlLabels(IEnumerable<RawProgramEntry> programs) =>
        programs.Where(p => !p.IsErase && p.Label.Length > 0).GroupBy(p => p.Label, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static bool RequiresEdlTransport(RawProgramEntry? program, HashSet<string> repeatedLabels) =>
        program is not null && (program.IsErase || repeatedLabels.Contains(program.Label) ||
            program.FileSectorOffset != 0 || program.PagesPerBlock != 0 ||
            program.IsDigestBound || program.SignatureSize != 0);

    private static FlashTarget MergeTarget(FlashTarget current, FlashTarget next) =>
        current == FlashTarget.Any ? next : next == FlashTarget.Any || current == next ? current : FlashTarget.Conflict;

    private static FlashTarget CommandTarget(FlashPartitionEntry row) => row.Command.Trim().ToUpperInvariant() switch
    {
        "PARAMETER" => FlashTarget.Rockchip,
        "FDL1" or "FDL2" => FlashTarget.Unisoc,
        "LOADER" => row.LoaderVendor,
        "WIPE_SUPER" or "SET_ACTIVE" when row.PackageTarget == FlashTarget.Any => FlashTarget.Fastboot,
        _ when MtkResourceCommand(row.Command) is not null => FlashTarget.MediaTek,
        _ when SunxiBootCommand(row.Command) is not null => FlashTarget.Allwinner,
        _ => FlashTarget.Any
    };

    internal static FlashTarget ResolveFlashTarget(IEnumerable<FlashPartitionEntry> rows)
    {
        var target = FlashTarget.Any;
        foreach (var row in rows)
        {
            target = MergeTarget(target, row.PackageTarget);
            target = MergeTarget(target, CommandTarget(row));
            if (target == FlashTarget.Conflict)
            {
                break;
            }
        }

        return target;
    }

    private void RefreshFlashTarget(bool publish = false)
    {
        var target = ResolveFlashTarget(Partitions);
        if (!publish && target == _flashTarget)
        {
            return;
        }

        _flashTarget = target;
        if (_surface is not null)
        {
            var title = target switch
            {
                FlashTarget.Any or FlashTarget.Conflict => null,
                FlashTarget.Unisoc => "UNISOC",
                _ => target.ToString()
            };
            WeakReferenceMessenger.Default.Send(new FlashTargetChangedMessage(title, target == FlashTarget.Conflict));
            RefreshDeviceUiGate();
        }
    }

    internal static bool TargetMatches(FlashTarget target, DeviceProtocolKind? protocol, bool spacemiT) => target switch
    {
        FlashTarget.Any => true,
        FlashTarget.Qualcomm => protocol == DeviceProtocolKind.Edl,
        FlashTarget.MediaTek => protocol == DeviceProtocolKind.Mtk,
        FlashTarget.Rockchip => protocol == DeviceProtocolKind.Rkdl,
        FlashTarget.Allwinner => protocol == DeviceProtocolKind.Sunxi,
        FlashTarget.Unisoc => protocol == DeviceProtocolKind.Unisoc,
        FlashTarget.Amlogic => protocol == DeviceProtocolKind.Amlogic,
        FlashTarget.SpacemiT => protocol == DeviceProtocolKind.Fastboot && spacemiT,
        FlashTarget.Fastboot => protocol == DeviceProtocolKind.Fastboot,
        _ => false
    };

    internal static bool AllowsImageTransfer(FlashTarget target, DeviceProtocolKind? protocol, bool flatBin,
        IEnumerable<FlashPartitionEntry> rows, bool destructiveOptions = false)
    {
        if (destructiveOptions)
        {
            return false;
        }

        if (protocol != DeviceProtocolKind.Fastboot &&
            !(protocol == DeviceProtocolKind.Adb && target == FlashTarget.Qualcomm && flatBin))
        {
            return false;
        }

        if (target is FlashTarget.Conflict or FlashTarget.SpacemiT or FlashTarget.Any)
        {
            return false;
        }

        var found = false;
        foreach (var row in rows)
        {
            if (CommandTarget(row) != FlashTarget.Any)
            {
                return false;
            }

            if (!row.IsSelected)
            {
                continue;
            }

            if (row.IsScriptStep || row.IsDestructiveErase || row.RequiresNativeTransport ||
                row.EffectiveCommand != "flash" || string.IsNullOrWhiteSpace(row.Name) ||
                row.Name.StartsWith("gpt", StringComparison.OrdinalIgnoreCase) ||
                row.Name.Equals("partition", StringComparison.OrdinalIgnoreCase) ||
                (protocol == DeviceProtocolKind.Adb && (row.FilePath.EndsWith(".zst", StringComparison.OrdinalIgnoreCase) ||
                    row.Name.Length > 128 || !row.Name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))) ||
                !IsPartitionImageFile(Path.GetFileName(row.FilePath)) || !HasImageData(row.FilePath))
            {
                return false;
            }

            found = true;
        }

        return found;
    }

    private static bool HasImageData(string path)
    {
        try
        {
            return new FileInfo(path) is { Exists: true, Length: > 0 };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private bool TargetAllows(string action)
    {
        if (action is not ("FlashSelectedButton" or "LoadBootButton" or "EraseSelectedButton" or "ReadbackSelectedButton"))
        {
            return true;
        }

        var protocol = SelectedDevice?.Protocol;
        return TargetMatches(_flashTarget, protocol, IsSpacemiTSelected) ||
            (action == "FlashSelectedButton" && _surface is not null &&
                AllowsImageTransfer(_flashTarget, protocol, _flatBinPackage, Partitions,
                    Field<CheckBox>("EraseDataBox").IsChecked == true || Field<CheckBox>("DeleteCowBox").IsChecked == true));
    }

    private bool CheckFlashTarget(string action)
    {
        if (TargetAllows(action))
        {
            return true;
        }

        AppendLog(_localizer.GetString(_flashTarget == FlashTarget.Conflict ? "Flash_TargetConflict" : "Flash_ModeMismatch"));
        return false;
    }
}