using System.Buffers.Binary;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Maintenance;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsMaintenanceCheckTests
{
    [Fact]
    public async Task CheckAsync_ValidCompressedImage_ReportsHealthyGeometry()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var superblock = ErofsMaintenanceTestSupport.Superblock(bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.True(report.IsHealthy, Describe(report));
        Assert.Empty(report.Issues);
        Assert.NotNull(report.Geometry);
        Assert.Equal(4096, report.Geometry!.BlockSize);
        Assert.Equal((ulong)(bytes.Length / 4096), report.Geometry.BlockCount);
        Assert.Equal(superblock.RootNid64, report.Geometry.RootNid);
        Assert.Equal(superblock.Inos, report.Geometry.InodeCount);
        Assert.Equal((long)bytes.Length, report.Geometry.ImageLength);
        Assert.True(report.Geometry.HasSuperblockChecksum);
        Assert.True(report.Capabilities.SupportsConsistencyCheck);
        Assert.True(report.Capabilities.SupportsDump);
        Assert.True(report.Capabilities.SupportsMetadataRepair);
        Assert.False(report.Capabilities.SupportsResize);
        Assert.False(report.Capabilities.SupportsMinimize);
    }

    [Fact]
    public async Task CheckAsync_VerifyPayloads_ReportsVerifiedFilesAndBytes()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var options = new ErofsCheckOptions { VerifyPayloads = true };

        var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);

        Assert.True(report.IsHealthy, Describe(report));
        Assert.True(report.PayloadVerificationRequested);
        Assert.Equal(3, report.VerifiedPayloadCount);
        Assert.Equal(5 + 5000 + 24000, report.VerifiedPayloadBytes);
    }

    [Fact]
    public async Task CheckAsync_BuilderLayoutVariants_AreHealthyWithPayloadsVerified()
    {
        using var temp = new TempDirectory();
        var variants = new (string Name, Action<ErofsOptions> Configure)[]
        {
            ("uncompressed", options => options.Compress = false),
            ("compressed", _ => { }),
            ("fragments", options => { options.Fragments = true; options.AllFilesAsFragments = true; }),
            ("metabox", options => options.Metabox = true),
            ("wide-layout", options => options.Use48BitLayout = true),
            ("chunked", options => { options.Compress = false; options.ChunkSize = 8192; }),
            ("compressed-directories", options => { options.CompressDirectories = true; options.Fragments = true; }),
            ("compressed-tail", options => options.CompressedTailPacking = true),
            ("dedupe", options => options.Dedup = true),
            ("big-pcluster", options => options.MaxPclusterSize = 16384),
            ("xattrs", options => options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
            {
                ["a.txt"] =
                [
                    new ErofsXattrEntry { Name = "user.test", Value = new byte[] { 1, 2 } },
                    new ErofsXattrEntry { Name = "security.selinux", Value = new byte[] { 0x61, 0x62 } },
                ],
            }),
            ("shared-xattrs", options =>
            {
                options.InlineXattrTolerance = 0;
                IReadOnlyList<ErofsXattrEntry> shared = [new ErofsXattrEntry { Name = "user.shared", Value = new byte[] { 7 } }];
                options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
                {
                    ["a.txt"] = shared,
                    ["dir/b.bin"] = shared,
                    ["dir/sub/c.txt"] = shared,
                };
            }),
            ("xattr-prefixes", options =>
            {
                options.XattrNamePrefixes = ["user.long.prefix."];
                options.FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
                {
                    ["a.txt"] = [new ErofsXattrEntry { Name = "user.long.prefix.test", Value = new byte[] { 5 } }],
                };
            }),
        };
        var options = new ErofsCheckOptions { VerifyPayloads = true };
        foreach (var (name, configure) in variants)
        {
            var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, configure);
            var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes, name + ".erofs");
            var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);
            Assert.True(report.IsHealthy, name + ": " + Describe(report));
            Assert.Equal(0, report.WarningCount);
            Assert.Equal(3, report.VerifiedPayloadCount);
        }
    }

    [Fact]
    public async Task CheckAsync_InvalidMagic_ReportsCriticalAndRejectsDump()
    {
        using var temp = new TempDirectory();
        var bytes = new byte[4096];
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Equal(1, report.CriticalCount);
        Assert.Null(report.Geometry);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockMagic && issue.Severity == ErofsCheckSeverity.Critical);
        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken));
        var repair = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);
        Assert.False(repair.OutputWritten);
        Assert.Equal(ErofsRepairStatus.Unrepairable, repair.Status);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task CheckAsync_SuperblockChecksumMismatch_ReportsRepairableError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        bytes[ErofsSuperblock.SuperblockOffset + 4] ^= 0xFF;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        var issue = Assert.Single(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockChecksum);
        Assert.Equal(ErofsCheckSeverity.Error, issue.Severity);
        Assert.Equal(ErofsRepairAction.SuperblockChecksum, issue.RepairAction);
        Assert.True(issue.Repairable);
    }

    [Fact]
    public async Task CheckAsync_MalformedRootDirectory_ReportsErrorAndRejectsConsumers()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var superblock = ErofsMaintenanceTestSupport.Superblock(bytes);
        var inodeOffset = ErofsMaintenanceTestSupport.RootInodeOffset(bytes);
        var inode = ErofsMaintenanceTestSupport.ReadInode(bytes, superblock.RootNid64);
        Assert.Equal(ErofsDataLayout.Inline, inode.DataLayout);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(inodeOffset + inode.InlineDataOffset + 8), 0);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var outputDirectory = Path.Combine(temp.Path, "extracted");
        var repairedPath = Path.Combine(temp.Path, "repaired.erofs");

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.DirectoryMalformed && issue.Severity == ErofsCheckSeverity.Error);
        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            ErofsImageMaintenance.DumpAsync(path, null, TestContext.Current.CancellationToken));
        var allowed = await ErofsImageMaintenance.DumpAsync(path,
            new ErofsDumpOptions { AllowInconsistent = true }, TestContext.Current.CancellationToken);
        Assert.Contains(allowed.Issues, issue => issue.Code == ErofsIssueCode.DirectoryMalformed);
        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            ErofsImageMaintenance.ExtractAsync(path, outputDirectory, null, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(outputDirectory));
        var repair = await ErofsImageMaintenance.RepairAsync(path, repairedPath, null, TestContext.Current.CancellationToken);
        Assert.False(repair.OutputWritten);
        Assert.Equal(ErofsRepairStatus.Unrepairable, repair.Status);
        Assert.False(File.Exists(repairedPath));
    }

    [Fact]
    public async Task CheckAsync_ExtraDevicesWithoutTable_ReportsDeviceTableFeature()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 86), 1);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.DeviceTableFeature);
    }

    [Theory]
    [InlineData(100, ErofsIssueCode.ImageTooSmall)]
    [InlineData(-4096, ErofsIssueCode.ImageBlockCount)]
    public async Task CheckAsync_TruncatedImage_ReportsError(int lengthAdjustment, ErofsIssueCode expectedCode)
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var length = lengthAdjustment < 0 ? bytes.Length + lengthAdjustment : lengthAdjustment;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes.AsSpan(0, length).ToArray());

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == expectedCode);
    }

    [Fact]
    public async Task CheckAsync_EntryBudgetExhausted_ReportsTruncatedBudgetIssue()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var options = new ErofsCheckOptions { MaximumEntries = 1 };

        var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.True(report.IssuesTruncated);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.BudgetEntries && issue.Severity == ErofsCheckSeverity.Critical);
    }

    [Fact]
    public async Task CheckAsync_DepthBudgetExhausted_ReportsBudgetDepth()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var options = new ErofsCheckOptions { MaximumDepth = 1 };

        var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.True(report.IssuesTruncated);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.BudgetDepth);
    }

    [Fact]
    public async Task CheckAsync_PayloadBudgetExhausted_ReportsBudgetPayloadBytes()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var options = new ErofsCheckOptions { VerifyPayloads = true, MaximumVerifiedBytes = 1 };

        var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.True(report.IssuesTruncated);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.BudgetPayloadBytes);
    }

    [Fact]
    public async Task CheckAsync_IssueBudgetExhausted_ReportsSingleBudgetIssue()
    {
        using var temp = new TempDirectory();
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, new byte[4096]);
        var options = new ErofsCheckOptions { MaximumIssues = 1 };

        var report = await ErofsImageMaintenance.CheckAsync(path, options, TestContext.Current.CancellationToken);

        Assert.True(report.IssuesTruncated);
        Assert.Single(report.Issues);
        Assert.Equal(ErofsIssueCode.BudgetIssues, report.Issues[0].Code);
        Assert.Equal(ErofsCheckSeverity.Critical, report.Issues[0].Severity);
    }

    [Fact]
    public async Task CheckAsync_ChunkFormatUndefinedBits_ReportsChunkFormatError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => { options.Compress = false; options.ChunkSize = 8192; });
        ulong nid;
        using (var parser = new ErofsParser(bytes))
        {
            nid = parser.EnumerateFiles().Single(entry => entry.Path == "dir/b.bin").Nid;
        }

        var inodeOffset = ErofsMaintenanceTestSupport.InodeOffset(bytes, nid);
        var format = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(inodeOffset + 16));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(inodeOffset + 16), format | 0x80u);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.ChunkFormat);
    }

    [Fact]
    public async Task CheckAsync_PackedInodeMissing_ReportsFragmentError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => { options.Fragments = true; options.AllFilesAsFragments = true; });
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 96), 0);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.CompressionFragment);
    }

    [Fact]
    public async Task CheckAsync_InvalidXattrNameIndex_ReportsMalformedXattrError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.FileXattrs =
            new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
            {
                ["a.txt"] = [new ErofsXattrEntry { Name = "user.test", Value = new byte[] { 1, 2 } }],
            });
        ulong nid;
        using (var parser = new ErofsParser(bytes))
        {
            nid = parser.EnumerateFiles().Single(entry => entry.Path == "a.txt").Nid;
        }

        var inodeOffset = ErofsMaintenanceTestSupport.InodeOffset(bytes, nid);
        var inode = ErofsMaintenanceTestSupport.ReadInode(bytes, nid);
        Assert.True(inode.XattrICount > 0);
        bytes[inodeOffset + inode.OnDiskSize + 13] = 5;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.XattrMalformed);
    }

    [Fact]
    public async Task CheckAsync_XattrNameFilterMismatch_ReportsRepairableWarning()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.FileXattrs =
            new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>
            {
                ["a.txt"] = [new ErofsXattrEntry { Name = "user.test", Value = new byte[] { 1, 2 } }],
            });
        ulong nid;
        using (var parser = new ErofsParser(bytes))
        {
            nid = parser.EnumerateFiles().Single(entry => entry.Path == "a.txt").Nid;
        }

        var inodeOffset = ErofsMaintenanceTestSupport.InodeOffset(bytes, nid);
        var inode = ErofsMaintenanceTestSupport.ReadInode(bytes, nid);
        bytes[inodeOffset + inode.OnDiskSize] ^= 0xFF;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        var issue = Assert.Single(report.Issues, issue => issue.Code == ErofsIssueCode.XattrNameFilter);
        Assert.Equal(ErofsCheckSeverity.Warning, issue.Severity);
        Assert.Equal(ErofsRepairAction.XattrNameFilter, issue.RepairAction);
    }

    [Fact]
    public async Task CheckAsync_InvalidBlockSizeShift_ReportsCriticalBlockSize()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        bytes[ErofsSuperblock.SuperblockOffset + 12] = 7;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Null(report.Geometry);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockBlockSize && issue.Severity == ErofsCheckSeverity.Critical);
    }

    [Fact]
    public async Task CheckAsync_DirectoryBlockShiftMismatch_ReportsDirectoryBlockSizeError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        bytes[ErofsSuperblock.SuperblockOffset + 90] = 11;
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockDirectoryBlockSize);
    }

    [Fact]
    public async Task CheckAsync_UnknownIncompatFeature_ReportsUnknownFeatureError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var offset = ErofsSuperblock.SuperblockOffset + 80;
        var incompat = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), incompat | 0x80000000u);
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockUnknownFeature);
    }

    [Fact]
    public async Task CheckAsync_CompressionBitmapOutsideDefinedAlgorithms_ReportsBitmapError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var offset = ErofsSuperblock.SuperblockOffset + 80;
        var incompat = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), incompat | 0x2u);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 84), 0xFFFF);
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.SuperblockCompressionBitmap);
    }

    [Fact]
    public async Task CheckAsync_DeviceTableSlotOffsetBeyondDevice_ReportsDeviceTableOffsetError()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var offset = ErofsSuperblock.SuperblockOffset + 80;
        var incompat = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), incompat | 0x8u);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 86), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 88), ushort.MaxValue);
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);

        Assert.False(report.IsHealthy);
        Assert.Contains(report.Issues, issue => issue.Code == ErofsIssueCode.DeviceTableOffset);
    }
    [Fact]
    public async Task CheckAsync_StreamOverload_LeavesStreamOpenAndReportsHealthy()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        await using var stream = new MemoryStream(bytes, writable: false);

        var report = await ErofsImageMaintenance.CheckAsync(stream, null, TestContext.Current.CancellationToken);

        Assert.True(report.IsHealthy, Describe(report));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public async Task CheckAsync_PreCanceledToken_ThrowsOperationCanceled()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ErofsImageMaintenance.CheckAsync(path, null, source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ErofsImageMaintenance.DumpAsync(path, null, source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ErofsImageMaintenance.RepairAsync(path, Path.Combine(temp.Path, "out.erofs"), null, source.Token));
        Assert.False(File.Exists(Path.Combine(temp.Path, "out.erofs")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ErofsImageMaintenance.ExtractAsync(path, Path.Combine(temp.Path, "out"), null, source.Token));
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "out")));
    }

    [Fact]
    public async Task CheckAsync_CorruptedCompressedPcluster_IsReportedOnlyWhenPayloadsAreVerified()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var initialPath = ErofsMaintenanceTestSupport.WriteImage(temp, bytes, "initial.erofs");
        var dump = await ErofsImageMaintenance.DumpAsync(initialPath, null, TestContext.Current.CancellationToken);
        var extent = dump.GetExtents("dir/sub/c.txt").First(item =>
            item.Kind == ErofsDumpExtentKind.Compressed && item.Storage == ErofsDumpStorage.Image && item.PhysicalLength > 0);
        bytes.AsSpan(checked((int)extent.PhysicalOffset), checked((int)extent.PhysicalLength)).Clear();
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes, "corrupted.erofs");

        var structural = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);
        Assert.True(structural.IsHealthy, Describe(structural));
        var verified = await ErofsImageMaintenance.CheckAsync(path, new ErofsCheckOptions { VerifyPayloads = true },
            TestContext.Current.CancellationToken);
        Assert.False(verified.IsHealthy);
        Assert.Contains(verified.Issues, issue => issue.Code == ErofsIssueCode.DataVerifyFailed && issue.Path == "dir/sub/c.txt");
    }
    private static string Describe(ErofsCheckReport report)
        => string.Join(" | ", report.Issues.Select(issue =>
            $"{issue.Severity}:{issue.Code}:{issue.Path}:{issue.Inode}:{issue.Message}"));
}