using System.Buffers.Binary;
using System.IO.Compression;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Hash.Crc32Ieee;
using UotanStudio.Services.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Covers the recovery package shape whose ZIP wraps one GPT whole-disk <c>.bin</c> image: the disk image must be
/// listed by content only, extracted from a copied container without a name collision, and recognized by the host
/// as a persistent <c>gpt</c> image format.
/// <para>覆盖 ZIP 包裹单个 GPT 整盘 <c>.bin</c> 镜像的恢复包形态：整盘镜像必须仅凭内容列出，能从已复制的容器中
/// 提取且不发生同名冲突，并被宿主识别为可持久化的 <c>gpt</c> 镜像格式。</para>
/// </summary>
public sealed class RecoveryZipCompatTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public RecoveryZipCompatTests() => FirmwareFormatRegistry.RegisterAll();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    [InlineData(65536)]
    public void Analyze_ZipWrappingGptDiskBin_ListsTheDiskImageAsGpt(int blockSize)
    {
        var disk = GptReaderTests.CreateDisk(blockSize);
        var zip = WriteZip("recovery.zip", [("android-desktop_signed_recovery_image.bin", disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Equal(ContainerKind.Zip, structure.Kind);
        var entry = Assert.Single(structure.Entries);
        Assert.Equal("android-desktop_signed_recovery_image.bin", entry.Name);
        Assert.Equal("bin", entry.Format);
        Assert.Equal("gpt", entry.InnerFormat);
        Assert.Equal((long)disk.Length, entry.SizeBytes);
        Assert.False(entry.FromPayload);
    }

    [Fact]
    public void Analyze_ZipWithNonGptBin_DoesNotListItOrDisturbOtherMembers()
    {
        var random = new byte[64 * 1024];
        new Random(7).NextBytes(random);
        var ext4 = new byte[4096];
        ext4[0x438] = 0x53;
        ext4[0x439] = 0xEF;
        var zip = WriteZip("mixed.zip", [("modem.bin", random), ("system.img", ext4)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Equal(ContainerKind.Zip, structure.Kind);
        var entry = Assert.Single(structure.Entries);
        Assert.Equal("system.img", entry.Name);
        Assert.Equal("ext4", entry.InnerFormat);
    }

    [Fact]
    public void Analyze_ZipWithDamagedGptHeaderCrc_DoesNotListTheBin()
    {
        var disk = GptReaderTests.CreateDisk(512);
        disk[512 + 16] ^= 0xFF;
        var zip = WriteZip("damaged.zip", [("disk.bin", disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Equal(ContainerKind.Zip, structure.Kind);
        Assert.Empty(structure.Entries);
    }

    [Fact]
    public void Analyze_ZipWithGptSignatureOnly_DoesNotListTheBin()
    {
        var fake = new byte[128 * 512];
        "EFI PART"u8.CopyTo(fake.AsSpan(512));
        var zip = WriteZip("fake.zip", [("disk.bin", fake)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Empty(structure.Entries);
    }

    [Fact]
    public void Analyze_ZipWithCorruptedPartitionArray_DoesNotListTheBin()
    {
        var disk = GptReaderTests.CreateDisk(512);
        disk[2 * 512 + 56] ^= 0xFF;
        var zip = WriteZip("array-damaged.zip", [("disk.bin", disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Empty(structure.Entries);
    }

    [Fact]
    public void Analyze_ZipWithGptWithoutAnyPartition_DoesNotListTheBin()
    {
        var disk = GptReaderTests.CreateDisk(512, entryCount: 128, blockCount: 128);
        ClearPartitionEntries(disk);
        var zip = WriteZip("empty-table.zip", [("disk.bin", disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Empty(structure.Entries);
    }

    [Fact]
    public async Task ExtractAsync_CopiedZipContainer_WritesInnerImageBesideWithoutNameCollision()
    {
        var disk = GptReaderTests.CreateDisk(512);
        var source = WriteZip("recovery-source.zip", [("android-desktop_signed_recovery_image.bin", disk)]);
        var images = Path.Combine(_temp.Path, "images");
        Directory.CreateDirectory(images);
        var copied = Path.Combine(images, "recovery.zip");
        File.Copy(source, copied);

        var result = await ContainerEntryExtractor.ExtractAsync(copied,
            ["android-desktop_signed_recovery_image.bin"], outputDirectory: images,
            cancellationToken: TestContext.Current.CancellationToken);

        var written = Assert.Single(result.OutputPaths);
        Assert.True(File.Exists(written));
        Assert.Equal(Path.Combine(images, "recovery_unpacked", "android-desktop_signed_recovery_image.bin"), written);
        Assert.Equal(disk, await File.ReadAllBytesAsync(written, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(copied));
    }

    [Fact]
    public void ImageInput_RecognizesExtractedGptDiskAsPersistableGptLabel()
    {
        var disk = GptReaderTests.CreateDisk(512);
        var path = Path.Combine(_temp.Path, "android-desktop_signed_recovery_image.bin");
        File.WriteAllBytes(path, disk);

        var format = ImageInputService.ProbeFormat(path);

        Assert.Equal(ImageFormatKind.Gpt, format);
        Assert.Equal("gpt", ImageInputService.DetectFormat(path));
        Assert.Equal(ImageFormatKind.Gpt, ImageInputService.ParseFormatLabel("gpt"));
        Assert.True(ImageInputService.SupportsUnpack(path, format));
    }

    private static void ClearPartitionEntries(byte[] disk)
    {
        var entries = disk.AsSpan(2 * 512, 128 * 128);
        entries.Clear();
        var arrayCrc = Crc32Ieee.Compute(entries);
        BinaryPrimitives.WriteUInt32LittleEndian(disk.AsSpan(512 + 88), arrayCrc);
        var header = disk.AsSpan(512, 92);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 0);
        var headerCrc = Crc32Ieee.Compute(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], headerCrc);
    }

    private string WriteZip(string name, IReadOnlyList<(string Name, byte[] Data)> entries)
    {
        var path = Path.Combine(_temp.Path, name);
        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (entryName, data) in entries)
        {
            var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            entryStream.Write(data);
        }

        return path;
    }
}