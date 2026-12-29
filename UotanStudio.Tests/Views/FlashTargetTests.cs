using UotanStudio.Services.Devices;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashTargetTests
{
    [Fact]
    public void ResolveFlashTarget_UncheckedSpecialCommandsFollowEditsAndRemoval()
    {
        var row = new FlashPartitionEntry { Name = "uboot", Command = "flash" };
        List<FlashPartitionEntry> rows = [row];
        Assert.Equal(FlashTarget.Any, FlashViewModel.ResolveFlashTarget(rows));
        row.Command = "FSE1";
        Assert.Equal(FlashTarget.Allwinner, FlashViewModel.ResolveFlashTarget(rows));
        rows.Add(new FlashPartitionEntry { PackageTarget = FlashTarget.Qualcomm });
        Assert.Equal(FlashTarget.Conflict, FlashViewModel.ResolveFlashTarget(rows));
        rows.RemoveAt(0);
        Assert.Equal(FlashTarget.Qualcomm, FlashViewModel.ResolveFlashTarget(rows));
        rows.Clear();
        Assert.Equal(FlashTarget.Any, FlashViewModel.ResolveFlashTarget(rows));
    }

    [Fact]
    public void ResolveFlashTarget_LoaderRequiresEvidenceAndConflictingCommandsFailClosed()
    {
        var loader = new FlashPartitionEntry { Command = "loader" };
        Assert.Equal(FlashTarget.Any, FlashViewModel.ResolveFlashTarget([loader]));
        loader.LoaderVendor = FlashTarget.MediaTek;
        Assert.Equal(FlashTarget.MediaTek, FlashViewModel.ResolveFlashTarget([loader]));
        var parameter = new FlashPartitionEntry { Command = "parameter" };
        Assert.Equal(FlashTarget.Rockchip, FlashViewModel.ResolveFlashTarget([parameter]));
        Assert.Equal(FlashTarget.Conflict, FlashViewModel.ResolveFlashTarget([loader, parameter]));
        Assert.Equal(FlashTarget.Unisoc, FlashViewModel.ResolveFlashTarget([new() { Command = "FDL2" }]));
    }

    [Fact]
    public void TargetMatches_SpecialActionsRequireNativeProtocol()
    {
        Assert.True(FlashViewModel.TargetMatches(FlashTarget.Qualcomm, DeviceProtocolKind.Edl, false));
        Assert.False(FlashViewModel.TargetMatches(FlashTarget.Qualcomm, DeviceProtocolKind.Adb, false));
        Assert.False(FlashViewModel.TargetMatches(FlashTarget.MediaTek, DeviceProtocolKind.Fastboot, false));
        Assert.True(FlashViewModel.TargetMatches(FlashTarget.MediaTek, DeviceProtocolKind.Mtk, false));
        Assert.False(FlashViewModel.TargetMatches(FlashTarget.SpacemiT, DeviceProtocolKind.Fastboot, false));
        Assert.True(FlashViewModel.TargetMatches(FlashTarget.SpacemiT, DeviceProtocolKind.Fastboot, true));
        Assert.False(FlashViewModel.TargetMatches(FlashTarget.Conflict, DeviceProtocolKind.Edl, false));
    }

    [Fact]
    public void AllowsImageTransfer_OnlySelectedStandaloneImagesCanCrossProtocols()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.img");
        try
        {
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            var image = new FlashPartitionEntry { Name = "boot", FilePath = path, Command = "flash", IsSelected = true };
            var special = new FlashPartitionEntry { Command = "loader", FilePath = path };
            bool Allowed(FlashTarget target, DeviceProtocolKind protocol, bool flat = true) =>
                FlashViewModel.AllowsImageTransfer(target, protocol, flat, [image, special]);

            Assert.True(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
            Assert.True(Allowed(FlashTarget.MediaTek, DeviceProtocolKind.Fastboot));
            Assert.True(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Adb));
            Assert.False(FlashViewModel.AllowsImageTransfer(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot,
                true, [image], destructiveOptions: true));
            Assert.False(FlashViewModel.AllowsImageTransfer(FlashTarget.Qualcomm, DeviceProtocolKind.Adb,
                true, [image], destructiveOptions: true));
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Adb, false));
            Assert.False(Allowed(FlashTarget.MediaTek, DeviceProtocolKind.Adb));
            Assert.False(Allowed(FlashTarget.Conflict, DeviceProtocolKind.Fastboot));
            Assert.False(Allowed(FlashTarget.SpacemiT, DeviceProtocolKind.Fastboot));
            special.IsSelected = true;
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
            special.IsSelected = false;
            special.LoaderVendor = FlashTarget.Qualcomm;
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
            special.LoaderVendor = FlashTarget.Any;
            image.Command = "erase";
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Adb));
            image.Command = "flash";
            image.Name = "gpt_main0";
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
            image.Name = "boot";
            var mapped = new FlashPartitionEntry
            {
                Name = "boot",
                FilePath = path,
                Command = "flash",
                IsSelected = true,
                RequiresNativeTransport = true
            };
            Assert.False(FlashViewModel.AllowsImageTransfer(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot, true, [mapped]));
            File.WriteAllBytes(path, []);
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
            image.FilePath = string.Empty;
            Assert.False(Allowed(FlashTarget.Qualcomm, DeviceProtocolKind.Fastboot));
        }
        finally
        {
            File.Delete(path);
        }
    }
}