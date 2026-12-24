using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins the single source of vendor port knowledge: every consumer that answers "which protocol owns this port"
/// must reach the same row, so a table edit cannot leave a stale copy behind. These cases are table-driven over the
/// real rows, not over a restated list, so adding a row extends the coverage instead of breaking it.
/// <para>钉住厂商端口知识的唯一来源：每个回答"这个端口属于哪个协议"的消费方都必须落到同一行，使改表不会留下过期副本。
/// 这些用例对真实行做表驱动，而不是对重述的清单做断言，因此新增一行会扩展覆盖而不是打破它。</para>
/// </summary>
/// <remarks>
/// <see cref="BootPortStage"/> is internal to the product assembly, so the stage arrives as the integer value it
/// carries rather than as the enum itself; every assertion still compares against the enum member.
/// <para><see cref="BootPortStage"/> 在产品程序集内为 internal，因此阶段以它所承载的整数值传入，而不是枚举本身；每条断言仍与
/// 枚举成员比较。</para>
/// </remarks>
public sealed class BootPortTableTests
{
    private const int UnknownStage = (int)BootPortStage.Unknown;
    private const int BootRomStage = (int)BootPortStage.BootRom;
    private const int PreLoaderStage = (int)BootPortStage.PreLoader;

    [Fact]
    public void Entries_DeclareEachVendorProductPairOnlyOnce()
    {
        var duplicates = BootPortTable.Entries
            .GroupBy(static entry => (entry.VendorId, entry.ProductId))
            .Where(static group => group.Count() > 1)
            .Select(static group => $"0x{group.Key.VendorId:X4}:0x{group.Key.ProductId:X4}")
            .ToArray();

        Assert.Empty(duplicates);
    }

    [Fact]
    public void Entries_UseCanonicalLowercaseProtocolTokens()
    {
        foreach (var entry in BootPortTable.Entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(entry.ProtocolToken));
            Assert.Equal(entry.ProtocolToken.ToLowerInvariant(), entry.ProtocolToken);
        }
    }

    [Fact]
    public void Entries_EveryBootProtocolTokenResolvesToTheOwningBringUpPolicy()
    {
        var tokens = BootPortTable.Entries
            .Select(static entry => entry.ProtocolToken)
            .Where(static token => !string.Equals(token, "diag", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);
        var unresolved = tokens
            .Where(token => DeviceBringUpPolicyRegistry.Default.Find(token) is null)
            .ToArray();

        Assert.Empty(unresolved);
    }

    [Fact]
    public void Entries_DiagnosticTokenOwnsNoBringUpPolicyOnPurpose()
    {
        Assert.Contains(BootPortTable.Entries, static entry => entry.ProtocolToken == "diag");
        Assert.Null(DeviceBringUpPolicyRegistry.Default.Find("diag"));
    }

    [Fact]
    public void ProtocolFor_EveryExactRow_AnswersThatRowsProtocol()
    {
        var mismatches = BootPortTable.Entries
            .Where(entry => !string.Equals(BootPortTable.ProtocolFor(entry.VendorId, entry.ProductId),
                entry.ProtocolToken, StringComparison.Ordinal))
            .Select(entry => $"0x{entry.VendorId:X4}:0x{entry.ProductId:X4} claimed {entry.ProtocolToken}")
            .ToArray();

        Assert.Empty(mismatches);
    }

    [Fact]
    public void TryFind_EveryExactRow_AnswersTheSameStageAndProtocol()
    {
        foreach (var entry in BootPortTable.Entries)
        {
            Assert.True(BootPortTable.TryFind(entry.VendorId, entry.ProductId, out var found));
            Assert.Equal(entry, found);
            Assert.Equal(entry.Stage, BootPortTable.StageOf(entry.VendorId, entry.ProductId));
            Assert.True(BootPortTable.IsPortOf(entry.VendorId, entry.ProductId, entry.ProtocolToken));
        }
    }

    [Theory]
    [InlineData(0x1004, 0x6000, PreLoaderStage)]
    [InlineData(0x22D9, 0x0006, PreLoaderStage)]
    [InlineData(0x0FCE, 0xF200, BootRomStage)]
    [InlineData(0x0FCE, 0xD1E9, BootRomStage)]
    [InlineData(0x0FCE, 0xD1E2, BootRomStage)]
    [InlineData(0x0FCE, 0xD1EC, BootRomStage)]
    [InlineData(0x0FCE, 0xD1DD, BootRomStage)]
    public void TryFindOemRebrand_DocumentedRebrandingPort_ReportsItsStage(ushort vendorId, ushort productId,
        int expectedStage)
    {
        Assert.True(BootPortTable.TryFindOemRebrand(vendorId, productId, out var entry));
        Assert.Equal((BootPortStage)expectedStage, entry.Stage);
        Assert.Equal("mtk", entry.ProtocolToken);
        Assert.True(BootPortTable.TryFindOemRebrand(vendorId, productId, out var rebrand));
        Assert.Equal(entry, rebrand);
        Assert.Equal(entry.Stage, rebrand.Stage);
    }

    [Theory]
    [InlineData(0x1004, 0x1234)]
    [InlineData(0x22D9, 0x0007)]
    [InlineData(0x0FCE, 0x1234)]
    public void TryFindOemRebrand_UndocumentedProductUnderARebrandingVendor_AnswersFalse(ushort vendorId,
        ushort productId)
    {
        Assert.False(BootPortTable.TryFindOemRebrand(vendorId, productId, out _));
        Assert.Null(BootPortTable.ProtocolFor(vendorId, productId));
        Assert.False(BootPortTable.IsPortOf(vendorId, productId, "mtk"));
    }

    [Theory]
    [InlineData(0x0E8D, 0x0003, BootRomStage)]
    [InlineData(0x0E8D, 0x2000, PreLoaderStage)]
    [InlineData(0x0E8D, 0x2001, PreLoaderStage)]
    [InlineData(0x0E8D, 0x201D, PreLoaderStage)]
    [InlineData(0x0E8D, 0x20FF, PreLoaderStage)]
    [InlineData(0x0E8D, 0x3000, PreLoaderStage)]
    [InlineData(0x0E8D, 0x6000, PreLoaderStage)]
    public void StageOf_MediaTekBootChainRow_MatchesTheDocumentedStage(ushort vendorId, ushort productId,
        int expectedStage)
    {
        Assert.Equal((BootPortStage)expectedStage, BootPortTable.StageOf(vendorId, productId));
        Assert.True(BootPortTable.IsPortOf(vendorId, productId, "mtk"));
    }

    [Theory]
    [InlineData(0x0E8D, 0x9999)]
    [InlineData(0x0E8D, 0x0000)]
    [InlineData(0x1234, 0x5678)]
    public void StageOf_PairOutsideTheTable_AnswersNull(ushort vendorId, ushort productId)
    {
        Assert.Null(BootPortTable.StageOf(vendorId, productId));
        Assert.Null(BootPortTable.ProtocolFor(vendorId, productId));
        Assert.False(BootPortTable.IsPortOf(vendorId, productId, "mtk"));
    }

    [Theory]
    [InlineData(0x0E8D)]
    [InlineData(0x05C6)]
    [InlineData(0x1F3A)]
    [InlineData(0x1782)]
    public void ProtocolFor_WithoutAProductId_AnswersNullEvenForAClaimedVendor(ushort vendorId)
    {
        Assert.Null(BootPortTable.ProtocolFor(vendorId, null));
    }

    [Theory]
    [InlineData(0x1F3A, 0xEFE8, "sunxi")]
    [InlineData(0x1782, 0x4D00, "unisoc")]
    [InlineData(0x05C6, 0x9008, "edl")]
    [InlineData(0x0FCE, 0x9DDE, "edl")]
    [InlineData(0x0FCE, 0xADED, "edl")]
    [InlineData(0x1199, 0x9062, "edl")]
    [InlineData(0x0846, 0x68E0, "edl")]
    [InlineData(0x19D2, 0x0076, "edl")]
    public void ProtocolFor_NonMediaTekBootRomRow_KeepsItsCanonicalProtocol(ushort vendorId, ushort productId,
        string expected)
    {
        Assert.Equal(expected, BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal(expected, UsbProtocolClassifier.Classify(vendorId, productId, null, null, null));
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
    public void StageOf_DiagnosticPort_ReportsNoBootStage(ushort vendorId, ushort productId)
    {
        Assert.Equal("diag", BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Equal(BootPortStage.Unknown, BootPortTable.StageOf(vendorId, productId));
        Assert.Equal(UnknownStage, (int)BootPortTable.StageOf(vendorId, productId)!);
    }

    [Theory]
    [InlineData(0x2207, 0x330A, "rkdl")]
    [InlineData(0x2207, 0x281A, "rkdl")]
    [InlineData(0x0BB4, 0x2910, null)]
    public void ProtocolFor_RockchipRangeRule_AnswersRockchipExceptForExcludedPairs(ushort vendorId,
        ushort productId, string? expected)
    {
        Assert.Equal(expected, BootPortTable.ProtocolFor(vendorId, productId));
    }

    [Fact]
    public void ProtocolIdFor_EveryExactRow_MatchesTheStringProjection()
    {
        var mismatches = BootPortTable.Entries
            .Where(entry => BootPortTable.ProtocolIdFor(entry.VendorId, entry.ProductId) is not { } protocol
                || !string.Equals(protocol.Value, BootPortTable.ProtocolFor(entry.VendorId, entry.ProductId),
                    StringComparison.Ordinal))
            .Select(entry => $"0x{entry.VendorId:X4}:0x{entry.ProductId:X4}")
            .ToArray();

        Assert.Empty(mismatches);
    }

    [Theory]
    [InlineData(0x1F3A, 0xEFE8, "sunxi")]
    [InlineData(0x1782, 0x4D00, "unisoc")]
    [InlineData(0x05C6, 0x9008, "edl")]
    [InlineData(0x0FCE, 0x9DDE, "edl")]
    [InlineData(0x0FCE, 0xF200, "mtk")]
    [InlineData(0x1004, 0x6000, "mtk")]
    [InlineData(0x22D9, 0x0006, "mtk")]
    [InlineData(0x05C6, 0x901D, "diag")]
    [InlineData(0x0955, 0x7820, "tegra")]
    [InlineData(0x2207, 0x330A, "rkdl")]
    public void ProtocolIdFor_DocumentedPort_ResolvesTheCanonicalIdentity(ushort vendorId, ushort productId,
        string expected)
    {
        var protocol = BootPortTable.ProtocolIdFor(vendorId, productId);

        Assert.NotNull(protocol);
        var identity = protocol!.Value;
        Assert.Equal(expected, identity.Value);
        Assert.Equal(ProtocolId.Parse(expected), protocol);
        Assert.Equal(BootPortTable.ProtocolFor(vendorId, productId), identity.Value);
        Assert.Equal(protocol, UsbProtocolClassifier.ClassifyBootromId(vendorId, productId));
    }

    [Theory]
    [InlineData(0x1234, 0x5678)]
    [InlineData(0x0E8D, 0x9999)]
    [InlineData(0x0BB4, 0x2910)]
    [InlineData(0x071B, 0x3203)]
    [InlineData(0x0955, 0x7011)]
    public void ProtocolIdFor_UnknownPair_FailsClosed(ushort vendorId, ushort productId)
    {
        Assert.Null(BootPortTable.ProtocolFor(vendorId, productId));
        Assert.Null(BootPortTable.ProtocolIdFor(vendorId, productId));
        Assert.Null(UsbProtocolClassifier.ClassifyBootromId(vendorId, productId));
    }

    [Fact]
    public void ProtocolIdFor_WithoutAProductId_FailsClosedForAClaimedVendor()
    {
        Assert.Null(BootPortTable.ProtocolIdFor(0x0E8D, null));
        Assert.Null(UsbProtocolClassifier.ClassifyBootromId(0x0E8D, null));
    }

    [Fact]
    public void ClassifyBootromId_EveryExactRow_MatchesTheStringClassifier()
    {
        foreach (var entry in BootPortTable.Entries)
        {
            var protocol = UsbProtocolClassifier.ClassifyBootromId(entry.VendorId, entry.ProductId);

            Assert.NotNull(protocol);
            var identity = protocol!.Value;
            Assert.Equal(UsbProtocolClassifier.Classify(entry.VendorId, entry.ProductId, null, null, null),
                identity.Value);
            Assert.Equal(entry.ProtocolToken, identity.Value);
        }
    }
}