using System.Text;
using UotanStudio.Core;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Ext4;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class Ext4ReadBudgetAndValidationTests
{
    [Fact]
    public void Parser_DefaultAndExplicitBudgets_AreFiniteAndClamped()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        using (var parser = new Ext4Parser(new MemoryStream(image, writable: false)))
        {
            Assert.Equal(100_000, Ext4Parser.DefaultMaximumEntries);
            Assert.Equal(16L * 1024 * 1024, Ext4Parser.DefaultMaximumPathCharacters);
            Assert.Equal(100_000, parser.MaximumEntries);
            Assert.Equal(16L * 1024 * 1024, parser.MaximumPathCharacters);
            Assert.True(parser.MaximumOutputBytes > 0);
        }

        using (var clamped = new Ext4Parser(new MemoryStream(image, writable: false), int.MaxValue,
            long.MaxValue, TestContext.Current.CancellationToken))
        {
            Assert.Equal(1_000_000, clamped.MaximumEntries);
            Assert.Equal(64L * 1024 * 1024, clamped.MaximumPathCharacters);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Ext4Parser(new MemoryStream(image, writable: false), 0, 100, default));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Ext4Parser(new MemoryStream(image, writable: false), 100, 0, default));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Ext4Parser(new MemoryStream(image, writable: false), 100, 100, 0, default));
    }

    [Fact]
    public void Parser_OutputBudgetExceeded_ReadFileThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("payload.bin", Enumerable.Range(0, 16).Select(static value => (byte)value).ToArray()));
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false), 1000, 1_000_000, 8,
            TestContext.Current.CancellationToken);

        using var output = new MemoryStream();
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("payload.bin", output));
        Assert.Empty(output.ToArray());
    }

    [Fact]
    public void Parser_CumulativeOutputBudgetExceeded_ExtractionStopsBeforeOverflowingEntry()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("a-first.bin", Enumerable.Repeat((byte)1, 4).ToArray()),
            ("b-second.bin", Enumerable.Repeat((byte)2, 8).ToArray()));
        var output = Path.Combine(temp.Path, "out");
        using var parser = new Ext4Parser(new MemoryStream(image, writable: false), 1000, 1_000_000, 10,
            TestContext.Current.CancellationToken);

        Assert.Throws<FileSystemCorruptedException>(() => parser.ExtractToDirectory(output));

        Assert.True(File.Exists(Path.Combine(output, "a-first.bin")));
        Assert.Equal(4, new FileInfo(Path.Combine(output, "a-first.bin")).Length);
        Assert.False(File.Exists(Path.Combine(output, "b-second.bin")));
    }

    [Fact]
    public async Task Handler_OutputBudgetExceeded_ReturnsFailure()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp,
            ("payload.bin", Enumerable.Repeat((byte)7, 64).ToArray()));
        var imagePath = Path.Combine(temp.Path, "budget.img");
        File.WriteAllBytes(imagePath, image);
        var output = Path.Combine(temp.Path, "out");
        var handler = new Ext4FormatHandler();

        var result = await handler.UnpackAsync(imagePath, output,
            new UnpackOptions { MaximumOutputBytes = 8 }, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("output budget", result.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Parser_StreamShorterThanSuperblock_ThrowsFileSystemCorruptedException()
    {
        Assert.Throws<FileSystemCorruptedException>(() =>
            new Ext4Parser(new MemoryStream(new byte[100], writable: false)));
    }

    [Fact]
    public void Parser_InvalidGeometry_ThrowsFileSystemCorruptedException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, Ext4ReadTestSupport.SuperblockOffset + 4, 0);

        Assert.Throws<FileSystemCorruptedException>(() =>
            new Ext4Parser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public void Parser_UnsupportedBlockSize_ThrowsFileSystemUnsupportedFeatureException()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        Ext4ReadTestSupport.WriteU32(image, Ext4ReadTestSupport.SuperblockOffset + 24, 8);

        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            new Ext4Parser(new MemoryStream(image, writable: false)));
    }

    [Fact]
    public async Task Parser_IndependentInstances_ReadConcurrentlyWithoutSharedState()
    {
        using var temp = new TempDirectory();
        var image = Ext4ReadTestSupport.BuildImage(temp, ("a.txt", Encoding.UTF8.GetBytes("alpha")));
        var token = TestContext.Current.CancellationToken;
        var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            using var parser = new Ext4Parser(new MemoryStream(image, writable: false), 1000, 1_000_000, 64, token);
            using var output = new MemoryStream();
            parser.ReadFile("a.txt", output);
            return Encoding.UTF8.GetString(output.ToArray());
        }, token));

        var results = await Task.WhenAll(tasks);

        Assert.All(results, value => Assert.Equal("alpha", value));
    }
}