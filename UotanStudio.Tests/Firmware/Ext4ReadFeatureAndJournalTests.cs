using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Journal;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class Ext4ReadFeatureAndJournalTests
{
    private const int SuperblockOffset = 1024;
    private const int CompatOffset = SuperblockOffset + 92;
    private const int IncompatOffset = SuperblockOffset + 96;
    private const int RoCompatOffset = SuperblockOffset + 100;
    private const uint IncompatCsumV3 = 0x10;
    private const uint IncompatAsyncCommit = 0x4;
    private const uint TagFlagLast = 0x8;

    [Theory]
    [InlineData(96, 0x1u)]
    [InlineData(96, 0x8u)]
    [InlineData(96, 0x100u)]
    [InlineData(96, 0x1000u)]
    [InlineData(96, 0x10000u)]
    [InlineData(96, 0x20000u)]
    [InlineData(92, 0x400u)]
    [InlineData(100, 0x80u)]
    [InlineData(100, 0x200u)]
    [InlineData(100, 0x4000u)]
    [InlineData(100, 0x8000u)]
    [InlineData(100, 0x10000u)]
    [InlineData(96, 0x40000000u)]
    public void Parser_UnsupportedFeatureBit_ThrowsFileSystemUnsupportedFeatureException(int offset, uint bit)
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, SuperblockOffset + offset,
            Ext4ReadTestSupport.ReadU32(image, SuperblockOffset + offset) | bit);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
        {
            using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
            _ = parser.ListFiles();
        });
    }

    [Fact]
    public void Parser_OrphanFileFeatureWithoutPendingOrphans_ReadsCleanImage()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, CompatOffset,
            Ext4ReadTestSupport.ReadU32(image, CompatOffset) | Ext4ReadTestSupport.FeatureCompatOrphanFile);
        Ext4ReadTestSupport.WriteU32(image, SuperblockOffset + 0x280, 11);
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));

        Assert.Contains(parser.ListFiles(), static entry => entry.Path == "a.txt");
    }

    [Fact]
    public void Parser_OrphanFileWithRecoveryRequired_ThrowsFileSystemUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, CompatOffset,
            Ext4ReadTestSupport.ReadU32(image, CompatOffset) | Ext4ReadTestSupport.FeatureCompatOrphanFile);
        Ext4ReadTestSupport.WriteU32(image, SuperblockOffset + 0x280, 11);
        SetRecover(image);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_PendingOrphanInodeList_ThrowsFileSystemUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, SuperblockOffset + 232, 11);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_RecoveryRequiredWithoutJournalFeature_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        SetRecover(image);
        Ext4ReadTestSupport.WriteU32(image, CompatOffset,
            Ext4ReadTestSupport.ReadU32(image, CompatOffset) & ~0x4u);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_DirtyJournalWithoutRecoveryRequest_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        WriteJournalSuperblock(image, geometry, journalStart, featureIncompat: 0, start: 1, sequence: 1, maxLen: 1024);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedJournalSuperblockChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        WriteJournalSuperblock(image, geometry, journalStart, IncompatCsumV3, start: 1, sequence: 1, maxLen: 1024);
        var checksumOffset = journalStart * geometry.BlockSize + JournalSuperblock.ChecksumFieldOffset;
        image[checksumOffset] ^= 0xFF;
        SetRecover(image);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedJournalDescriptorChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("journaled.bin", BuildPattern(0x11)));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        var target = FindPatternBlock(image, geometry, BuildPattern(0x11));
        var seed = WriteJournalSuperblock(image, geometry, journalStart, IncompatCsumV3, start: 1, sequence: 1, maxLen: 1024);
        WriteSignedDescriptor(image, geometry, journalStart, 1, 1, target, BuildPattern(0x22), IncompatCsumV3, seed, corruptDescriptor: true);
        WriteSignedCommit(image, geometry, journalStart, 3, 1, IncompatCsumV3, seed, corruptCommit: false);
        SetRecover(image);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedJournalTagChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("journaled.bin", BuildPattern(0x11)));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        var target = FindPatternBlock(image, geometry, BuildPattern(0x11));
        var seed = WriteJournalSuperblock(image, geometry, journalStart, IncompatCsumV3, start: 1, sequence: 1, maxLen: 1024);
        WriteSignedDescriptor(image, geometry, journalStart, 1, 1, target, BuildPattern(0x22), IncompatCsumV3, seed, corruptTag: true);
        WriteSignedCommit(image, geometry, journalStart, 3, 1, IncompatCsumV3, seed, corruptCommit: false);
        SetRecover(image);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_CorruptedJournalCommitChecksum_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("journaled.bin", BuildPattern(0x11)));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        var target = FindPatternBlock(image, geometry, BuildPattern(0x11));
        var seed = WriteJournalSuperblock(image, geometry, journalStart, IncompatCsumV3, start: 1, sequence: 1, maxLen: 1024);
        WriteSignedDescriptor(image, geometry, journalStart, 1, 1, target, BuildPattern(0x22), IncompatCsumV3, seed);
        WriteSignedCommit(image, geometry, journalStart, 3, 1, IncompatCsumV3, seed, corruptCommit: true);
        SetRecover(image);

        Assert.Throws<FileSystemCorruptedException>(() => CreateParser(image));
    }

    [Fact]
    public void Parser_AsyncCommitCheckedJournal_ReplaysCommittedTransaction()
    {
        using var temp = new TempDirectory();
        var disk = BuildPattern(0x11);
        var journaled = BuildPattern(0x22);
        var image = Ext4ReadTestSupport.BuildImage(temp, ("journaled.bin", disk));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        var target = FindPatternBlock(image, geometry, disk);
        var featureIncompat = IncompatCsumV3 | IncompatAsyncCommit;
        var seed = WriteJournalSuperblock(image, geometry, journalStart, featureIncompat, start: 1, sequence: 1, maxLen: 1024);
        WriteSignedDescriptor(image, geometry, journalStart, 1, 1, target, journaled, featureIncompat, seed);
        WriteSignedCommit(image, geometry, journalStart, 3, 1, featureIncompat, seed, corruptCommit: false);
        SetRecover(image);

        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        Assert.Equal(journaled, ReadFile(parser, "journaled.bin"));
        Assert.Equal(disk, image.AsSpan(target * geometry.BlockSize, geometry.BlockSize).ToArray());
    }

    [Fact]
    public void Parser_FastCommitJournalFeature_ThrowsFileSystemUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        var geometry = Ext4ReadTestSupport.ReadGeometry(image);
        var journalStart = Ext4ReadTestSupport.LocateJournalStart(image, geometry);
        WriteJournalSuperblock(image, geometry, journalStart, JournalSuperblock.FeatureIncompatFastCommit,
            start: 1, sequence: 1, maxLen: 1024);
        SetRecover(image);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() => CreateParser(image));
    }

    private static void SetRecover(byte[] image)
        => Ext4ReadTestSupport.WriteU32(image, IncompatOffset,
            Ext4ReadTestSupport.ReadU32(image, IncompatOffset) | Ext4ReadTestSupport.FeatureIncompatRecover);

    private static void CreateParser(byte[] image)
    {
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false));
        _ = parser.ListFiles();
    }

    private static byte[] ReadFile(Ext4Parser parser, string path)
    {
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }

    private static byte[] BuildPattern(byte seed)
    {
        var data = new byte[4096];
        for (var index = 0; index < data.Length; index++)
        {
            data[index] = unchecked((byte)(seed + index * 7));
        }

        return data;
    }

    private static int FindPatternBlock(byte[] image, Ext4ReadTestSupport.Geometry geometry, byte[] pattern)
    {
        for (var block = 0; block * geometry.BlockSize + geometry.BlockSize <= image.Length; block++)
        {
            if (image.AsSpan(block * geometry.BlockSize, geometry.BlockSize).SequenceEqual(pattern))
            {
                return block;
            }
        }

        throw new InvalidOperationException("Pattern block not found.");
    }

    private static uint WriteJournalSuperblock(byte[] image, Ext4ReadTestSupport.Geometry geometry,
        int journalStart, uint featureIncompat, uint start, uint sequence, uint maxLen)
    {
        var blockSize = geometry.BlockSize;
        var original = image.AsSpan(journalStart * blockSize, blockSize);
        var uuid = original.Slice(0x30, 16).ToArray();
        var block = new byte[blockSize];
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0, 4), JournalSuperblock.Magic);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(4, 4), JournalSuperblock.BlockTypeSuperblockV2);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x0C, 4), (uint)blockSize);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x10, 4), maxLen);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x14, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x18, 4), sequence);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x1C, 4), start);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x28, 4), featureIncompat);
        uuid.CopyTo(block, 0x30);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(0x40, 4), 1);
        if ((featureIncompat & (JournalSuperblock.FeatureIncompatCsumV2 | JournalSuperblock.FeatureIncompatCsumV3)) != 0)
        {
            block[JournalSuperblock.ChecksumTypeOffset] = JournalSuperblock.ChecksumTypeCrc32c;
            var crc = Crc32c.Compute(block.AsSpan(0, 0xFC), Crc32c.InitialSeed);
            Span<byte> zeros = stackalloc byte[4];
            crc = Crc32c.Compute(zeros, crc);
            crc = Crc32c.Compute(block.AsSpan(0x100, 0x400 - 0x100), crc);
            BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(JournalSuperblock.ChecksumFieldOffset, 4), crc);
        }

        block.CopyTo(image, journalStart * blockSize);
        return Crc32c.Compute(uuid, Crc32c.InitialSeed);
    }

    private static void WriteSignedDescriptor(byte[] image, Ext4ReadTestSupport.Geometry geometry,
        int journalStart, int logOffset, uint sequence, long targetBlock, byte[] data, uint featureIncompat,
        uint seed, bool corruptDescriptor = false, bool corruptTag = false)
    {
        var blockSize = geometry.BlockSize;
        var descriptor = new byte[blockSize];
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(0, 4), JournalSuperblock.Magic);
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(8, 4), sequence);
        var offset = JournalSuperblock.HeaderSize;
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(offset, 4), (uint)targetBlock);
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(offset + 4, 4), TagFlagLast);
        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(offset + 8, 4), (uint)(targetBlock >> 32));
        Span<byte> sequenceBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(sequenceBytes, sequence);
        var tagCrc = Crc32c.Compute(sequenceBytes, seed);
        tagCrc = Crc32c.Compute(data, tagCrc);
        if (corruptTag)
        {
            tagCrc ^= 0xFF;
        }

        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(offset + 12, 4), tagCrc);
        var tailOffset = blockSize - 4;
        var crc = Crc32c.Compute(descriptor.AsSpan(0, tailOffset), seed);
        Span<byte> zeros = stackalloc byte[4];
        crc = Crc32c.Compute(zeros, crc);
        if (corruptDescriptor)
        {
            crc ^= 0xFF;
        }

        BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(tailOffset, 4), crc);
        descriptor.CopyTo(image, (journalStart + logOffset) * blockSize);
        data.CopyTo(image, (journalStart + logOffset + 1) * blockSize);
    }

    private static void WriteSignedCommit(byte[] image, Ext4ReadTestSupport.Geometry geometry,
        int journalStart, int logOffset, uint sequence, uint featureIncompat, uint seed, bool corruptCommit)
    {
        var blockSize = geometry.BlockSize;
        var commit = new byte[blockSize];
        BinaryPrimitives.WriteUInt32BigEndian(commit.AsSpan(0, 4), JournalSuperblock.Magic);
        BinaryPrimitives.WriteUInt32BigEndian(commit.AsSpan(4, 4), 2);
        BinaryPrimitives.WriteUInt32BigEndian(commit.AsSpan(8, 4), sequence);
        var crc = Crc32c.Compute(commit.AsSpan(0, 16), seed);
        Span<byte> zeros = stackalloc byte[4];
        crc = Crc32c.Compute(zeros, crc);
        crc = Crc32c.Compute(commit.AsSpan(20, blockSize - 20), crc);
        if (corruptCommit)
        {
            crc ^= 0xFF;
        }

        BinaryPrimitives.WriteUInt32BigEndian(commit.AsSpan(16, 4), crc);
        commit.CopyTo(image, (journalStart + logOffset) * blockSize);
    }
}