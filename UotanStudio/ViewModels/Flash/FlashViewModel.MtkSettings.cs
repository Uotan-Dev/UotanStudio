using System.Globalization;
using Avalonia.Controls;
using Avalonia.Threading;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private DetectedDevice? _mtkSettingsDevice;

    private void InitializeMtkControls()
    {
        var protocol = Field<ComboBox>("MtkProtocolBox");
        protocol.ItemsSource = _mtkProtocolOptions.Options;
        protocol.SelectedIndex = 0;
        var storage = Field<ComboBox>("MtkStorageKindBox");
        storage.ItemsSource = new[] { "eMMC", "UFS" };
        storage.SelectedIndex = -1;
        storage.SelectionChanged += (_, _) => UpdateEdlButton();
        protocol.SelectionChanged += (_, _) =>
        {
            ClearMtkMatch();
            var previous = storage.SelectedIndex;
            storage.ItemsSource = SelectedMtkProtocol == MtkDaProtocol.Legacy
                ? new[] { "eMMC" }
                : new[] { "eMMC", "UFS" };
            storage.SelectedIndex = MtkStorageForSelection(SelectedMtkProtocol, previous) is null ? -1 : previous;
            UpdateEdlButton();
        };
        var completion = Field<ComboBox>("MtkLegacyCompletionBox");
        completion.ItemsSource = _mtkLegacyCompletionOptions.Options;
        completion.SelectedIndex = 0;
        ClearMtkMatch();
        UpdateMtkControls(false, false, string.Empty);
    }

    internal static MtkXFlashStorageKind? MtkStorageForSelection(MtkDaProtocol family, int index) => (family, index) switch
    {
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml or MtkDaProtocol.Legacy, 0) => MtkXFlashStorageKind.Emmc,
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml, 1) => MtkXFlashStorageKind.Ufs,
        _ => null
    };

    internal static string? MtkSelectionFailure(DetectedDevice? device, MtkXFlashStorageKind? storage,
        bool hasLoader, string? scatterStorage = null)
    {
        if (device is not { Protocol: DeviceProtocolKind.Mtk, Transport: DeviceTransportKind.Usb })
        {
            return "Flash_MtkUsbDeviceRequired";
        }

        if (device.State is not (MtkStageBootRom or MtkStagePreloader))
        {
            return "Flash_MtkCommandUnavailable";
        }

        if (!hasLoader)
        {
            return "Flash_MtkDaRequired";
        }

        if (storage is not (MtkXFlashStorageKind.Emmc or MtkXFlashStorageKind.Ufs))
        {
            return "Flash_MtkSelectStorage";
        }

        if (scatterStorage is not null)
        {
            var name = storage == MtkXFlashStorageKind.Emmc ? "EMMC" : "UFS";
            var label = scatterStorage.Trim();
            if (!label.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                !label.Equals("HW_STORAGE_" + name, StringComparison.OrdinalIgnoreCase))
            {
                return "Flash_MtkStorageMismatch";
            }
        }

        return null;
    }

    private bool MtkSelectionStillCurrent(DetectedDevice device, MtkDaProtocol family, MtkXFlashStorageKind kind) =>
        ReferenceEquals(SelectedDevice, device) && SelectedMtkProtocol == family &&
        MtkStorageForSelection(family, Field<ComboBox>("MtkStorageKindBox").SelectedIndex) == kind &&
        MtkSelectionFailure(device, kind, File.Exists(_mtkLoaderPath)) is null;

    internal static string MtkStageLabelKey(string stage) => stage switch
    {
        MtkStageBootRom => "Flash_MtkStageBootRom",
        MtkStagePreloader => "Flash_MtkStagePreloader",
        MtkStageDa => "Flash_MtkStageDa",
        _ => "Device_ProtocolUnknown"
    };

    internal static int? MtkMatchedEntry(MtkProfileSelection selection) =>
        selection is
        {
            Decision: MtkProfileDecision.SingleMatch, EntryIndex: >= 0,
            StageOneRegionIndex: >= 0, StageTwoRegionIndex: >= 0
        } ? selection.EntryIndex : null;

    private void UpdateMtkControls(bool isMtk, bool isMtkUsb, string stage)
    {
        if (_surface is null)
        {
            return;
        }

        var device = isMtk ? SelectedDevice : null;
        var storage = Field<ComboBox>("MtkStorageKindBox");
        if (!ReferenceEquals(_mtkSettingsDevice, device))
        {
            _mtkSettingsDevice = device;
            ClearMtkMatch();
            storage.SelectedIndex = -1;
        }

        Field<TextBlock>("MtkDetectedStageText").Text = stage is MtkStageLogging or "adb"
            ? stage
            : _localizer.GetString(MtkStageLabelKey(stage));
        var family = SelectedMtkProtocol;
        var selected = MtkStorageForSelection(family, storage.SelectedIndex);
        var unavailable = MtkSelectionFailure(device, selected, File.Exists(_mtkLoaderPath));
        var canQuery = !_busy && isMtkUsb && unavailable is null;
        if (isMtk)
        {
            var ready = canQuery && _mtkResolution is { } scatter && PackagePath == _loadedPath &&
                MtkSelectionFailure(device, selected, true, scatter.StorageLabel) is null;
            var canWrite = ready && Partitions.Any(row => row.IsSelected && _mtkRows.ContainsKey(row));
            SetControlEnabled("FlashSelectedButton", canWrite);
            SetControlEnabled("ReadbackSelectedButton", canWrite);
            SetControlEnabled("EraseSelectedButton", ready && Partitions.Any(row => row.IsSelected && _mtkPartitions.ContainsKey(row)));
        }

        var infoHint = isMtk && family != MtkDaProtocol.XFlash ? "Flash_MtkInfoXFlashOnly"
            : isMtk && unavailable is not null ? unavailable : "Flash_ReadInfo";
        ToolTip.SetTip(Field<Button>("ReadInfoButton"), _localizer.GetString(infoHint));

        var emi = FamilyUsesEmiParameters(family);
        SetControlEnabled("ReadInfoButton", !isMtk || (canQuery && family == MtkDaProtocol.XFlash));
        SetControlEnabled("MtkLegacyParamsGroup", family == MtkDaProtocol.Legacy);
        SetControlEnabled("MtkEmiPathBox", emi);
        SetControlEnabled("ChooseMtkEmiButton", emi);
        ToolTip.SetTip(Field<Button>("ChooseMtkEmiButton"), emi ? null : _localizer.GetString("Flash_MtkXmlEmiIgnored"));
        ToolTip.SetTip(storage, family == MtkDaProtocol.Legacy ? _localizer.GetString("Flash_MtkLegacyStorageUnsupported") : null);
        var xml = family == MtkDaProtocol.Xml;
        SetControlEnabled("MtkXmlPropertyBox", xml);
        SetControlEnabled("MtkXmlPropertyQueryButton", xml && canQuery);
        ToolTip.SetTip(Field<Button>("MtkXmlPropertyQueryButton"), _localizer.GetString(xml
            ? unavailable ?? "Flash_MtkXmlPropertyQuery"
            : "Flash_MtkXmlPropertyFamilyRequired"));
    }

    private void ClearMtkMatch() => Field<TextBlock>("MtkMatchText").Text = _localizer.GetString("Flash_MtkAwaitMatch");

    private Task<bool> RunMatchedMtkAsync(DetectedDevice device, MtkAutoStartup startup,
        Func<MtkSession, Task<bool>> operation, CancellationToken token)
    {
        var family = SelectedMtkProtocol;
        ClearMtkMatch();
        return App.DeviceMonitor.RunMtkAsync(device, async session =>
        {
            token.ThrowIfCancellationRequested();
            var identity = session.DeviceInfo ?? throw new InvalidOperationException("MTK identity is unavailable.");
            var selection = startup.Profile.SelectEntry(identity, startup.IdentityMatch);
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                token.ThrowIfCancellationRequested();
                if (!MtkSelectionStillCurrent(device, family, startup.StorageKind) ||
                    !string.Equals(_mtkLoaderPath, startup.Profile.FilePath, StringComparison.Ordinal))
                {
                    throw new OperationCanceledException(token);
                }

                var label = Field<TextBlock>("MtkMatchText");
                if (MtkMatchedEntry(selection) is not { } index)
                {
                    label.Text = _localizer.GetString("Flash_MtkNoMatch");
                    throw new InvalidOperationException(label.Text);
                }

                label.Text = string.Format(CultureInfo.InvariantCulture, _localizer.GetString("Flash_MtkLoaderEntry"),
                    index, identity.HardwareCode.ToString("X4"), identity.HardwareSubCode.ToString("X4"),
                    $"{identity.HardwareVersion}.{identity.SoftwareVersion}");
                return await operation(session).ConfigureAwait(true);
            });
        }, token);
    }
}