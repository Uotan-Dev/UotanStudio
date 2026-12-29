using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class MtkIoTSelectionTests
{
    [Theory]
    [InlineData(0x6261)]
    [InlineData(0x2523)]
    [InlineData(0x2625)]
    [InlineData(0x7682)]
    [InlineData(0x7686)]
    [InlineData(0x5932)]
    public void Refresh_SupportedIoTChip_SelectsIoTAndAllowsNor(int code)
    {
        var device = Device((ushort)code);
        var selection = new FlashViewModel.MtkProtocolSelection();

        var result = selection.Refresh(device, busy: false);

        Assert.Equal(3, result.ProtocolIndex);
        Assert.True(result.ResetStorage);
        Assert.Null(FlashViewModel.MtkIoTSelectionFailure(device, MtkXFlashStorageKind.Nor, true));
        Assert.Equal("Flash_MtkIoTUnsupported", FlashViewModel.MtkSelectionFailure(device, MtkXFlashStorageKind.Emmc, true));
    }

    [Theory]
    [InlineData(0x0321, 1)]
    [InlineData(0x0907, 2)]
    [InlineData(0x0279, 0)]
    [InlineData(0xFFFF, 0)]
    [InlineData(0x2601, 0)]
    public void Refresh_OtherChip_UsesOrdinaryIndexAndRefusesIoT(int code, int expected)
    {
        var device = Device((ushort)code);
        var selection = new FlashViewModel.MtkProtocolSelection();

        Assert.Equal(expected, selection.Refresh(device, false).ProtocolIndex);
        Assert.Equal("Flash_MtkIoTUnsupported", FlashViewModel.MtkIoTSelectionFailure(device, MtkXFlashStorageKind.Nor, true));
    }

    [Fact]
    public void MtkSelectionFailure_UnimplementedIoTHint_RefusesOrdinaryProtocolToo()
    {
        Assert.Equal("Flash_MtkIoTUnsupported", FlashViewModel.MtkSelectionFailure(Device(0x2601), MtkXFlashStorageKind.Ufs, true));
    }

    [Fact]
    public void Refresh_LateIdentityWhileBusy_DefersPreselectionUntilIdle()
    {
        var selection = new FlashViewModel.MtkProtocolSelection();
        var device = Device(null);
        Assert.Equal(0, selection.Refresh(device, false).ProtocolIndex);
        Assert.Equal("Flash_MtkIoTUnsupported", FlashViewModel.MtkIoTSelectionFailure(device, MtkXFlashStorageKind.Nor, true));

        device.MtkIdentity = new MtkDeviceInfo(0x6261, 0, 0, 0, 0);

        Assert.Null(selection.Refresh(device, true).ProtocolIndex);
        Assert.Equal(3, selection.Refresh(device, false).ProtocolIndex);
    }

    [Fact]
    public void Refresh_ManualChoiceSurvivesSameEndpointRescan_ButNotSwitchOrDisconnect()
    {
        var selection = new FlashViewModel.MtkProtocolSelection();
        selection.Refresh(Device(null), false);
        selection.MarkManual();

        var refreshed = selection.Refresh(Device(0x6261), false);
        Assert.Null(refreshed.ProtocolIndex);
        Assert.False(refreshed.ResetStorage);
        var switched = selection.Refresh(Device(0x0907, key: "other"), false);
        Assert.Equal(2, switched.ProtocolIndex);
        Assert.True(switched.ResetStorage);

        selection.MarkManual();
        Assert.Equal(0, selection.Refresh(null, false).ProtocolIndex);
        Assert.Equal(2, selection.Refresh(Device(0x0907, key: "other"), false).ProtocolIndex);
    }

    [Fact]
    public void Refresh_BusyDisconnectAndSameKeyReconnect_ResetsAfterOperation()
    {
        var selection = new FlashViewModel.MtkProtocolSelection();
        var device = Device(0x6261);
        selection.Refresh(device, false);
        selection.MarkManual();

        Assert.False(selection.Refresh(null, true).ResetStorage);
        Assert.Null(selection.Refresh(device, true).ProtocolIndex);
        var resumed = selection.Refresh(device, false);

        Assert.True(resumed.ResetStorage);
        Assert.Equal(3, resumed.ProtocolIndex);
    }

    [Fact]
    public void Refresh_DifferentChipOnSameKey_DiscardsManualSelection()
    {
        var selection = new FlashViewModel.MtkProtocolSelection();
        selection.Refresh(Device(0x0321), false);
        selection.MarkManual();

        var current = selection.Refresh(Device(0x6261), false);

        Assert.True(current.ResetStorage);
        Assert.Equal(3, current.ProtocolIndex);
    }

    [Fact]
    public void Refresh_IdentityLostOnSameKey_DropsPreviousStorageAndManualChoice()
    {
        var selection = new FlashViewModel.MtkProtocolSelection();
        selection.Refresh(Device(0x6261), false);
        selection.MarkManual();

        var pending = selection.Refresh(Device(null), false);

        Assert.True(pending.ResetStorage);
        Assert.Equal(0, pending.ProtocolIndex);
        Assert.Equal(2, selection.Refresh(Device(0x0907), false).ProtocolIndex);
    }

    [Fact]
    public void MtkStorageIndex_SwitchingFamilies_NeverReinterpretsNorAsEmmc()
    {
        const MtkDaProtocol iot = MtkDaProtocol.LegacyIoT;
        Assert.Equal(0, FlashViewModel.MtkStorageIndex(iot, "UFS"));
        Assert.Equal(MtkXFlashStorageKind.Nor, FlashViewModel.MtkStorageForSelection(iot, 0));
        Assert.Null(FlashViewModel.MtkStorageForSelection(iot, 1));
        Assert.Equal(-1, FlashViewModel.MtkStorageIndex(MtkDaProtocol.XFlash, "NOR"));
        Assert.Equal(-1, FlashViewModel.MtkStorageIndex(MtkDaProtocol.Legacy, "UFS"));
        Assert.Equal(1, FlashViewModel.MtkStorageIndex(MtkDaProtocol.Xml, "UFS"));
        Assert.Equal(0, FlashViewModel.MtkStorageIndex(MtkDaProtocol.Legacy, "eMMC"));
        Assert.False(FlashViewModel.FamilyUsesEmiParameters(iot));
    }

    [Theory]
    [InlineData("brom", "NOR", null)]
    [InlineData("preloader", " hw_storage_nor ", null)]
    [InlineData("", "NOR", null)]
    [InlineData("brom", "EMMC", "Flash_MtkStorageMismatch")]
    [InlineData("preloader", "UFS", "Flash_MtkStorageMismatch")]
    [InlineData("da", "NOR", "Flash_MtkCommandUnavailable")]
    [InlineData("logging", "NOR", "Flash_MtkCommandUnavailable")]
    public void MtkIoTSelectionFailure_StageAndScatter_RequiresBootEndpointAndNor(string stage, string scatter, string? error)
    {
        Assert.Equal(error, FlashViewModel.MtkIoTSelectionFailure(Device(0x6261, stage), MtkXFlashStorageKind.Nor, true, scatter));
    }

    [Fact]
    public void MtkIoTSelectionFailure_IncompleteSelection_RefusesStartup()
    {
        var device = Device(0x6261);
        const MtkXFlashStorageKind nor = MtkXFlashStorageKind.Nor;
        Assert.Equal("Flash_MtkUsbDeviceRequired", FlashViewModel.MtkIoTSelectionFailure(null, nor, true));
        Assert.Equal("Flash_MtkUsbDeviceRequired", FlashViewModel.MtkIoTSelectionFailure(
            Device(0x6261, transport: DeviceTransportKind.Tcp), nor, true));
        Assert.Equal("Flash_MtkDaRequired", FlashViewModel.MtkIoTSelectionFailure(device, nor, false));
        Assert.Equal("Flash_MtkSelectStorage", FlashViewModel.MtkIoTSelectionFailure(device, null, true));
        Assert.Equal("Flash_MtkSelectStorage", FlashViewModel.MtkIoTSelectionFailure(device, MtkXFlashStorageKind.Emmc, true));
    }

    [Fact]
    public void MtkPartitionActions_IoTPartitionWithoutImage_AllowsReadButNeverErase()
    {
        Assert.Equal((false, true, false), FlashViewModel.MtkPartitionActions(MtkDaProtocol.LegacyIoT, false, true));
        Assert.Equal((true, true, false), FlashViewModel.MtkPartitionActions(MtkDaProtocol.LegacyIoT, true, true));
        Assert.Equal((false, false, false), FlashViewModel.MtkPartitionActions(MtkDaProtocol.LegacyIoT, false, false));
        Assert.Equal((false, false, true), FlashViewModel.MtkPartitionActions(MtkDaProtocol.XFlash, false, true));
    }

    private static DetectedDevice Device(ushort? code, string stage = "brom", string key = "test",
        DeviceTransportKind transport = DeviceTransportKind.Usb) => new()
        {
            Key = key,
            Serial = "offline",
            Protocol = DeviceProtocolKind.Mtk,
            Transport = transport,
            State = stage,
            MtkIdentity = code is { } value ? new MtkDeviceInfo(value, 0, 0, 0, 0) : null
        };
}