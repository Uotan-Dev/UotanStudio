using Avalonia.Controls;
using Avalonia.Threading;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Services.Devices;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private readonly MtkProtocolSelection _mtkSelection = new();
    private bool _updatingMtkSelection;

    internal sealed class MtkProtocolSelection
    {
        private string? _key;
        private ushort? _hardwareCode;
        private bool _manual;
        private bool _resetStorage;

        internal void MarkManual() => _manual = _key is not null;

        internal (int? ProtocolIndex, bool ResetStorage) Refresh(DetectedDevice? device, bool busy)
        {
            var code = device?.MtkIdentity?.HardwareCode;
            if (_key != device?.Key || (_hardwareCode.HasValue && _hardwareCode != code))
            {
                _key = device?.Key;
                _manual = false;
                _resetStorage = true;
            }

            _hardwareCode = code;
            if (busy)
            {
                return (null, false);
            }

            var reset = _resetStorage;
            _resetStorage = false;
            if (_manual)
            {
                return (null, reset);
            }

            var hint = code is { } hardwareCode ? MtkChipCatalog.Lookup(hardwareCode).ExpectedProtocol : null;
            return (hint switch
            {
                MtkDaProtocolHint.Legacy => 1,
                MtkDaProtocolHint.Xml => 2,
                MtkDaProtocolHint.LegacyIoT when code is { } id && MtkChipCatalog.SupportsLegacyIoT(id) => 3,
                _ => 0
            }, reset);
        }
    }

    private void InitializeMtkControls()
    {
        var protocol = Field<ComboBox>("MtkProtocolBox");
        protocol.ItemsSource = _mtkProtocolOptions.Options;
        protocol.SelectedIndex = 0;
        var storage = Field<ComboBox>("MtkStorageKindBox");
        storage.ItemsSource = new[] { "eMMC", "UFS" };
        storage.SelectedIndex = -1;
        storage.SelectionChanged += (_, _) =>
        {
            if (!_updatingMtkSelection)
            {
                UpdateEdlButton();
            }
        };
        protocol.SelectionChanged += (_, _) =>
        {
            if (_updatingMtkSelection || protocol.SelectedIndex < 0)
            {
                return;
            }

            _mtkSelection.MarkManual();
            ApplyMtkSelection(protocol, storage, protocol.SelectedIndex, resetStorage: false);
            UpdateEdlButton();
        };
        var completion = Field<ComboBox>("MtkLegacyCompletionBox");
        completion.ItemsSource = _mtkLegacyCompletionOptions.Options;
        completion.SelectedIndex = 0;
        ClearMtkMatch();
        UpdateMtkControls(false, false, string.Empty);
    }

    private void ApplyMtkSelection(ComboBox protocol, ComboBox storage, int index, bool resetStorage)
    {
        _updatingMtkSelection = true;
        try
        {
            ClearMtkMatch();
            protocol.SelectedIndex = index;
            var previous = resetStorage ? null : storage.SelectedItem as string;
            storage.ItemsSource = SelectedMtkProtocol switch
            {
                MtkDaProtocol.LegacyIoT => new[] { "NOR" },
                MtkDaProtocol.Legacy => new[] { "eMMC" },
                _ => new[] { "eMMC", "UFS" }
            };
            storage.SelectedIndex = MtkStorageIndex(SelectedMtkProtocol, previous);
        }
        finally
        {
            _updatingMtkSelection = false;
        }
    }

    internal static int MtkStorageIndex(MtkDaProtocol family, string? previous) => (family, previous) switch
    {
        (MtkDaProtocol.LegacyIoT, _) => 0,
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml or MtkDaProtocol.Legacy, "eMMC") => 0,
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml, "UFS") => 1,
        _ => -1
    };

    internal static MtkXFlashStorageKind? MtkStorageForSelection(MtkDaProtocol family, int index) => (family, index) switch
    {
        (MtkDaProtocol.LegacyIoT, 0) => MtkXFlashStorageKind.Nor,
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml or MtkDaProtocol.Legacy, 0) => MtkXFlashStorageKind.Emmc,
        (MtkDaProtocol.XFlash or MtkDaProtocol.Xml, 1) => MtkXFlashStorageKind.Ufs,
        _ => null
    };

    internal static string? MtkIoTSelectionFailure(DetectedDevice? device, MtkXFlashStorageKind? storage,
        bool hasLoader, string? scatterStorage = null) =>
        ValidateMtkSelection(device, storage, hasLoader, scatterStorage, iot: true);

    internal static string? MtkSelectionFailure(DetectedDevice? device, MtkXFlashStorageKind? storage,
        bool hasLoader, string? scatterStorage = null) =>
        ValidateMtkSelection(device, storage, hasLoader, scatterStorage, iot: false);

    private static string? ValidateMtkSelection(DetectedDevice? device, MtkXFlashStorageKind? storage,
        bool hasLoader, string? scatterStorage, bool iot)
    {
        if (device is not { Protocol: DeviceProtocolKind.Mtk, Transport: DeviceTransportKind.Usb })
        {
            return "Flash_MtkUsbDeviceRequired";
        }

        var code = device.MtkIdentity?.HardwareCode;
        if (iot ? code is null || !MtkChipCatalog.SupportsLegacyIoT(code.Value)
            : code is { } hardwareCode && IsMtkIoTChip(hardwareCode))
        {
            return "Flash_MtkIoTUnsupported";
        }

        if (device.State is not (MtkStageBootRom or MtkStagePreloader) && !(iot && device.State == string.Empty))
        {
            return "Flash_MtkCommandUnavailable";
        }

        if (!hasLoader)
        {
            return "Flash_MtkDaRequired";
        }

        var name = (iot, storage) switch
        {
            (true, MtkXFlashStorageKind.Nor) => "NOR",
            (false, MtkXFlashStorageKind.Emmc) => "EMMC",
            (false, MtkXFlashStorageKind.Ufs) => "UFS",
            _ => null
        };
        if (name is null)
        {
            return "Flash_MtkSelectStorage";
        }

        if (scatterStorage is not null)
        {
            var label = scatterStorage.Trim();
            if (!label.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                !label.Equals("HW_STORAGE_" + name, StringComparison.OrdinalIgnoreCase))
            {
                return "Flash_MtkStorageMismatch";
            }
        }

        return null;
    }

    private static bool IsMtkIoTChip(ushort code) =>
        MtkChipCatalog.Lookup(code).ExpectedProtocol == MtkDaProtocolHint.LegacyIoT;

    private bool MtkSelectionStillCurrent(DetectedDevice device, MtkDaProtocol family, MtkXFlashStorageKind kind) =>
        ReferenceEquals(SelectedDevice, device) && SelectedMtkProtocol == family &&
        MtkStorageForSelection(family, Field<ComboBox>("MtkStorageKindBox").SelectedIndex) == kind &&
        _mtkResourceError is null && ValidateMtkSelection(device, kind, File.Exists(_mtkLoaderPath), null,
            family == MtkDaProtocol.LegacyIoT) is null;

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

    internal static (bool Write, bool Read, bool Erase) MtkPartitionActions(MtkDaProtocol family,
        bool hasImage, bool hasPartition) => family == MtkDaProtocol.LegacyIoT
            ? (hasImage, hasPartition, false)
            : (hasImage, hasImage, hasPartition);

    private void UpdateMtkControls(bool isMtk, bool isMtkUsb, string stage)
    {
        if (_surface is null)
        {
            return;
        }

        var device = isMtk ? SelectedDevice : null;
        var protocol = Field<ComboBox>("MtkProtocolBox");
        var storage = Field<ComboBox>("MtkStorageKindBox");
        var (suggested, reset) = _mtkSelection.Refresh(device, _busy);
        var index = suggested ?? protocol.SelectedIndex;
        if (reset || index != protocol.SelectedIndex)
        {
            ApplyMtkSelection(protocol, storage, index, reset);
        }

        Field<TextBlock>("MtkDetectedStageText").Text = stage is MtkStageLogging or "adb"
            ? stage
            : _localizer.GetString(MtkStageLabelKey(stage));
        var family = SelectedMtkProtocol;
        var iot = family == MtkDaProtocol.LegacyIoT;
        var selected = MtkStorageForSelection(family, storage.SelectedIndex);
        var unavailable = ValidateMtkSelection(device, selected, File.Exists(_mtkLoaderPath), null, iot);
        var matchError = RefreshMtkMatch(device?.MtkIdentity, family);
        unavailable ??= matchError;
        var canQuery = !_busy && isMtkUsb && unavailable is null;
        if (isMtk)
        {
            var ready = canQuery && _mtkResolution is { } scatter && PackagePath == _loadedPath &&
                ValidateMtkSelection(device, selected, true, scatter.StorageLabel, iot) is null;
            var actions = MtkPartitionActions(family,
                ready && Partitions.Any(row => row.IsSelected && IsWritableEntry(row) && _mtkRows.ContainsKey(row)),
                ready && Partitions.Any(row => row.IsSelected && IsWritableEntry(row) && _mtkPartitions.ContainsKey(row)));
            SetControlEnabled("FlashSelectedButton", actions.Write);
            SetControlEnabled("ReadbackSelectedButton", actions.Read);
            SetControlEnabled("EraseSelectedButton", actions.Erase);
        }

        var supportsInfo = family is MtkDaProtocol.XFlash or MtkDaProtocol.LegacyIoT;
        var unsupported = unavailable == "Flash_MtkIoTUnsupported";
        var infoHint = isMtk && !supportsInfo && !unsupported ? "Flash_MtkInfoXFlashOnly"
            : isMtk && unavailable is not null ? unavailable : "Flash_ReadInfo";
        ToolTip.SetTip(protocol, unsupported ? _localizer.GetString("Flash_MtkIoTUnsupported") : null);
        ToolTip.SetTip(Field<Button>("ReadInfoButton"), _localizer.GetString(infoHint));

        SetControlEnabled("ReadInfoButton", !isMtk || (canQuery && supportsInfo));
        SetControlEnabled("MtkLegacyParamsGroup", family == MtkDaProtocol.Legacy);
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
        return App.DeviceMonitor.RunMtkAsync(device, async session =>
        {
            token.ThrowIfCancellationRequested();
            var identity = session.DeviceInfo ?? throw new InvalidOperationException("MTK identity is unavailable.");
            var iot = family == MtkDaProtocol.LegacyIoT;
            if (iot ? device.MtkIdentity is not { } expected || expected.HardwareCode != identity.HardwareCode
                || expected.HardwareSubCode != identity.HardwareSubCode || expected.HardwareVersion != identity.HardwareVersion
                || expected.SoftwareVersion != identity.SoftwareVersion : IsMtkIoTChip(identity.HardwareCode))
            {
                throw new OperationCanceledException(token);
            }

            var entry = FindMtkEntry(startup.Profile, identity, family, startup.IdentityMatch);
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                token.ThrowIfCancellationRequested();
                if (!MtkSelectionStillCurrent(device, family, startup.StorageKind) ||
                    !string.Equals(_mtkLoaderPath, startup.Profile.FilePath, StringComparison.Ordinal))
                {
                    throw new OperationCanceledException(token);
                }

                var label = Field<TextBlock>("MtkMatchText");
                if (entry is not { } index)
                {
                    label.Text = _localizer.GetString("Flash_MtkNoMatch");
                    throw new InvalidOperationException(label.Text);
                }

                label.Text = FormatMtkMatch(index, identity);
                return await operation(session).ConfigureAwait(true);
            });
        }, token);
    }
}