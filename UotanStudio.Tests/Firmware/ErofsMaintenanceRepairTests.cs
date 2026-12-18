using System.Buffers.Binary;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Maintenance;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsMaintenanceRepairTests
{
    [Fact]
    public async Task RepairAsync_HealthyImage_WritesNothingAndReportsHealthy()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");

        var report = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.Equal(ErofsRepairStatus.Healthy, report.Status);
        Assert.False(report.OutputWritten);
        Assert.True(report.InitialCheck.IsHealthy);
        Assert.True(report.FinalCheck.IsHealthy);
        Assert.Empty(report.Repairs);
        Assert.False(File.Exists(output));
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task RepairAsync_SuperblockChecksumMismatch_RepairsAndPreservesInput()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var originalChecksum = bytes.AsSpan(ErofsSuperblock.SuperblockOffset + 4, 4).ToArray();
        bytes[ErofsSuperblock.SuperblockOffset + 4] ^= 0xFF;
        var corrupted = bytes.ToArray();
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");

        var report = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.Equal(ErofsRepairStatus.Repaired, report.Status);
        Assert.True(report.OutputWritten);
        Assert.False(report.InitialCheck.IsHealthy);
        Assert.True(report.FinalCheck.IsHealthy);
        Assert.Contains(report.Repairs, repair => repair.Action == ErofsRepairAction.SuperblockChecksum);
        var repaired = File.ReadAllBytes(output);
        Assert.Equal(originalChecksum, repaired.AsSpan(ErofsSuperblock.SuperblockOffset + 4, 4).ToArray());
        Assert.Equal(corrupted, File.ReadAllBytes(path));
        using var parser = new ErofsParser(repaired);
        Assert.Equal("alpha", System.Text.Encoding.UTF8.GetString(parser.ReadFileBytes("a.txt")));
        var check = await ErofsImageMaintenance.CheckAsync(output, null, TestContext.Current.CancellationToken);
        Assert.True(check.IsHealthy);
    }

    [Fact]
    public async Task RepairAsync_DisabledChecksumRepair_DoesNotPublishOutput()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        bytes[ErofsSuperblock.SuperblockOffset + 4] ^= 0xFF;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");
        var options = new ErofsRepairOptions { RepairSuperblockChecksum = false };

        var report = await ErofsImageMaintenance.RepairAsync(path, output, options, TestContext.Current.CancellationToken);

        Assert.Equal(ErofsRepairStatus.Unrepairable, report.Status);
        Assert.False(report.OutputWritten);
        Assert.False(File.Exists(output));
        Assert.False(report.FinalCheck.IsHealthy);
        Assert.Contains(report.InitialCheck.Issues, issue => issue.Code == ErofsIssueCode.SuperblockChecksum);
    }

    [Fact]
    public async Task RepairAsync_DirectoryFileTypeMismatch_RepairsByteAndChecksum()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        _ = ErofsMaintenanceTestSupport.RootDirectoryBlockDescription(bytes, "a.txt", out var fileTypeOffset);
        var expectedType = bytes[fileTypeOffset];
        bytes[fileTypeOffset] = 3;
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var mutated = bytes.ToArray();
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");

        var initial = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);
        var initialIssue = Assert.Single(initial.Issues, issue => issue.Code == ErofsIssueCode.DirectoryFileType);
        Assert.Equal(ErofsCheckSeverity.Warning, initialIssue.Severity);
        Assert.Equal(ErofsRepairAction.DirectoryFileType, initialIssue.RepairAction);
        Assert.Equal(fileTypeOffset, initialIssue.Offset);
        Assert.True(initial.IsHealthy);

        var report = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.True(report.OutputWritten);
        Assert.True(report.Status is ErofsRepairStatus.Repaired or ErofsRepairStatus.RepairedWithWarnings);
        Assert.True(report.FinalCheck.IsHealthy);
        Assert.Equal(0, report.FinalCheck.WarningCount);
        Assert.Contains(report.Repairs, repair => repair.Action == ErofsRepairAction.DirectoryFileType && repair.Offset == fileTypeOffset);
        var repaired = File.ReadAllBytes(output);
        Assert.Equal(expectedType, repaired[fileTypeOffset]);
        Assert.Equal(mutated, File.ReadAllBytes(path));
        var check = await ErofsImageMaintenance.CheckAsync(output, new ErofsCheckOptions { VerifyPayloads = true },
            TestContext.Current.CancellationToken);
        Assert.True(check.IsHealthy);
        Assert.Equal(0, check.WarningCount);
    }

    [Fact]
    public async Task RepairAsync_XattrNameFilterMismatch_RestoresFilterWord()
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
        var ibodyOffset = inodeOffset + inode.OnDiskSize;
        var expectedFilter = bytes.AsSpan(ibodyOffset, 4).ToArray();
        bytes[ibodyOffset] ^= 0xFF;
        ErofsMaintenanceTestSupport.RewriteChecksum(bytes, 4096);
        var mutated = bytes.ToArray();
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "repaired.erofs");

        var report = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.True(report.OutputWritten);
        Assert.True(report.FinalCheck.IsHealthy);
        Assert.Contains(report.Repairs, repair => repair.Action == ErofsRepairAction.XattrNameFilter && repair.Offset == ibodyOffset);
        var repaired = File.ReadAllBytes(output);
        Assert.Equal(expectedFilter, repaired.AsSpan(ibodyOffset, 4).ToArray());
        Assert.Equal(mutated, File.ReadAllBytes(path));
        var check = await ErofsImageMaintenance.CheckAsync(output, null, TestContext.Current.CancellationToken);
        Assert.True(check.IsHealthy);
        Assert.Equal(0, check.WarningCount);
    }

    [Fact]
    public async Task RepairAsync_UnrepairableCorruption_PreservesExistingOutput()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var superblock = ErofsMaintenanceTestSupport.Superblock(bytes);
        var inodeOffset = ErofsMaintenanceTestSupport.RootInodeOffset(bytes);
        var inode = ErofsMaintenanceTestSupport.ReadInode(bytes, superblock.RootNid64);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(inodeOffset + inode.InlineDataOffset + 8), 0);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "existing.erofs");
        var sentinel = new byte[] { 9, 8, 7, 6, 5 };
        File.WriteAllBytes(output, sentinel);

        var report = await ErofsImageMaintenance.RepairAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.Equal(ErofsRepairStatus.Unrepairable, report.Status);
        Assert.False(report.OutputWritten);
        Assert.Equal(sentinel, File.ReadAllBytes(output));
        Assert.Empty(Directory.EnumerateFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task RepairAsync_InPlace_RepairsInputAfterChecksumFailure()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        bytes[ErofsSuperblock.SuperblockOffset + 4] ^= 0xFF;
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.RepairAsync(path, path, null, TestContext.Current.CancellationToken);

        Assert.True(report.OutputWritten);
        Assert.Equal(ErofsRepairStatus.Repaired, report.Status);
        var check = await ErofsImageMaintenance.CheckAsync(path, null, TestContext.Current.CancellationToken);
        Assert.True(check.IsHealthy);
        Assert.Empty(Directory.EnumerateFiles(temp.Path, "*.tmp"));
    }
}