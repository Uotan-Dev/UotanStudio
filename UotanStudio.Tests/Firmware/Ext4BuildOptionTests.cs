using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4BuildOptionTests
{
    private const int SuperOffset = 1024;
    private const long BuildTime = 1_700_000_000;
    private static readonly byte[] TestUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];
    private static readonly byte[] TestHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];

    [Theory]
    [InlineData(1024, 0, 1, 8192, 8192)]
    [InlineData(2048, 1, 0, 16384, 4096)]
    [InlineData(4096, 2, 0, 32768, 2048)]
    public void Build_SupportedBlockSize_WritesGeometryAndRoundTrips(int blockSize, int expectedLog, int expectedFirstData, int expectedBlocksPerGroup, int expectedBlocks)
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "blocksize-" + blockSize, "alpha");
        var output = Path.Combine(temp.Path, "blocksize-" + blockSize + ".img");
        Ext4Builder.Build(source, output, CreateOptions(blockSize: blockSize, targetSizeBytes: 8L * 1024 * 1024));

        var image = File.ReadAllBytes(output);
        Assert.Equal(8L * 1024 * 1024, image.Length);
        Assert.Equal((uint)expectedLog, U32(image, SuperOffset + 0x18));
        Assert.Equal((uint)expectedFirstData, U32(image, SuperOffset + 0x14));
        Assert.Equal((uint)expectedBlocksPerGroup, U32(image, SuperOffset + 0x20));
        Assert.Equal((uint)expectedBlocks, U32(image, SuperOffset + 0x04));
        Assert.Equal(256, U16(image, SuperOffset + 0x58));

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var paths = parser.ListFiles().Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(["a.txt", "lost+found", "sub", "sub/b.txt"], paths);
        using var content = new MemoryStream();
        parser.ReadFile("a.txt", content);
        Assert.Equal("alpha", Encoding.UTF8.GetString(content.ToArray()));
    }

    [Theory]
    [InlineData(512)]
    [InlineData(1024)]
    public void Build_AlternativeInodeSize_RoundTripsAndStoresInlineCapabilityXattr(int inodeSize)
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "inode-" + inodeSize, "alpha", includePing: true);
        var fsConfig = Path.Combine(temp.Path, "inode-" + inodeSize + ".fs_config");
        File.WriteAllText(fsConfig, "/ 0 0 0755\n/lost+found 0 0 0700\n/system/a.txt 0 0 0644\n/system/sub 0 0 0755\n/system/sub/b.txt 0 0 0644\n/system/bin 0 0 0755\n/system/bin/ping 0 0 0755 capabilities=0x2000\n", new UTF8Encoding(false));
        var output = Path.Combine(temp.Path, "inode-" + inodeSize + ".img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            BlockSize = 4096,
            InodeSize = inodeSize,
            TargetSizeBytes = 8L * 1024 * 1024,
            FsConfigPath = fsConfig,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(inodeSize, U16(image, SuperOffset + 0x58));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "bin/ping");
        Assert.NotNull(entry.Xattrs);
        var capability = Assert.Contains("security.capability", entry.Xattrs);
        Assert.Equal(20, capability.Length);
        Assert.Equal(0x02000001U, BinaryPrimitives.ReadUInt32LittleEndian(capability.AsSpan(0, 4)));
        Assert.Equal(0x2000U, BinaryPrimitives.ReadUInt32LittleEndian(capability.AsSpan(4, 4)));
        var raw = ReadInode(image, entry.Inode);
        Assert.Equal((ushort)32, U16(raw, 0x80));
        Assert.Equal(0xEA020000U, U32(raw, 0xA0));
        Assert.Equal(0U, U32(raw, 0x68));
    }

    [Fact]
    public void Build_MinimalInodeSizeWithExtraIsizeCleared_RoundTrips()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "inode-128", "alpha");
        var output = Path.Combine(temp.Path, "inode-128.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            BlockSize = 4096,
            InodeSize = 128,
            Features = "^extra_isize",
            TargetSizeBytes = 8L * 1024 * 1024,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(128, U16(image, SuperOffset + 0x58));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var paths = parser.ListFiles().Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(["a.txt", "lost+found", "sub", "sub/b.txt"], paths);
        using var content = new MemoryStream();
        parser.ReadFile("sub/b.txt", content);
        Assert.Equal("beta", Encoding.UTF8.GetString(content.ToArray()));

        var reject = Path.Combine(temp.Path, "inode-128-reject.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options
            {
                InodeSize = 128,
                TargetSizeBytes = 8L * 1024 * 1024,
            }));
    }

    [Fact]
    public void Build_SparseSuper2WithTwoGroups_WritesBackupGroupAndSuperblock()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "sparse2", "alpha");
        var output = Path.Combine(temp.Path, "sparse2.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            BlockSize = 2048,
            Features = "sparse_super2",
            TargetSizeBytes = 17408L * 2048,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.NotEqual(0U, U32(image, SuperOffset + 0x5C) & 0x200U);
        Assert.Equal(0U, U32(image, SuperOffset + 0x24C));
        Assert.Equal(1U, U32(image, SuperOffset + 0x250));
        var backupOffset = 16384 * 2048;
        Assert.Equal(0xEF53, U16(image, backupOffset + 0x38));
        Assert.Equal(1, U16(image, backupOffset + 0x5A));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");

        var reject = Path.Combine(temp.Path, "sparse2-reject.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options
            {
                BlockSize = 1024,
                Features = "sparse_super2",
                TargetSizeBytes = 16L * 1024 * 1024,
            }));
        Assert.False(File.Exists(reject));
    }

    [Fact]
    public void Build_JournalBlocks_AppliesExplicitSizeAndRejectsOutOfRange()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "journal", "alpha");
        var output = Path.Combine(temp.Path, "journal.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 16L * 1024 * 1024,
            JournalBlocks = 1500,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(8U, U32(image, SuperOffset + 0xE0));
        var journal = ReadInode(image, 8);
        Assert.Equal(1500L * 4096, ReadInodeSize(journal));
        Assert.Equal(1500L * 8, ReadInodeBlocks(journal));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");

        var reject = Path.Combine(temp.Path, "journal-reject.img");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { TargetSizeBytes = 16L * 1024 * 1024, JournalBlocks = 500 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { TargetSizeBytes = 16L * 1024 * 1024, JournalBlocks = 0 }));
        Assert.Throws<InvalidOperationException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { TargetSizeBytes = 16L * 1024 * 1024, JournalBlocks = 2000 }));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { Features = "^has_journal", JournalBlocks = 1024 }));
        Assert.False(File.Exists(reject));
    }

    [Fact]
    public void Build_RaidStrideAndStripeWidth_ShiftsNonFlexTablesAndWritesSuperblock()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "raid", "alpha");
        var output = Path.Combine(temp.Path, "raid.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 16L * 1024 * 1024,
            RaidStride = 8,
            RaidStripeWidth = 32,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(8, U16(image, SuperOffset + 0x164));
        Assert.Equal(32U, U32(image, SuperOffset + 0x170));
        Assert.Equal(258U, U32(image, 4096));
        Assert.Equal(259U, U32(image, 4096 + 4));
        Assert.Equal(2U, U32(image, 4096 + 8));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");

        var reject = Path.Combine(temp.Path, "raid-reject.img");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { RaidStride = 70000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { RaidStride = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { RaidStripeWidth = 4_294_967_296L }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { RaidStripeWidth = -1 }));
    }

    [Fact]
    public void Build_ReservedUidGidAndFlexBgSize_WritesSuperblockFields()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "misc", "alpha");
        var output = Path.Combine(temp.Path, "misc.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 16L * 1024 * 1024,
            ReservedUid = 1000,
            ReservedGid = 2000,
            Features = "flex_bg",
            FlexBgSize = 4,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(1000, U16(image, SuperOffset + 0x50));
        Assert.Equal(2000, U16(image, SuperOffset + 0x52));
        Assert.Equal(2, image[SuperOffset + 0x174]);
        Assert.NotEqual(0U, U32(image, SuperOffset + 0x60) & 0x200U);
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");

        var reject = Path.Combine(temp.Path, "misc-reject.img");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { ReservedUid = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { ReservedUid = 70000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { ReservedGid = 70000 }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { Features = "flex_bg", FlexBgSize = 3 }));
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { FlexBgSize = 8 }));
    }

    [Fact]
    public void Build_TargetSizeTrim_TrimsTrailingPartialGroup()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "trim", "alpha");
        var output = Path.Combine(temp.Path, "trim.img");
        const long requestedBytes = (2 * 8192 + 40) * 1024L;
        Ext4Builder.Build(source, output, new Ext4Options
        {
            BlockSize = 1024,
            TargetSizeBytes = requestedBytes,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(16385L * 1024, image.Length);
        Assert.Equal(16385U, U32(image, SuperOffset + 0x04));
        Assert.Equal(163U, U32(image, SuperOffset + 0x08));
        Assert.Equal(4112U, U32(image, SuperOffset + 0x00));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");

        var unaligned = Path.Combine(temp.Path, "unaligned.img");
        Assert.Throws<ArgumentException>(() =>
            Ext4Builder.Build(source, unaligned, new Ext4Options
            {
                BlockSize = 1024,
                TargetSizeBytes = (8L * 1024 * 1024) + 512,
            }));
        Assert.False(File.Exists(unaligned));
    }

    [Fact]
    public void Build_InlineAndExternalXattrs_RoundTripAndRejectDisabledExtAttr()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "xattr", "alpha");
        var inlineValue = Encoding.UTF8.GetBytes("inline-value");
        var externalValue = new byte[600];
        for (var index = 0; index < externalValue.Length; index++)
        {
            externalValue[index] = (byte)(index % 251);
        }

        var output = Path.Combine(temp.Path, "xattr.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 8L * 1024 * 1024,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
            FileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>
            {
                ["a.txt"] = new Dictionary<string, byte[]>
                {
                    ["user.inline"] = inlineValue,
                    ["user.external"] = externalValue,
                },
            },
        });

        var image = File.ReadAllBytes(output);
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "a.txt");
        Assert.NotNull(entry.Xattrs);
        Assert.Equal(inlineValue, Assert.Contains("user.inline", entry.Xattrs));
        Assert.Equal(externalValue, Assert.Contains("user.external", entry.Xattrs));
        var raw = ReadInode(image, entry.Inode);
        Assert.NotEqual(0U, U32(raw, 0x68));
        Assert.Equal(0xEA020000U, U32(raw, 0xA0));

        var reject = Path.Combine(temp.Path, "xattr-reject.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options
            {
                Features = "^ext_attr",
                FileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>
                {
                    ["a.txt"] = new Dictionary<string, byte[]> { ["user.inline"] = inlineValue },
                },
            }));
    }

    [Fact]
    public void Build_EaInodeXattr_StoresLargeValueInDedicatedInodeAndRoundTrips()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "ea", "alpha");
        var largeValue = new byte[5000];
        for (var index = 0; index < largeValue.Length; index++)
        {
            largeValue[index] = (byte)((index * 37 + 11) % 251);
        }

        var output = Path.Combine(temp.Path, "ea.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = 8L * 1024 * 1024,
            Features = "ea_inode",
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
            FileXattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>
            {
                ["a.txt"] = new Dictionary<string, byte[]> { ["user.large"] = largeValue },
            },
        });

        var image = File.ReadAllBytes(output);
        Assert.NotEqual(0U, U32(image, SuperOffset + 0x60) & 0x400U);
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "a.txt");
        Assert.NotNull(entry.Xattrs);
        Assert.Equal(largeValue, Assert.Contains("user.large", entry.Xattrs));
        var raw = ReadInode(image, entry.Inode);
        Assert.Equal(0xEA020000U, U32(raw, 0xA0));
        var eaInodeNumber = U32(raw, 0xA4 + 4);
        Assert.NotEqual(0U, eaInodeNumber);
        var eaInode = ReadInode(image, eaInodeNumber);
        Assert.NotEqual(0U, U32(eaInode, 0x20) & 0x00200000U);
        Assert.Equal(5000L, ReadInodeSize(eaInode));
        Assert.Equal((ushort)0x8180, U16(eaInode, 0));
    }

    [Fact]
    public void Build_ProfileAndFeatureCommands_SelectModernAndClearBaselineFeatures()
    {
        using var temp = new TempDirectory();
        var source = CreateSource(temp, "features", "alpha");
        var output = Path.Combine(temp.Path, "features.img");
        Ext4Builder.Build(source, output, new Ext4Options
        {
            Features = "none,extents,filetype,metadata_csum",
            TargetSizeBytes = 8L * 1024 * 1024,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        });

        var image = File.ReadAllBytes(output);
        Assert.Equal(0U, U32(image, SuperOffset + 0x5C));
        Assert.Equal(0x40U | 0x02U, U32(image, SuperOffset + 0x60));
        Assert.Equal(0x400U, U32(image, SuperOffset + 0x64));
        Assert.Equal(0U, U32(image, SuperOffset + 0xE0));

        var reject = Path.Combine(temp.Path, "features-reject.img");
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            Ext4Builder.Build(source, reject, new Ext4Options { Features = "none" }));
    }

    private static Ext4Options CreateOptions(long? targetSizeBytes = null, int blockSize = 4096)
        => new()
        {
            BlockSize = blockSize,
            TargetSizeBytes = targetSizeBytes,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        };

    private static string CreateSource(TempDirectory temp, string name, string content, bool includePing = false)
    {
        var source = Path.Combine(temp.Path, name + "-src");
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "a.txt"), content);
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "sub", "b.txt"), "beta");
        if (includePing)
        {
            Directory.CreateDirectory(Path.Combine(source, "bin"));
            File.WriteAllText(Path.Combine(source, "bin", "ping"), "#!/bin/sh\nexit 0\n");
        }

        return source;
    }

    private static uint U32(byte[] image, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(offset, 4));

    private static ushort U16(byte[] image, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset, 2));

    private static long ReadInodeSize(byte[] inode)
        => (long)U32(inode, 0x04) | ((long)U32(inode, 0x6C) << 32);

    private static long ReadInodeBlocks(byte[] inode)
        => ((long)U16(inode, 0x74) << 32) | U32(inode, 0x1C);

    private static byte[] ReadInode(byte[] image, uint inodeNumber)
    {
        var blockSize = 1024 << (int)U32(image, SuperOffset + 0x18);
        var descriptorSize = U16(image, SuperOffset + 0xFE);
        if (descriptorSize == 0)
        {
            descriptorSize = 32;
        }

        var firstDataBlock = U32(image, SuperOffset + 0x14);
        var inodesPerGroup = U32(image, SuperOffset + 0x28);
        var inodeSize = U16(image, SuperOffset + 0x58);
        var group = (inodeNumber - 1) / inodesPerGroup;
        var gdtOffset = checked((int)((firstDataBlock + 1) * (uint)blockSize));
        var descriptorOffset = gdtOffset + checked((int)group * descriptorSize);
        var table = (long)U32(image, descriptorOffset + 8);
        if (descriptorSize >= 64)
        {
            table |= (long)U32(image, descriptorOffset + 40) << 32;
        }

        var index = (long)((inodeNumber - 1) % inodesPerGroup) * inodeSize;
        var offset = checked((int)(table * blockSize + index));
        return image.AsSpan(offset, inodeSize).ToArray();
    }
}