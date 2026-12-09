using System.Buffers.Binary;
using UotanStudio.Assets;
using UotanStudio.Core.Magic;
using UotanStudio.Core.Magic.Generated;
using UotanStudio.Hash.Digests;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Verifies the shipped catalog end to end: every bundle carries exactly one frame whose identity <see cref="AssetBundle.Pack"/>
/// declares, every entry of a present bundle decodes to the declared length and SHA-256 through <see cref="AssetStore"/>,
/// and each bundle keeps the composition its consumers rely on.
/// <para>端到端校验随包资源目录：每个资源包恰好由一个帧承载，其身份由 <see cref="AssetBundle.Pack"/> 声明；存在资源包的
/// 每个条目都能经 <see cref="AssetStore"/> 解出清单声明的长度与 SHA-256，且每个资源包保持消费方依赖的构成。</para>
/// </summary>
public class AssetCatalogIntegrityTests
{
    private const int MiSansEntryCount = 1;

    private const int JetBrainsMonoEntryCount = 2;

    private const int MagicRulesEntryCount = 1;

    [Fact]
    public void Bundles_PresentEntries_DecodeToDeclaredLengthAndDigest()
    {
        var verified = 0;
        foreach (var bundle in AssetCatalog.Bundles)
        {
            if (!bundle.IsPresent)
            {
                continue;
            }

            foreach (var entry in bundle.Entries)
            {
                var payload = AssetStore.Read(entry);
                Assert.Equal(entry.Length, payload.LongLength);
                Assert.Equal(entry.Sha256, Sha256.ComputeHexLower(payload));
                verified++;
            }
        }

        var expected = AssetCatalog.Bundles.Where(static bundle => bundle.IsPresent).Sum(static bundle => bundle.Entries.Count);
        Assert.Equal(expected, verified);
        Assert.True(verified >= MiSansEntryCount + JetBrainsMonoEntryCount + MagicRulesEntryCount);
    }

    [Fact]
    public void Bundles_PresentEntries_EachDeclareAPackFrameWithAUsableIdentity()
    {
        foreach (var bundle in AssetCatalog.Bundles)
        {
            if (!bundle.IsPresent)
            {
                Assert.Null(bundle.Pack);
                continue;
            }

            var pack = bundle.Pack;
            Assert.NotNull(pack);
            Assert.Equal(bundle.Key, pack.Bundle);
            Assert.True(pack.ZipLength > 0, "a shipped bundle declares a positive decoded frame length");
            Assert.Equal(64, pack.FrameSha256.Length);
            Assert.All(pack.FrameSha256, static character =>
                Assert.True(character is >= '0' and <= '9' or >= 'a' and <= 'f', "the frame digest is lowercase hexadecimal"));
        }
    }

    [Fact]
    public void Bundles_ShippedCatalog_DeclaresTheFourBundlesWithoutTheDeliveryUpdater()
    {
        var present = AssetCatalog.Bundles.Where(static bundle => bundle.IsPresent).ToArray();

        string[] keys =
        [
            AssetNames.Bundles.MiSansFonts,
            AssetNames.Bundles.JetBrainsMonoFonts,
            AssetNames.Bundles.MagicRules,
            AssetNames.Bundles.Mirroring,
        ];

        Assert.All(present, bundle => Assert.Contains(bundle.Key, keys));
        Assert.Equal(4, AssetCatalog.Bundles.Count);
        Assert.Contains(AssetCatalog.MiSans, present);
        Assert.Contains(AssetCatalog.JetBrainsMono, present);
        Assert.Contains(AssetCatalog.MagicRules, present);
        Assert.Equal(
            MiSansEntryCount + JetBrainsMonoEntryCount + MagicRulesEntryCount,
            present.Where(static bundle => bundle.Key != AssetNames.Bundles.Mirroring).Sum(static bundle => bundle.Entries.Count));
        Assert.DoesNotContain(AssetCatalog.Mirroring.Entries, static entry => entry.Bundle == "delivery");
    }

    [Fact]
    public void MiSans_ShippedBundle_DeclaresOnlyTheVariableFace()
    {
        var bundle = AssetCatalog.MiSans;

        Assert.True(bundle.IsPresent);
        Assert.Equal(AssetNames.Bundles.MiSansFonts, bundle.Key);
        var entry = Assert.Single(bundle.Entries);
        Assert.Equal(AssetNames.Fonts.Variable, entry.Path);
        var payload = AssetStore.Read(entry);
        Assert.Equal(entry.Length, payload.LongLength);
        Assert.Equal(entry.Sha256, Sha256.ComputeHexLower(payload));
        Assert.True(payload.Length > 0x00010000, "a TrueType variable face must be a full sfnt");
        Assert.Equal(0x00010000u, BinaryPrimitives.ReadUInt32BigEndian(payload));
    }

    [Fact]
    public void JetBrainsMono_ShippedBundle_DeclaresTheUprightAndItalicFaces()
    {
        var bundle = AssetCatalog.JetBrainsMono;

        Assert.True(bundle.IsPresent);
        Assert.Equal(AssetNames.Bundles.JetBrainsMonoFonts, bundle.Key);
        string[] faces = [AssetNames.Fonts.Monospace, AssetNames.Fonts.MonospaceItalic];
        Assert.Equal(faces.Order(StringComparer.Ordinal).ToArray(),
            bundle.Entries.Select(static entry => entry.Path).Order(StringComparer.Ordinal).ToArray());
        foreach (var face in faces)
        {
            var entry = bundle[face];
            var payload = AssetStore.Read(entry);
            Assert.Equal(entry.Length, payload.LongLength);
            Assert.Equal(entry.Sha256, Sha256.ComputeHexLower(payload));
            Assert.True(payload.Length > 0x00010000, "a TrueType variable face must be a full sfnt");
            Assert.Equal(0x00010000u, BinaryPrimitives.ReadUInt32BigEndian(payload));
        }
    }

    [Fact]
    public void MagicRules_ShippedBundle_DeclaresTheGeneratedRuleTable()
    {
        var bundle = AssetCatalog.MagicRules;

        Assert.True(bundle.IsPresent);
        Assert.Equal(AssetNames.Bundles.MagicRules, bundle.Key);
        var entry = Assert.Single(bundle.Entries);
        Assert.Equal(AssetNames.Magic.Rules, entry.Path);
        var payload = AssetStore.Read(entry);
        Assert.Equal(entry.Length, payload.LongLength);
        Assert.Equal(entry.Sha256, Sha256.ComputeHexLower(payload));
    }

    [Fact]
    public void MagicRules_LoadedEngine_ReportsTheGeneratedTopLevelRuleCount()
    {
        var bundle = AssetCatalog.MagicRules;

        Assert.True(bundle.IsPresent);
        Assert.True(bundle[AssetNames.Magic.Rules].Length > 0);

        CompiledMagicEngine.EnsureLoaded();

        Assert.Equal(CompiledMagicData.RuleCount, CompiledMagicEngine.TopLevelCount);
    }

    [Fact]
    public void Mirroring_MissingFromThisBuild_DeclaresNoEntriesButKeepsTheRemoteFrameIdentity()
    {
        var bundle = AssetCatalog.Mirroring;

        if (bundle.IsPresent)
        {
            Assert.All(bundle.Entries, static entry => Assert.Equal(AssetNames.Bundles.Mirroring, entry.Bundle));
            Assert.All(bundle.Entries, static entry => Assert.DoesNotContain('/', entry.Path));
            return;
        }

        Assert.Empty(bundle.Entries);
    }

    [Fact]
    public void Mirroring_ShippedBundle_DeclaresTheDeviceLibraries()
    {
        var bundle = AssetCatalog.Mirroring;

        if (!bundle.IsPresent)
        {
            return;
        }

        Assert.All(bundle.Entries, static entry => Assert.EndsWith(".so", entry.Path, StringComparison.Ordinal));
        var first = bundle.Entries[0];
        Assert.Equal(first.Sha256, Sha256.ComputeHexLower(AssetStore.Read(first)));
    }
}