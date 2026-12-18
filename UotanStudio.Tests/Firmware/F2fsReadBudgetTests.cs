using UotanStudio.FileSystem;
using UotanStudio.FileSystem.F2fs;
using UotanStudio.FileSystem.F2fs.Planner;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class F2fsReadBudgetTests
{
    [Fact]
    public void Parser_InvalidConstructorArguments_Throw()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "budget-args", F2fsReadFixture.PlainEntries());
        Assert.Throws<ArgumentOutOfRangeException>(() => new F2fsParser(new MemoryStream(image, writable: false), 0, long.MaxValue, TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentOutOfRangeException>(() => new F2fsParser(new MemoryStream(image, writable: false), 1, 0, TestContext.Current.CancellationToken));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => new F2fsParser(new MemoryStream(image, writable: false), 1, 1, cancelled.Token));
    }

    [Fact]
    public void ListFiles_EntryBudgetExceeded_Throws()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("a.txt", "a"u8, mtime: (uint)F2fsReadFixture.BuildTime),
            F2fsSloadEntry.File("b.txt", "b"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-entries", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false), 1, long.MaxValue, TestContext.Current.CancellationToken);
        Assert.Throws<FileSystemCorruptedException>(parser.ListFiles);
    }

    [Fact]
    public void ListFiles_PathBudgetExceeded_Throws()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("long-name.txt", "a"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-path", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false), 100, 3, TestContext.Current.CancellationToken);
        Assert.Throws<FileSystemCorruptedException>(parser.ListFiles);
    }

    [Fact]
    public void ReadFile_OutputBudgetExceeded_Throws()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("large.bin", F2fsReadFixture.BuildLargerContent(4), mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-output", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false)) { MaximumOutputBytes = 16 };
        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("large.bin", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ExtractToDirectory_OutputBudgetExceeded_PreservesExistingFile()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("large.bin", F2fsReadFixture.BuildLargerContent(4), mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-extract", entries);
        var output = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "large.bin"), "host");
        using var parser = new F2fsParser(new MemoryStream(image, writable: false)) { MaximumOutputBytes = 16 };
        Assert.Throws<FileSystemCorruptedException>(() => parser.ExtractToDirectory(output));
        Assert.Equal("host", File.ReadAllText(Path.Combine(output, "large.bin")));
        Assert.Single(Directory.EnumerateFiles(output));
    }

    [Fact]
    public void ReadFile_InvalidOrNonNormalizedPath_ThrowsArgumentException()
    {
        using var temp = new TempDirectory();
        var image = F2fsReadFixture.BuildBytes(temp, "budget-paths", F2fsReadFixture.PlainEntries());
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        Assert.Throws<ArgumentException>(() => parser.ReadFile("/hello.txt", new MemoryStream(), TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => parser.ReadFile("../hello.txt", new MemoryStream(), TestContext.Current.CancellationToken));
        Assert.Throws<ArgumentException>(() => parser.ReadFile("sub/../hello.txt", new MemoryStream(), TestContext.Current.CancellationToken));
        Assert.Throws<FileNotFoundException>(() => parser.ReadFile("missing.txt", new MemoryStream(), TestContext.Current.CancellationToken));
        Assert.Throws<InvalidOperationException>(() => parser.ReadFile("sub", new MemoryStream(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void ReadFile_CancelledDuringWrite_ThrowsOperationCanceled()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("large.bin", F2fsReadFixture.BuildLargerContent(4), mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-cancel-read", entries);
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        using var cancellation = new CancellationTokenSource();
        using var output = new CancellingWriteStream(cancellation);
        Assert.ThrowsAny<OperationCanceledException>(() => parser.ReadFile("large.bin", output, cancellation.Token));
    }

    [Fact]
    public void ExtractToDirectory_PreCancelledToken_LeavesExistingOutputUntouched()
    {
        using var temp = new TempDirectory();
        var entries = new List<F2fsSloadEntry>
        {
            F2fsSloadEntry.File("hello.txt", "image\n"u8, mtime: (uint)F2fsReadFixture.BuildTime),
        };
        var image = F2fsReadFixture.BuildBytes(temp, "budget-cancel-extract", entries);
        var output = Path.Combine(temp.Path, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "hello.txt"), "host");
        using var parser = new F2fsParser(new MemoryStream(image, writable: false));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => parser.ExtractToDirectory(output, null, cancellation.Token));
        Assert.Equal("host", File.ReadAllText(Path.Combine(output, "hello.txt")));
    }

    private sealed class CancellingWriteStream(CancellationTokenSource cancellation) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            cancellation.Cancel();
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            cancellation.Cancel();
        }
    }
}