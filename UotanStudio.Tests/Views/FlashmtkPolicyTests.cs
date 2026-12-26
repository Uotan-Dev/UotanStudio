using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Services.Devices;
using UotanStudio.Services.Flash;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashmtkPolicyTests
{
    [Theory]
    [InlineData(MtkDaProtocol.XFlash, 0, MtkXFlashStorageKind.Emmc, 8u)]
    [InlineData(MtkDaProtocol.XFlash, 1, MtkXFlashStorageKind.Ufs, 3u)]
    [InlineData(MtkDaProtocol.Legacy, 0, MtkXFlashStorageKind.Emmc, 8u)]
    [InlineData(MtkDaProtocol.Xml, 0, MtkXFlashStorageKind.Emmc, 8u)]
    [InlineData(MtkDaProtocol.Xml, 1, MtkXFlashStorageKind.Ufs, 3u)]
    public void MtkStorageForSelection_SupportedFamily_UsesExplicitUserRegion(MtkDaProtocol family, int index,
        MtkXFlashStorageKind expected, uint region)
    {
        var kind = FlashViewModel.MtkStorageForSelection(family, index);

        var selected = Assert.IsType<MtkXFlashStorageKind>(kind);
        Assert.Equal(expected, selected);
        Assert.Equal(region, MtkScatterPackage.GetPhysicalPartition(selected));
        Assert.Equal(family != MtkDaProtocol.Xml, FlashViewModel.FamilyUsesEmiParameters(family));
    }

    [Theory]
    [InlineData(MtkDaProtocol.XFlash, -1)]
    [InlineData(MtkDaProtocol.XFlash, 2)]
    [InlineData(MtkDaProtocol.Xml, 3)]
    [InlineData(MtkDaProtocol.Xml, 4)]
    [InlineData(MtkDaProtocol.Legacy, 1)]
    [InlineData(MtkDaProtocol.Legacy, 4)]
    public void MtkStorageForSelection_UnknownAutoOrUnsupported_DoesNotFallBackToEmmc(MtkDaProtocol family, int index)
    {
        var kind = FlashViewModel.MtkStorageForSelection(family, index);

        Assert.Null(kind);
        Assert.Equal("Flash_MtkSelectStorage", FlashViewModel.MtkSelectionFailure(Device("brom"), kind, true));
    }

    [Theory]
    [InlineData("brom", "Flash_MtkStageBootRom", null)]
    [InlineData("preloader", "Flash_MtkStagePreloader", null)]
    [InlineData("da", "Flash_MtkStageDa", "Flash_MtkCommandUnavailable")]
    [InlineData("", "Device_ProtocolUnknown", "Flash_MtkCommandUnavailable")]
    public void MtkSelectionFailure_DetectedStage_OnlyAllowsBootHandshakeEndpoints(string stage, string label, string? error)
    {
        var device = Device(stage);

        Assert.Equal(label, FlashViewModel.MtkStageLabelKey(device.State));
        Assert.Equal(error, FlashViewModel.MtkSelectionFailure(device, MtkXFlashStorageKind.Ufs, true));
    }

    [Fact]
    public void MtkSelectionFailure_DisconnectedLoggingOrMissingLoader_BlocksStartup()
    {
        const MtkXFlashStorageKind storage = MtkXFlashStorageKind.Emmc;

        Assert.Equal("Flash_MtkUsbDeviceRequired", FlashViewModel.MtkSelectionFailure(null, storage, true));
        Assert.Equal("Flash_MtkUsbDeviceRequired",
            FlashViewModel.MtkSelectionFailure(Device("brom", DeviceTransportKind.Tcp), storage, true));
        Assert.Equal("Flash_MtkCommandUnavailable", FlashViewModel.MtkSelectionFailure(Device("logging"), storage, true));
        Assert.Equal("Flash_MtkDaRequired", FlashViewModel.MtkSelectionFailure(Device("brom"), storage, false));
    }

    [Theory]
    [InlineData(MtkXFlashStorageKind.Emmc, "EMMC", null)]
    [InlineData(MtkXFlashStorageKind.Ufs, "hw_storage_ufs", null)]
    [InlineData(MtkXFlashStorageKind.Emmc, "UFS", "Flash_MtkStorageMismatch")]
    [InlineData(MtkXFlashStorageKind.Ufs, "HW_STORAGE_EMMC", "Flash_MtkStorageMismatch")]
    [InlineData(MtkXFlashStorageKind.Emmc, "NAND", "Flash_MtkStorageMismatch")]
    public void MtkSelectionFailure_ScatterStorage_RejectsMismatchedOrUnknownLabels(MtkXFlashStorageKind storage,
        string label, string? error)
    {
        Assert.Equal(error, FlashViewModel.MtkSelectionFailure(Device("brom"), storage, true, label));
    }

    [Fact]
    public void MtkMatchedEntry_NonFirstEntry_RequiresUniqueMatchAndBothRegions()
    {
        var selection = new MtkProfileSelection
        {
            Decision = MtkProfileDecision.SingleMatch,
            EntryIndex = 29,
            StageOneRegionIndex = 1,
            StageTwoRegionIndex = 2,
            Reasons = ["Matched"],
            Sha256Hex = new string('0', 64)
        };

        Assert.Equal(29, FlashViewModel.MtkMatchedEntry(selection));
        Assert.Null(FlashViewModel.MtkMatchedEntry(selection with { Decision = MtkProfileDecision.Ambiguous }));
        Assert.Null(FlashViewModel.MtkMatchedEntry(selection with { StageTwoRegionIndex = null }));
        Assert.Null(FlashViewModel.MtkMatchedEntry(selection with { StageOneRegionIndex = null }));
        Assert.Null(FlashViewModel.MtkMatchedEntry(selection with { EntryIndex = null }));
    }

    private static DetectedDevice Device(string stage, DeviceTransportKind transport = DeviceTransportKind.Usb) => new()
    {
        Key = "mtk-offline",
        Serial = "test",
        Protocol = DeviceProtocolKind.Mtk,
        Transport = transport,
        State = stage
    };
}