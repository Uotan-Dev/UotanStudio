using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Hash.Crc32c;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsLclusterAdviseTests
{
    private const int BlockSize = 4096;
    private const int IndexRowSize = 8;
    private const int FullIndexStart = ZErofsMapHeader.Size + 8;

    [Fact]
    public void ValidateAdvise_BitFourteenSet_ThrowsFileSystemCorruptedException()
    {
        var entry = new ZErofsLclusterIndex((ushort)(1 << 14), 0, 0);

        Assert.Throws<FileSystemCorruptedException>(entry.ValidateAdvise);
    }

    [Fact]
    public void ValidateAdvise_D0CblkCntAdviseBit_IsAccepted()
    {
        var entry = new ZErofsLclusterIndex(ZErofsLclusterIndex.LiD0CblkCnt, 0, 0);

        entry.ValidateAdvise();

        Assert.True(entry.HasD0CblkCntAdvise);
    }

    [Fact]
    public void ValidateAdvise_PartialRefBit_IsAccepted()
    {
        var entry = new ZErofsLclusterIndex(
            (ushort)(ZErofsLclusterIndex.LiPartialRef | ZErofsLclusterIndex.LclusterTypeHead1), 0, 0);

        entry.ValidateAdvise();

        Assert.True(entry.IsPartial);
        Assert.True(entry.IsHead1);
    }

    [Fact]
    public void CompressedBlockCount_Delta0WithMarker_ReturnsBlockCount()
    {
        Assert.Equal(3, ZErofsLclusterIndex.CompressedBlockCount((ushort)(ZErofsLclusterIndex.LiD0CblkCnt | 3)));
        Assert.Equal(0, ZErofsLclusterIndex.CompressedBlockCount(7));
    }

    [Fact]
    public void DumpIndexClusters_IndexRowWithBitFourteenAdvise_ThrowsFileSystemCorruptedException()
    {
        var image = BuildFullIndexImage(out var headerOffset);
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan((int)headerOffset + FullIndexStart));
        BinaryPrimitives.WriteUInt16LittleEndian(
            image.AsSpan((int)headerOffset + FullIndexStart), (ushort)(advise | (1 << 14)));
        RepairSuperblockChecksum(image);

        using var parser = new ErofsParser(image);

        Assert.Throws<FileSystemCorruptedException>(() => parser.DumpIndexClusters("data.bin"));
    }

    [Fact]
    public void DumpIndexClusters_IndexRowWithPartialRefAdvise_Parses()
    {
        var image = BuildFullIndexImage(out var headerOffset);
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan((int)headerOffset + FullIndexStart));
        BinaryPrimitives.WriteUInt16LittleEndian(
            image.AsSpan((int)headerOffset + FullIndexStart), (ushort)(advise | ZErofsLclusterIndex.LiPartialRef));
        RepairSuperblockChecksum(image);

        using var parser = new ErofsParser(image);

        Assert.NotEmpty(parser.DumpIndexClusters("data.bin"));
    }

    [Fact]
    public void DumpIndexClusters_NonHeadDelta0WithCblkCntMarker_ConvertsDeltaToHeadDistance()
    {
        var image = BuildBigPclusterImage(out var headerOffset);
        int nonHead;
        using (var probe = new ErofsParser(image))
        {
            var rows = probe.DumpIndexClusters("data.bin");
            nonHead = rows.FindIndex(row => row.Type == ZErofsLclusterIndex.LclusterTypeNonHead);
        }

        Assert.True(nonHead >= 0, "the fixture produced no NONHEAD full index row");
        var delta0Offset = (int)headerOffset + FullIndexStart + nonHead * IndexRowSize + 4;
        BinaryPrimitives.WriteUInt16LittleEndian(
            image.AsSpan(delta0Offset), (ushort)(ZErofsLclusterIndex.LiD0CblkCnt | 3));
        RepairSuperblockChecksum(image);

        using var parser = new ErofsParser(image);
        var patched = parser.DumpIndexClusters("data.bin");

        Assert.Equal(ZErofsLclusterIndex.LclusterTypeNonHead, patched[nonHead].Type);
        Assert.Equal(1u, patched[nonHead].Delta0);
    }

    private static byte[] BuildFullIndexImage(out long headerOffset)
    {
        using var source = new TempDirectory();
        source.Write("data.bin", string.Concat(Enumerable.Repeat("The quick brown fox jumps over the lazy dog. ", 400)));
        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = true,
            SuperblockChecksum = false,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            UseLegacyCompressionIndexes = true,
        });
        using var parser = new ErofsParser(image);
        headerOffset = parser.CompressedMapHeaderOffset("data.bin");
        return image;
    }

    private static byte[] BuildBigPclusterImage(out long headerOffset)
    {
        using var source = new TempDirectory();
        var tile = new byte[128];
        new Random(20261011).NextBytes(tile);
        var payload = new byte[16 * BlockSize];
        for (var offset = 0; offset < payload.Length; offset += tile.Length)
        {
            tile.AsSpan(0, Math.Min(tile.Length, payload.Length - offset)).CopyTo(payload.AsSpan(offset));
        }

        source.WriteBytes("data.bin", payload);
        var image = InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = true,
            SuperblockChecksum = false,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = 2 * BlockSize,
            UseLegacyCompressionIndexes = true,
        });
        using var parser = new ErofsParser(image);
        headerOffset = parser.CompressedMapHeaderOffset("data.bin");
        return image;
    }
    private const uint SuperblockChecksumSeed = 0x5045B54A;

    private static void RepairSuperblockChecksum(byte[] image)
    {
        var superblock = ErofsSuperblock.FromImage(image);
        if (!superblock.HasCompatChecksum)
        {
            return;
        }

        var windowLength = Math.Min(
            superblock.BlockSize - ErofsSuperblock.SuperblockOffset,
            image.Length - ErofsSuperblock.SuperblockOffset);
        var crc = Crc32c.Compute(
            image.AsSpan(ErofsSuperblock.SuperblockOffset + 8, windowLength - 8), SuperblockChecksumSeed);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(ErofsSuperblock.SuperblockOffset + 4), crc);
    }
}