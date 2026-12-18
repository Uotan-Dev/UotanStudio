using System.Buffers.Binary;
using System.IO.Compression;
using UotanStudio.Firmware.Application.Containers;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Hash.Crc32Ieee;
using UotanStudio.Services.Firmware;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Covers the recovery package shape whose ZIP wraps one GPT whole-disk <c>.bin</c> image: the disk image is expanded
/// into the primary GPT image, every partition as its own <c>.img</c> and the backup GPT image, carved in one
/// decompression pass from a copied container without a name collision, and recognized by the host as persistent
/// images.
/// <para>覆盖 ZIP 包裹单个 GPT 整盘 <c>.bin</c> 镜像的恢复包形态：整盘镜像被展开为主 GPT 镜像、每个分区各自
/// 的 <c>.img</c> 与备份 GPT 镜像，从已复制的容器一次解压切出且不发生同名冲突，并被宿主识别为可持久化镜像。</para>
/// </summary>
public sealed class RecoveryZipCompatTests : IDisposable
{
    private const string DiskMember = "android-desktop_signed_recovery_image.bin";
    private readonly TempDirectory _temp = new();

    public RecoveryZipCompatTests() => FirmwareFormatRegistry.RegisterAll();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    [InlineData(65536)]
    public void Analyze_ZipWrappingGptDiskBin_ExpandsIntoGptImagesAndAllPartitions(int blockSize)
    {
        var disk = GptReaderTests.CreateDisk(blockSize);
        var zip = WriteZip("recovery.zip", [(DiskMember, disk)]);
        var arrayBlocks = (16384 + blockSize - 1) / blockSize;
        var backupLba = 128 - 1 - arrayBlocks;

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Equal(ContainerKind.Zip, structure.Kind);
        Assert.Equal(3, structure.Entries.Count);
        var main = structure.Entries[0];
        Assert.Equal(DiskMember + "/gpt_main.img", main.Name);
        Assert.Equal("img", main.Format);
        Assert.Equal("gpt", main.InnerFormat);
        Assert.Equal((long)(2 + arrayBlocks) * blockSize, main.SizeBytes);
        Assert.False(main.FromPayload);
        var boot = structure.Entries[1];
        Assert.Equal(DiskMember + "/boot.img", boot.Name);
        Assert.Equal("img", boot.Format);
        Assert.Null(boot.InnerFormat);
        Assert.Equal(4L * blockSize, boot.SizeBytes);
        var backup = structure.Entries[2];
        Assert.Equal(DiskMember + "/gpt_backup.img", backup.Name);
        Assert.Equal("img", backup.Format);
        Assert.Equal("gpt", backup.InnerFormat);
        Assert.Equal((long)(128 - backupLba) * blockSize, backup.SizeBytes);
    }

    [Fact]
    public void Analyze_ZipWithTwoPartitions_OrdersAllPartitionsByDiskPosition()
    {
        var disk = GptReaderTests.CreateDisk(512);
        AddSecondPartition(disk, "system", 44, 47);
        var zip = WriteZip("two-partitions.zip", [(DiskMember, disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Equal([DiskMember + "/gpt_main.img", DiskMember + "/boot.img",
            DiskMember + "/system.img", DiskMember + "/gpt_backup.img"],
            structure.Entries.Select(entry => entry.Name).ToArray());
        Assert.Equal(4 * 512L, structure.Entries[2].SizeBytes);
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
    public void Analyze_ZipWithOverlappingPartitions_DoesNotListTheBin()
    {
        var disk = GptReaderTests.CreateDisk(512);
        AddSecondPartition(disk, "system", 42, 45);
        var zip = WriteZip("overlap.zip", [("disk.bin", disk)]);

        var structure = ContainerStructureAnalyzer.Analyze(zip);

        Assert.Empty(structure.Entries);
    }

    [Fact]
    public async Task ExtractAsync_CopiedZipContainer_CarvesAllGptImagesWithoutNameCollision()
    {
        var disk = GptReaderTests.CreateDisk(512);
        AddSecondPartition(disk, "system", 44, 47);
        var source = WriteZip("recovery-source.zip", [(DiskMember, disk)]);
        var images = Path.Combine(_temp.Path, "images");
        Directory.CreateDirectory(images);
        var copied = Path.Combine(images, "recovery.zip");
        File.Copy(source, copied);
        var structure = ContainerStructureAnalyzer.Analyze(copied);
        var selected = structure.Entries.Select(entry => entry.Name).ToArray();

        var result = await ContainerEntryExtractor.ExtractAsync(copied, selected, outputDirectory: images,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(4, result.OutputPaths.Count);
        var directory = Path.Combine(images, "recovery_unpacked");
        Assert.Equal(Path.Combine(directory, "gpt_main.img"), result.OutputPaths[0]);
        Assert.Equal(Path.Combine(directory, "boot.img"), result.OutputPaths[1]);
        Assert.Equal(Path.Combine(directory, "system.img"), result.OutputPaths[2]);
        Assert.Equal(Path.Combine(directory, "gpt_backup.img"), result.OutputPaths[3]);
        Assert.Equal(disk.AsSpan(0, 34 * 512).ToArray(), await File.ReadAllBytesAsync(result.OutputPaths[0], TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(40 * 512, 4 * 512).ToArray(), await File.ReadAllBytesAsync(result.OutputPaths[1], TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(44 * 512, 4 * 512).ToArray(), await File.ReadAllBytesAsync(result.OutputPaths[2], TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(95 * 512).ToArray(), await File.ReadAllBytesAsync(result.OutputPaths[3], TestContext.Current.CancellationToken));
        Assert.True(File.Exists(copied));
    }

    [Fact]
    public async Task ExtractAsync_GptZipMember_SinglePartitionSelectionWritesOnlyThatImage()
    {
        var disk = GptReaderTests.CreateDisk(512);
        var zip = WriteZip("single.zip", [(DiskMember, disk)]);
        var output = Path.Combine(_temp.Path, "single-out");

        var result = await ContainerEntryExtractor.ExtractAsync(zip, [DiskMember + "/boot.img"],
            outputDirectory: output, cancellationToken: TestContext.Current.CancellationToken);

        var written = Assert.Single(result.OutputPaths);
        Assert.Equal(Path.Combine(output, "single.zip", "boot.img"), written);
        Assert.Equal(disk.AsSpan(40 * 512, 4 * 512).ToArray(), await File.ReadAllBytesAsync(written, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(output, "single.zip", "gpt_main.img")));
        Assert.False(File.Exists(Path.Combine(output, "single.zip", "gpt_backup.img")));
    }

    [Fact]
    public async Task GptFormatHandler_UnpackAsync_CarvesPrimaryBackupAndEveryPartition()
    {
        var disk = GptReaderTests.CreateDisk(512);
        AddSecondPartition(disk, "system", 44, 47);
        var path = Path.Combine(_temp.Path, "android-desktop_signed_recovery_image.bin");
        await File.WriteAllBytesAsync(path, disk, TestContext.Current.CancellationToken);
        var output = Path.Combine(_temp.Path, "gpt-unpack");

        var result = await new GptFormatHandler().UnpackAsync(path, output,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.True(File.Exists(Path.Combine(output, "gpt-partitions.tsv")));
        Assert.Equal(disk.AsSpan(0, 34 * 512).ToArray(), await File.ReadAllBytesAsync(Path.Combine(output, "gpt_main.img"), TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(40 * 512, 4 * 512).ToArray(), await File.ReadAllBytesAsync(Path.Combine(output, "boot.img"), TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(44 * 512, 4 * 512).ToArray(), await File.ReadAllBytesAsync(Path.Combine(output, "system.img"), TestContext.Current.CancellationToken));
        Assert.Equal(disk.AsSpan(95 * 512).ToArray(), await File.ReadAllBytesAsync(Path.Combine(output, "gpt_backup.img"), TestContext.Current.CancellationToken));
        Assert.Contains(result.Entries, entry => entry.EndsWith("boot.img", StringComparison.Ordinal));
        Assert.Contains(result.Entries, entry => entry.EndsWith("gpt_backup.img", StringComparison.Ordinal));
    }

    [Fact]
    public void ImageInput_RecognizesExtractedGptDiskAsPersistableGptLabel()
    {
        var disk = GptReaderTests.CreateDisk(512);
        var path = Path.Combine(_temp.Path, DiskMember);
        File.WriteAllBytes(path, disk);

        var format = ImageInputService.ProbeFormat(path);

        Assert.Equal(ImageFormatKind.Gpt, format);
        Assert.Equal("gpt", ImageInputService.DetectFormat(path));
        Assert.Equal(ImageFormatKind.Gpt, ImageInputService.ParseFormatLabel("gpt"));
        Assert.True(ImageInputService.SupportsUnpack(path, format));
    }

    private static void AddSecondPartition(byte[] disk, string name, ulong firstLba, ulong lastLba)
    {
        var entry = disk.AsSpan(1024 + 128, 128);
        new Guid("0fc63daf-8483-4772-8e79-3d69d8477de4").TryWriteBytes(entry[..16]);
        new Guid("22222222-3333-4444-5555-666666666666").TryWriteBytes(entry[16..32]);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[32..], firstLba);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[40..], lastLba);
        System.Text.Encoding.Unicode.GetBytes(name, entry[56..]);
        GptReaderTests.FixArrays(disk);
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