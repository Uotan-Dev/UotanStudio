using System.Xml.Linq;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.Architecture;
using UotanStudio.ViewModels.Flash;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class FlashSharedActionTests
{
    [Fact]
    public void ReadbackManifest_Generalized_UsesEachLunBoundary()
    {
        var first = new EdlReadbackManifestEntry
        {
            PartitionName = "tail",
            StartSector = 96,
            SectorCount = 4,
            PhysicalPartitionNumber = 0,
            NumDiskSectors = 100,
            FileName = "tail.img"
        };
        var second = first with { PhysicalPartitionNumber = 1, NumDiskSectors = 200 };
        var xml = EdlReadbackManifestWriter.Generate([first, second], 4096, numDiskSectors: 0, generalized: true);
        var entries = XDocument.Parse(xml).Descendants("program").ToArray();
        Assert.Equal("NUM_DISK_SECTORS-4.", entries.Single(e => (int?)e.Attribute("physical_partition_number") == 0).Attribute("start_sector")?.Value);
        Assert.Equal("96", entries.Single(e => (int?)e.Attribute("physical_partition_number") == 1).Attribute("start_sector")?.Value);
    }

    private static FlashGateContext Edl => new(FlashDeviceMode.Edl, FlashDeviceKind.Unknown, RockchipStage.Unknown, false, false);

    [Fact]
    public void RebootAfterFlash_SharedSwitch_SelectsRebootOrPowerOffForAllThreeProtocols()
    {
        var model = new FlashViewModel();
        Assert.False(model.RebootAfterFlash);
        Assert.Equal(AmlogicRebootMode.PowerOff, model.AmlogicCompletion);
        Assert.Equal(UnisocCompletionMode.PowerOff, model.UnisocCompletion);
        Assert.Equal(SunxiToolMode.PowerOff, model.SunxiCompletion);

        model.RebootAfterFlash = true;
        Assert.Equal(AmlogicRebootMode.Reboot, model.AmlogicCompletion);
        Assert.Equal(UnisocCompletionMode.Reboot, model.UnisocCompletion);
        Assert.Equal(SunxiToolMode.Reboot, model.SunxiCompletion);

        model.RebootAfterFlash = false;
        Assert.Equal(AmlogicRebootMode.PowerOff, model.AmlogicCompletion);
        Assert.Equal(UnisocCompletionMode.PowerOff, model.UnisocCompletion);
        Assert.Equal(SunxiToolMode.PowerOff, model.SunxiCompletion);
    }

    [Fact]
    public void FlashPage_SharesRebootControlAndKeepsProtocolActions()
    {
        var doc = XDocument.Load(Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));
        var elements = doc.Descendants().ToArray();
        var named = elements.Where(x => x.Attribute("Name") is not null).ToDictionary(x => x.Attribute("Name")!.Value);
        Assert.DoesNotContain(elements, x => (string?)x.Attribute("Click") == "OnOperationMenuClick");
        foreach (var name in new[] { "RebootAfterBox", "SpacemiTVerifyBox", "EdlDigestPartitionBox",
            "AmlogicVerifyBox", "AmlogicEraseBox", "SunxiFlashModeBox", "UnisocFlashModeBox" })
        {
            Assert.True(named.ContainsKey(name), name);
        }

        foreach (var (pane, button, handler) in new[]
        {
            ("EdlPane", "EdlReadLunButton", "OnEdlReadLunClick"),
            ("EdlPane", "EdlPartitionDigestButton", "OnEdlPartitionDigestClick"),
            ("RkPane", "RkLbaWriteButton", "OnRkLbaWriteClick"),
            ("RkPane", "RkEraseSectorsButton", "OnRkEraseSectorsClick"),
            ("ActionPane", "LoadBootButton", "OnLoadBootClick")
        })
        {
            Assert.Contains(named[pane], named[button].Ancestors());
            Assert.Equal(handler, named[button].Attribute("Click")?.Value);
        }
        foreach (var name in new[] { "RkUserSectorMapButton", "RkEraseFlashButton", "RkEraseSystemButton",
            "RkLowerFormatButton", "RkEraseUserDataButton", "RkLbaGroup" })
        {
            Assert.Equal("{Binding FlashExpertMode}", named[name].Attribute("IsVisible")?.Value);
        }
        Assert.Null(named["RkEnterMaskromButton"].Attribute("IsVisible"));
        Assert.Same(named["RkUserSectorMapButton"], named["RkEnterMaskromButton"].ElementsAfterSelf().First());
        foreach (var name in new[] { "RkForceAddressBox", "RkLbaAddressBox", "RkLbaCountBox",
            "RkLbaReadButton", "RkLbaWriteButton", "RkEraseSectorsButton" })
        {
            Assert.Contains(named["RkLbaGroup"], named[name].Ancestors());
        }
        Assert.DoesNotContain(named["RkLbaGroup"], named["RkExportConfigButton"].Ancestors());
        Assert.Same(named["EdlLunBox"].Parent, named["EdlReadLunButton"].Parent);
        Assert.Equal("0", named["EdlLunBox"].Attribute("Grid.Column")?.Value);
        Assert.Equal("1", named["EdlReadLunButton"].Attribute("Grid.Column")?.Value);
        Assert.Equal("OnEdlProgrammerPickChanged", named["EdlProgrammerPickBox"].Attribute("SelectionChanged")?.Value);
        Assert.False(named.ContainsKey("EdlGenerateXmlBox"));
        Assert.Equal("{Binding GenerateFlashPlan, Mode=TwoWay}", named["GenerateFlashPlanBox"].Attribute("IsChecked")?.Value);
        Assert.False(named.ContainsKey("EdlGeneralizedXmlBox"));
        foreach (var name in new[] { "EdlProgrammerPathBox", "EdlChooseProgrammerButton", "EdlClearSignatureButton",
            "EdlResetButton", "EdlRebootTargetBox", "EdlRebootTargetButton", "EdlBootImageBox", "EdlBootImageButton" })
        {
            Assert.False(named.ContainsKey(name), name);
        }

        foreach (var name in new[] { "EdlQudRecoveryBox", "EdlPendingCompletionBox", "EdlSkipResponseBox" })
        {
            Assert.Equal("{Binding FlashExpertMode}", named[name].Attribute("IsVisible")?.Value);
        }

        Assert.Equal("{Binding FlashExpertMode}", named["MtkLegacyParamsGroup"].Attribute("IsVisible")?.Value);
        foreach (var name in new[] { "MtkLegacyCompletionBox", "MtkLegacyAgentPacketBox", "MtkLegacyStoragePacketBox", "MtkLegacyForceChargeBox" })
        {
            Assert.Contains(named["MtkLegacyParamsGroup"], named[name].Ancestors());
        }
        Assert.DoesNotContain(named["MtkPane"].Descendants(), x => ((string?)x.Attribute("Name"))?.StartsWith("ChooseMtk", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(named["SunxiPane"].Descendants(), x => x.Name.LocalName is "Button" or "TextBox");
        Assert.Equal("{Binding RebootAfterFlash, Mode=TwoWay}", named["RebootAfterBox"].Attribute("IsChecked")?.Value);
        foreach (var obsolete in new[] { "AmlogicRebootBox", "SunxiPostActionBox", "UnisocPostActionBox" })
        {
            Assert.False(named.ContainsKey(obsolete), obsolete);
        }
        foreach (var pane in new[] { "SunxiPane", "UnisocPane" })
        {
            Assert.Single(named[pane].Descendants(), x => x.Name.LocalName == "ComboBox");
        }
    }

    [Fact]
    public void RockchipStorage_MaskromCannotWriteStorage()
    {
        var rk = Edl with { Mode = FlashDeviceMode.Rkdl, Stage = RockchipStage.Maskrom };
        var gate = FlashControlGate.Section("RkLbaWriteButton", FlashDeviceMode.Rkdl);
        Assert.False(gate.IsOffered(rk));
        Assert.True(gate.IsOffered(rk with { Stage = RockchipStage.Loader }));
        Assert.False(FlashControlGate.EraseSelected("erase").IsOffered(rk with { Stage = RockchipStage.Loader }));
    }

    [Fact]
    public void SunxiBoot_RequiresFelAndReadbackRequiresFes()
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
    public void SunxiBootFiles_CommandRowsResolveByRoleAndRejectMissingOrDuplicateInputs()
    {
        var first = Path.GetTempFileName();
        var second = Path.GetTempFileName();
        try
        {
            var fes = new FlashPartitionEntry { Command = "FSE1", FilePath = first };
            var uboot = new FlashPartitionEntry { Command = "uboot", FilePath = second };
            var dtb = new FlashPartitionEntry { Command = "DTB", FilePath = first };
            var partition = new FlashPartitionEntry { Name = "uboot", Command = "flash" };
            Assert.Null(FlashViewModel.ResolveSunxiBootFiles([fes, partition]));
            Assert.Null(FlashViewModel.ResolveSunxiBootFiles([uboot]));
            Assert.Equal(new FlashViewModel.SunxiBootFiles(first, second, null, null, null),
                FlashViewModel.ResolveSunxiBootFiles([uboot, partition, fes]));
            Assert.Null(FlashViewModel.ResolveSunxiBootFiles([fes, uboot, new() { Command = "FES1", FilePath = second }]));
            Assert.False(FlashViewModel.IsWritableEntry(fes));
            Assert.True(FlashViewModel.IsWritableEntry(partition));
            fes.Command = "fes1";
            Assert.Equal(new FlashViewModel.SunxiBootFiles(first, second, first, second, first),
                FlashViewModel.ResolveSunxiBootFiles([dtb, uboot, fes, new() { Command = "SYS_CONFIG", FilePath = second },
                    new() { Command = "BOARD_CONFIG", FilePath = first }]));
            dtb.FilePath = string.Empty;
            Assert.Null(FlashViewModel.ResolveSunxiBootFiles([fes, uboot, dtb]));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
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
    public void FlashMenuTitles_UseVendorNamesOnly()
    {
        var zh = LoadResources("Common.zh-CN.resx");
        var en = LoadResources("Common.resx");
        var expectedZh = new Dictionary<string, string>
        {
            ["Flash_Edl"] = "高通",
            ["Flash_Mtk"] = "联发科",
            ["Flash_Rockchip"] = "瑞芯微",
            ["Flash_Sunxi"] = "全志",
            ["Flash_Unisoc"] = "紫光展锐",
            ["Flash_Tegra"] = "英伟达",
            ["Flash_Amlogic"] = "晶晨",
            ["Flash_Image"] = "镜像操作"
        };
        var expectedEn = new Dictionary<string, string>
        {
            ["Flash_Edl"] = "Qualcomm",
            ["Flash_Mtk"] = "MediaTek",
            ["Flash_Rockchip"] = "Rockchip",
            ["Flash_Sunxi"] = "Allwinner",
            ["Flash_Unisoc"] = "UNISOC",
            ["Flash_Tegra"] = "NVIDIA",
            ["Flash_Amlogic"] = "Amlogic",
            ["Flash_Image"] = "Image actions"
        };

        foreach (var (key, value) in expectedZh)
        {
            Assert.Equal(value, zh[key]);
        }

        foreach (var (key, value) in expectedEn)
        {
            Assert.Equal(value, en[key]);
        }

        foreach (var key in new[]
        {
            "Flash_Edl", "Flash_Mtk", "Flash_Rockchip", "Flash_Sunxi",
            "Flash_Unisoc", "Flash_Tegra", "Flash_Amlogic", "Flash_Image"
        })
        {
            Assert.DoesNotMatch("[A-Za-z]", zh[key]);
        }
    }

    [Fact]
    public void FlashPage_ProtocolHints_AreRemoved()
    {
        var doc = XDocument.Load(Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio", "Views", "Flash", "FlashView.axaml"));
        var text = doc.ToString();
        var resources = new[]
        {
            LoadResources("Common.resx"),
            LoadResources("Common.zh-CN.resx")
        };

        foreach (var key in new[] { "Flash_AmlogicHint", "Flash_TegraHint", "Flash_TegraRcmHint" })
        {
            Assert.DoesNotContain(key, text, StringComparison.Ordinal);
            foreach (var bundle in resources)
            {
                Assert.False(bundle.ContainsKey(key), key);
            }
        }

        Assert.DoesNotContain("NvidiaRcmHint", text, StringComparison.Ordinal);
    }

    private static Dictionary<string, string> LoadResources(string fileName)
    {
        var doc = XDocument.Load(Path.Combine(RepositoryLayout.LocateRoot(), "UotanStudio", "Locale", fileName));
        return doc.Root!.Elements("data").ToDictionary(
            data => (string)data.Attribute("name")!,
            data => (string)data.Element("value")!);
    }
}