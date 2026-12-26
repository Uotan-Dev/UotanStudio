using Avalonia.Automation;
using Avalonia.Controls;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;

namespace UotanStudio.ViewModels.Flash;

public sealed partial class FlashViewModel
{
    private readonly LocalizedOptionSet _normalFinish = new("Flash_StayConnected", "Flash_RebootAfter");
    private readonly LocalizedOptionSet _powerFinish = new("Flash_FinishReboot", "Flash_FinishOff");
    private readonly Dictionary<FlashDeviceMode, (int Finish, bool Verify)> _lastOptions = [];
    private FlashDeviceMode? _optionsMode;

    internal string? OperationDeviceKey => SelectedDevice?.Key;

    private bool CanBootSunxi => SelectedDevice is { Protocol: DeviceProtocolKind.Sunxi } device &&
        _sunxiStatusCache is { } cached && cached.Key == device.Key && !cached.Status.IsFes && HasSunxiServiceImages;

    private void UpdateSunxiLoaderIntent()
    {
        if (DeviceMode == FlashDeviceMode.Sunxi)
        {
            SetControlEnabled("LoadBootButton", CanBootSunxi);
        }
    }

    internal static bool HasPowerChoice(FlashDeviceMode mode) =>
        mode is FlashDeviceMode.Sunxi or FlashDeviceMode.Amlogic or FlashDeviceMode.Unisoc;

    private bool RebootRequested => Field<ComboBox>("FinishActionBox").SelectedIndex ==
        (HasPowerChoice(DeviceMode) ? 0 : 1);

    internal static bool AllowsExtra(string action, FlashGateContext context, bool firehose, bool onePartition) =>
        action switch
        {
            "SlotSetA" or "SlotSetB" => (context.Mode == FlashDeviceMode.Edl && firehose) ||
                (context.Mode == FlashDeviceMode.Fastboot && !context.IsSpacemiTFastboot),
            "SlotResetCurrent" => context.Mode == FlashDeviceMode.Fastboot && !context.IsSpacemiTFastboot,
            "LoaderRow" => context.Mode is FlashDeviceMode.Mtk or FlashDeviceMode.Rkdl or FlashDeviceMode.Edl,
            "EdlReadLun" => context.Mode == FlashDeviceMode.Edl && firehose,
            "EdlPartitionDigest" => context.Mode == FlashDeviceMode.Edl && firehose && onePartition,
            "RkLbaWrite" or "RkGetStorage" or "RkTestDevice" or "RkUserSectorMap" or "RkLbaRead" or
            "RkEraseSectors" or "RkEraseUserData" or "RkEraseSystem" or "RkEraseFlash" or "RkLowerFormat" =>
                context.Mode == FlashDeviceMode.Rkdl && context.Stage != RockchipStage.Maskrom,
            _ => false
        };

    internal bool CanRunExtra(string action, string? deviceKey) =>
        !_busy && !_confirming && deviceKey is not null && deviceKey == OperationDeviceKey &&
        (action != "LoaderRow" || CanUseLoaderRow) &&
        AllowsExtra(action, GateContext, EdlStage == EdlProtocolState.Firehose,
            action == "EdlPartitionDigest" && SelectedDigestRow() is not null);

    private bool CanUseLoaderRow => CanLoadBoot && CurrentLoaderTarget != LoaderTarget.Any &&
        Partitions.Any(row => row.Command == LoaderCommand && File.Exists(row.FilePath));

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

    private FlashPartitionEntry? SelectedDigestRow()
    {
        FlashPartitionEntry? selected = null;
        foreach (var row in Partitions)
        {
            if (!row.IsSelected || row.IsScriptStep || !IsWritableEntry(row))
            {
                continue;
            }

            if (selected is not null)
            {
                return null;
            }

            selected = row;
        }

        return selected;
    }

    private void InitializeSharedActions()
    {
        Field<ComboBox>("EdlStorageTypeBox").SelectionChanged += (_, _) => UpdateEdlDependencies();
        Field<ComboBox>("EdlRebootTargetBox").SelectionChanged += (_, _) => UpdateEdlDependencies();
        Field<CheckBox>("EdlWipeConfirmBox").IsCheckedChanged += (_, _) => UpdateEdlDependencies();
        Field<CheckBox>("VerifyAfterBox").IsCheckedChanged += (_, _) =>
            VerifyAfterFlash = Field<CheckBox>("VerifyAfterBox").IsChecked == true;
        UpdateSharedActions();
    }

    private void ResetSensitiveOptions()
    {
        Field<CheckBox>("EdlWipeConfirmBox").IsChecked = false;
        Field<CheckBox>("EdlWipeEntireBox").IsChecked = false;
        Field<TextBox>("EdlWipeFirstBox").Text = "0";
        Field<TextBox>("EdlBootImageBox").Text = string.Empty;
        Field<CheckBox>("RkForceAddressBox").IsChecked = false;
        Field<ComboBox>("UnisocLayoutBox").SelectedIndex = 0;
        SunxiFlashModeIndex = 2;
        UnisocFlashModeIndex = 1;
        AmlogicEraseBeforeFlash = false;
    }

    private bool SelectedEdlNand => StoragePolicyForSelection(Field<ComboBox>("EdlStorageTypeBox").SelectedIndex)
        ?.StorageType == FirehoseStorageType.Nand;

    private void UpdateEdlDependencies()
    {
        var target = Field<ComboBox>("EdlRebootTargetBox").SelectedItem as EdlRebootTargetOption;
        var needsImage = target is not null && EdlModeSwitchPlanner.Plan(target.Target).BootloaderControlImage is not null;
        SetControlEnabled("EdlBootImageBox", needsImage);
        SetControlEnabled("EdlBootImageButton", needsImage);
        SetControlEnabled("EdlPagesPerBlockBox", SelectedEdlNand);
        var allowWipe = Field<CheckBox>("EdlWipeConfirmBox").IsChecked == true;
        SetControlEnabled("EdlWipeEntireBox", allowWipe);
        if (!allowWipe)
        {
            Field<CheckBox>("EdlWipeEntireBox").IsChecked = false;
        }
    }

    private void RefreshSharedAvailability(FlashGateContext context)
    {
        UpdateSunxiLoaderIntent();
        var rk = AllowsExtra("RkLbaRead", context, false, false);
        SetControlEnabled("MoreLoaderButton", CanUseLoaderRow);
        SetControlEnabled("SwitchSlotButton", AllowsExtra("SlotSetA", context, EdlStage == EdlProtocolState.Firehose, false));
        SetControlEnabled("MoreInfoButton", rk);
        SetControlEnabled("MoreWriteButton", rk);
        SetControlEnabled("MoreEraseButton", rk);
        SetControlEnabled("MoreReadButton", rk || AllowsExtra("EdlReadLun", context, EdlStage == EdlProtocolState.Firehose, false));
    }

    private void UpdateSharedActions()
    {
        if (_surface is null)
        {
            return;
        }

        UpdateEdlDependencies();
        RefreshSharedAvailability(GateContext);
        var mode = DeviceMode;
        var finish = Field<ComboBox>("FinishActionBox");
        var verify = Field<CheckBox>("VerifyAfterBox");
        if (_optionsMode != mode)
        {
            if (_optionsMode is { } previous)
            {
                _lastOptions[previous] = (finish.SelectedIndex, verify.IsChecked == true);
            }

            _optionsMode = mode;
            var initial = _lastOptions.GetValueOrDefault(FlashDeviceMode.None);
            var defaults = (HasPowerChoice(mode) ? 0 : initial.Finish, mode == FlashDeviceMode.Amlogic || initial.Verify);
            var options = _lastOptions.GetValueOrDefault(mode, defaults);
            finish.ItemsSource = (HasPowerChoice(mode) ? _powerFinish : _normalFinish).Options;
            finish.SelectedIndex = options.Item1;
            verify.IsChecked = options.Item2;
        }

        SetControlEnabled("FinishActionBox", mode is FlashDeviceMode.None or FlashDeviceMode.Fastboot || HasPowerChoice(mode));
        var label = _localizer.GetString(mode switch
        {
            FlashDeviceMode.Mtk => "Flash_MtkDaFile",
            FlashDeviceMode.Sunxi => "Flash_SunxiBootFes",
            _ => "Flash_LoadBoot"
        });
        Field<TextBlock>("LoaderCaption").Text = label;
        var loader = Field<Button>("LoadBootButton");
        AutomationProperties.SetName(loader, label);
        ToolTip.SetTip(loader, label);
    }
}