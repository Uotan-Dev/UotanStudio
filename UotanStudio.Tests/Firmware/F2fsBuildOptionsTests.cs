using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsBuildOptionsTests
{
    private const long BuildTimeSeconds = 1_700_000_000;
    private const long MiB = 1024L * 1024;
    private const string KernelVersion = "uotan-f2fs-test-kernel";

    [Fact]
    public void FeaturesParse_ReturnsRequestedBits_AndRejectsUnsupportedNames()
    {
        Assert.Equal(F2fsFeature.ExtraAttr | F2fsFeature.Compression, F2fsFeatures.Parse("extra_attr, compression"));
        Assert.Equal(F2fsFeature.ReadOnly, F2fsFeatures.Parse("ro"));
        Assert.Equal(F2fsFeature.None, F2fsFeatures.Parse(string.Empty));
        Assert.Throws<ArgumentNullException>(() => F2fsFeatures.Parse(null!));
        foreach (var name in new[] { "blkzoned", "atomic_write", "device_alias", "bogus" })
        {
            Assert.Throws<FileSystemUnsupportedFeatureException>(() => F2fsFeatures.Parse(name));
        }
    }

    [Fact]
    public void Build_InvalidOptions_RejectedBeforeOutputAppears()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), "a");
        var imagePath = Path.Combine(temp.Path, "invalid.img");
        var token = TestContext.Current.CancellationToken;
        var invalid = new (F2fsOptions Options, Type Expected)[]
        {
            (new F2fsOptions { ImageSizeBytes = 0, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { Features = (F2fsFeature)0x2, CancellationToken = token }, typeof(FileSystemUnsupportedFeatureException)),
            (new F2fsOptions { Profile = (F2fsProfile)99, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { OverprovisionPercent = double.NaN, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { OverprovisionPercent = -1, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { Encoding = "utf16", CancellationToken = token }, typeof(FileSystemUnsupportedFeatureException)),
            (new F2fsOptions { CasefoldDirectories = ["dir"], CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions { CasefoldDirectories = ["../dir"], Features = F2fsFeature.Casefold, CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions { CompressionLogClusterSize = 3, CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions { EnableCompression = true, CompressionLogClusterSize = 1, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { EnableCompression = true, CompressionLogClusterSize = 2, CompressionMinBlocks = 4, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { EnableCompression = true, CompressionIncludeExtensions = ["txt"], CompressionExcludeExtensions = ["bin"], CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions { EnableCompression = true, CompressionAlgorithm = (CompressionAlgorithm)9, CancellationToken = token }, typeof(ArgumentOutOfRangeException)),
            (new F2fsOptions { EnableCompression = true, CompressionAlgorithm = CompressionAlgorithm.Lzorle, CancellationToken = token }, typeof(FileSystemUnsupportedFeatureException)),
            (new F2fsOptions { ColdExtensions = ["12345678"], CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions { HotExtensions = [""], CancellationToken = token }, typeof(ArgumentException)),
            (new F2fsOptions
            {
                FileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>
                {
                    ["a.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["bogus.name"] = [1] },
                },
                CancellationToken = token,
            }, typeof(FileSystemUnsupportedFeatureException)),
        };
        foreach (var (options, expected) in invalid)
        {
            var error = Assert.Throws(expected, () => F2fsBuilder.Build(source, imagePath, options));
            Assert.NotNull(error);
            Assert.False(File.Exists(imagePath));
        }
    }

    [Fact]
    public void Build_StandardProfile_AppliesIdentityFeaturesLayoutAndOwnership()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "data.txt"), "standard profile");
        var configPath = Path.Combine(temp.Path, "fs_config");
        File.WriteAllText(configPath, "data.txt 3000000000 4000000000 0640\n");
        var imagePath = Path.Combine(temp.Path, "standard.img");
        var uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var options = new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Features = F2fsFeatures.Parse("extra_attr,inode_crtime,lost_found,quota"),
            VolumeName = "stdvol",
            Uuid = uuid,
            BuildTime = BuildTimeSeconds,
            KernelVersion = KernelVersion,
            RootUid = 0x12345678,
            RootGid = 0x9ABCDEF0,
            OverprovisionPercent = 10,
            LargeNatBitmap = true,
            Trimmed = false,
            FsConfigPath = configPath,
            ImageSizeBytes = 96 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        };

        F2fsBuilder.Build(source, imagePath, options);

        var sb = F2fsSuperblock.FromBytes(ReadSuperblockBytes(imagePath));
        Assert.Equal("stdvol", sb.VolumeName);
        Assert.Equal(uuid.ToByteArray(true), sb.Uuid);
        Assert.Equal(0x388u, sb.Feature);
        Assert.Equal(0u, sb.ChecksumOffset);
        Assert.Equal([4u, 5u, 0u], sb.QuotaInodeNumbers);
        Assert.Equal(Encoding.UTF8.GetBytes(KernelVersion), sb.Version[..Encoding.UTF8.GetByteCount(KernelVersion)]);
        var cp = ReadCheckpoint(imagePath, sb.CpBlkaddr);
        Assert.NotEqual(0u, cp.CkptFlags & 0x400u);
        Assert.Equal(0u, cp.CkptFlags & 0x100u);
        Assert.Equal(192u, cp.ChecksumOffset);
        Assert.Equal(17u, cp.RsvdSegmentCount);
        Assert.Equal(23u, cp.OverprovSegmentCount);
        Assert.Equal(8704UL, cp.UserBlockCount);
        Assert.Equal(0x7A21C57FUL, cp.CheckpointVer);
        using var parser = new F2fsParser(imagePath);
        var entries = parser.ListEntriesWithRoot();
        var root = entries.Single(static entry => entry.Path == ".");
        Assert.Equal(0x12345678u, root.Uid);
        Assert.Equal(0x9ABCDEF0u, root.Gid);
        Assert.Equal((ushort)0x41ED, root.Mode);
        Assert.NotNull(root.Metadata);
        Assert.Equal(BuildTimeSeconds, root.Metadata!.ModificationTime!.Seconds);
        Assert.Equal(BuildTimeSeconds, root.Metadata.BirthTime!.Seconds);
        Assert.Equal(3u, root.Metadata.LinkCount);
        var file = entries.Single(static entry => entry.Path == "data.txt");
        Assert.Equal(3000000000u, file.Uid);
        Assert.Equal(4000000000u, file.Gid);
        Assert.Equal((ushort)(0x8000 | 0x1A0), file.Mode);
        Assert.Equal(BuildTimeSeconds, file.Metadata!.BirthTime!.Seconds);
        using var content = new MemoryStream();
        parser.ReadFile("data.txt", content, TestContext.Current.CancellationToken);
        Assert.Equal("standard profile"u8.ToArray(), content.ToArray());
    }

    [Fact]
    public void Build_AndroidProfile_ForcesDefaultFeaturesAndRootOwnership()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "data.txt"), "android profile");
        var imagePath = Path.Combine(temp.Path, "android.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            RootUid = 1234,
            RootGid = 5678,
            Uuid = Guid.Empty,
            BuildTime = BuildTimeSeconds,
            KernelVersion = KernelVersion,
            ImageSizeBytes = 96 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        var sb = F2fsSuperblock.FromBytes(ReadSuperblockBytes(imagePath));
        Assert.Equal(0x499u, sb.Feature);
        Assert.Equal(1, sb.HotExtensionCount);
        var cp = ReadCheckpoint(imagePath, sb.CpBlkaddr);
        Assert.NotEqual(0u, cp.CkptFlags & 0x100u);
        Assert.NotEqual(0u, cp.CkptFlags & 0x200u);
        var natBlock = ReadBlock(imagePath, sb.NatBlkaddr);
        var rootBlock = BlockAddress(natBlock, 3);
        var root = ReadBlock(imagePath, rootBlock);
        Assert.Equal((ushort)0x41ED, BinaryPrimitives.ReadUInt16LittleEndian(root.AsSpan(0)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(4)));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(8)));
    }

    [Fact]
    public void Build_CustomExtensionLists_AreAppendedAfterDefaultsAndDeduplicated()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var imagePath = Path.Combine(temp.Path, "extensions.img");
        F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            Uuid = Guid.Empty,
            BuildTime = BuildTimeSeconds,
            KernelVersion = KernelVersion,
            ColdExtensions = ["foo", "so", "bar"],
            HotExtensions = ["baz", "db", "vdi"],
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        });

        var raw = ReadSuperblockBytes(imagePath);
        Assert.Equal(38u, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(1148)));
        Assert.Equal((byte)5, raw[2757]);
        Assert.Equal("foo"u8.ToArray(), raw.AsSpan(1152 + 36 * 8, 3).ToArray());
        Assert.Equal("bar"u8.ToArray(), raw.AsSpan(1152 + 37 * 8, 3).ToArray());
        Assert.Equal("db"u8.ToArray(), raw.AsSpan(1152 + 38 * 8, 2).ToArray());
        Assert.Equal("vmdk"u8.ToArray(), raw.AsSpan(1152 + 39 * 8, 4).ToArray());
        Assert.Equal("vdi"u8.ToArray(), raw.AsSpan(1152 + 40 * 8, 3).ToArray());
        Assert.Equal("qcow2"u8.ToArray(), raw.AsSpan(1152 + 41 * 8, 5).ToArray());
        Assert.Equal("baz"u8.ToArray(), raw.AsSpan(1152 + 42 * 8, 3).ToArray());
    }

    [Fact]
    public void Build_TooManyExtensionEntries_RejectedWithoutPublishing()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var imagePath = Path.Combine(temp.Path, "too-many.img");
        var extensions = Enumerable.Range(0, 64).Select(static index => "e" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Throws<ArgumentException>(() => F2fsBuilder.Build(source, imagePath, new F2fsOptions
        {
            Profile = F2fsProfile.Standard,
            ColdExtensions = extensions,
            ImageSizeBytes = 64 * MiB,
            CancellationToken = TestContext.Current.CancellationToken,
        }));
        Assert.False(File.Exists(imagePath));
    }

    [Fact]
    public void PackingOptions_MapsAllOptionKeysOntoBuilderOptions()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var uuid = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["F2fsProfile"] = "Standard",
            ["F2fsFeatures"] = "extra_attr,casefold,compression",
            ["BlockSize"] = "4096",
            ["SegmentSize"] = "2097152",
            ["VolumeName"] = "packed",
            ["Uuid"] = uuid.ToString(),
            ["BuildTime"] = "1700000000",
            ["KernelVersion"] = "packed-kernel",
            ["EnableCompression"] = "1",
            ["CompressionAlgorithm"] = "Zstd",
            ["CompressionLogClusterSize"] = "3",
            ["CompressionMinBlocks"] = "2",
            ["CompressionReadOnly"] = "1",
            ["CompressionIncludeExtensions"] = "txt, bin",
            ["RootUid"] = "4000000000",
            ["RootGid"] = "4000000001",
            ["FakeSeed"] = "0",
            ["Trimmed"] = "0",
            ["OverprovisionPercent"] = "12.5",
            ["LargeNatBitmap"] = "1",
            ["F2fsEncoding"] = "utf8:strict",
            ["CasefoldDirectories"] = "one,two",
            ["ColdExtensions"] = "foo;bar",
            ["HotExtensions"] = "baz",
            ["FsConfigPath"] = "fs_config.txt",
            ["FileContextsPath"] = "file_contexts.txt",
        };
        var mapped = F2fsFormatHandler.CreatePackingOptions(source, values, false, 64 * MiB,
            TestContext.Current.CancellationToken);
        mapped.Validate();
        Assert.Equal(F2fsProfile.Standard, mapped.Profile);
        Assert.Equal(F2fsFeature.ExtraAttr | F2fsFeature.Casefold | F2fsFeature.Compression, mapped.Features);
        Assert.Equal("packed", mapped.VolumeName);
        Assert.Equal(uuid, mapped.Uuid);
        Assert.Equal(1_700_000_000, mapped.BuildTime);
        Assert.Equal("packed-kernel", mapped.KernelVersion);
        Assert.True(mapped.EnableCompression);
        Assert.Equal(CompressionAlgorithm.Zstd, mapped.CompressionAlgorithm);
        Assert.Equal(3, mapped.CompressionLogClusterSize);
        Assert.Equal(2, mapped.CompressionMinBlocks);
        Assert.True(mapped.CompressionReadOnly);
        Assert.Equal(["txt", "bin"], mapped.CompressionIncludeExtensions!.ToArray());
        Assert.Equal(4000000000u, mapped.RootUid);
        Assert.Equal(4000000001u, mapped.RootGid);
        Assert.False(mapped.FakeSeed);
        Assert.False(mapped.Trimmed);
        Assert.Equal(12.5, mapped.OverprovisionPercent);
        Assert.True(mapped.LargeNatBitmap);
        Assert.Equal("utf8:strict", mapped.Encoding);
        Assert.Equal(["one", "two"], mapped.CasefoldDirectories!.ToArray());
        Assert.Equal(["foo", "bar"], mapped.ColdExtensions!.ToArray());
        Assert.Equal(["baz"], mapped.HotExtensions!.ToArray());
        Assert.Equal("fs_config.txt", mapped.FsConfigPath);
        Assert.Equal("file_contexts.txt", mapped.FileContextsPath);
        Assert.Equal(64 * MiB, mapped.ImageSizeBytes);
    }

    [Fact]
    public void PackingOptions_InvalidValues_Rejected()
    {
        using var temp = new TempDirectory();
        var source = Path.Combine(temp.Path, "source");
        Directory.CreateDirectory(source);
        var token = TestContext.Current.CancellationToken;
        var cases = new (string Key, string Value)[]
        {
            ("CompressionAlgorithm", "Bogus"),
            ("Uuid", "not-a-guid"),
            ("BuildTime", "yesterday"),
            ("RootUid", "-1"),
            ("OverprovisionPercent", "NaN?"),
            ("F2fsProfile", "Unknown"),
            ("F2fsFeatures", "blkzoned"),
        };
        foreach (var (key, value) in cases)
        {
            Assert.ThrowsAny<Exception>(() => F2fsFormatHandler.CreatePackingOptions(source,
                new Dictionary<string, string>(StringComparer.Ordinal) { [key] = value }, false, null, token));
        }
    }

    private static uint BlockAddress(byte[] natBlock, uint nid)
        => BinaryPrimitives.ReadUInt32LittleEndian(natBlock.AsSpan(checked((int)nid * 9 + 5)));

    private static byte[] ReadBlock(string path, uint blockAddress)
    {
        var buffer = new byte[4096];
        using var stream = File.OpenRead(path);
        stream.Position = (long)blockAddress * 4096;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private static F2fsCheckpoint ReadCheckpoint(string path, uint cpBlkaddr)
    {
        var buffer = new byte[4096];
        using var stream = File.OpenRead(path);
        stream.Position = (long)cpBlkaddr * 4096;
        stream.ReadExactly(buffer);
        return F2fsCheckpoint.FromBytes(buffer);
    }

    private static byte[] ReadSuperblockBytes(string path)
    {
        var buffer = new byte[3072];
        using var stream = File.OpenRead(path);
        stream.Position = 1024;
        stream.ReadExactly(buffer);
        return buffer;
    }
}