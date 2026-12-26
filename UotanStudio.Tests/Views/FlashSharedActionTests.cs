using System.Xml.Linq;
using UotanStudio.Tests.Architecture;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashSharedActionTests
{
    private static FlashGateContext Edl => new(FlashDeviceMode.Edl, FlashDeviceKind.Unknown, RockchipStage.Unknown, false, false);

    [Fact]
    public void GeneralActions_AreUniqueAndDoNotIncreaseDefaultScope()
    {
        var doc = XDocument.Load(Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));
        var elements = doc.Descendants().ToArray();
        var names = elements.Attributes("Name").Select(a => a.Value).ToArray();
        Assert.Equal(names.Length, names.Distinct().Count());
        foreach (var name in new[] { "LoadBootButton", "FlashSelectedButton", "ReadbackSelectedButton",
            "EraseSelectedButton", "ReadInfoButton", "SwitchSlotButton", "FinishActionBox", "VerifyAfterBox" })
        {
            Assert.Contains(name, names);
        }

        foreach (var removed in new[] { "ChooseMtkDaButton", "MtkStageBox", "MtkAutoMatchBox", "MtkEntryIndexBox",
            "SunxiBootFesButton", "EdlResetButton", "EdlDigestPartitionBox", "EdlReadLunButton", "AmlogicVerifyBox",
            "AmlogicRebootBox", "SunxiPostActionBox", "UnisocPostActionBox", "NvidiaRebootForcedRecoveryButton" })
        {
            Assert.DoesNotContain(removed, names);
        }

        var menus = elements.Where(x => (string?)x.Attribute("Opening") == "OnOperationMenuOpening").ToArray();
        Assert.Equal(6, menus.Length);
        var items = menus.SelectMany(x => x.Elements()).ToArray();
        Assert.Equal(16, items.Length);
        Assert.All(items, item => Assert.Equal("OnOperationMenuClick", (string?)item.Attribute("Click")));
        var tags = items.Attributes("Tag").Select(a => a.Value).ToArray();
        Assert.Equal(items.Length, tags.Distinct().Count());
        var rk = Edl with { Mode = FlashDeviceMode.Rkdl, Stage = RockchipStage.Loader };
        var fastboot = Edl with { Mode = FlashDeviceMode.Fastboot, Kind = FlashDeviceKind.Fastboot };
        foreach (var action in tags)
        {
            Assert.True(new[] { Edl, rk, fastboot }.Any(c => FlashViewModel.AllowsExtra(action, c, true, true)), action);
            Assert.False(FlashViewModel.AllowsExtra(action, default, false, false));
        }
    }

    [Fact]
    public void EdlMenus_LunBackupIndependentOfSelection_DigestNeedsOneAndResetCurrentNeverMeansA()
    {
        Assert.False(FlashViewModel.AllowsExtra("EdlReadLun", Edl, false, true));
        Assert.True(FlashViewModel.AllowsExtra("EdlReadLun", Edl, true, false));
        Assert.False(FlashViewModel.AllowsExtra("EdlPartitionDigest", Edl, true, false));
        Assert.True(FlashViewModel.AllowsExtra("EdlPartitionDigest", Edl, true, true));
        Assert.False(FlashViewModel.AllowsExtra("SlotResetCurrent", Edl, true, true));
        Assert.True(FlashViewModel.AllowsExtra("SlotSetB", Edl, true, false));
        Assert.False(FlashViewModel.AllowsExtra("RkEraseFlash", Edl, true, true));
    }

    [Theory]
    [InlineData("RkEraseSectors")]
    [InlineData("RkLbaWrite")]
    [InlineData("RkLowerFormat")]
    public void RockchipMenus_MaskromCannotWriteStorage(string action)
    {
        var rk = Edl with { Mode = FlashDeviceMode.Rkdl, Stage = RockchipStage.Maskrom };
        Assert.False(FlashViewModel.AllowsExtra(action, rk, false, true));
        Assert.True(FlashViewModel.AllowsExtra(action, rk with { Stage = RockchipStage.Loader }, false, false));
        Assert.False(FlashControlGate.EraseSelected("erase").IsOffered(rk with { Stage = RockchipStage.Loader }));
    }

    [Fact]
    public void BootAndReadback_UseOppositeSunxiStages_AndTegraRebootRequiresAdb()
    {
        var fel = Edl with { Mode = FlashDeviceMode.Sunxi, Kind = FlashDeviceKind.Sunxi };
        var fes = fel with { IsSunxiFes = true };
        var boot = FlashControlGate.LoaderOnly("boot");
        Assert.True(boot.IsOffered(fel));
        Assert.False(boot.IsOffered(fes));
        Assert.False(FlashControlGate.Readback("read").IsOffered(fel));
        Assert.True(FlashControlGate.Readback("read").IsOffered(fes));
        var apx = Edl with { Mode = FlashDeviceMode.Tegra, Kind = FlashDeviceKind.Tegra };
        Assert.False(FlashControlGate.Tegra("rcm").IsOffered(apx));
        Assert.False(FlashControlGate.SharedFlash("write").IsOffered(apx));
        Assert.True(FlashControlGate.Tegra("rcm").IsOffered(Edl with { Mode = FlashDeviceMode.Shared, Kind = FlashDeviceKind.Adb }));
    }

    [Fact]
    public void BundleLabels_RejectEmptyOrIndistinguishableSelection_OnlyFullSelectionCanOmitFilter()
    {
        Assert.False(FlashViewModel.TrySelectBundleLabels([], out _));
        Assert.False(FlashViewModel.TrySelectBundleLabels([("x", false)], out _));
        Assert.False(FlashViewModel.TrySelectBundleLabels([("", true), ("y", false)], out _));
        Assert.False(FlashViewModel.TrySelectBundleLabels([("BOOT", true), ("boot", false)], out _));
        Assert.True(FlashViewModel.TrySelectBundleLabels([("x", true), ("y", false)], out var labels));
        Assert.Equal(new[] { "x" }, labels);
        Assert.True(FlashViewModel.TrySelectBundleLabels([("x", true), ("y", true)], out var full));
        Assert.Null(full);
    }

    [Fact]
    public void UnisocRepartition_RequiresAllImages_NotLoaderRowsOrEraseOnlyRows()
    {
        var loader = new FlashPartitionEntry { IsSelected = true, IsScriptStep = true };
        var erase = new FlashPartitionEntry { IsDestructiveErase = true };
        var image = new FlashPartitionEntry { Name = "boot" };
        Assert.False(FlashViewModel.CanRepartition([loader, erase]));
        Assert.False(FlashViewModel.CanRepartition([loader, erase, image]));
        image.IsSelected = true;
        Assert.True(FlashViewModel.CanRepartition([loader, erase, image]));
        Assert.False(FlashViewModel.CanRepartition([image, new FlashPartitionEntry { Name = "system" }]));
    }

    [Fact]
    public void Completion_PowerOffOnlyOfferedOnSupportedProtocols()
    {
        Assert.True(FlashViewModel.HasPowerChoice(FlashDeviceMode.Unisoc));
        Assert.True(FlashViewModel.HasPowerChoice(FlashDeviceMode.Amlogic));
        Assert.True(FlashViewModel.HasPowerChoice(FlashDeviceMode.Sunxi));
        Assert.False(FlashViewModel.HasPowerChoice(FlashDeviceMode.Fastboot));
        Assert.False(FlashViewModel.HasPowerChoice(FlashDeviceMode.Edl));
    }
}