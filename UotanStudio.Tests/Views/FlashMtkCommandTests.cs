using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Services;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.Protocols;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

[Collection("Composite device cards")]
public sealed class FlashMtkCommandTests
{
    [Theory]
    [InlineData(" da ", "DA")]
    [InlineData("Emi", "EMI")]
    [InlineData("sla", "SLA")]
    [InlineData("AUTH", "AUTH")]
    public void MtkResourceCommand_ResourceRowsAreNotImages(string input, string command)
    {
        var row = new FlashPartitionEntry { Command = input };
        Assert.Equal(command, FlashViewModel.MtkResourceCommand(input));
        Assert.True(FlashPartitionEntry.CommandTakesFile(input));
        Assert.False(FlashPartitionEntry.TakesSelectAll(row));
        Assert.False(FlashViewModel.IsWritableEntry(row));
        Assert.Equal(FlashTarget.MediaTek, FlashViewModel.ResolveFlashTarget([row]));
        Assert.Equal(FlashTarget.Conflict, FlashViewModel.ResolveFlashTarget([row, new() { Command = "FES1" }]));
    }

    [Fact]
    public void MtkResourceRows_ScatterKeepsExistingDaAndAddsMissingResources()
    {
        var da = new FlashPartitionEntry { Command = "DA", FilePath = "selected.bin" };
        var rows = FlashViewModel.MtkResourceRows([da]).ToArray();
        Assert.Equal(["DA", "EMI", "SLA", "AUTH"], rows.Select(row => row.Command));
        Assert.Same(da, rows[0]);
        Assert.All(rows, row => Assert.True(row.AcceptsFile));
    }

    [Fact]
    public async Task FindMtkEntry_MapsHardwareAndReevaluatesSubcodeVersionsAndDuplicates()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var profile = await MtkLoaderProfile.FromFileAsync(temp.WriteBytes("da.bin", MtkIoTLoaderTests.Container(0x6765)), token);
        var identity = new MtkDeviceInfo(0x0766, 1, 2, 3, 0);
        Assert.Single(MtkScatterPackage.ListUsableLoaderEntries(profile, token));
        Assert.Equal(0, FlashViewModel.FindMtkEntry(profile, identity, MtkDaProtocol.XFlash));
        Assert.Null(FlashViewModel.FindMtkEntry(profile, identity with { HardwareCode = 0x6582 }, MtkDaProtocol.Legacy));
        Assert.Null(FlashViewModel.FindMtkEntry(profile, identity with { HardwareSubCode = 2 }, MtkDaProtocol.XFlash));
        Assert.Null(FlashViewModel.FindMtkEntry(profile, identity with { SoftwareVersion = 4 }, MtkDaProtocol.XFlash));
        var duplicate = await MtkLoaderProfile.FromFileAsync(temp.WriteBytes("dup.bin", MtkIoTLoaderTests.Container(0x6765, 2)), token);
        Assert.Null(FlashViewModel.FindMtkEntry(duplicate, identity, MtkDaProtocol.XFlash));
        var iot = await MtkLoaderProfile.FromFileAsync(temp.WriteBytes("iot.bin", MtkIoTLoaderTests.Container(0x6261)), token);
        Assert.Equal(0, FlashViewModel.FindMtkEntry(iot, identity with { HardwareCode = 0x6261 }, MtkDaProtocol.LegacyIoT));
        Assert.Null(FlashViewModel.FindMtkEntry(iot, identity, MtkDaProtocol.LegacyIoT));
    }

    [Fact]
    public async Task ResourceRows_ReplacementDuplicateAndRemoval_InvalidateOldResults()
    {
        using var temp = new TempDirectory();
        var valid = temp.WriteBytes("da.bin", MtkIoTLoaderTests.Container(0x6261));
        var invalid = temp.WriteBytes("invalid.bin", [1, 2, 3]);
        var vm = new FlashViewModel();
        var da = new FlashPartitionEntry { Command = "DA", FilePath = valid };
        vm.Partitions.Add(da);
        var previous = vm.SpecialFileRowCheck;
        da.FilePath = invalid;
        await Task.WhenAll(previous, vm.SpecialFileRowCheck);
        Assert.Equal(Text("Flash_LoaderInvalidStatus"), da.StatusText);
        da.FilePath = valid;
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_LoaderValid"), da.StatusText);
        var identity = new MtkDeviceInfo(0x6261, 1, 2, 3, 0);
        Assert.Null(vm.RefreshMtkMatch(identity, MtkDaProtocol.LegacyIoT));
        Assert.Contains("6261:0001", da.StatusText);
        Assert.Equal("Flash_MtkNoMatch", vm.RefreshMtkMatch(identity with { HardwareCode = 0x6582 }, MtkDaProtocol.Legacy));
        Assert.Equal(Text("Flash_MtkNoMatch"), da.StatusText);
        Assert.Null(vm.RefreshMtkMatch(null, MtkDaProtocol.XFlash));
        Assert.Equal(Text("Flash_LoaderValid"), da.StatusText);
        var other = new FlashPartitionEntry { Command = "da", FilePath = valid };
        vm.Partitions.Add(other);
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkDuplicateResource"), da.StatusText);
        Assert.Equal(da.StatusText, other.StatusText);
        vm.Partitions.Remove(other);
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_LoaderValid"), da.StatusText);
        da.Command = "SLA";
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkResourceInvalid"), da.StatusText);
        da.FilePath = temp.Path;
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkResourceReady"), da.StatusText);
        da.Command = "AUTH";
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkResourceInvalid"), da.StatusText);
        da.FilePath = invalid;
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkResourceReady"), da.StatusText);
        da.Command = "EMI";
        await vm.SpecialFileRowCheck;
        Assert.Equal(Text("Flash_MtkResourceInvalid"), da.StatusText);
        da.Command = "flash";
        Assert.Empty(da.FilePath);
        Assert.Empty(da.FileName);
        Assert.Null(vm.RefreshMtkMatch(identity, MtkDaProtocol.LegacyIoT));
    }

    private static string Text(string key) => LanguageService.Instance.GetString(key);
}