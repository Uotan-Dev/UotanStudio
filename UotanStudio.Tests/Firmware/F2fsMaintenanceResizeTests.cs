using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class F2fsMaintenanceResizeTests
{
    private const long SegmentSize = 2L * 1024 * 1024;

    [Fact]
    public async Task DefragmentAsync_CompressedImage_PreservesCompressionAndContent()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root, withCompressible: true);
        var image = Path.Combine(temp.Path, "compressed.img");
        F2fsMaintenanceFixture.Build(root, image, compression: true);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        Assert.True(before.Compression.CompressedFileCount > 0);
        var output = Path.Combine(temp.Path, "compressed-defrag.img");

        var report = await F2fsImageMaintenance.DefragmentAsync(image, output, cancellationToken: cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var after = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.Equal(before.Compression.CompressedFileCount, after.Compression.CompressedFileCount);
        Assert.Equal(before.Compression.CompressedBlockCount, after.Compression.CompressedBlockCount);
        Assert.True(after.Tree.Single(static entry => entry.Path == "compressible.txt").Compression.IsCompressed);
        Assert.Equal(64 * 1024, F2fsMaintenanceFixture.ReadF2fsFile(output, "compressible.txt").Length);
    }

    [Fact]
    public async Task CheckAsync_ReadOnlyImage_IsCleanAndRepairKeepsBytes()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "readonly.img");
        F2fsMaintenanceFixture.Build(root, image, readOnly: true);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = F2fsMaintenanceFixture.ReadImage(image);

        var report = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        var repair = await F2fsImageMaintenance.RepairAsync(image, image, cancellationToken);
        Assert.True(repair.IsClean, F2fsMaintenanceFixture.Describe(repair.Issues));
        Assert.False(repair.Changed);
        Assert.Equal(before, F2fsMaintenanceFixture.ReadImage(image));
        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        Assert.Contains(dump.Geometry.Features, static feature => feature == "read_only");
        Assert.Contains(dump.Tree, static entry => entry.Path == "hello.txt");
    }

    [Fact]
    public async Task ResizeAsync_ExpandImage_UpdatesGeometryAndPreservesTree()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "source.img");
        F2fsMaintenanceFixture.Build(root, image);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var beforePaths = before.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
        var target = checked((long)before.Geometry.ImageBytes + 2 * SegmentSize);
        var output = Path.Combine(temp.Path, "expanded.img");

        var resize = await F2fsImageMaintenance.ResizeAsync(image, output, target, cancellationToken: cancellationToken);

        Assert.True(resize.IsClean, F2fsMaintenanceFixture.Describe(resize.Issues));
        Assert.Equal(before.Geometry.ImageBytes, (ulong)resize.OriginalSizeBytes);
        Assert.Equal(target, resize.ResultSizeBytes);
        Assert.True(resize.ResultSegmentCount > resize.OriginalSegmentCount);
        Assert.Equal(target, new FileInfo(output).Length);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var after = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.Equal(after.Geometry.SegmentCountMain, resize.ResultSegmentCount);
        Assert.Equal(beforePaths, after.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
        Assert.Equal("inner content", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "sub/inner.txt")));
    }

    [Fact]
    public async Task ResizeAsync_ShrinkImage_UpdatesGeometryAndPreservesContent()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "source.img");
        var largeSize = 64L * 1024 * 1024;
        F2fsMaintenanceFixture.Build(root, image, imageSizeBytes: largeSize);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var target = 48L * 1024 * 1024;
        var output = Path.Combine(temp.Path, "shrunk.img");

        var resize = await F2fsImageMaintenance.ResizeAsync(image, output, target, cancellationToken: cancellationToken);

        Assert.True(resize.IsClean, F2fsMaintenanceFixture.Describe(resize.Issues));
        Assert.Equal(largeSize, resize.OriginalSizeBytes);
        Assert.Equal(target, resize.ResultSizeBytes);
        Assert.True(resize.ResultSegmentCount < resize.OriginalSegmentCount);
        Assert.Equal(target, new FileInfo(output).Length);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var after = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.Equal(
            before.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray(),
            after.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task ResizeAsync_TargetTooSmall_ThrowsAndPreservesDestination()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "source.img");
        F2fsMaintenanceFixture.Build(root, image);
        var destinationDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(destinationDirectory);
        var output = Path.Combine(destinationDirectory, "existing.img");
        File.WriteAllText(output, "keep");

        await Assert.ThrowsAnyAsync<FileSystemException>(() =>
            F2fsImageMaintenance.ResizeAsync(image, output, 2 * 1024 * 1024, cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Single(Directory.EnumerateFiles(destinationDirectory));
    }

    [Fact]
    public async Task ResizeAsync_CancelledToken_ThrowsAndLeavesDestinationUntouched()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "source.img");
        F2fsMaintenanceFixture.Build(root, image);
        var destinationDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(destinationDirectory);
        var output = Path.Combine(destinationDirectory, "existing.img");
        File.WriteAllText(output, "keep");
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            F2fsImageMaintenance.ResizeAsync(image, output, 32L * 1024 * 1024, cancellationToken: source.Token));

        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Single(Directory.EnumerateFiles(destinationDirectory));
    }

    [Fact]
    public async Task MinimizeAsync_LargeImage_ShrinksImageAndPreservesContent()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "large.img");
        var largeSize = 64L * 1024 * 1024;
        F2fsMaintenanceFixture.Build(root, image, imageSizeBytes: largeSize);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var beforePaths = before.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray();
        var output = Path.Combine(temp.Path, "minimized.img");

        var report = await F2fsImageMaintenance.MinimizeAsync(image, output, cancellationToken: cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        Assert.True(report.Changed);
        Assert.Equal(largeSize, report.OriginalSizeBytes);
        Assert.True(report.ResultSizeBytes < largeSize);
        Assert.True(report.ResultSegmentCount < report.OriginalSegmentCount);
        Assert.Equal(report.ResultSizeBytes, new FileInfo(output).Length);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        var after = await F2fsImageMaintenance.DumpAsync(output, cancellationToken);
        Assert.Equal(beforePaths, after.Tree.Select(static entry => entry.Path).OrderBy(static path => path, StringComparer.Ordinal).ToArray());
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
        Assert.Equal(before.Tree.Single(static entry => entry.Path == "large.bin").Size, after.Tree.Single(static entry => entry.Path == "large.bin").Size);
        Assert.Equal(F2fsMaintenanceFixture.ReadF2fsFile(image, "large.bin"), F2fsMaintenanceFixture.ReadF2fsFile(output, "large.bin"));
    }

    [Fact]
    public async Task DefragmentAsync_Image_CompactsAndPreservesContentAtSameSize()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "fragmented.img");
        var size = 64L * 1024 * 1024;
        F2fsMaintenanceFixture.Build(root, image, imageSizeBytes: size);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);
        Assert.True(before.IsClean, F2fsMaintenanceFixture.Describe(before.Issues));
        var output = Path.Combine(temp.Path, "defragmented.img");

        var report = await F2fsImageMaintenance.DefragmentAsync(image, output, cancellationToken: cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        Assert.Equal(size, report.SizeBytes);
        Assert.True(report.MovedBlocks > 0);
        Assert.True(report.ReclaimedSegments >= 0);
        Assert.Equal(size, new FileInfo(output).Length);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
        Assert.Equal(F2fsMaintenanceFixture.ReadF2fsFile(image, "blob.bin"), F2fsMaintenanceFixture.ReadF2fsFile(output, "blob.bin"));
    }

    [Fact]
    public async Task ResizeAsync_CorruptImageWithRepairBeforeResize_SucceedsAndPublishesCleanImage()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "corrupt.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes => F2fsMaintenanceFixture.WriteUInt32(bytes, 1024 + 3068, 0xDEADBEEF));
        var cancellationToken = TestContext.Current.CancellationToken;
        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var target = checked((long)dump.Geometry.ImageBytes + 2 * SegmentSize);
        var output = Path.Combine(temp.Path, "resized.img");

        var report = await F2fsImageMaintenance.ResizeAsync(image, output, target, repairBeforeResize: true,
            cancellationToken: cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        Assert.Equal(target, report.ResultSizeBytes);
        var verified = await F2fsImageMaintenance.CheckAsync(output, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(output, "hello.txt")));
    }

    [Fact]
    public async Task ResizeAsync_CorruptImageWithoutRepair_ThrowsAndPreservesDestination()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "corrupt.img");
        F2fsMaintenanceFixture.Build(root, image);
        F2fsMaintenanceFixture.PatchImage(image, static bytes => F2fsMaintenanceFixture.WriteUInt32(bytes, 1024 + 3068, 0xDEADBEEF));
        var cancellationToken = TestContext.Current.CancellationToken;
        var dump = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var target = checked((long)dump.Geometry.ImageBytes + 2 * SegmentSize);
        var destinationDirectory = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(destinationDirectory);
        var output = Path.Combine(destinationDirectory, "existing.img");
        File.WriteAllText(output, "keep");

        await Assert.ThrowsAsync<FileSystemCorruptedException>(() =>
            F2fsImageMaintenance.ResizeAsync(image, output, target, cancellationToken: cancellationToken));

        Assert.Equal("keep", File.ReadAllText(output));
        Assert.Single(Directory.EnumerateFiles(destinationDirectory));
    }

    [Fact]
    public async Task ResizeAsync_InPlace_ReplacesImageWithExpandedGeometry()
    {
        using var temp = new TempDirectory();
        var root = Path.Combine(temp.Path, "src");
        F2fsMaintenanceFixture.CreateTree(root);
        var image = Path.Combine(temp.Path, "inplace.img");
        F2fsMaintenanceFixture.Build(root, image);
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await F2fsImageMaintenance.DumpAsync(image, cancellationToken);
        var target = checked((long)before.Geometry.ImageBytes + 2 * SegmentSize);

        var report = await F2fsImageMaintenance.ResizeAsync(image, image, target, cancellationToken: cancellationToken);

        Assert.True(report.IsClean, F2fsMaintenanceFixture.Describe(report.Issues));
        Assert.Equal(target, new FileInfo(image).Length);
        var verified = await F2fsImageMaintenance.CheckAsync(image, cancellationToken);
        Assert.True(verified.IsClean, F2fsMaintenanceFixture.Describe(verified.Issues));
        Assert.Equal("hello f2fs maintenance", Encoding.UTF8.GetString(F2fsMaintenanceFixture.ReadF2fsFile(image, "hello.txt")));
    }
}