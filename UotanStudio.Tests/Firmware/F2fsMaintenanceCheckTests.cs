using System.Buffers.Binary;
using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class F2fsMaintenanceCheckTests
{
    [Fact]
    public async Task CheckAsync_CleanImage_ReportsNoErrorsAndDumpDescribesTree()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "clean.img");
        F2fsMaintenanceFixture.Build(root, image);
        var cancellationToken = TestContext.Current.CancellationToken;

        var report = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        var geometry = Assert.IsType<F2fsGeometryInfo>(report.Geometry);
        Assert.Equal(4096, geometry.BlockSize);
        Assert.Equal(new FileInfo(image).Length, (long)geometry.ImageBytes);
        var checkpoint = Assert.IsType<F2fsCheckpointInfo>(report.Checkpoint);
        Assert.InRange(checkpoint.ActivePack, 1, 2);

        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);

        Assert.DoesNotContain(dump.Issues, static issue => issue.Severity == F2fsMaintenanceSeverity.Error);
        Assert.Equal(report.Geometry.SegmentCountMain, (uint)dump.Segments.Count);
        Assert.Equal(6, dump.Segments.Count(static segment => segment.IsCurrent));
        Assert.True(dump.Nat.ValidEntries > 0);
        var paths = dump.Tree.Select(static entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(".", paths);
        Assert.Contains("hello.txt", paths);
        Assert.Contains("blob.bin", paths);
        Assert.Contains("large.bin", paths);
        Assert.Contains("sub", paths);
        Assert.Contains("sub/inner.txt", paths);
        var hello = dump.Tree.Single(static entry => entry.Path == "hello.txt");
        Assert.Equal(F2fsParser.F2fsEntryKind.File, hello.Kind);
        Assert.Equal(DataSizeOfHello, (int)hello.Size);
        Assert.False(hello.Compression.IsCompressed);
        Assert.Equal(3, dump.Quotas.Count);
        Assert.Contains(dump.Quotas, static quota => quota.Inode != 0 && quota.IsValid);
        Assert.True(dump.Compression.RegularFileCount >= 4);
        Assert.Empty(dump.Orphans);
    }

    private const int DataSizeOfHello = 22;

    [Fact]
    public async Task DumpAsync_CompressedImage_ReportsCompressionAttributes()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root, withCompressible: true);
        var image = Path.Combine(temp.Path, "compressed.img");
        F2fsMaintenanceFixture.Build(root, image, compression: true);
        var cancellationToken = TestContext.Current.CancellationToken;

        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);

        Assert.DoesNotContain(dump.Issues, static issue => issue.Severity == F2fsMaintenanceSeverity.Error);
        Assert.True(dump.Compression.CompressedFileCount > 0);
        Assert.True(dump.Compression.CompressedBlockCount > 0);
        Assert.True(dump.Compression.Algorithms.ContainsKey("lz4"));
        var entry = dump.Tree.Single(static item => item.Path == "compressible.txt");
        Assert.True(entry.Compression.IsCompressed);
        Assert.Equal("lz4", entry.Compression.AlgorithmName);
        Assert.True(entry.Compression.CompressedBlocks > 0);
        using var parser = new F2fsParser(image);
        using var output = new MemoryStream();
        parser.ReadFile("compressible.txt", output, TestContext.Current.CancellationToken);
        Assert.Equal(64 * 1024, (int)output.Length);
        Assert.All(output.ToArray(), static value => Assert.Equal((byte)'A', value));
    }

    [Fact]
    public async Task CheckAsync_CorruptedSuperblockCrc_ReportsIssueAndRepairRestoresCleanCopies()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "crc.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes => F2fsMaintenanceFixture.WriteUInt32(bytes, 1024 + 3068, 0xDEADBEEF));
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockChecksumMismatch");
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockCopiesDiffer");

        var output = Path.Combine(temp.Path, "crc-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        Assert.True(repair.Changed);
        Assert.True(repair.RepairedCount > 0);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task RepairAsync_SuperblockGeometryCorrupted_NormalizesLayoutAndRepairs()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "geometry.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            F2fsMaintenanceFixture.WriteUInt32(bytes, 1024 + 80, 0);
            F2fsMaintenanceFixture.WriteUInt64(bytes, 1024 + 36, 0);
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockAreaAddressesInvalid");
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockBlockCountMismatch");
        var geometry = Assert.IsType<F2fsGeometryInfo>(check.Geometry);
        Assert.True(geometry.SitBlockAddress > geometry.CheckpointBlockAddress);

        var output = Path.Combine(temp.Path, "geometry-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task CheckAsync_OneSuperblockCopyDamaged_RepairRestoresBothCopies()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "magic.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes => F2fsMaintenanceFixture.WriteUInt32(bytes, 1024, 0));
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockMagicMissing");

        var output = Path.Combine(temp.Path, "magic-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var repaired = F2fsMaintenanceFixture.ReadImage(output);
        Assert.Equal(repaired.AsSpan(1024, 3072).ToArray(), repaired.AsSpan(4096 + 1024, 3072).ToArray());
    }

    [Fact]
    public async Task CheckAsync_BothSuperblockCopiesInvalid_ReportsUnusableAndRepairPreservesDestination()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "broken.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            F2fsMaintenanceFixture.WriteUInt32(bytes, 1024, 0);
            F2fsMaintenanceFixture.WriteUInt32(bytes, 4096 + 1024, 0);
        });
        var destinationDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(destinationDirectory);
        var output = Path.Combine(destinationDirectory, "existing.img");
        File.WriteAllText(output, "keep");
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "SuperblockUnusable");
        await Assert.ThrowsAsync<FileSystemCorruptedException>(() => F2fsImageMaintenance.RepairAsync(image, output, cancellationToken));
        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Single(Directory.EnumerateFiles(destinationDirectory));
    }

    [Fact]
    public async Task CheckAsync_DamagedCheckpointPack_UsesValidPackAndRepairRewritesBoth()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "checkpoint.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            var sb = F2fsMaintenanceFixture.ReadSuperblock(bytes);
            bytes[checked((int)sb.CpBlkaddr * 4096)] ^= 0x5A;
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "CheckpointPackInvalid");
        var checkpoint = Assert.IsType<F2fsCheckpointInfo>(check.Checkpoint);
        Assert.Equal(2, checkpoint.ActivePack);

        var output = Path.Combine(temp.Path, "checkpoint-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task CheckAsync_BothCheckpointPacksChecksumDamaged_RecoversAndRepairsCleanly()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "recover.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            var sb = F2fsMaintenanceFixture.ReadSuperblock(bytes);
            bytes[checked((int)sb.CpBlkaddr * 4096) + 4090] ^= 0xFF;
            bytes[checked((int)(sb.CpBlkaddr + 512) * 4096) + 4090] ^= 0xFF;
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "CheckpointRecovered");

        var output = Path.Combine(temp.Path, "recover-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("inner content", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "sub/inner.txt")));
    }

    [Fact]
    public async Task CheckAsync_DamagedDentryMetadata_RepairCorrectsHashAndType()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "dentry.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            var directoryBlock = F2fsMaintenanceFixture.GetRootDirectoryBlock(bytes);
            var block = F2fsMaintenanceFixture.ReadBlock(bytes, directoryBlock);
            var location = F2fsMaintenanceFixture.FindDentry(block, "hello.txt");
            F2fsMaintenanceFixture.WriteUInt32(block, location.DentryOffset, location.Hash ^ 0xFFFFFFFFu);
            block[location.DentryOffset + 10] = 5;
            F2fsMaintenanceFixture.WriteBlock(bytes, directoryBlock, block);
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "DentryMetadataMismatch");

        var output = Path.Combine(temp.Path, "dentry-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task CheckAsync_DamagedExtent_RepairRecomputesExtentAndPreservesPayload()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "extent.img");
        F2fsMaintenanceFixture.Build(root, image);
        var expectedLarge = F2fsMaintenanceFixture.ReadF2fsFile(image, "large.bin");
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            var ino = F2fsMaintenanceFixture.FindDentryInode(bytes, "large.bin");
            var page = F2fsMaintenanceFixture.ReadInodePage(bytes, ino);
            F2fsMaintenanceFixture.WriteUInt32(page, 348, 100000);
            F2fsMaintenanceFixture.WriteUInt32(page, 352, 0);
            F2fsMaintenanceFixture.WriteUInt32(page, 356, 1);
            F2fsMaintenanceFixture.WriteInodePage(bytes, ino, page);
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code is "ExtentOutOfRange" or "ExtentInvalid" or "ExtentMappingMismatch");

        var output = Path.Combine(temp.Path, "extent-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal(expectedLarge, F2fsMaintenanceFixture.ReadF2fsFile(output, "large.bin"));
    }

    [Fact]
    public async Task CheckAsync_DamagedXattrHeader_RepairRestoresAttribute()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "xattr.img");
        F2fsMaintenanceFixture.Build(root, image);
        uint xattrOffset = 0;
        F2fsMaintenanceFixture.PatchImage(image, bytes =>
        {
            var ino = F2fsMaintenanceFixture.FindDentryInode(bytes, "hello.txt");
            var page = F2fsMaintenanceFixture.ReadInodePage(bytes, ino);
            var inode = F2fsMaintenanceFixture.ReadInode(bytes, ino);
            xattrOffset = (uint)(inode.InlineXattrOffset - 360);
            var header = new byte[24];
            BinaryPrimitives.WriteUInt32LittleEndian(header, 0xF2F52011u);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 1u);
            page.AsSpan(inode.InlineXattrOffset, 24).Clear();
            header.CopyTo(page, inode.InlineXattrOffset);
            var entryOffset = inode.InlineXattrOffset + 24;
            page[entryOffset] = 1;
            page[entryOffset + 1] = 4;
            BinaryPrimitives.WriteUInt16LittleEndian(page.AsSpan(entryOffset + 2), 5);
            "test"u8.CopyTo(page.AsSpan(entryOffset + 4));
            "value"u8.CopyTo(page.AsSpan(entryOffset + 8));
            page.AsSpan(entryOffset + 13, 3).Clear();
            page.AsSpan(entryOffset + 16, 4).Clear();
            F2fsMaintenanceFixture.WriteInodePage(bytes, ino, page);
        });
        var preDump = await F2fsImageMaintenance.DumpAsync(image, TestContext.Current.CancellationToken);
        var preEntry = preDump.Tree.Single(static item => item.Path == "hello.txt");
        Assert.True(preEntry.Xattrs.ContainsKey("user.test"));
        Assert.Equal("value", Encoding.UTF8.GetString(preEntry.Xattrs["user.test"]));
        F2fsMaintenanceFixture.PatchImage(image, static bytes =>
        {
            var ino = F2fsMaintenanceFixture.FindDentryInode(bytes, "hello.txt");
            var page = F2fsMaintenanceFixture.ReadInodePage(bytes, ino);
            var inode = F2fsMaintenanceFixture.ReadInode(bytes, ino);
            page[inode.InlineXattrOffset] = 0;
            F2fsMaintenanceFixture.WriteInodePage(bytes, ino, page);
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "XattrHeaderInvalid");
        Assert.True(xattrOffset > 0);

        var output = Path.Combine(temp.Path, "xattr-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var dump = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        var entry = dump.Tree.Single(static item => item.Path == "hello.txt");
        Assert.True(entry.Xattrs.ContainsKey("user.test"));
        Assert.Equal("value", Encoding.UTF8.GetString(entry.Xattrs["user.test"]));
    }

    [Fact]
    public async Task CheckAsync_CorruptedQuotaFile_RepairRebuildsQuota()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "quota.img");
        F2fsMaintenanceFixture.Build(root, image);
        var cancellationToken = TestContext.Current.CancellationToken;
        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var quota = dump.Quotas.First(static item => item.Inode != 0);
        Assert.True(quota.IsValid);
        F2fsMaintenanceFixture.PatchImage(image, bytes =>
        {
            var page = F2fsMaintenanceFixture.ReadInodePage(bytes, quota.Inode);
            var inode = F2fsMaintenanceFixture.ReadInode(bytes, quota.Inode);
            var dataBlock = F2fsMaintenanceFixture.ReadUInt32(page, 360 + inode.ExtraIsizeWords * 4);
            var block = F2fsMaintenanceFixture.ReadBlock(bytes, dataBlock);
            block[0] ^= 0xFF;
            F2fsMaintenanceFixture.WriteBlock(bytes, dataBlock, block);
        });

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "QuotaFileCorrupt");

        var output = Path.Combine(temp.Path, "quota-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var repairedDump = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.All(repairedDump.Quotas.Where(static item => item.Inode != 0), static item => Assert.True(item.IsValid));
    }

    [Fact]
    public async Task CheckAsync_UnreachableInode_RepairRemovesOrphanAndStaysClean()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "orphan.img");
        F2fsMaintenanceFixture.Build(root, image);
        var cancellationToken = TestContext.Current.CancellationToken;
        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var freeSegment = dump.Segments.First(static segment => segment.IsFree);
        var imageBytes = F2fsMaintenanceFixture.ReadImage(image);
        var volume = F2fsMaintenanceFixture.OpenVolume(imageBytes, out _, out var stream);
        uint newNid = 0;
        for (var candidate = 4u; candidate < volume.MaxNid; candidate++)
        {
            if (!volume.TryReadNatEntry(candidate, out var existing) || existing.BlockAddress == 0)
            {
                newNid = candidate;
                break;
            }
        }

        Assert.NotEqual(0u, newNid);
        var rootIno = F2fsMaintenanceFixture.ReadSuperblock(imageBytes).RootIno;
        var rootBlock = F2fsMaintenanceFixture.GetInodeBlock(imageBytes, rootIno);
        var clone = F2fsMaintenanceFixture.ReadBlock(imageBytes, rootBlock);
        F2fsMaintenanceFixture.WriteUInt32(clone, 4072, newNid);
        F2fsMaintenanceFixture.WriteUInt32(clone, 4076, newNid);
        var freeBlock = freeSegment.StartBlock;
        F2fsMaintenanceFixture.WriteBlock(imageBytes, freeBlock, clone);
        var natBlockOffset = newNid / 455u;
        var natBlock = volume.CurrentNatBlockAddress(natBlockOffset);
        var castBlock = natBlock;
        stream.Dispose();
        var entryOffset = checked((long)castBlock * 4096 + (newNid % 455u) * 9);
        imageBytes[entryOffset] = 0;
        F2fsMaintenanceFixture.WriteUInt32(imageBytes, entryOffset + 1, newNid);
        F2fsMaintenanceFixture.WriteUInt32(imageBytes, entryOffset + 5, freeBlock);
        File.WriteAllBytes(image, imageBytes);

        var check = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.False(check.IsClean);
        Assert.Contains(check.Issues, static issue => issue.Code == "UnreachableInode");
        var checkedDump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        Assert.Contains(newNid, checkedDump.Orphans);

        var output = Path.Combine(temp.Path, "orphan-repaired.img");
        var repair = await F2fsImageMaintenance.RepairAsync(image, output, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var repairedDump = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.Empty(repairedDump.Orphans);
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task RepairAsync_InPlace_ReplacesImageAtomically()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "inplace.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes => F2fsMaintenanceFixture.WriteUInt32(bytes, 1024 + 3068, 0xDEADBEEF));
        var cancellationToken = TestContext.Current.CancellationToken;

        var repair = await F2fsImageMaintenance.RepairAsync(image, image, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        Assert.True(repair.Changed);
        var verified = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(image, "hello.txt")));
    }

    [Fact]
    public async Task RepairAsync_CleanImage_LeavesImageBytesUnchanged()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "clean.img");
        F2fsMaintenanceFixture.Build(root, image);
        var before = F2fsMaintenanceFixture.ReadImage(image);
        var cancellationToken = TestContext.Current.CancellationToken;

        var repair = await F2fsImageMaintenance.RepairAsync(image, image, cancellationToken);

        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        Assert.False(repair.Changed);
        Assert.Equal(before, F2fsMaintenanceFixture.ReadImage(image));
    }

    [Fact]
    public async Task RepairAsync_CancelledToken_ThrowsAndPreservesDestinationWithoutTempFiles()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "cancel.img");
        F2fsMaintenanceFixture.Build(root, image);
        var destinationDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(destinationDirectory);
        var output = Path.Combine(destinationDirectory, "existing.img");
        File.WriteAllText(output, "keep");
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            F2fsImageMaintenance.RepairAsync(image, output, source.Token));

        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Single(Directory.EnumerateFiles(destinationDirectory));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            F2fsImageMaintenance.CheckAsync(image, source.Token));
    }

    [Fact]
    public async Task CheckAsync_NonF2fsFile_ReportsUnusableSuperblock()
    {
        using var temp = new TempDirectory();
        var image = Path.Combine(temp.Path, "garbage.img");
        File.WriteAllBytes(image, new byte[8192]);

        var report = await F2fsImageMaintenance.CheckAsync(image, TestContext.Current.CancellationToken);

        Assert.False(report.IsClean);
        Assert.Contains(report.Issues, static issue => issue.Code == "SuperblockMagicMissing");
        Assert.Null(report.Geometry);
        Assert.Null(report.Checkpoint);
    }

    [Fact]
    public async Task DumpAsync_StreamInput_DoesNotDisposeOrModifyStream()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "stream.img");
        F2fsMaintenanceFixture.Build(root, image);
        var bytes = F2fsMaintenanceFixture.ReadImage(image);
        using var stream = new MemoryStream(bytes, writable: false);

        var dump = await F2fsImageMaintenance.DumpAsync(stream, TestContext.Current.CancellationToken);

        Assert.True(stream.CanRead);
        Assert.Equal(bytes.Length, stream.Length);
        Assert.Contains(dump.Tree, static entry => entry.Path == "hello.txt");
    }
}