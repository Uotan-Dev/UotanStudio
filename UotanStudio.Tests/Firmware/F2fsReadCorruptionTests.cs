using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadCorruptionTests
{
    [Fact]
    public void Parser_TruncatedImage_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "truncated", F2fsReadFixture.PlainEntries());
        var truncated = image.AsSpan(0, image.Length - F2fsReadFixture.BlockSize).ToArray();
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(truncated, writable: false)));
    }

    [Fact]
    public void Parser_InvalidSectorGeometry_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "sector-geometry", F2fsReadFixture.PlainEntries());
        F2fsReadFixture.Write32(image, F2fsSuperblock.SuperblockOffset + 8, 10);
        Assert.Throws<FileSystemCorruptedException>(() => new F2fsParser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_InlineXattrSizeOutOfRange_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "inline-xattr-size", F2fsReadFixture.PlainEntries(),
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.FlexibleInlineXattr);
        var block = F2fsReadFixture.NodeBlockOf(image, "hello.txt");
        var offset = checked((int)block * F2fsReadFixture.BlockSize);
        image[offset + 3] |= 0x01;
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(offset + 362), ushort.MaxValue);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(parser.ListFiles);
    }

    [Fact]
    public void Parser_InlineDataSizeBeyondCapacity_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "inline-data-size", F2fsReadFixture.PlainEntries());
        var block = F2fsReadFixture.NodeBlockOf(image, "hello.txt");
        var inode = F2fsReadFixture.ReadInodeAt(image, block);
        Assert.True(inode.HasInlineData);
        F2fsReadFixture.Write64(image, checked((int)block * F2fsReadFixture.BlockSize + 16), (ulong)inode.MaxInlineData + 1);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("hello.txt", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Parser_DataBlockAddressOutsideMainArea_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "data-block-address", F2fsReadFixture.PlainEntries());
        var block = F2fsReadFixture.NodeBlockOf(image, "large.bin");
        var inode = F2fsReadFixture.ReadInodeAt(image, block);
        var offset = checked((int)block * F2fsReadFixture.BlockSize);
        if (inode.Extent.IsValid)
        {
            F2fsReadFixture.Write32(image, offset + 352, 1);
        }
        else
        {
            F2fsReadFixture.Write32(image, offset + 360 + inode.ExtraIsizeWords * 4, 1);
        }

        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("large.bin", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Parser_TruncatedCompressedPayload_ThrowsCorruption()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("compressed.bin", F2fsReadFixture.BuildLargeContent(), mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var options = new F2fsSloadOptions
        {
            Compression = new F2fsSloadCompressionOptions { Enabled = true, Algorithm = F2fsSloadCompressionAlgorithm.Lz4 },
        };
        var image = F2fsReadFixture.BuildBytes(temp, "compressed-truncated", entries,
            F2fsPlannerFeature.ExtraAttr | F2fsPlannerFeature.Compression, options);
        var block = F2fsReadFixture.NodeBlockOf(image, "compressed.bin");
        var inode = F2fsReadFixture.ReadInodeAt(image, block);
        var payload = inode.Addr[inode.ExtraIsizeWords + 1];
        F2fsReadFixture.Write32(image, checked((int)payload * F2fsReadFixture.BlockSize), 5000);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("compressed.bin", new MemoryStream(), TestContext.Current.CancellationToken));
    }
}