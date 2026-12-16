using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Drives the EROFS inherit path end to end inside the repository: capture the verified source profile,
/// persist it as the structured metadata document, restore it, rebuild the extracted tree and re-parse the
/// output, so the rebuilt superblock words are compared against the source words instead of against a
/// freshly derived layout.
/// <para>在仓库内贯通驱动 EROFS 继承链路：采集已校验源档案、以结构化元数据文档持久化、还原、重建解包目录树并
/// 重新解析输出，使重建后的超级块特性字与源特性字比对，而不是与重新推导的布局比对。</para>
/// </summary>
public sealed class ErofsRebuildFeatureReplayTests
{
    private const int BlockSize = 4096;

    private const ulong PinnedBuildTime = 1_700_000_000UL;
    private const uint ModernIncompat = ErofsSuperblock.IncompatLz4_0Padding | ErofsSuperblock.IncompatBigPcluster;
    private const uint FragmentedLegacyIncompat =
        ErofsSuperblock.IncompatLz4_0Padding | ErofsSuperblock.IncompatFragments;
    private const long ExtraDeviceBytes = 1L << 20;

    [Fact]
    public void Capture_Restore_SourceWithoutTheAdviseBit_ReplaysDotOmittedDisabledAndKeepsInodeBitClear()
    {
        using var source = BuildAdviceFixture(false, out var image);
        var census = AdviceBitCensus(image);
        Assert.True(census.Files > 0);
        Assert.Equal(0, census.WithAdviceBit);

        var replay = Replay(image, source.Path);
        Assert.Equal(ErofsTriStateFeature.Disabled.ToString(),
            JsonNode.Parse(ToJson(replay.Profile))!.AsObject()["dotOmitted"]!.GetValue<string>());
        Assert.Equal(ErofsTriStateFeature.Disabled, replay.Restored.DotOmitted);

        var rebuilt = InMemoryImage.Erofs(replay.Extracted, replay.Restored);
        Assert.Equal(0, AdviceBitCensus(rebuilt).WithAdviceBit);
        using var parser = new ErofsParser(rebuilt);
        Assert.Equal(
            1UL,
            parser.EnumerateEntries().Where(candidate => !candidate.IsDirectory).ToArray()[0].LinkCount);
    }

    [Fact]
    public void Capture_Restore_SourceWithoutNlinkOneAdvice_ReplaysDotOmittedDisabledAndKeepsInodeBitClear()
    {
        using var source = BuildAdviceFixture(true, out var image);
        var census = AdviceBitCensus(image);
        Assert.True(census.Files > 0);
        Assert.Equal(0, census.WithAdviceBit);

        var replay = Replay(image, source.Path);
        Assert.Equal(ErofsTriStateFeature.Disabled.ToString(),
            JsonNode.Parse(ToJson(replay.Profile))!.AsObject()["dotOmitted"]!.GetValue<string>());
        Assert.Equal(ErofsTriStateFeature.Disabled, replay.Restored.DotOmitted);

        var rebuilt = InMemoryImage.Erofs(replay.Extracted, replay.Restored);
        Assert.Equal(0, AdviceBitCensus(rebuilt).WithAdviceBit);
    }

    [Fact]
    public void Capture_Restore_DisabledAdviceDeclarationOnModernProfile_KeepsInodeBitClear()
    {
        using var source = BuildAdviceFixture(false, out var image);
        var census = AdviceBitCensus(image);
        Assert.Equal(0, census.WithAdviceBit);

        var replay = Replay(image, source.Path);
        replay.Restored.DotOmitted = ErofsTriStateFeature.Disabled;

        var rebuilt = InMemoryImage.Erofs(replay.Extracted, replay.Restored);
        Assert.Equal(0, AdviceBitCensus(rebuilt).WithAdviceBit);
        using var parser = new ErofsParser(rebuilt);
        Assert.Equal(64 * 1024, parser.ReadFileBytes("data.bin").Length);
    }

    [Theory]
    [InlineData(ErofsSuperblock.IncompatChunkedFile, "chunked_file")]
    [InlineData(ErofsSuperblock.IncompatXattrPrefixes, "xattr_prefixes")]
    [InlineData(ErofsSuperblock.Incompat48Bit, "48bit")]
    public void Restore_ProfileWithInheritedIncompatBit_KeepsTheDeclaredBit(uint incompat, string upstreamName)
    {
        var parameters = new ErofsRebuildParameters
        {
            BlockSize = BlockSize,
            Compress = true,
            Algorithm = "Lz4",
            SuperblockChecksum = true,
            FeatureCompat = ErofsSuperblock.CompatSbChecksum,
            FeatureIncompat = incompat,
        };

        var options = ErofsRebuildMetadata.Restore(parameters);

        Assert.Equal(incompat, options.Features.IncompatBits & incompat);
        Assert.Contains(upstreamName, ErofsSuperblock.DescribeIncompat(incompat), StringComparison.Ordinal);
    }

    [Fact]
    public void Restore_InodeAlgorithmWithoutConfigurationRecord_ThrowsCorruptionNamingAlgorithmAndPath()
    {
        var parameters = new ErofsRebuildParameters
        {
            BlockSize = BlockSize,
            Compress = true,
            Algorithm = "Lz4",
        };
        parameters.Codecs.Add(new ErofsRebuildCodec
        {
            Algorithm = "Lz4",
            BlockSize = BlockSize,
            MaxPclusterSize = BlockSize,
            Lz4MaxDistance = 65535,
        });
        parameters.Inodes.Add(new ErofsRebuildInode
        {
            Nid = 9,
            Path = "packed.bin",
            Compressed = true,
            Algorithm = "Zstd",
            LogicalClusterSize = BlockSize,
        });

        var error = Assert.Throws<FileSystemCorruptedException>(
            () => ErofsRebuildMetadata.Restore(parameters));

        Assert.Contains("Zstd", error.Message, StringComparison.Ordinal);
        Assert.Contains("packed.bin", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Restore_InodeAlgorithmMatchingConfigurationRecord_KeepsRecordAndCodecTogether()
    {
        var parameters = new ErofsRebuildParameters
        {
            BlockSize = BlockSize,
            Compress = true,
            Algorithm = "Lz4",
        };
        parameters.Codecs.Add(new ErofsRebuildCodec
        {
            Algorithm = "Lz4",
            BlockSize = BlockSize,
            MaxPclusterSize = BlockSize,
            Lz4MaxDistance = 65535,
        });
        parameters.Inodes.Add(new ErofsRebuildInode
        {
            Nid = 9,
            Path = "packed.bin",
            Compressed = true,
            Algorithm = "Lz4",
            LogicalClusterSize = BlockSize,
        });

        var restored = ErofsRebuildMetadata.Restore(parameters);

        Assert.True(restored.SourceInodes!.ContainsKey(9));
        Assert.Equal(ErofsCompressionAlgorithm.Lz4, restored.SourceInodes[9].SourceAlgorithm);
        Assert.NotNull(restored.SourceCompressionOptions);
    }

    private static ErofsFeatureSet Declare(params ErofsFeature[] features)
    {
        var set = ErofsFeatureSet.FromWords(ErofsSuperblock.CompatSbChecksum, 0u);
        foreach (var feature in features)
        {
            set = set.With(feature);
        }

        return set;
    }

    private static ErofsFeatureSet DeclareWithoutSuperblockChecksum(params ErofsFeature[] features)
    {
        var set = ErofsFeatureSet.FromWords(0u, 0u);
        foreach (var feature in features)
        {
            set = set.With(feature);
        }

        return set;
    }

    private static TempDirectory BuildAdviceFixture(bool legacy, out byte[] image)
    {
        var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x53, 64 * 1024).ToArray());
        source.WriteBytes("small.txt", "advice"u8.ToArray());
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)PinnedBuildTime).UtcDateTime;
        File.SetLastWriteTimeUtc(Path.Combine(source.Path, "data.bin"), pinned);
        File.SetLastWriteTimeUtc(Path.Combine(source.Path, "small.txt"), pinned);
        image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = legacy ? BlockSize : 4 * BlockSize,
            BuildTime = PinnedBuildTime,
        });
        return source;
    }

    private static (int Files, int WithAdviceBit) AdviceBitCensus(byte[] image, bool allowUnreadableFormat = false)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        if (allowUnreadableFormat)
        {
            var rawFiles = 0;
            var rawMarked = 0;
            var limit = image.Length - superblock.MetadataByteOffset;
            for (long nid = 0; nid * ErofsSuperblock.CompactInodeSize + 32 <= limit; nid++)
            {
                var slot = (int)(superblock.MetadataByteOffset + nid * ErofsSuperblock.CompactInodeSize);
                var format = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(slot));
                var mode = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(slot + 4));
                if (format == 0 || (mode & 0xF000) == 0)
                {
                    continue;
                }

                var isDirectory = (mode & 0xF000) == 0x4000;
                if (isDirectory)
                {
                    continue;
                }

                var wideNlink = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(slot + 6));
                var nlinkIsOne = (format & ErofsInode.AdviseBitNlinkOneOrDotOmitted) != 0 && wideNlink == 0;
                if (!nlinkIsOne && wideNlink != 1)
                {
                    continue;
                }

                rawFiles++;
                if (nlinkIsOne)
                {
                    rawMarked++;
                }
            }

            return (rawFiles, rawMarked);
        }

        using var parser = new ErofsParser(image);
        var files = 0;
        var marked = 0;
        foreach (var entry in parser.EnumerateEntries())
        {
            if (entry.IsDirectory || entry.LinkCount != 1)
            {
                continue;
            }

            files++;
            var iFormat = BinaryPrimitives.ReadUInt16LittleEndian(
                image.AsSpan((int)superblock.GetInodeOffset(entry.Nid), 2));
            if ((iFormat & ErofsInode.AdviseBitNlinkOneOrDotOmitted) != 0)
            {
                marked++;
            }
        }

        return (files, marked);
    }

    [Fact]
    public void Capture_Restore_IshareFingerprintPrefix_ReRegistersItAndRecomputesTheDigest()
    {
        using var source = new TempDirectory();
        var payload = Enumerable.Repeat((byte)0x5D, 4096).ToArray();
        source.WriteBytes("data.bin", payload);
        const string prefix = "erofs.fingerprint.v1";
        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            IshareXattrs = true,
            IshareXattrPrefix = prefix,
        });
        var sourceSuperblock = ErofsSuperblock.FromImage(image);
        Assert.True((sourceSuperblock.FeatureCompat & ErofsSuperblock.CompatIshareXattrs) != 0);
        Assert.Equal(1, sourceSuperblock.XattrPrefixCount);
        Assert.True(sourceSuperblock.IshareXattrPrefixId < sourceSuperblock.XattrPrefixCount);
        Assert.Equal(0, sourceSuperblock.IshareXattrPrefixId & ErofsXattr.LongPrefixFlag);

        var replay = Replay(image, source.Path);
        Assert.Equal(prefix, replay.Restored.IshareXattrPrefix);

        var rebuilt = InMemoryImage.Erofs(replay.Extracted, replay.Restored);
        using var parser = new ErofsParser(rebuilt);
        var file = parser.EnumerateFiles().Single(entry => entry.Path.EndsWith("data.bin", StringComparison.Ordinal));
        var fingerprint = Assert.Single(file.Xattrs ?? [], x => x.Name == prefix);
        var expected = new byte[7 + 32];
        "sha256:"u8.CopyTo(expected);
        System.Security.Cryptography.SHA256.HashData(payload).CopyTo(expected, 7);
        Assert.Equal(expected, fingerprint.Value);
    }

    private static ushort ReadConfigurationLength(byte[] image, ErofsSuperblock superblock)
        => BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(ConfigurationOffset(superblock)));

    private static ushort ReadPclusterBlocks(byte[] image, ErofsSuperblock superblock)
        => BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(ConfigurationOffset(superblock) + 4, 2));

    private static int ConfigurationOffset(ErofsSuperblock superblock)
        => ErofsSuperblock.SuperblockOffset + ErofsSuperblock.SuperblockSize
            + superblock.SbExtSlots * ErofsSuperblock.ExtSlotSize;

    /// <summary>
    /// Captures and restores one source image for a byte-level replay, with the pack gate off because these cases
    /// deliberately exercise layouts the managed writer does not fully pack through the direct builder path.
    /// <para>为逐字节回放捕获并恢复一个源镜像，并关闭打包闸门，因为这些用例刻意在直接构建器路径上验证托管写入方
    /// 尚未完整打包的布局。</para>
    /// </summary>
    /// <param name="image">Source EROFS image. <para>源 EROFS 镜像。</para></param>
    /// <param name="directory">Directory receiving the extraction. <para>接收解包内容的目录。</para></param>
    /// <returns>The extracted tree, the restored options and the captured profile.
    /// <para>解包目录、恢复选项与捕获的档案。</para></returns>
    private static ReplayProfile Replay(byte[] image, string directory)
    {
        var extracted = Path.Combine(directory, "extracted");
        ErofsRebuildParameters profile;
        using (var parser = new ErofsParser(image))
        {
            parser.ExtractToDirectory(extracted);
            profile = ErofsRebuildMetadata.Capture(parser.ReadRebuildOptions());
        }

        var restored = ErofsRebuildMetadata.Restore(FromJson(ToJson(profile)));
        return new ReplayProfile(extracted, restored, profile);
    }

    private static string ToJson(ErofsRebuildParameters parameters)
        => JsonSerializer.Serialize(parameters, FileSystemPreservationJsonContext.Default.ErofsRebuildParameters);

    private static ErofsRebuildParameters FromJson(string json)
        => JsonSerializer.Deserialize(json,
            FileSystemPreservationJsonContext.Default.ErofsRebuildParameters)!;

    private sealed record ReplayProfile(string Extracted, ErofsOptions Restored, ErofsRebuildParameters Profile);
}