using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadCompressionTests
{
    [Theory]
    [InlineData(CompressionAlgorithm.Lz4)]
    [InlineData(CompressionAlgorithm.Lzo)]
    [InlineData(CompressionAlgorithm.Zstd)]
    public void Parser_CompressedImageReadsContentForEachAlgorithm(CompressionAlgorithm algorithm)
    {
        using var temp = new TempDirectory();
        var content = F2fsReadFixture.BuildLargeContent();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("compressed.bin", content, mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("tiny.txt", "tiny\n"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var options = new F2fsSloadOptions
        {
            Compression = new F2fsSloadCompressionOptions
            {
                Enabled = true,
                Algorithm = algorithm switch
                {
                    CompressionAlgorithm.Lz4 => F2fsSloadCompressionAlgorithm.Lz4,
                    CompressionAlgorithm.Lzo => F2fsSloadCompressionAlgorithm.Lzo,
                    CompressionAlgorithm.Zstd => F2fsSloadCompressionAlgorithm.Zstd,
                    _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
                },
                LogClusterSize = 2,
                MinBlocks = 1,
            },
        };
        var image = F2fsReadFixture.BuildBytes(temp, "compress-" + algorithm, entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression, options);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        var entry = parser.ListFiles().Single(static item => item.Path == "compressed.bin");
        Assert.True((entry.Flags & F2fsInode.ComprFlag) != 0);
        Assert.Contains(algorithm, parser.ReadCompressionAlgorithms());
        using var output = new MemoryStream();
        parser.ReadFile("compressed.bin", output, TestContext.Current.CancellationToken);
        Assert.Equal(content, output.ToArray());
    }

    [Fact]
    public void Parser_LzorleAlgorithmId_UsesRleDecoderAndReadsContent()
    {
        using var temp = new TempDirectory();
        var content = F2fsReadFixture.BuildLargeContent();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("compressed.bin", content, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var options = new F2fsSloadOptions
        {
            Compression = new F2fsSloadCompressionOptions
            {
                Enabled = true,
                Algorithm = F2fsSloadCompressionAlgorithm.Lzo,
                LogClusterSize = 2,
                MinBlocks = 1,
            },
        };
        var image = F2fsReadFixture.BuildBytes(temp, "compress-lzorle", entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression, options);
        var block = F2fsReadFixture.NodeBlockOf(image, "compressed.bin");
        Assert.Equal((byte)0, image[checked((int)block * F2fsReadFixture.BlockSize + 392)]);
        F2fsReadFixture.PatchInodeAlgorithm(image, block, 3);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Contains(CompressionAlgorithm.Lzorle, parser.ReadCompressionAlgorithms());
        using var output = new MemoryStream();
        parser.ReadFile("compressed.bin", output, TestContext.Current.CancellationToken);
        Assert.Equal(content, output.ToArray());
    }

    [Fact]
    public void Parser_UnknownCompressionAlgorithmId_IsRejected()
    {
        using var temp = new TempDirectory();
        var content = F2fsReadFixture.BuildLargeContent();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("compressed.bin", content, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var options = new F2fsSloadOptions
        {
            Compression = new F2fsSloadCompressionOptions { Enabled = true, Algorithm = F2fsSloadCompressionAlgorithm.Lz4 },
        };
        var image = F2fsReadFixture.BuildBytes(temp, "compress-unknown", entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression, options);
        var block = F2fsReadFixture.NodeBlockOf(image, "compressed.bin");
        F2fsReadFixture.PatchInodeAlgorithm(image, block, 4);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(parser.ListFiles);
    }

    [Fact]
    public void Parser_CompressedClusterLengthBeyondReservedBlocks_IsRejected()
    {
        using var temp = new TempDirectory();
        var content = F2fsReadFixture.BuildLargeContent();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("compressed.bin", content, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var options = new F2fsSloadOptions
        {
            Compression = new F2fsSloadCompressionOptions { Enabled = true, Algorithm = F2fsSloadCompressionAlgorithm.Lz4 },
        };
        var image = F2fsReadFixture.BuildBytes(temp, "compress-corrupt", entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression, options);
        var block = F2fsReadFixture.NodeBlockOf(image, "compressed.bin");
        var inode = F2fsReadFixture.ReadInodeAt(image, block);
        var first = inode.Addr[inode.ExtraIsizeWords];
        var payload = inode.Addr[inode.ExtraIsizeWords + 1];
        Assert.Equal(F2fsNode.CompressAddr, first);
        F2fsReadFixture.Write32(image, checked((int)payload * F2fsReadFixture.BlockSize), 0x7FFF_FFFF);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("compressed.bin", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void CompressCluster_Lzorle_IsRejectedAsDecompressionOnly()
    {
        Assert.Throws<NotSupportedException>(() => F2fsCompression.CompressCluster("payload"u8, CompressionAlgorithm.Lzorle));
    }

    [Fact]
    public void DecompressCluster_LzorleZeroRun_DecodesRleBitstream()
    {
        var prefix = new byte[] { 0x41, 0x42, 0x43, 0x44 };
        const int zeroCount = 100;
        var run = zeroCount - 4;
        var payload = new List<byte> { 17, 1, 21, 0x41, 0x42, 0x43, 0x44, (byte)(0x18 | (run & 7)), 0xfc, 0xff, (byte)(run >> 3), 0x11, 0, 0 };
        var decoded = F2fsCompression.DecompressCluster(payload.ToArray(), CompressionAlgorithm.Lzorle, prefix.Length + zeroCount, prefix.Length + zeroCount);
        Assert.Equal(prefix.Length + zeroCount, decoded.Length);
        Assert.Equal(prefix, decoded.AsSpan(0, prefix.Length).ToArray());
        Assert.All(decoded.AsSpan(prefix.Length).ToArray(), static value => Assert.Equal(0, value));
    }

    [Fact]
    public void DecompressCluster_LzorleTruncatedRle_ThrowsInvalidData()
    {
        var payload = new byte[] { 17, 1, 21, 0x41, 0x42, 0x43, 0x44, 0x18, 0xfc, 0xff, 0x0c };
        Assert.ThrowsAny<InvalidDataException>(() => F2fsCompression.DecompressCluster(payload, CompressionAlgorithm.Lzorle, 104, 104));
    }
}