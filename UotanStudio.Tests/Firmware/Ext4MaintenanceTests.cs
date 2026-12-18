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
public sealed class Ext4MaintenanceTests
{
    private const int BlockSize = 4096;
    private const int InodeSize = 256;
    private const long DefaultTargetSize = 16L * 1024 * 1024;

    [Fact]
    public async Task CheckAsync_BuiltImage_ReportsCleanResult()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "clean.img", source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "hello maintenance\n");
            Directory.CreateDirectory(Path.Combine(source, "sub"));
            File.WriteAllText(Path.Combine(source, "sub", "inner.txt"), "inner\n");
        });

        var result = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsClean);
        Assert.DoesNotContain(result.Issues, static issue => issue.Severity == Ext4MaintenanceSeverity.Error);
        Assert.Equal(0, result.ErrorCount);
        Assert.Equal(0, result.WarningCount);
        Assert.Equal(0, result.RepairedCount);
        Assert.Contains("EXT4 check", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DumpAsync_BuiltImage_ReportsGeometryGroupsInodesAndDirectoryEntries()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "dump.img", source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "hello dump\n");
            Directory.CreateDirectory(Path.Combine(source, "sub"));
            File.WriteAllText(Path.Combine(source, "sub", "inner.txt"), "inner dump\n");
        });

        var dump = await Ext4ImageMaintenance.DumpAsync(image, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(BlockSize, dump.Geometry.BlockSize);
        Assert.Equal(DefaultTargetSize / BlockSize, dump.Geometry.BlockCount);
        Assert.Equal(1, dump.Geometry.GroupCount);
        Assert.Equal(InodeSize, dump.Geometry.InodeSize);
        Assert.Equal(32, dump.Geometry.DescriptorSize);
        Assert.False(dump.Geometry.HasMetadataChecksum);
        Assert.Equal("system", dump.Geometry.VolumeName);
        Assert.Equal("/system", dump.Geometry.LastMountedPath);
        Assert.Single(dump.Groups);
        Assert.Equal(0, dump.Groups[0].Index);
        Assert.True(dump.Groups[0].BlockCount > 0);
        Assert.True(dump.Groups[0].FreeBlocks > 0);
        Assert.True(dump.Groups[0].FreeInodes > 0);
        Assert.True(dump.Statistics.TotalInodes > 0);
        Assert.True(dump.Statistics.AllocatedInodes > 0);
        Assert.Equal(dump.Statistics.TotalInodes, dump.Statistics.AllocatedInodes + dump.Statistics.FreeInodes);
        Assert.True(dump.Statistics.RegularFileCount >= 2);
        Assert.True(dump.Statistics.DirectoryCount >= 3);

        var hello = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/hello.txt"));
        Assert.Equal(Ext4MaintenanceEntryKind.RegularFile, hello.Kind);
        Assert.Equal("hello dump\n".Length, hello.Size);
        Assert.NotEmpty(hello.Extents);
        Assert.True(hello.Blocks512 > 0);
        Assert.True(hello.LinksCount >= 1);

        var inner = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/sub/inner.txt"));
        Assert.Equal("inner dump\n".Length, inner.Size);

        var root = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/"));
        Assert.Equal(2u, root.InodeNumber);
        Assert.Equal(Ext4MaintenanceEntryKind.Directory, root.Kind);
        Assert.Contains(root.DirectoryEntries, static entry => entry.Name == "hello.txt");
        Assert.Contains(root.DirectoryEntries, static entry => entry.Name == "lost+found");
        Assert.Contains(root.DirectoryEntries, static entry => entry.Name == "sub");
        var sub = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/sub"));
        Assert.Contains(sub.DirectoryEntries, static entry => entry.Name == ".");
        Assert.Contains(sub.DirectoryEntries, static entry => entry.Name == "..");
    }

    [Fact]
    public async Task DumpAsync_XattrImage_ReportsAttributesAndValueToggle()
    {
        using var temp = new TempDirectory();
        var largeValue = new byte[3000];
        for (var i = 0; i < largeValue.Length; i++)
        {
            largeValue[i] = (byte)(i * 7 + 3);
        }

        var xattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal)
        {
            ["hello.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["user.test"] = "value"u8.ToArray(),
                ["user.big"] = largeValue,
            },
        };
        var image = BuildImage(temp, "xattr.img", source => File.WriteAllText(Path.Combine(source, "hello.txt"), "xattr file"),
            xattrs: xattrs);

        var dump = await Ext4ImageMaintenance.DumpAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        var hello = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/hello.txt"));
        Assert.Contains(hello.Xattrs, static xattr => xattr.Name == "user.test" && xattr.ValueLength == 5);
        Assert.Contains(hello.Xattrs, xattr => xattr.Name == "user.big" && xattr.ValueLength == largeValue.Length);
        Assert.True(dump.Statistics.ExtendedAttributeCount >= 2);

        var withoutValues = await Ext4ImageMaintenance.DumpAsync(image, new Ext4MaintenanceOptions { IncludeXattrValues = false },
            TestContext.Current.CancellationToken);
        var helloWithoutValues = Assert.Single(withoutValues.Inodes, inode => inode.Paths.Contains("/hello.txt"));
        Assert.All(helloWithoutValues.Xattrs, static xattr => Assert.Null(xattr.Value));
        Assert.Contains(helloWithoutValues.Xattrs, xattr => xattr.ValueLength == largeValue.Length);
    }

    [Fact]
    public async Task CheckAsync_CorruptedGroupDescriptorChecksum_ReportsMismatchAndRepairRestoresCleanImage()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "group-csum.img", source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "payload"));
        PatchByte(image, BlockSize + 0x1E, value => (byte)(value ^ 0xFF));

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Kind == Ext4MaintenanceIssueKind.GroupDescriptorChecksumMismatch);
        Assert.True(check.ErrorCount > 0);

        var repairedPath = Path.Combine(temp.Path, "repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.True(repaired.RepairedCount >= 1);
        Assert.Contains(repaired.Issues, static issue =>
            issue.Kind == Ext4MaintenanceIssueKind.GroupDescriptorChecksumMismatch && issue.Repaired);

        var after = await Ext4ImageMaintenance.CheckAsync(repairedPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.IsClean);
        Assert.Equal("payload", ReadEntryText(repairedPath, "hello.txt"));
    }

    [Fact]
    public async Task CheckAsync_CorruptedLinkCount_ReportsMismatchAndRepairFixesInode()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "links.img", source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "linked"));
        var inode = FindInode(image, "hello.txt");
        var inodeOffset = InodeOffset(image, inode);
        WriteUInt16(image, inodeOffset + 0x1A, 7);

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        var issue = Assert.Single(check.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.InodeLinksMismatch && issue.Inode == inode);
        Assert.Equal(Ext4MaintenanceSeverity.Error, issue.Severity);
        Assert.False(issue.Repaired);

        var repairedPath = Path.Combine(temp.Path, "links-repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.Contains(repaired.Issues, issue =>
            issue.Kind == Ext4MaintenanceIssueKind.InodeLinksMismatch && issue.Inode == inode && issue.Repaired);
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(File.ReadAllBytes(repairedPath).AsSpan(InodeOffset(repairedPath, inode) + 0x1A, 2)));
        Assert.Equal("linked", ReadEntryText(repairedPath, "hello.txt"));
    }

    [Fact]
    public async Task CheckAsync_ReferencedBlockMarkedFree_ReportsBitmapMismatchAndRepairRestoresCleanBitmap()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "bitmap.img", source =>
        {
            var content = new byte[BlockSize * 3];
            Encoding.ASCII.GetBytes("payload").CopyTo(content, 0);
            File.WriteAllBytes(Path.Combine(source, "data.bin"), content);
        });
        var dump = await Ext4ImageMaintenance.DumpAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        var dataInode = Assert.Single(dump.Inodes, inode => inode.Paths.Contains("/data.bin"));
        var dataBlock = dataInode.Extents[0].PhysicalBlock;
        var blockBitmapBlock = BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(image).AsSpan(BlockSize, 4));
        var bitmapOffset = (int)blockBitmapBlock * BlockSize + (int)(dataBlock >> 3);
        var bit = (byte)(1 << (int)(dataBlock & 7));
        PatchByte(image, bitmapOffset, value => (byte)(value & ~bit));

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.BlockReferencedButFree && issue.Block == dataBlock);

        var repairedPath = Path.Combine(temp.Path, "bitmap-repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        var after = await Ext4ImageMaintenance.CheckAsync(repairedPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.IsClean);
        Assert.Equal(dataInode.Size, (long)ReadEntryBytes(repairedPath, "data.bin").Length);
    }

    [Fact]
    public async Task CheckAsync_SuperblockFreeBlockCountMismatch_ReportsAndRepairFixesCounts()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "super-counts.img", source =>
            File.WriteAllText(Path.Combine(source, "hello.txt"), "counts"));
        WriteUInt32(image, 1024 + 0x0C, 1);

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        var issue = Assert.Single(check.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.SuperblockFreeBlocksMismatch);
        Assert.False(issue.Repaired);

        var repairedPath = Path.Combine(temp.Path, "super-counts-repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.Contains(repaired.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.SuperblockFreeBlocksMismatch && issue.Repaired);
        Assert.True(BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(repairedPath).AsSpan(1024 + 0x0C, 4)) > 1);
        var after = await Ext4ImageMaintenance.CheckAsync(repairedPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.IsClean);
    }

    [Fact]
    public async Task RepairAsync_OrphanInodeList_FreesInodeAndRemovesDirectoryReference()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "orphan.img", source =>
            File.WriteAllText(Path.Combine(source, "orphan.txt"), "orphan data"));
        var inode = FindInode(image, "orphan.txt");
        var inodeOffset = InodeOffset(image, inode);
        WriteUInt16(image, inodeOffset + 0x1A, 0);
        WriteUInt32(image, inodeOffset + 0x14, 0);
        WriteUInt32(image, 1024 + 0xE8, inode);

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.InodeOrphan && issue.Inode == inode);

        var repairedPath = Path.Combine(temp.Path, "orphan-repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(repairedPath).AsSpan(1024 + 0xE8, 4)));
        var after = await Ext4ImageMaintenance.CheckAsync(repairedPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.IsClean);
        using var parser = new Ext4Parser(repairedPath);
        Assert.DoesNotContain(parser.ListFiles(), entry => entry.Path == "orphan.txt");
        Assert.Contains(parser.ListFiles(), entry => entry.Path == "lost+found");
    }

    [Fact]
    public async Task RepairAsync_ExternalXattrRefCountMismatch_FixesReferenceCount()
    {
        using var temp = new TempDirectory();
        var largeValue = new byte[3000];
        Array.Fill(largeValue, (byte)0x5A);
        var xattrs = new Dictionary<string, IReadOnlyDictionary<string, byte[]>>(StringComparer.Ordinal)
        {
            ["hello.txt"] = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["user.big"] = largeValue,
            },
        };
        var image = BuildImage(temp, "xattr-count.img", source => File.WriteAllText(Path.Combine(source, "hello.txt"), "xattr"),
            xattrs: xattrs);
        var inode = FindInode(image, "hello.txt");
        var inodeOffset = InodeOffset(image, inode);
        var aclBlock = BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(image).AsSpan(inodeOffset + 0x68, 4));
        Assert.NotEqual(0u, aclBlock);
        WriteUInt32(image, (int)aclBlock * BlockSize + 4, 9);

        var check = await Ext4ImageMaintenance.CheckAsync(image, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, issue => issue.Kind == Ext4MaintenanceIssueKind.XattrRefCountMismatch && issue.Block == aclBlock);

        var repairedPath = Path.Combine(temp.Path, "xattr-count-repaired.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(image, repairedPath,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(repairedPath).AsSpan((int)aclBlock * BlockSize + 4, 4)));
        var after = await Ext4ImageMaintenance.CheckAsync(repairedPath, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(after.IsClean);
    }

    [Fact]
    public async Task CheckAsync_IssueBudget_CapsRecordedFindings()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "budget.img", source =>
        {
            for (var i = 0; i < 8; i++)
            {
                File.WriteAllText(Path.Combine(source, $"f{i}.txt"), new string('x', 100));
            }
        });
        var blockBitmapBlock = BinaryPrimitives.ReadUInt32LittleEndian(File.ReadAllBytes(image).AsSpan(BlockSize, 4));
        var imageBytes = File.ReadAllBytes(image);
        Array.Clear(imageBytes, (int)blockBitmapBlock * BlockSize, BlockSize);
        File.WriteAllBytes(image, imageBytes);

        var options = new Ext4MaintenanceOptions { MaximumIssues = 8 };
        var check = await Ext4ImageMaintenance.CheckAsync(image, options, TestContext.Current.CancellationToken);

        Assert.False(check.IsClean);
        Assert.InRange(check.Issues.Count, 1, 8);
        Assert.Contains(check.Issues, static issue => issue.Kind == Ext4MaintenanceIssueKind.IssueLimitReached);
    }

    [Fact]
    public async Task CheckAsync_ProgressCancellation_ThrowsOperationCanceled()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "cancel-check.img", source => File.WriteAllText(Path.Combine(source, "a.txt"), "a"));
        using var cts = new CancellationTokenSource();
        var options = new Ext4MaintenanceOptions
        {
            Progress = new ActionProgress(progress =>
            {
                if (progress.Stage == "superblock")
                {
                    cts.Cancel();
                }
            }),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Ext4ImageMaintenance.CheckAsync(image, options, cts.Token));
    }

    [Fact]
    public async Task CheckAsync_WhenTokenAlreadyCanceled_ThrowsOperationCanceled()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "cancel-pre.img", source => File.WriteAllText(Path.Combine(source, "a.txt"), "a"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Ext4ImageMaintenance.CheckAsync(image, cancellationToken: cts.Token));
    }

    [Fact]
    public async Task RepairAsync_InvalidImage_PreservesExistingTargetAndStagingCleanup()
    {
        using var temp = new TempDirectory();
        var input = Path.Combine(temp.Path, "invalid.img");
        File.WriteAllBytes(input, new byte[512]);
        var output = Path.Combine(temp.Path, "existing.img");
        var sentinel = "keep-existing"u8.ToArray();
        File.WriteAllBytes(output, sentinel);

        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            Ext4ImageMaintenance.RepairAsync(input, output, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
        Assert.Equal(2, Directory.GetFiles(temp.Path).Length);
    }

    [Fact]
    public async Task RepairAsync_CancellationDuringWriteStage_PreservesExistingTarget()
    {
        using var temp = new TempDirectory();
        var image = BuildImage(temp, "cancel-repair.img", source => File.WriteAllText(Path.Combine(source, "a.txt"), "a"));
        var inode = FindInode(image, "a.txt");
        WriteUInt16(image, InodeOffset(image, inode) + 0x1A, 9);
        var output = Path.Combine(temp.Path, "target.img");
        var sentinel = "target-sentinel"u8.ToArray();
        File.WriteAllBytes(output, sentinel);
        using var cts = new CancellationTokenSource();
        var options = new Ext4MaintenanceOptions
        {
            Progress = new ActionProgress(progress =>
            {
                if (progress.Stage == "write")
                {
                    cts.Cancel();
                }
            }),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Ext4ImageMaintenance.RepairAsync(image, output, options, cts.Token));

        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task CheckAndDumpAsync_SparseInput_ReadLogicalFilesystem()
    {
        FirmwareFormatRegistry.RegisterAll();
        using var temp = new TempDirectory();
        var raw = BuildImage(temp, "raw-for-sparse.img", source =>
        {
            File.WriteAllText(Path.Combine(source, "hello.txt"), "sparse payload");
            Directory.CreateDirectory(Path.Combine(source, "dir"));
            File.WriteAllText(Path.Combine(source, "dir", "nested.txt"), "nested sparse");
        });
        var sparse = Path.Combine(temp.Path, "image.simg");
        var handler = new SparseFormatHandler();
        var packed = await handler.PackAsync(raw, sparse, TestContext.Current.CancellationToken);
        Assert.True(packed.Success);
        Assert.True(File.Exists(sparse));

        var check = await Ext4ImageMaintenance.CheckAsync(sparse, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(check.IsClean);

        var dump = await Ext4ImageMaintenance.DumpAsync(sparse, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(BlockSize, dump.Geometry.BlockSize);
        Assert.Contains(dump.Inodes, inode => inode.Paths.Contains("/dir/nested.txt"));

        var output = Path.Combine(temp.Path, "from-sparse.img");
        var repaired = await Ext4ImageMaintenance.RepairAsync(sparse, output,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(repaired.IsClean);
        Assert.Equal("sparse payload", ReadEntryText(output, "hello.txt"));
        Assert.Equal("nested sparse", ReadEntryText(output, "dir/nested.txt"));
    }

    private static string BuildImage(TempDirectory temp, string name, Action<string> populate, long? targetSize = null,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, byte[]>>? xattrs = null)
    {
        var source = Path.Combine(temp.Path, "src-" + Path.GetFileNameWithoutExtension(name));
        Directory.CreateDirectory(source);
        populate(source);
        var output = Path.Combine(temp.Path, name);
        Ext4Builder.Build(source, output, new Ext4Options
        {
            TargetSizeBytes = targetSize ?? DefaultTargetSize,
            FileXattrs = xattrs,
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
        var bytes = File.ReadAllBytes(imagePath);
        var logBlockSize = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(1024 + 0x18, 4));
        var blockSize = 1024 << (int)logBlockSize;
        var inodeSize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1024 + 0x58, 2));
        if (inodeSize == 0)
        {
            inodeSize = InodeSize;
        }

        var group = (inodeNumber - 1) / BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(1024 + 0x28, 4));
        var descriptorSize = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(1024 + 0xFE, 2));
        if (descriptorSize == 0)
        {
            descriptorSize = 32;
        }

        var inodeTable = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(blockSize + (int)(group * descriptorSize) + 8, 4));
        return (int)((long)inodeTable * blockSize + ((inodeNumber - 1) % BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(1024 + 0x28, 4))) * inodeSize);
    }

    private static void PatchByte(string path, int offset, Func<byte, byte> transform)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        stream.Position = offset;
        var value = stream.ReadByte();
        Assert.InRange(value, 0, 255);
        stream.Position = offset;
        stream.WriteByte(transform((byte)value));
        stream.Flush(true);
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

    private static void WriteUInt32(string path, int offset, uint value)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        stream.Position = offset;
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        stream.Write(buffer);
        stream.Flush(true);
    }

    private static byte[] ReadEntryBytes(string imagePath, string path)
    {
        using var parser = new Ext4Parser(imagePath);
        using var output = new MemoryStream();
        parser.ReadFile(path, output);
        return output.ToArray();
    }

    private static string ReadEntryText(string imagePath, string path) => Encoding.UTF8.GetString(ReadEntryBytes(imagePath, path));

    private sealed class ActionProgress(Action<Ext4MaintenanceProgress> action) : IProgress<Ext4MaintenanceProgress>
    {
        public void Report(Ext4MaintenanceProgress value) => action(value);
    }
}