using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Maintenance;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsMaintenanceExtractionTests
{
    [Fact]
    public async Task ExtractAsync_ValidCompressedImage_ExtractsAndVerifiesRegularFiles()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "extracted");

        var report = await ErofsImageMaintenance.ExtractAsync(path, output, null, TestContext.Current.CancellationToken);

        Assert.True(report.Check.IsHealthy);
        Assert.True(report.IsVerified);
        Assert.Equal(3, report.FileCount);
        Assert.Equal(2, report.DirectoryCount);
        Assert.Equal(0, report.SymlinkCount);
        Assert.Equal(0, report.SpecialFileCount);
        Assert.Equal(29005L, report.ExtractedBytes);
        Assert.Equal(3, report.VerifiedRegularFileCount);
        Assert.Equal(29005L, report.VerifiedBytes);
        Assert.Equal(0, report.SymlinkFallbackCount);
        Assert.Equal("alpha", File.ReadAllText(Path.Combine(output, "a.txt")));
        Assert.True(Directory.Exists(Path.Combine(output, "dir", "sub")));
        Assert.Equal(string.Concat(Enumerable.Repeat("compress me ", 2000)),
            File.ReadAllText(Path.Combine(output, "dir", "sub", "c.txt")));
        var expected = Enumerable.Range(0, 5000).Select(index => (byte)(index * 31)).ToArray();
        Assert.Equal(expected, File.ReadAllBytes(Path.Combine(output, "dir", "b.bin")));
    }

    [Fact]
    public async Task ExtractAsync_CorruptImage_RejectsBeforeCreatingOutput()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options => options.Compress = false);
        var inodeOffset = ErofsMaintenanceTestSupport.RootInodeOffset(bytes);
        var inode = ErofsMaintenanceTestSupport.ReadInode(bytes, ErofsMaintenanceTestSupport.Superblock(bytes).RootNid64);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(
            bytes.AsSpan(inodeOffset + inode.InlineDataOffset + 8), 0);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "extracted");

        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            ErofsImageMaintenance.ExtractAsync(path, output, null, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task VerifyExtractionAsync_ValidImage_UsesTemporaryDirectoryAndCleansIt()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);

        var report = await ErofsImageMaintenance.VerifyExtractionAsync(path, null, TestContext.Current.CancellationToken);

        Assert.True(report.IsVerified);
        Assert.Equal(3, report.FileCount);
        Assert.Equal(3, report.VerifiedRegularFileCount);
        Assert.Equal(29005L, report.VerifiedBytes);
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(report.OutputDirectory),
            StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(report.OutputDirectory));
    }

    [Fact]
    public async Task ExtractAsync_ExistingFileWithoutOverwrite_PreservesExistingContentAndVerifiesNewFiles()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp);
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "extracted");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "a.txt"), "old");

        var report = await ErofsImageMaintenance.ExtractAsync(path, output,
            new ErofsExtractOptions { Overwrite = false }, TestContext.Current.CancellationToken);

        Assert.Equal("old", File.ReadAllText(Path.Combine(output, "a.txt")));
        Assert.Equal(3, report.FileCount);
        Assert.Equal(2, report.VerifiedRegularFileCount);
        Assert.Equal(29000L, report.VerifiedBytes);
        Assert.True(report.IsVerified);
        Assert.True(File.Exists(Path.Combine(output, "dir", "b.bin")));
    }
    [Fact]
    public async Task ExtractAsync_CompressedDirectoryImage_ReportsUnsupportedLayout()
    {
        using var temp = new TempDirectory();
        var bytes = ErofsMaintenanceTestSupport.BuildImage(temp, options =>
        {
            options.CompressDirectories = true;
            options.Fragments = true;
        });
        var path = ErofsMaintenanceTestSupport.WriteImage(temp, bytes);
        var output = Path.Combine(temp.Path, "extracted");

        await Assert.ThrowsAsync<FileSystemUnsupportedFeatureException>(() =>
            ErofsImageMaintenance.ExtractAsync(path, output, null, TestContext.Current.CancellationToken));
    }
}