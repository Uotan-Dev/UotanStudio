using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Hash.Xxh32;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Pins the EROFS feature declaration channel: an explicit declaration is the authority for both superblock
/// feature words, a layout option may not demand a bit the declaration omits, and the feature table
/// resolves alias names, read-only bits and the oldest mounting kernel.
/// <para>钉住 EROFS 特性声明通道：显式声明是两个超级块特性字的权威，布局选项不得要求声明缺失的位，特性表
/// 解析别名、只读位与最老可挂载内核。</para>
/// </summary>
public sealed class ErofsFeatureDeclarationTests
{
    private const int BlockSize = 4096;

    [Fact]
    public void Build_MetaboxLayoutWithUndeclaredFeature_ThrowsNamingMetabox()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x5A, 12 * 1024).ToArray());
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            Compress = false,
            Metabox = true,
            Features = ErofsFeatureSet.FromWords(0, 0),
        };

        var error = Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, options));

        Assert.Contains("EROFS planner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_DeviceTableLayoutWithUndeclaredFeature_ThrowsNamingDeviceTable()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x5A, 12 * 1024).ToArray());
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            ExtraDeviceCount = 1,
            ExtraDeviceImages = DeviceDescriptors(1),
            Features = Declare(ErofsFeature.Lz4ZeroPadding | ErofsFeature.BigPcluster),
        };

        var error = Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, options));

        Assert.Contains("EROFS planner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_DeclaredFortyEightBitWithNoWideField_Throws()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x42, 8 * 1024).ToArray());
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            Features = Declare(ErofsFeature.Lz4ZeroPadding).With(ErofsFeature.FortyEightBit),
        };

        var error = Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, options));

        Assert.Contains("EROFS planner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_DeclaredXattrPrefixesWithNoPrefixTable_Throws()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x42, 8 * 1024).ToArray());
        var options = new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            Features = Declare(ErofsFeature.Lz4ZeroPadding).With(ErofsFeature.XattrPrefixes),
        };

        var error = Assert.Throws<FileSystemUnsupportedFeatureException>(() => InMemoryImage.Erofs(source.Path, options));

        Assert.Contains("EROFS planner", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_IshareFingerprintPrefix_WritesDigestAndNamesThePrefixInTheSuperblock()
    {
        using var source = new TempDirectory();
        var payload = Enumerable.Repeat((byte)0x77, 3000).ToArray();
        source.WriteBytes("data.bin", payload);
        const string prefix = "erofs.fingerprint.v1";
        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            IshareXattrs = true,
            IshareXattrPrefix = prefix,
        });

        var superblock = ReadSuperblock(image);
        Assert.True((superblock.FeatureCompat & ErofsSuperblock.CompatIshareXattrs) != 0);
        Assert.True(superblock.XattrPrefixCount > 0);
        Assert.True(superblock.IshareXattrPrefixId < superblock.XattrPrefixCount);
        Assert.Equal(0, superblock.IshareXattrPrefixId & ErofsXattr.LongPrefixFlag);

        using var parser = new ErofsParser(new MemoryStream(image));
        var file = parser.EnumerateFiles().Single(entry => entry.Path.EndsWith("data.bin", StringComparison.Ordinal));
        var fingerprint = Assert.Single(file.Xattrs ?? [], x => x.Name == prefix);
        var expected = new byte[7 + 32];
        "sha256:"u8.CopyTo(expected);
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(expected, 7);
        Assert.Equal(expected, fingerprint.Value);
    }

    [Fact]
    public void ComputeNameFilter_MatchesUpstreamXxh32Vectors()
    {
        Assert.Equal(0x02CC5D05u, Xxh32.Compute([], 0));
        Assert.Equal(0x550D7456u, Xxh32.Compute("a"u8, 0));
        Assert.Equal(0x32D153FFu, Xxh32.Compute("abc"u8, 0));
    }

    [Fact]
    public void Xxh32Accumulator_ChunkedAppendAndReset_MatchOneShotHash()
    {
        var input = Enumerable.Range(0, 1000).Select(index => (byte)(index * 31)).ToArray();
        var accumulator = new Xxh32Accumulator(1234);
        accumulator.Append(input.AsSpan(0, 333));
        accumulator.Append(input.AsSpan(333, 0));
        accumulator.Append(input.AsSpan(333, 667));

        Assert.Equal(Xxh32.Compute(input, 1234), accumulator.GetCurrentHash());

        accumulator.Reset();
        accumulator.Append(input);

        Assert.Equal(Xxh32.Compute(input, 1234), accumulator.GetCurrentHash());
    }

    private static ErofsSuperblock ReadSuperblock(byte[] image)
    {
        var superblock = new byte[ErofsSuperblock.SuperblockSize + ErofsSuperblock.ExtSlotSize];
        Array.Copy(image, ErofsSuperblock.SuperblockOffset, superblock, 0, superblock.Length);
        return ErofsSuperblock.FromBytes(superblock);
    }

    [Fact]
    public void With_FragmentsThenDedupe_SetsOneSharedBitAndPrintsThePairedName()
    {
        var declared = ErofsFeatureSet.Auto.With(ErofsFeature.Fragments).With(ErofsFeature.Dedupe);

        Assert.Equal(ErofsSuperblock.IncompatFragments, declared.IncompatBits);
        Assert.Equal(ErofsSuperblock.IncompatDedupe, ErofsFeatureTable.BitOf(ErofsFeature.Fragments));
        Assert.True(declared.Contains(ErofsFeature.Fragments));
        Assert.True(declared.Contains(ErofsFeature.Dedupe));
        Assert.Equal("fragments/dedupe", declared.ToString());
        var described = ErofsSuperblock.DescribeIncompat(declared.IncompatBits);
        Assert.Contains("fragments", described, StringComparison.Ordinal);
        Assert.Contains("dedupe", described, StringComparison.Ordinal);
        Assert.False(declared.Without(ErofsFeature.Fragments).Contains(ErofsFeature.Dedupe));
        Assert.Equal(0u, declared.Without(ErofsFeature.Dedupe).IncompatBits);
    }

    [Theory]
    [InlineData("big_pcluster", 0x00000000u, 0x00000001u, 0x00000000u, 0x00000003u)]
    [InlineData("BIG_PCLUSTER", 0x00000000u, 0x00000001u, 0x00000000u, 0x00000003u)]
    [InlineData("!big_pcluster", 0x00000000u, 0x00000003u, 0x00000000u, 0x00000001u)]
    [InlineData("ztailpacking,!fragments", 0x00000000u, 0x00000021u, 0x00000000u, 0x00000011u)]
    [InlineData("mtime,xattr_filter", 0x00000000u, 0x00000000u, 0x00000006u, 0x00000000u)]
    [InlineData("!mtime", 0x00000006u, 0x00000000u, 0x00000004u, 0x00000000u)]
    [InlineData("metabox,lz4_0padding", 0x00000000u, 0x00000000u, 0x00000000u, 0x00000101u)]
    public void TryApplyEdits_UpstreamTokens_SetAndClearBaselineBits(string text, uint baseCompat,
        uint baseIncompat, uint expectedCompat, uint expectedIncompat)
    {
        var applied = ErofsFeatureTable.TryApplyEdits(text, baseCompat, baseIncompat, out var compat,
            out var incompat, out var error);

        Assert.True(applied);
        Assert.Null(error);
        Assert.Equal(expectedCompat, compat);
        Assert.Equal(expectedIncompat, incompat);
    }

    [Fact]
    public void TryApplyEdits_AutoToken_ReturnsBaselineWords()
    {
        var applied = ErofsFeatureTable.TryApplyEdits("big_pcluster,auto", 0x00000006u, 0x00000021u, out var compat,
            out var incompat, out var error);

        Assert.True(applied);
        Assert.Null(error);
        Assert.Equal(0x00000006u, compat);
        Assert.Equal(0x00000021u, incompat);
    }

    [Theory]
    [InlineData("no_such_feature", "no_such_feature")]
    [InlineData("big_pcluster,!not_a_feature", "not_a_feature")]
    [InlineData("!", "!")]
    public void TryApplyEdits_UnknownToken_FailsAndReportsTheRejectedToken(string text, string expectedToken)
    {
        var applied = ErofsFeatureTable.TryApplyEdits(text, 0x00000000u, 0x00000001u, out var compat,
            out var incompat, out var error);

        Assert.False(applied);
        Assert.Contains(expectedToken, error ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(0x00000000u, compat);
    }

    [Fact]
    public void MinimumKernel_MetaboxDeclaration_OverridesLowerBigPclusterFloor()
    {
        var declared = ErofsFeatureSet.Auto
            .With(ErofsFeature.Lz4ZeroPadding)
            .With(ErofsFeature.BigPcluster)
            .With(ErofsFeature.Metabox);

        Assert.Equal(6, declared.MinimumKernelMajor);
        Assert.Equal(17, declared.MinimumKernelMinor);
        Assert.Equal("6.17", ErofsFeatureTable.DescribeKernel(ErofsFeature.Metabox));
        var modern = ErofsFeatureSet.Auto.With(ErofsFeature.Lz4ZeroPadding).With(ErofsFeature.CompressionConfigs);
        Assert.Equal(5, modern.MinimumKernelMajor);
        Assert.Equal(13, modern.MinimumKernelMinor);
        Assert.Equal("5.13", ErofsFeatureTable.DescribeKernel(ErofsFeature.BigPcluster));
    }

    [Fact]
    public void MinimumKernel_CompatOnlyDeclaration_IsZeroAndAutoPrintsAuto()
    {
        var declared = ErofsFeatureSet.Auto.With(ErofsFeature.Mtime).With(ErofsFeature.XattrFilter);

        Assert.Equal(0, declared.MinimumKernelMajor);
        Assert.Equal(0, declared.MinimumKernelMinor);
        Assert.Equal("mtime,xattr_filter", declared.ToString());
        Assert.True(ErofsFeatureSet.Auto.IsAuto);
        Assert.Equal("auto", ErofsFeatureSet.Auto.ToString());
        Assert.Equal(0u, ErofsFeatureSet.Auto.IncompatBits);
        Assert.Equal("any", ErofsFeatureTable.DescribeKernel(ErofsFeature.Mtime));
        Assert.True(ErofsFeatureTable.IsCompat(ErofsFeature.XattrFilter));
        Assert.False(ErofsFeatureTable.IsCompat(ErofsFeature.Metabox));
    }

    private static ErofsFeatureSet Declare(ErofsFeature declared)
    {
        var set = ErofsFeatureSet.FromWords(ErofsSuperblock.CompatSbChecksum, 0u);
        foreach (var feature in Enum.GetValues<ErofsFeature>())
        {
            if (feature != ErofsFeature.None && declared.HasFlag(feature))
            {
                set = set.With(feature);
            }
        }

        return set;
    }

    private static IReadOnlyList<ErofsDeviceSpec>? DeviceDescriptors(int extraDevices)
    {
        IReadOnlyList<ErofsDeviceSpec>? descriptors = extraDevices > 0
            ? [new ErofsDeviceSpec("other.img", 1L << 20)]
            : null;
        return descriptors;
    }

    private static byte[] BuildWholeBlockImage(string directory, ErofsFeatureSet features)
        => InMemoryImage.Erofs(directory, new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            BuildTime = 1_700_000_000UL,
            Uuid = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16],
            Features = features,
        });
}