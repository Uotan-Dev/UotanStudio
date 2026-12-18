using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;
using Crc = UotanStudio.Hash.Crc32c.Crc32c;

namespace UotanStudio.Tests.Firmware;

public sealed class Ext4BuildFeatureTests
{
    private const int SuperOffset = 1024;
    private const long BlockSize4096 = 4096;
    private const long DefaultTargetSize = 16L * 1024 * 1024;
    private const long BuildTime = 1_700_000_000;
    private static readonly byte[] TestUuid = [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x33, 0x33, 0x44, 0x44, 0x55, 0x55, 0x55, 0x55, 0x55, 0x55];
    private static readonly byte[] TestHashSeed = [0xAA, 0xAA, 0xAA, 0xAA, 0xBB, 0xBB, 0xCC, 0xCC, 0xDD, 0xDD, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE, 0xEE];

    [Fact]
    public void Build_ModernProfile_WritesFeatureWordsDescriptorSizeAndChecksums()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "modern", new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));

        Assert.Equal(4096L * 4096, image.Length);
        Assert.Equal(0x103CU, U32(image, SuperOffset + 0x5C));
        Assert.Equal(0x22C2U, U32(image, SuperOffset + 0x60));
        Assert.Equal(0x46BU, U32(image, SuperOffset + 0x64));
        Assert.Equal(64, U16(image, SuperOffset + 0xFE));
        Assert.Equal(1, image[SuperOffset + 0x175]);
        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        Assert.Equal(seed, U32(image, SuperOffset + 0x270));
        Assert.Equal(Crc.Compute(image.AsSpan(SuperOffset, 0x3FC), 0xFFFFFFFFu), U32(image, SuperOffset + 0x3FC));
        Assert.Equal(4096U, U32(image, SuperOffset));
        Assert.Equal(4096U, U32(image, SuperOffset + 0x04));
        Assert.Equal(40U, U32(image, SuperOffset + 0x08));
        AssertGroupDescriptorChecksum(image, 0, seed);
        AssertInodeChecksum(image, 2, seed);
        AssertInodeChecksum(image, 8, seed);
        AssertDirectoryBlockChecksum(image, 2, seed);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "a.txt");
        Assert.Equal(Ext4Parser.Ext4EntryKind.File, entry.Kind);
        using var content = new MemoryStream();
        parser.ReadFile("a.txt", content);
        Assert.Equal("alpha", Encoding.UTF8.GetString(content.ToArray()));
    }

    [Fact]
    public void Build_ModernProfile_CreatesOrphanFileAndResizeInode()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "modern-special", new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));

        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        Assert.Equal(12U, U32(image, SuperOffset + 0x280));
        var orphan = ReadInode(image, 12);
        Assert.Equal((ushort)0x8180, U16(orphan, 0));
        Assert.Equal(1, U16(orphan, 0x1A));
        Assert.NotEqual(0U, U32(orphan, 0x20) & 0x00080000U);
        Assert.Equal(32L * 4096, ReadInodeSize(orphan));
        Assert.Equal(32L * 8, ReadInodeBlocks(orphan));
        var orphanBlockNumber = FirstExtentPhysical(orphan);
        var orphanBlock = image.AsSpan(checked((int)(orphanBlockNumber * 4096)), 4096).ToArray();
        Assert.Equal(0x0B10CA04U, U32(orphanBlock, 4096 - 8));
        Span<byte> orphanInodeBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(orphanInodeBytes, 12);
        Span<byte> orphanGenerationBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(orphanGenerationBytes, 0);
        Span<byte> orphanBlockBytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(orphanBlockBytes, (ulong)orphanBlockNumber);
        var orphanCrc = Crc.Compute(orphanInodeBytes, seed);
        orphanCrc = Crc.Compute(orphanGenerationBytes, orphanCrc);
        orphanCrc = Crc.Compute(orphanBlockBytes, orphanCrc);
        orphanCrc = Crc.Compute(orphanBlock.AsSpan(0, 4096 - 8), orphanCrc);
        Assert.Equal(orphanCrc, U32(orphanBlock, 4096 - 4));

        var resize = ReadInode(image, 7);
        Assert.Equal((ushort)0x8180, U16(resize, 0));
        Assert.Equal(1, U16(resize, 0x1A));
        const long addressesPerBlock = 4096 / 4;
        Assert.Equal((addressesPerBlock * addressesPerBlock + addressesPerBlock + 12) * 4096, ReadInodeSize(resize));
        var doubleIndirect = U32(resize, 0x28 + (13 * 4));
        Assert.NotEqual(0U, doubleIndirect);
        var dindir = image.AsSpan(checked((int)(doubleIndirect * 4096)), 4096).ToArray();
        Assert.Equal(2U, U32(dindir, 4));
        Assert.Equal(2L * 8, ReadInodeBlocks(resize));

        var journal = ReadInode(image, 8);
        Assert.Equal(1024L * 4096, ReadInodeSize(journal));
        Assert.Equal(1024L * 8, ReadInodeBlocks(journal));
    }

    [Fact]
    public void Build_ModernProfile_MultiGroup1024Blocks_PlacesFlexTablesAndBackupSuperblock()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "modern-flex", new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            BlockSize = 1024,
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source =>
        {
            File.WriteAllText(Path.Combine(source, "one.txt"), "one");
            Directory.CreateDirectory(Path.Combine(source, "dir"));
            File.WriteAllText(Path.Combine(source, "dir", "two.txt"), "two");
        });

        Assert.Equal(16L * 1024 * 1024, image.Length);
        Assert.Equal(0U, U32(image, SuperOffset + 0x18));
        Assert.Equal(1U, U32(image, SuperOffset + 0x14));
        Assert.Equal(8192U, U32(image, SuperOffset + 0x20));
        Assert.Equal(16384U, U32(image, SuperOffset + 0x04));
        Assert.Equal(4, image[SuperOffset + 0x174]);
        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        AssertGroupDescriptorChecksum(image, 0, seed);
        AssertGroupDescriptorChecksum(image, 1, seed);

        var gdtOffset = 2 * 1024;
        var group0BlockBitmap = U32(image, gdtOffset);
        var group1BlockBitmap = U32(image, gdtOffset + 64);
        var group0InodeBitmap = U32(image, gdtOffset + 4);
        var group1InodeBitmap = U32(image, gdtOffset + 64 + 4);
        var group0InodeTable = U32(image, gdtOffset + 8);
        var group1InodeTable = U32(image, gdtOffset + 64 + 8);
        var inodesPerGroup = U32(image, SuperOffset + 0x28);
        var inodeSize = U16(image, SuperOffset + 0x58);
        var inodeBlocksPerGroup = (int)(((long)inodesPerGroup * inodeSize + 1023) / 1024);
        Assert.Equal(group0BlockBitmap + 1, group1BlockBitmap);
        Assert.True(group0InodeBitmap < 8192);
        Assert.True(group1InodeBitmap < 8192);
        Assert.Equal(group0InodeTable + inodeBlocksPerGroup, group1InodeTable);
        Assert.True(group1InodeTable + inodeBlocksPerGroup <= 8192);

        var backupOffset = 8193 * 1024;
        Assert.Equal(0xEF53, U16(image, backupOffset + 0x38));
        Assert.Equal(1, U16(image, backupOffset + 0x5A));
        Assert.Equal(Crc.Compute(image.AsSpan(backupOffset, 0x3FC), 0xFFFFFFFFu), U32(image, backupOffset + 0x3FC));
        AssertInodeChecksum(image, 2, seed);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var paths = parser.ListFiles().Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(["dir", "dir/two.txt", "lost+found", "one.txt"], paths);
        using var content = new MemoryStream();
        parser.ReadFile("dir/two.txt", content);
        Assert.Equal("two", Encoding.UTF8.GetString(content.ToArray()));
    }

    [Fact]
    public void Build_MetadataCsumWithoutSeed_ValidatesChecksumsWith32ByteDescriptors()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "csum", new Ext4Options
        {
            TargetSizeBytes = DefaultTargetSize,
            Features = "metadata_csum",
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));

        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        Assert.Equal(0x2CU, U32(image, SuperOffset + 0x5C));
        Assert.Equal(0x42U, U32(image, SuperOffset + 0x60));
        Assert.Equal(0x46BU, U32(image, SuperOffset + 0x64));
        Assert.Equal(0, U16(image, SuperOffset + 0xFE));
        Assert.Equal(0U, U32(image, SuperOffset + 0x270));
        Assert.Equal(1, image[SuperOffset + 0x175]);
        Assert.Equal(Crc.Compute(image.AsSpan(SuperOffset, 0x3FC), 0xFFFFFFFFu), U32(image, SuperOffset + 0x3FC));
        AssertGroupDescriptorChecksum(image, 0, seed);
        AssertInodeChecksum(image, 2, seed);
        AssertDirectoryBlockChecksum(image, 2, seed);

        var descOffset = 4096;
        var blockBitmap = U32(image, descOffset);
        var inodeBitmap = U32(image, descOffset + 4);
        var blocksPerGroup = U32(image, SuperOffset + 0x20);
        var inodesPerGroup = U32(image, SuperOffset + 0x28);
        var blockBitmapData = image.AsSpan(checked((int)(blockBitmap * 4096)), checked((int)(blocksPerGroup / 8)));
        var inodeBitmapData = image.AsSpan(checked((int)(inodeBitmap * 4096)), checked((int)((inodesPerGroup + 7) / 8)));
        Assert.Equal((ushort)(Crc.Compute(blockBitmapData, seed) & 0xFFFF), U16(image, descOffset + 0x18));
        Assert.Equal((ushort)(Crc.Compute(inodeBitmapData, seed) & 0xFFFF), U16(image, descOffset + 0x1A));

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");
    }

    [Fact]
    public void Build_MetadataCsumSeed_StoresDerivedSeedAndUsesIt()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "csum-seed", new Ext4Options
        {
            TargetSizeBytes = DefaultTargetSize,
            Features = "metadata_csum,metadata_csum_seed",
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));

        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        Assert.NotEqual(0U, U32(image, SuperOffset + 0x60) & 0x2000U);
        Assert.Equal(seed, U32(image, SuperOffset + 0x270));
        Assert.Equal(Crc.Compute(image.AsSpan(SuperOffset, 0x3FC), 0xFFFFFFFFu), U32(image, SuperOffset + 0x3FC));
        AssertGroupDescriptorChecksum(image, 0, seed);
        AssertInodeChecksum(image, 2, seed);
        AssertDirectoryBlockChecksum(image, 2, seed);
    }

    [Fact]
    public void Build_ModernProfile_SparseFileTriggersExtentLeafChecksumAndRoundTrips()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "extent-leaf", new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source =>
        {
            using var file = new FileStream(Path.Combine(source, "sparse.bin"), FileMode.Create, FileAccess.Write);
            for (var index = 0; index < 9; index++)
            {
                file.Position = index * 2 * 4096L;
                file.WriteByte((byte)(index + 1));
            }

            file.SetLength(16 * 4096L + 1);
        });

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        var entry = Assert.Single(parser.ListFiles(), static entry => entry.Path == "sparse.bin");
        using var decoded = new MemoryStream();
        parser.ReadFile("sparse.bin", decoded);
        var bytes = decoded.ToArray();
        Assert.Equal(16 * 4096 + 1, bytes.Length);
        for (var index = 0; index < 9; index++)
        {
            Assert.Equal((byte)(index + 1), bytes[index * 2 * 4096]);
            if ((index * 2 * 4096) + 1 < bytes.Length)
            {
                Assert.Equal(0, bytes[index * 2 * 4096 + 1]);
            }
        }

        for (var index = 0; index < 16; index++)
        {
            var blockOffset = index * 4096;
            if (index % 2 == 0 && index < 18)
            {
                continue;
            }

            Assert.Equal(0, bytes[blockOffset]);
        }

        var inode = ReadInode(image, entry.Inode);
        Assert.Equal(1, U16(inode, 0x28 + 6));
        var leafPhysical = (long)U32(inode, 0x28 + 12 + 4) | ((long)U16(inode, 0x28 + 12 + 8) << 32);
        var leaf = image.AsSpan(checked((int)(leafPhysical * 4096)), 4096).ToArray();
        Assert.Equal(0xF30A, U16(leaf, 0));
        var maxEntries = U16(leaf, 4);
        var tailOffset = 12 + (maxEntries * 12);
        var seed = Crc.Compute(TestUuid, 0xFFFFFFFFu);
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, entry.Inode);
        var crc = Crc.Compute(word, seed);
        var generation = U32(inode, 0x64);
        BinaryPrimitives.WriteUInt32LittleEndian(word, generation);
        crc = Crc.Compute(word, crc);
        crc = Crc.Compute(leaf.AsSpan(0, tailOffset), crc);
        Assert.Equal(crc, U32(leaf, tailOffset));
    }

    [Fact]
    public void Build_JournalLess_ClearsJournalFieldsAndRoundTrips()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "journal-less", new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            Features = "^has_journal,^orphan_file",
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));

        Assert.Equal(0U, U32(image, SuperOffset + 0x5C) & 0x0004U);
        Assert.Equal(0U, U32(image, SuperOffset + 0x5C) & 0x1000U);
        Assert.Equal(0U, U32(image, SuperOffset + 0xE0));
        Assert.Equal(0U, U32(image, SuperOffset + 0x280));
        var journalInode = ReadInode(image, 8);
        Assert.Equal((ushort)0, U16(journalInode, 0));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");
    }

    [Fact]
    public void Build_ModernProfile_SameOptionsAndSource_ProduceIdenticalBytes()
    {
        using var temp = new TempDirectory();
        var options = new Ext4Options
        {
            Profile = Ext4Profile.Modern,
            TargetSizeBytes = DefaultTargetSize,
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        };
        var first = Build(temp, "deterministic-a", options, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));
        var second = Build(temp, "deterministic-b", options, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));
        Assert.Equal(first, second);
    }

    [Fact]
    public void Build_FeatureEdit_ClearsUninitBgAndRejectsUnsupportedCombinations()
    {
        using var temp = new TempDirectory();
        var image = Build(temp, "csum-clears-uninit", new Ext4Options
        {
            TargetSizeBytes = DefaultTargetSize,
            Features = "metadata_csum,uninit_bg",
            Uuid = TestUuid,
            HashSeed = TestHashSeed,
            BuildTime = BuildTime,
        }, static source => File.WriteAllText(Path.Combine(source, "a.txt"), "alpha"));
        Assert.Equal(0U, U32(image, SuperOffset + 0x64) & 0x10U);
        Assert.NotEqual(0U, U32(image, SuperOffset + 0x64) & 0x400U);

        var source = Path.Combine(temp.Path, "reject-src");
        Directory.CreateDirectory(source);
        var output = Path.Combine(temp.Path, "reject.img");
        var invalid = new[]
        {
            "unknown_feature",
            "bigalloc",
            "meta_bg",
            "inline_data",
            "encrypt",
            "casefold",
            "dirdata",
            "quota",
            "verity",
            "shared_blocks",
            "^extents",
            "metadata_csum_seed",
            "^has_journal,orphan_file",
            "orphan_file,^has_journal",
            "orphan_present",
            "resize_inode,^sparse_super",
        };
        foreach (var features in invalid)
        {
            Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
                Ext4Builder.Build(source, output, new Ext4Options
                {
                    Features = features,
                    TargetSizeBytes = DefaultTargetSize,
                }));
            Assert.False(File.Exists(output));
        }
    }

    private static byte[] Build(TempDirectory temp, string name, Ext4Options options, Action<string> populate)
    {
        var source = Path.Combine(temp.Path, name + "-src");
        Directory.CreateDirectory(source);
        populate(source);
        var output = Path.Combine(temp.Path, name + ".img");
        Ext4Builder.Build(source, output, options);
        return File.ReadAllBytes(output);
    }

    private static int BlockSize(byte[] image)
        => 1024 << (int)U32(image, SuperOffset + 0x18);

    private static uint U32(byte[] image, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(offset, 4));

    private static ushort U16(byte[] image, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset, 2));

    private static long ReadInodeSize(byte[] inode)
        => (long)U32(inode, 0x04) | ((long)U32(inode, 0x6C) << 32);

    private static long ReadInodeBlocks(byte[] inode)
        => ((long)U16(inode, 0x74) << 32) | U32(inode, 0x1C);

    private static byte[] ReadInode(byte[] image, uint inodeNumber)
    {
        var blockSize = BlockSize(image);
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

    private static long FirstExtentPhysical(byte[] inode)
    {
        var header = 0x28;
        Assert.Equal(0xF30A, U16(inode, header));
        var entries = U16(inode, header + 2);
        var depth = U16(inode, header + 6);
        Assert.True(entries >= 1);
        Assert.Equal(0, depth);
        var start = U32(inode, header + 12 + 8);
        var high = U16(inode, header + 12 + 6);
        return ((long)high << 32) | start;
    }

    private static void AssertInodeChecksum(byte[] image, uint inodeNumber, uint seed)
    {
        var raw = ReadInode(image, inodeNumber);
        var copy = (byte[])raw.Clone();
        var extraIsize = raw.Length >= 160 ? U16(raw, 0x80) : (ushort)0;
        var hasHigh = raw.Length > 128 && extraIsize >= 4;
        var storedLow = U16(copy, 0x7C);
        var storedHigh = hasHigh ? U16(copy, 0x82) : (ushort)0;
        copy[0x7C] = 0;
        copy[0x7D] = 0;
        if (hasHigh)
        {
            copy[0x82] = 0;
            copy[0x83] = 0;
        }

        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc.Compute(word, seed);
        crc = Crc.Compute(copy.AsSpan(0x64, 4), crc);
        crc = Crc.Compute(copy, crc);
        Assert.Equal((ushort)(crc & 0xFFFF), storedLow);
        if (hasHigh)
        {
            Assert.Equal((ushort)(crc >> 16), storedHigh);
        }
    }

    private static void AssertGroupDescriptorChecksum(byte[] image, int group, uint seed)
    {
        var blockSize = BlockSize(image);
        var descriptorSize = U16(image, SuperOffset + 0xFE);
        if (descriptorSize == 0)
        {
            descriptorSize = 32;
        }

        var firstDataBlock = U32(image, SuperOffset + 0x14);
        var gdtOffset = checked((int)((firstDataBlock + 1) * (uint)blockSize));
        var descriptorOffset = gdtOffset + (group * descriptorSize);
        var descriptor = image.AsSpan(descriptorOffset, descriptorSize).ToArray();
        var stored = U16(descriptor, 0x1E);
        descriptor[0x1E] = 0;
        descriptor[0x1F] = 0;
        Span<byte> groupBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(groupBytes, (uint)group);
        var crc = Crc.Compute(groupBytes, seed);
        crc = Crc.Compute(descriptor, crc);
        Assert.Equal((ushort)(crc & 0xFFFF), stored);
    }

    private static void AssertDirectoryBlockChecksum(byte[] image, uint inodeNumber, uint seed)
    {
        var blockSize = BlockSize(image);
        var raw = ReadInode(image, inodeNumber);
        var physical = FirstExtentPhysical(raw);
        var block = image.AsSpan(checked((int)(physical * blockSize)), blockSize).ToArray();
        var tail = blockSize - 12;
        Assert.Equal(0U, U32(block, tail));
        Assert.Equal(12, U16(block, tail + 4));
        Assert.Equal(0xDE00, U16(block, tail + 6));
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, inodeNumber);
        var crc = Crc.Compute(word, seed);
        BinaryPrimitives.WriteUInt32LittleEndian(word, U32(raw, 0x64));
        crc = Crc.Compute(word, crc);
        crc = Crc.Compute(block.AsSpan(0, tail), crc);
        Assert.Equal(crc, U32(block, tail + 8));
    }
}