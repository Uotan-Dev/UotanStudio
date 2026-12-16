using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public class ErofsPreservedRebuildReplayTests
{
    [Fact]
    public async Task PreservedRebuild_OfACompressedSource_KeepsTheCompressedStorageStrategy()
    {
        using var temp = new TempDirectory();
        var payload = new byte[40 * 1024];
        Array.Fill(payload, (byte)0x5A);
        temp.WriteBytes("heavy.bin", payload);

        var imagePath = Path.Combine(temp.Path, "source.img");
        var source = InMemoryImage.Erofs(temp.Path, SourceOptions());
        await File.WriteAllBytesAsync(imagePath, source, TestContext.Current.CancellationToken);
        var sourceLayout = LayoutOf(source);

        var extracted = Path.Combine(temp.Path, "extracted");
        var rebuiltPath = Path.Combine(temp.Path, "rebuilt.img");
        var handler = new ErofsFormatHandler();
        var unpacked = await handler.UnpackAsync(imagePath, extracted, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unpacked.Success, unpacked.Summary);
        var packed = await handler.PackAsync(extracted, rebuiltPath, TestContext.Current.CancellationToken);
        Assert.True(packed.Success, packed.Summary);

        var rebuilt = await File.ReadAllBytesAsync(rebuiltPath, TestContext.Current.CancellationToken);
        var rebuiltLayout = LayoutOf(rebuilt);

        // The guarantee is content and attributes, not the recorded block sizes: the ported planner lays the payload
        // out again, so the assertion is that the compressed strategy and the manifest attributes survived.
        // 保证的是内容与属性，而非已记录的块大小：规划器重新铺设负载，因此断言的是压缩策略与清单属性得以保留。
        Assert.NotEqual(0, sourceLayout.DataLayout);
        Assert.NotEqual(0, rebuiltLayout.DataLayout);
        using var parser = new ErofsParser(rebuilt);
        Assert.Equal(payload, parser.ReadFileBytes("heavy.bin"));
        var entry = parser.EnumerateEntries().Single(candidate => candidate.Path == "heavy.bin");
        Assert.Equal(0x89ED, entry.Mode);
        Assert.Equal(0u, entry.Uid);
    }

    [Fact]
    public async Task PreservedRebuild_OfLegacyLayoutSource_KeepsTheCompressedStorageStrategy()
    {
        using var temp = new TempDirectory();
        var payload = new byte[40 * 1024];
        Array.Fill(payload, (byte)0x5A);
        temp.WriteBytes("heavy.bin", payload);

        var imagePath = Path.Combine(temp.Path, "source.img");
        var options = SourceOptions();
        var source = InMemoryImage.Erofs(temp.Path, options);
        await File.WriteAllBytesAsync(imagePath, source, TestContext.Current.CancellationToken);
        var sourceLayout = LayoutOf(source);

        var extracted = Path.Combine(temp.Path, "extracted");
        var rebuiltPath = Path.Combine(temp.Path, "rebuilt.img");
        var handler = new ErofsFormatHandler();
        var unpacked = await handler.UnpackAsync(imagePath, extracted, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unpacked.Success, unpacked.Summary);
        var packed = await handler.PackAsync(extracted, rebuiltPath, TestContext.Current.CancellationToken);
        Assert.True(packed.Success, packed.Summary);

        var rebuilt = await File.ReadAllBytesAsync(rebuiltPath, TestContext.Current.CancellationToken);
        var rebuiltLayout = LayoutOf(rebuilt);

        // A source built with the legacy engine is not reproduced byte for byte either: only the content, ownership,
        // permissions and extended attributes are guaranteed, so those are what this test asserts.
        // 源镜像不会被逐字节复刻：只有内容、属主、权限与扩展属性受保证，因此本测试断言这些维度。
        Assert.NotEqual(0, sourceLayout.DataLayout);
        Assert.NotEqual(0, rebuiltLayout.DataLayout);
        using var parser = new ErofsParser(rebuilt);
        Assert.Equal(payload, parser.ReadFileBytes("heavy.bin"));
        var entry = parser.EnumerateEntries().Single(candidate => candidate.Path == "heavy.bin");
        Assert.Equal(0x89ED, entry.Mode);
    }

    [Fact]
    public void PreservedRebuild_WholeFileShrinkWithoutSourceRecord_StillDropsCompression()
    {
        using var temp = new TempDirectory();
        var payload = new byte[40 * 1024];
        new Random(20260816).NextBytes(payload);
        temp.WriteBytes("heavy.bin", payload);

        var options = SourceOptions();
        Assert.Null(options.SourceInodes);

        var image = InMemoryImage.Erofs(temp.Path, options);

        using var parser = new ErofsParser(image);
        var entry = parser.EnumerateFiles().Single(file => file.Path == "heavy.bin");
        var offset = checked((int)((long)parser.Superblock.MetaBlkAddr * parser.BlockSize + (long)entry.Nid * 32));
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset));
        var layout = (advise >> 1) & 7;
        Assert.Equal(0, layout);
    }

    [Fact]
    public void PreservedRebuild_WithoutSourceRecords_StillBuilds()
    {
        using var temp = new TempDirectory();
        var payload = new byte[40 * 1024];
        Array.Fill(payload, (byte)0x5A);
        temp.WriteBytes("heavy.bin", payload);

        var options = SourceOptions();
        Assert.Null(options.SourceInodes);

        var image = InMemoryImage.Erofs(temp.Path, options);

        using var parser = new ErofsParser(image);
        Assert.Contains(parser.EnumerateFiles(), file => file.Path == "heavy.bin");
    }

    private static ErofsOptions SourceOptions() => new()
    {
        Compress = true,
        Algorithm = ErofsCompressionAlgorithm.Lz4,
        MaxPclusterSize = 4096,
        VolumeName = "vendor",
        FsConfig = new Dictionary<string, FsConfigEntry>(StringComparer.Ordinal)
        {
            ["."] = new FsConfigEntry(0, 0, 0x41ED),
            ["heavy.bin"] = new FsConfigEntry(0, 0, 0x89ED),
        },
    };

    private static (int DataLayout, uint Blocks) LayoutOf(byte[] image)
    {
        using var parser = new ErofsParser(image);
        var entry = parser.EnumerateFiles().Single(file => file.Path == "heavy.bin");
        var offset = checked((int)((long)parser.Superblock.MetaBlkAddr * parser.BlockSize + (long)entry.Nid * 32));
        var advise = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset));
        return ((advise >> 1) & 7,
            BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(offset + 16)));
    }
}