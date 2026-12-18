using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.FileSystem.Ext4.Builder;
using UotanStudio.FileSystem.Ext4.Maintenance;
using UotanStudio.Firmware.Application.Formats;
using UotanStudio.Firmware.Formats.Sparse;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

[Collection("Workspace state")]
public sealed class Ext4MaintenanceResizeTests
{
    private const int BlockSize = 4096;
    private const long DefaultTargetSize = 16L * 1024 * 1024;
    private const long MultiGroupTargetSize = 136L * 1024 * 1024;

    [Fact]
    public async Task MinimizeAsync_BuiltImage_ShrinksToUsedBlocksAndPreservesContent()
    {
        using var temp = new TempDirectory();
        var payload = new byte[96 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 29 + 11);
        }

        var image = BuildImage(temp, "min-source.img", DefaultTargetSize, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "hello minimized\n");
            Directory.CreateDirectory(Path.Combine(source, "sub"));
            File.WriteAllText(Path.Combine(source, "sub", "inner.txt"), "inner minimized\n");
            File.WriteAllBytes(Path.Combine(source, "payload.bin"), payload);
        });
        var output = Path.Combine(temp.Path, "min-result.img");

        var result = await Ext4ImageMaintenance.MinimizeAsync(image, output,
            cancellationToken: TestContext.Current.CancellationToken);

        var originalBlocks = DefaultTargetSize / BlockSize;
        Assert.Equal(originalBlocks, result.OriginalBlockCount);
        Assert.InRange(result.ResultBlockCount, 1L, originalBlocks - 1);
        Assert.Equal(result.ResultBlockCount * BlockSize, result.ResultSizeBytes);
        Assert.Equal(result.ResultSizeBytes, new FileInfo(output).Length);
        Assert.True(result.IsClean);

        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);

        using (var parser = new Ext4Parser(output))
        {
            Assert.Equal(result.ResultSizeBytes, parser.PartitionSize);
            Assert.Equal("hello minimized\n", ReadEntryText(parser, "hello.txt"));
            Assert.Equal("inner minimized\n", ReadEntryText(parser, "sub/inner.txt"));
            Assert.Equal(payload, ReadEntryBytes(parser, "payload.bin"));
        }

        var dump = await Ext4ImageMaintenance.DumpAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(result.ResultBlockCount, dump.Geometry.BlockCount);
        Assert.Equal(0L, dump.Statistics.FreeBlocks);
        Assert.True(dump.Statistics.FreeInodes > 0);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(output).AsSpan(1024 + 0x0C, 4)));
    }

    [Fact]
    public async Task MinimizeAsync_MultiGroupImage_DropsUnusedTrailingGroups()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "multigroup-source.img", MultiGroupTargetSize, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "multi group minimized\n");
            Directory.CreateDirectory(Path.Combine(source, "dir"));
            File.WriteAllText(Path.Combine(source, "dir", "child.txt"), "child\n");
        });
        var output = Path.Combine(temp.Path, "multigroup-min.img");

        var result = await Ext4ImageMaintenance.MinimizeAsync(image, output,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(MultiGroupTargetSize / BlockSize, result.OriginalBlockCount);
        Assert.True(result.ResultBlockCount < 32768);
        Assert.True(result.IsClean);
        var dump = await Ext4ImageMaintenance.DumpAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, dump.Geometry.GroupCount);
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
        using var parser = new Ext4Parser(output);
        Assert.Equal("multi group minimized\n", ReadEntryText(parser, "hello.txt"));
        Assert.Equal("child\n", ReadEntryText(parser, "dir/child.txt"));
    }

    [Fact]
    public async Task ResizeAsync_GrowWithinGroup_ExtendsFilesystemAndPreservesContent()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "grow-source.img", DefaultTargetSize, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "grow payload\n");
        });
        var output = Path.Combine(temp.Path, "grow-result.img");
        long targetSize = 24L * 1024 * 1024;

        var result = await Ext4ImageMaintenance.ResizeAsync(image, output, targetSize,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(DefaultTargetSize / BlockSize, result.OriginalBlockCount);
        Assert.Equal(targetSize / BlockSize, result.ResultBlockCount);
        Assert.Equal(targetSize, result.ResultSizeBytes);
        Assert.Equal(targetSize, new FileInfo(output).Length);
        Assert.True(result.IsClean);
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
        var dump = await Ext4ImageMaintenance.DumpAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(targetSize / BlockSize, dump.Geometry.BlockCount);
        Assert.Equal(1, dump.Geometry.GroupCount);
        using var parser = new Ext4Parser(output);
        Assert.Equal(targetSize, parser.PartitionSize);
        Assert.Equal("grow payload\n", ReadEntryText(parser, "hello.txt"));
    }

    [Fact]
    public async Task ResizeAsync_GrowAcrossGroups_CreatesNewGroupMetadataAndBackups()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "grow-groups-source.img", DefaultTargetSize, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "across groups\n");
        });
        var output = Path.Combine(temp.Path, "grow-groups-result.img");
        var targetBlocks = 32768L + 512;
        var targetSize = targetBlocks * BlockSize;

        var result = await Ext4ImageMaintenance.ResizeAsync(image, output, targetSize,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(targetBlocks, result.ResultBlockCount);
        Assert.Equal(targetSize, new FileInfo(output).Length);
        Assert.True(result.IsClean);
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
        var dump = await Ext4ImageMaintenance.DumpAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, dump.Geometry.GroupCount);
        Assert.Equal(targetBlocks, dump.Geometry.BlockCount);
        Assert.Equal(2, dump.Groups.Count);
        Assert.Equal(32768, dump.Groups[1].FirstBlock);
        Assert.True(dump.Groups[1].FreeBlocks > 0);
        Assert.True(dump.Groups[1].FreeInodes > 0);

        using (var stream = File.OpenRead(output))
        {
            stream.Position = 32768L * BlockSize + 0x38;
            Span<byte> magic = stackalloc byte[2];
            stream.ReadExactly(magic);
            Assert.Equal((ushort)0xEF53, BinaryPrimitives.ReadUInt16LittleEndian(magic));
            stream.Position = 32768L * BlockSize + 0x5A;
            Span<byte> groupNumber = stackalloc byte[2];
            stream.ReadExactly(groupNumber);
            Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(groupNumber));
        }

        using var parser = new Ext4Parser(output);
        Assert.Equal(targetSize, parser.PartitionSize);
        Assert.Equal("across groups\n", ReadEntryText(parser, "hello.txt"));
        Assert.Contains(parser.ListFiles(), entry => entry.Path == "lost+found");
    }

    [Fact]
    public async Task ResizeAsync_ShrinkToRequestedSize_RelocatesAndKeepsContent()
    {
        using var temp = new TempDirectory();
        var payload = new byte[128 * 1024];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)(i * 17 + 5);
        }

        var image = BuildImage(temp, "shrink-source.img", 24L * 1024 * 1024, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "shrink payload\n");
            File.WriteAllBytes(Path.Combine(source, "payload.bin"), payload);
        });
        var minimalPath = Path.Combine(temp.Path, "minimal-reference.img");
        var minimal = await Ext4ImageMaintenance.MinimizeAsync(image, minimalPath,
            cancellationToken: TestContext.Current.CancellationToken);
        var targetBlocks = minimal.ResultBlockCount + 100;
        var output = Path.Combine(temp.Path, "shrink-result.img");

        var result = await Ext4ImageMaintenance.ResizeAsync(image, output, targetBlocks * BlockSize,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(targetBlocks, result.ResultBlockCount);
        Assert.Equal(100L * BlockSize, result.ResultSizeBytes - minimal.ResultSizeBytes);
        Assert.True(result.IsClean);
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
        using var parser = new Ext4Parser(output);
        Assert.Equal("shrink payload\n", ReadEntryText(parser, "hello.txt"));
        Assert.Equal(payload, ReadEntryBytes(parser, "payload.bin"));
    }

    [Fact]
    public async Task ResizeAsync_BelowMinimumOrUnaligned_PreservesExistingTarget()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "reject-source.img", DefaultTargetSize, source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "reject payload\n"));
        var minimalPath = Path.Combine(temp.Path, "minimal-reference.img");
        var minimal = await Ext4ImageMaintenance.MinimizeAsync(image, minimalPath,
            cancellationToken: TestContext.Current.CancellationToken);
        var output = Path.Combine(temp.Path, "existing-target.img");
        var sentinel = "existing-target-bytes"u8.ToArray();
        File.WriteAllBytes(output, sentinel);

        var belowMinimum = (minimal.ResultBlockCount - 1) * BlockSize;
        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            Ext4ImageMaintenance.ResizeAsync(image, output, belowMinimum, TestContext.Current.CancellationToken));
        Assert.Equal(sentinel, File.ReadAllBytes(output));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Ext4ImageMaintenance.ResizeAsync(image, output, BlockSize + 1, TestContext.Current.CancellationToken));
        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task MinimizeAsync_RepairBeforeResize_FixesCorruptionBeforeShrinking()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "repair-min-source.img", DefaultTargetSize, source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "repair minimize\n"));
        var inode = FindInode(image, "hello.txt");
        WriteUInt16(image, InodeOffset(image, inode) + 0x1A, 11);
        var rejectedOutput = Path.Combine(temp.Path, "rejected.img");
        var sentinel = "must-stay"u8.ToArray();
        File.WriteAllBytes(rejectedOutput, sentinel);

        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            Ext4ImageMaintenance.MinimizeAsync(image, rejectedOutput, repairBeforeResize: false,
                TestContext.Current.CancellationToken));
        Assert.Equal(sentinel, File.ReadAllBytes(rejectedOutput));

        var output = Path.Combine(temp.Path, "repaired-min.img");
        var result = await Ext4ImageMaintenance.MinimizeAsync(image, output, repairBeforeResize: true,
            TestContext.Current.CancellationToken);
        Assert.True(result.IsClean);
        Assert.True(result.ResultBlockCount < result.OriginalBlockCount);
        using var parser = new Ext4Parser(output);
        Assert.Equal("repair minimize\n", ReadEntryText(parser, "hello.txt"));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(output).AsSpan(InodeOffset(output, inode) + 0x1A, 2)));
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
    }

    [Fact]
    public async Task MinimizeAsync_Cancellation_PreservesExistingTarget()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "cancel-min-source.img", DefaultTargetSize, source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "cancel minimize\n"));
        var output = Path.Combine(temp.Path, "cancel-target.img");
        var sentinel = "cancel-target-bytes"u8.ToArray();
        File.WriteAllBytes(output, sentinel);
        using var cts = new CancellationTokenSource();
        var options = new Ext4MaintenanceOptions
        {
            Progress = new ActionProgress(progress =>
            {
                if (progress.Stage == "resize")
                {
                    cts.Cancel();
                }
            }),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Ext4ImageMaintenance.MinimizeAsync(image, output, repairBeforeResize: false, options, cts.Token));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task MinimizeAsync_SparseInput_ProducesRawMinimizedImage()
    {
        FirmwareFormatRegistry.RegisterAll();
        using var temp = new TempDirectory();
        var raw = BuildImage(temp, "sparse-min-source.img", DefaultTargetSize, source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "sparse minimize\n");
        });
        var sparse = Path.Combine(temp.Path, "sparse-min-source.simg");
        var handler = new SparseFormatHandler();
        var packed = await handler.PackAsync(raw, sparse, TestContext.Current.CancellationToken);
        Assert.True(packed.Success);
        var output = Path.Combine(temp.Path, "sparse-min-result.img");

        var result = await Ext4ImageMaintenance.MinimizeAsync(sparse, output,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsClean);
        Assert.True(result.ResultSizeBytes < DefaultTargetSize);
        Assert.Equal(result.ResultSizeBytes, new FileInfo(output).Length);
        var outputBytes = File.ReadAllBytes(output);
        Assert.Equal((ushort)0xEF53, BinaryPrimitives.ReadUInt16LittleEndian(outputBytes.AsSpan(1024 + 56, 2)));
        var check = await Ext4ImageMaintenance.CheckAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);
        using var parser = new Ext4Parser(output);
        Assert.Equal("sparse minimize\n", ReadEntryText(parser, "hello.txt"));
    }

    private static string BuildImage(TempDirectory temp, string name, long targetSize, Action<string> populate)
    {
        var source = Path.Combine(temp.Path, "src-" + Path.GetFileNameWithoutExtension(name));
        Directory.CreateDirectory(source);
        populate(source);
        var output = Path.Combine(temp.Path, name);
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = targetSize,
            CancellationToken = TestContext.Current.CancellationToken,
        });
        return output;
    }

    private static uint FindInode(string imagePath, string path)
    {
        using var parser = new Ext4Parser(imagePath);
        return parser.ListFiles().Single(entry => entry.Path == path).Inode;
    }

    private static int InodeOffset(string imagePath, uint inodeNumber)
    {
        using var parser = new Ext4Parser(imagePath);
        var blockSize = (int)parser.BlockSize;
        var bytes = File.ReadAllBytes(imagePath);
        var inodeSize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1024 + 0x58, 2));
        if (inodeSize == 0)
        {
            inodeSize = 256;
        }

        var inodesPerGroup = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(1024 + 0x28, 4));
        var group = (inodeNumber - 1) / inodesPerGroup;
        var descriptorSize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1024 + 0xFE, 2));
        if (descriptorSize == 0)
        {
            descriptorSize = 32;
        }

        var inodeTable = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(blockSize + (int)(group * descriptorSize) + 8, 4));
        return (int)((long)inodeTable * blockSize + ((inodeNumber - 1) % inodesPerGroup) * inodeSize);
    }

    private static void WriteUInt16(string path, int offset, ushort value)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        stream.Position = offset;
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        stream.Write(buffer);
        stream.Flush(true);
    }

    private static byte[] ReadEntryBytes(Ext4Parser parser, string path)
    {
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }

    private static string ReadEntryText(Ext4Parser parser, string path) => Encoding.UTF8.GetString(ReadEntryBytes(parser, path));

    private sealed class ActionProgress(Action<Ext4MaintenanceProgress> action) : IProgress<Ext4MaintenanceProgress>
    {
        public void Report(Ext4MaintenanceProgress value) => action(value);
    }
}