using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsReadValidationTests : IDisposable
{
    private const int BlockSize = 4096;

    private const ulong PinnedBuildTime = 1_700_000_000UL;

    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "uotan-erofs-read-validation-" + Guid.NewGuid().ToString("N"));

    public ErofsReadValidationTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void Constructor_SuperblockUnknownIncompatBit_Rejects()
    {
        var image = BuildPlainImage(("a.txt", "payload"u8.ToArray()));
        BinaryPrimitives.WriteUInt32LittleEndian(
            image.AsSpan(ErofsSuperblock.SuperblockOffset + 80, 4),
            BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(ErofsSuperblock.SuperblockOffset + 80, 4)) | 0x200u);

        var exception = Assert.Throws<FormatException>(() => new ErofsParser(image));

        Assert.Contains("unknown incompatible feature bits", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_DeclaredExtraDevicesWithoutDeviceTable_Rejects()
    {
        var image = BuildPlainImage(("a.txt", "payload"u8.ToArray()));
        BinaryPrimitives.WriteUInt16LittleEndian(
            image.AsSpan(ErofsSuperblock.SuperblockOffset + 86, 2), 1);

        var exception = Assert.Throws<FileSystemCorruptedException>(() => new ErofsParser(image));

        Assert.Contains("device table", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadContent_DeclaredExtraDevicesWithoutStreams_RejectsWhileMetadataRemainsReadable()
    {
        var image = BuildPlainImage(("a.txt", "payload"u8.ToArray()));
        DeclareOneExtraDevice(image);
        using var parser = new ErofsParser(image);

        Assert.Equal(BlockSize, parser.BlockSize);
        var exception = Assert.Throws<FileSystemUnsupportedFeatureException>(parser.EnumerateFiles);
        Assert.Contains("extra device", exception.Message, StringComparison.Ordinal);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() => parser.ReadFileBytes("a.txt"));
        using var maintenance = new MemoryStream();
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            parser.ReadInodeDataForMaintenance(0, maintenance));

        using var primary = new MemoryStream(image, writable: false);
        using var extra = new MemoryStream(new byte[1024]);
        using var withDevices = new ErofsParser(new Stream[] { primary, extra });
        Assert.Equal("a.txt", Assert.Single(withDevices.EnumerateFiles()).Path);
    }

    [Fact]
    public void ReadFile_UnknownCompressedAlgorithmId_RejectsBeforeDecode()
    {
        var image = BuildCompressedImage();
        var headerOffset = MapHeaderOffset(image);
        image[headerOffset + 6] = (byte)((image[headerOffset + 6] & 0xF0) | 4);
        using var parser = new ErofsParser(image);

        var exception = Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            parser.ReadFileBytes("data.bin"));

        Assert.Contains("algorithm ids 4", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFile_UnknownMapHeaderAdviseBit_Rejects()
    {
        var image = BuildCompressedImage();
        var headerOffset = MapHeaderOffset(image);
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(headerOffset + 4, 2));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(headerOffset + 4, 2), (ushort)(advise | 0x0080));
        using var parser = new ErofsParser(image);

        var exception = Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            parser.ReadFileBytes("data.bin"));

        Assert.Contains("advise bits 0x0080", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFile_ChunkShiftBeyondBlockWindow_Rejects()
    {
        using var source = new TempDirectory();
        source.WriteBytes("data.bin", Enumerable.Repeat((byte)0x33, 2 * BlockSize).ToArray());
        var options = new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = false,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = BlockSize,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = PinnedBuildTime,
            ChunkSize = BlockSize,
        };
        var image = InMemoryImage.Erofs(source.Path, options);
        using (var original = new ErofsParser(image))
        {
            var entry = Assert.Single(original.EnumerateFiles());
            var superblock = ErofsSuperblock.FromImage(image);
            var inodeOffset = superblock.GetInodeOffset(entry.Nid);
            var chunkFormat = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan((int)inodeOffset + 16, 2));
            BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan((int)inodeOffset + 16, 2),
                (ushort)((chunkFormat & ~ErofsInode.ChunkFormatBlkBitsMask) | 0x1F));
        }

        using var parser = new ErofsParser(image);
        var exception = Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            parser.ReadFileBytes("data.bin"));

        Assert.Contains("chunk size shift 31", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadFile_InterlacedPlainPcluster_RotatesBytesWithinTheBlock()
    {
        var (image, payload) = BuildInterlacedPlainImage();
        using var parser = new ErofsParser(image);

        var value = parser.ReadFileBytes("f");

        Assert.Equal(payload, value);
    }

    [Fact]
    public void ReadFile_InterlacedPlainPclusterWithInlinePclusterCombination_Rejects()
    {
        var (image, _) = BuildInterlacedPlainImage();
        var headerOffset = MapHeaderOffset(image, "f");
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(headerOffset + 4, 2));
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(headerOffset + 4, 2),
            (ushort)(advise | ZErofsMapHeader.AdviseInlinePcluster));
        using var parser = new ErofsParser(image);

        var exception = Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            parser.ReadFileBytes("f"));

        Assert.Contains("Interlaced plain pcluster", exception.Message, StringComparison.Ordinal);
    }

    private byte[] BuildPlainImage((string Path, byte[] Content) file)
    {
        using var source = new TempDirectory();
        source.WriteBytes(file.Path, file.Content);
        return InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = false,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = PinnedBuildTime,
        });
    }

    private static void DeclareOneExtraDevice(byte[] image)
    {
        var superblockOffset = ErofsSuperblock.SuperblockOffset;
        var incompat = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(superblockOffset + 80, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(
            image.AsSpan(superblockOffset + 80, 4), incompat | ErofsSuperblock.IncompatDeviceTable);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(superblockOffset + 86, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(superblockOffset + 88, 2), 0);
        var slot = new ErofsDeviceSlot { Blocks = 1, UniAddr = 0 };
        slot.WriteTo(image.AsSpan(0, ErofsDeviceSlot.Size));
    }

    private byte[] BuildCompressedImage()
    {
        using var source = new TempDirectory();
        var payload = new byte[40_000];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i % 23);
        }

        source.WriteBytes("data.bin", payload);
        return InMemoryImage.Erofs(source.Path, new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = true,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = BlockSize,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = PinnedBuildTime,
        });
    }

    private static int MapHeaderOffset(byte[] image, string path = "data.bin")
    {
        using var parser = new ErofsParser(image);
        return checked((int)parser.CompressedMapHeaderOffset(path));
    }

    private static (byte[] Image, byte[] Payload) BuildInterlacedPlainImage()
    {
        const int prefixLength = 4219;
        const int totalLength = 4319;
        const int plainOffset = 123;
        const int headerOffset = BlockSize + 64;
        var payload = new byte[totalLength];
        for (var i = 0; i < prefixLength; i++)
        {
            payload[i] = (byte)(i % 17);
        }

        for (var i = prefixLength; i < totalLength; i++)
        {
            payload[i] = (byte)(0x80 + i - prefixLength);
        }

        var maximum = ErofsCompression.MaximumOutputSize(prefixLength);
        var compressed = new byte[maximum];
        var compressedLength = ErofsCompression.Compress(payload, 0, prefixLength, compressed, 0, maximum, 1);
        Assert.InRange(compressedLength, 1, BlockSize);
        Assert.NotEqual(0, compressed[0]);
        var image = new byte[BlockSize * 5];
        new ErofsSuperblock
        {
            MagicValue = ErofsSuperblock.Magic,
            BlockSizeBits = 12,
            RootNid = 0,
            Inos = 2,
            Blocks = 5,
            MetaBlkAddr = 1,
        }.WriteTo(image.AsSpan(ErofsSuperblock.SuperblockOffset, ErofsSuperblock.SuperblockSize));
        new ErofsInode
        {
            IFormat = ErofsInode.DataLayoutFlat,
            DataLayout = ErofsDataLayout.Flat,
            Mode = ErofsInode.ModeDirectory | 0x1ED,
            Size = BlockSize,
            Idata = new ErofsFlatIdata { BlockAddress = 2 },
            Nlink = 2,
        }.WriteTo(image.AsSpan(BlockSize, ErofsInode.CompactSize));
        new ErofsInode
        {
            IFormat = ErofsInode.DataLayoutCompressed,
            DataLayout = ErofsDataLayout.Compressed,
            Mode = ErofsInode.ModeRegularFile | 0x1A4,
            Size = totalLength,
            Idata = new ErofsCompressedIdata { Blocks = 2 },
            Nlink = 1,
        }.WriteTo(image.AsSpan(BlockSize + ErofsInode.CompactSize, ErofsInode.CompactSize));
        new ZErofsMapHeader(0, ZErofsMapHeader.AdviseInterlacedPcluster, 0, 0)
            .WriteTo(image.AsSpan(headerOffset, ZErofsMapHeader.Size));
        new ZErofsLclusterIndex(1, 0, 3).WriteTo(image.AsSpan(headerOffset + 8 + 8, ZErofsLclusterIndex.Size));
        new ZErofsLclusterIndex(0, plainOffset, 4)
            .WriteTo(image.AsSpan(headerOffset + 8 + 8 + ZErofsLclusterIndex.Size, ZErofsLclusterIndex.Size));
        var directory = 2 * BlockSize;
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(directory), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(directory + 8), 12);
        image[directory + 10] = ErofsInode.FileTypeRegularFile;
        image[directory + 12] = (byte)'f';
        compressed.AsSpan(0, compressedLength).CopyTo(
            image.AsSpan(3 * BlockSize + BlockSize - compressedLength));
        image.AsSpan(4 * BlockSize, BlockSize).Fill(0xCC);
        payload.AsSpan(prefixLength, totalLength - prefixLength).CopyTo(
            image.AsSpan(4 * BlockSize + plainOffset));
        return (image, payload);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}