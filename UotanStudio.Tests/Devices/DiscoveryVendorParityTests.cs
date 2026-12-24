using System.Globalization;
using UotanStudio.Comm.Knowledge.Ports;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins the vendor identity facts the shared port knowledge claims against the reference vendor implementations
/// and driver packages: every VID/PID row, its protocol and stage, and the hardware ids derived for pre-install.
/// <para>对照参考厂商实现与驱动包固定共享端口知识所声明的厂商身份事实：每个 VID/PID 行、所属协议与阶段，
/// 以及为预装推导出的硬件 ID。</para>
/// </summary>
public sealed class DiscoveryVendorParityTests
{
    private const int UnknownStage = (int)BootPortStage.Unknown;
    private const int BootRomStage = (int)BootPortStage.BootRom;
    private const int PreLoaderStage = (int)BootPortStage.PreLoader;

    [Theory]
    [InlineData(0x0E8D, 0x0003, BootRomStage, false)]
    [InlineData(0x0E8D, 0x2000, PreLoaderStage, false)]
    [InlineData(0x0E8D, 0x2001, PreLoaderStage, false)]
    [InlineData(0x0E8D, 0x201D, PreLoaderStage, false)]
    [InlineData(0x0E8D, 0x20FF, PreLoaderStage, false)]
    [InlineData(0x0E8D, 0x3000, PreLoaderStage, false)]
    [InlineData(0x0E8D, 0x6000, PreLoaderStage, false)]
    [InlineData(0x1004, 0x6000, PreLoaderStage, true)]
    [InlineData(0x22D9, 0x0006, PreLoaderStage, true)]
    [InlineData(0x0FCE, 0xF200, BootRomStage, true)]
    [InlineData(0x0FCE, 0xD1E9, BootRomStage, true)]
    [InlineData(0x0FCE, 0xD1E2, BootRomStage, true)]
    [InlineData(0x0FCE, 0xD1EC, BootRomStage, true)]
    [InlineData(0x0FCE, 0xD1DD, BootRomStage, true)]
    public void BootPortTable_MediaTekPorts_MatchMtkClientUsbIdsReference(ushort vendorId, ushort productId,
        int expectedStage, bool expectedOemRebrand)
    {
        Assert.Equal("mtk", BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal((BootPortStage)expectedStage, BootPortTable.StageOf(vendorId, productId));
        Assert.True(BootPortTable.IsPortOf(vendorId, productId, "mtk"));
        Assert.Equal(expectedOemRebrand, BootPortTable.TryFindOemRebrand(vendorId, productId, out _));
        Assert.Equal("mtk", UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
    }

    [Theory]
    [InlineData(0x05C6, 0x9008)]
    [InlineData(0x05C6, 0x9006)]
    [InlineData(0x05C6, 0x900E)]
    [InlineData(0x05C6, 0x9025)]
    [InlineData(0x0FCE, 0x9DDE)]
    [InlineData(0x0FCE, 0xADE3)]
    [InlineData(0x0FCE, 0xADE5)]
    [InlineData(0x0FCE, 0xADED)]
    [InlineData(0x1199, 0x9062)]
    [InlineData(0x1199, 0x9070)]
    [InlineData(0x1199, 0x9090)]
    [InlineData(0x0846, 0x68E0)]
    [InlineData(0x19D2, 0x0076)]
    public void BootPortTable_EdlPorts_MatchQualcommAndVendorReferences(ushort vendorId, ushort productId)
    {
        Assert.Equal("edl", BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal(BootPortStage.BootRom, BootPortTable.StageOf(vendorId, productId));
        Assert.True(BootPortTable.IsPortOf(vendorId, productId, "edl"));
        Assert.False(BootPortTable.TryFindOemRebrand(vendorId, productId, out _));
        Assert.Equal("edl", UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
    }

    [Theory]
    [InlineData(0x05C6, 0x676C)]
    [InlineData(0x05C6, 0x901D)]
    [InlineData(0x05C6, 0x9091)]
    [InlineData(0x05C6, 0x9092)]
    [InlineData(0x1199, 0x9071)]
    [InlineData(0x1199, 0x9091)]
    [InlineData(0x2C7C, 0x0125)]
    [InlineData(0x0846, 0x68E2)]
    [InlineData(0x19D2, 0x0016)]
    public void BootPortTable_DiagnosticPorts_MatchEdlClientDiagnosticList(ushort vendorId, ushort productId)
    {
        Assert.Equal("diag", BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal((BootPortStage)UnknownStage, BootPortTable.StageOf(vendorId, productId));
        Assert.True(BootPortTable.IsPortOf(vendorId, productId, "diag"));
    }

    [Theory]
    [InlineData(0x1F3A, 0xEFE8, "sunxi")]
    [InlineData(0x1782, 0x4D00, "unisoc")]
    [InlineData(0x1B8E, 0xC003, "amlogic")]
    [InlineData(0x1B8E, 0xC004, "amlogic")]
    public void BootPortTable_VendorDownloadPairs_MatchBootRomReferences(ushort vendorId, ushort productId,
        string expectedToken)
    {
        Assert.Equal(expectedToken, BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal(BootPortStage.BootRom, BootPortTable.StageOf(vendorId, productId));
        Assert.True(BootPortTable.IsPortOf(vendorId, productId, expectedToken));
        Assert.Equal(expectedToken, UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
    }

    [Fact]
    public void BootPortTable_SonyVendor_SeparatesEdlPortsFromRebrandedMediaTekPorts()
    {
        Assert.Equal("edl", BootPortTable.ProtocolFor(0x0FCE, 0x9DDE));
        Assert.False(BootPortTable.TryFindOemRebrand(0x0FCE, 0x9DDE, out var edl));
        Assert.Equal(BootPortStage.BootRom, edl.Stage);
        Assert.Equal("mtk", BootPortTable.ProtocolFor(0x0FCE, 0xD1DD));
        Assert.True(BootPortTable.TryFindOemRebrand(0x0FCE, 0xD1DD, out var mtk));
        Assert.Equal(BootPortStage.BootRom, mtk.Stage);
        Assert.Null(BootPortTable.ProtocolFor(0x0FCE, 0x1234));
    }

    [Theory]
    [InlineData(0x281A)]
    [InlineData(0x290A)]
    [InlineData(0x292A)]
    [InlineData(0x300A)]
    [InlineData(0x300B)]
    [InlineData(0x301A)]
    [InlineData(0x310A)]
    [InlineData(0x310B)]
    [InlineData(0x310C)]
    [InlineData(0x320A)]
    [InlineData(0x320B)]
    [InlineData(0x320C)]
    [InlineData(0x330A)]
    [InlineData(0x330B)]
    [InlineData(0x330C)]
    [InlineData(0x350A)]
    [InlineData(0x350B)]
    public void BootPortTable_RockchipDocumentedProduct_ClassifiesAsRkdl(ushort productId)
    {
        Assert.True(RockchipBootromRule.IsBootromProduct(productId));
        Assert.Equal("rkdl", BootPortTable.ProtocolFor(0x2207, productId));
        Assert.Equal("rkdl", UsbProtocolClassifier.Classify(0x2207, productId, null, null, null));
    }

    [Theory]
    [InlineData("mtk")]
    [InlineData("unisoc")]
    [InlineData("edl")]
    [InlineData("sunxi")]
    [InlineData("amlogic")]
    public void UsbInterfaceCatalog_TableDerivedProfile_CoversEveryRecognizedRowOfThatProtocol(string token)
    {
        var profile = Assert.Single(UsbInterfaceCatalog.All, candidate => candidate.Token == token);
        var expected = BootPortTable.Entries
            .Where(entry => entry.ProtocolToken == token)
            .Select(entry => UsbInterfaceCatalog.HardwareId(entry.VendorId, entry.ProductId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
        var actual = profile.HardwareIds.OrderBy(id => id, StringComparer.Ordinal).ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void UsbInterfaceCatalog_RockchipProfile_UsesRockchipBootromProductIds()
    {
        var profile = Assert.Single(UsbInterfaceCatalog.All, candidate => candidate.Token == "rkdl");
        var expected = RockchipBootromRule.KnownBootromProductIds
            .Select(productId => UsbInterfaceCatalog.HardwareId(0x2207, productId))
            .ToArray();

        Assert.Equal(expected, profile.HardwareIds);
    }

    [Fact]
    public void UsbInterfaceCatalog_TegraProfile_UsesNvidiaApxHardwareIds()
    {
        var profile = Assert.Single(UsbInterfaceCatalog.All, candidate => candidate.Token == "tegra");
        string[] documented =
        [
            "USB\\VID_0955&PID_7320",
            "USB\\VID_0955&PID_7820",
            "USB\\VID_0955&PID_7135",
            "USB\\VID_0955&PID_7835",
            "USB\\VID_0955&PID_7140",
        ];

        foreach (var hardwareId in documented)
        {
            Assert.Contains(hardwareId, profile.HardwareIds);
        }

        Assert.DoesNotContain("USB\\VID_0955&PID_0020", profile.HardwareIds);
        Assert.DoesNotContain("USB\\VID_0955&PID_0030", profile.HardwareIds);
        Assert.DoesNotContain("USB\\VID_0955&PID_0035", profile.HardwareIds);
        Assert.DoesNotContain("USB\\VID_0955&PID_0040", profile.HardwareIds);
        Assert.Equal(64, profile.HardwareIds.Count);
        Assert.Equal(profile.HardwareIds.Count,
            profile.HardwareIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void UsbInterfaceCatalog_TegraProfile_EveryHardwareIdIsAnRcmEndpoint()
    {
        var profile = Assert.Single(UsbInterfaceCatalog.All, candidate => candidate.Token == "tegra");

        foreach (var productId in NvidiaRcmRule.KnownRcmProductIds)
        {
            var hardwareId = UsbInterfaceCatalog.HardwareId(NvidiaRcmRule.NvidiaVendorId, productId);
            Assert.Contains(hardwareId, profile.HardwareIds);
            Assert.Equal("tegra", UsbProtocolClassifier.Classify(NvidiaRcmRule.NvidiaVendorId, productId,
                null, null, null));
        }
    }

    [Fact]
    public void UsbInterfaceCatalog_EveryProfileHardwareId_ClassifiesAsItsProtocol()
    {
        foreach (var profile in UsbInterfaceCatalog.All)
        {
            foreach (var hardwareId in profile.HardwareIds)
            {
                var vendorId = ushort.Parse(hardwareId[8..12], NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);
                var productId = ushort.Parse(hardwareId[^4..], NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture);

                Assert.Equal(profile.Token, UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
            }
        }
    }
}