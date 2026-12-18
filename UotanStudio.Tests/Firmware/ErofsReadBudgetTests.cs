using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsReadBudgetTests : IDisposable
{
    private const int BlockSize = 4096;

    private const ulong PinnedBuildTime = 1_700_000_000UL;

    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "uotan-erofs-read-budget-" + Guid.NewGuid().ToString("N"));

    public ErofsReadBudgetTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void PublicConstructors_DefaultBudgets_AreFiniteAndExposeEffectiveValues()
    {
        using var source = new TempDirectory();
        source.WriteBytes("hello.txt", "hello"u8.ToArray());
        var image = InMemoryImage.Erofs(source.Path, PlainOptions());
        var imagePath = Path.Combine(_root, "image.erofs");
        File.WriteAllBytes(imagePath, image);

        using (var parser = new ErofsParser(image))
        {
            Assert.Equal(ErofsParser.DefaultMaximumEntries, parser.MaximumEntries);
            Assert.Equal(ErofsParser.DefaultMaximumPathCharacters, parser.MaximumPathCharacters);
            Assert.InRange(parser.MaximumEntries, 1, int.MaxValue - 1);
            Assert.InRange(parser.MaximumPathCharacters, 1, long.MaxValue - 1);
        }

        using (var parser = new ErofsParser(imagePath))
        {
            Assert.Equal(ErofsParser.DefaultMaximumEntries, parser.MaximumEntries);
            Assert.Equal(ErofsParser.DefaultMaximumPathCharacters, parser.MaximumPathCharacters);
        }

        using (var stream = new MemoryStream(image, writable: false))
        using (var parser = new ErofsParser(stream))
        {
            Assert.Equal(ErofsParser.DefaultMaximumEntries, parser.MaximumEntries);
            Assert.Equal(ErofsParser.DefaultMaximumPathCharacters, parser.MaximumPathCharacters);
        }

        using (var stream = new MemoryStream(image, writable: false))
        using (var parser = new ErofsParser(stream, int.MaxValue, long.MaxValue,
                   TestContext.Current.CancellationToken))
        {
            Assert.InRange(parser.MaximumEntries, 1, 1_000_000);
            Assert.InRange(parser.MaximumPathCharacters, 1, 64L * 1024 * 1024);
            Assert.True(parser.MaximumEntries < int.MaxValue);
            Assert.True(parser.MaximumPathCharacters < long.MaxValue);
        }
    }

    [Fact]
    public void ReadAndExtract_DeclaredSizeAboveOutputBudget_RejectsWithoutPublishingOutput()
    {
        using var source = new TempDirectory();
        var payload = Enumerable.Repeat((byte)0x5A, 2 * BlockSize).ToArray();
        source.WriteBytes("large.bin", payload);
        var image = InMemoryImage.Erofs(source.Path, PlainOptions());
        using var parser = new ErofsParser(image) { MaximumOutputBytes = BlockSize };

        Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFileBytes("large.bin"));
        using (var target = new MemoryStream())
        {
            Assert.Throws<FileSystemCorruptedException>(() => parser.ReadFile("large.bin", target));
            Assert.Equal(0, target.Length);
        }

        var output = Path.Combine(_root, "out-budget");
        Assert.Throws<FileSystemCorruptedException>(() => parser.ExtractToDirectory(output));
        Assert.False(File.Exists(Path.Combine(output, "large.bin")));
        Assert.Empty(Directory.GetFiles(output, "*.tmp-*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ExtractToDirectory_PreCancelledToken_RejectsBeforeCreatingOutput()
    {
        using var source = new TempDirectory();
        source.WriteBytes("a.txt", "payload"u8.ToArray());
        var image = InMemoryImage.Erofs(source.Path, PlainOptions());
        using var parser = new ErofsParser(image);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var output = Path.Combine(_root, "out-cancelled");

        Assert.Throws<OperationCanceledException>(() =>
            parser.ExtractToDirectory(output, null, cancellation.Token));

        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void MaintenanceAccessors_MetaboxBytesAndInodeData_MatchSourcePayload()
    {
        using var source = new TempDirectory();
        var payload = Encoding.UTF8.GetBytes("metabox payload");
        source.WriteBytes("file.bin", payload);
        var options = PlainOptions();
        options.Metabox = true;
        var image = InMemoryImage.Erofs(source.Path, options);
        using var parser = new ErofsParser(image);
        var entry = Assert.Single(parser.EnumerateFiles());

        var metabox = parser.MetaboxBytesForMaintenance;

        Assert.NotNull(metabox);
        Assert.NotEmpty(metabox);
        using var data = new MemoryStream();
        parser.ReadInodeDataForMaintenance(entry.Nid, data);
        Assert.Equal(payload, data.ToArray());
    }

    [Fact]
    public void MaintenanceAccessors_PackedInodeRange_DecodesAndHonorsOutputBudget()
    {
        using var source = new TempDirectory();
        var payload = Compressible(200_000);
        source.WriteBytes("big.bin", payload);
        var options = new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = true,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = BlockSize,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = PinnedBuildTime,
            Fragments = true,
        };
        var image = InMemoryImage.Erofs(source.Path, options);
        using (var parser = new ErofsParser(image))
        {
            Assert.NotEqual(0UL, parser.Superblock.PackedNid);
            var entry = Assert.Single(parser.EnumerateFiles());
            using var data = new MemoryStream();
            parser.ReadInodeDataForMaintenance(entry.Nid, data);
            Assert.Equal(payload, data.ToArray());
            using var packed = new MemoryStream();
            parser.WritePackedInodeRangeForMaintenance(0, 64, packed);
            Assert.Equal(64, packed.Length);
        }

        using (var bounded = new ErofsParser(image) { MaximumOutputBytes = 16 })
        {
            Assert.Throws<FileSystemCorruptedException>(() =>
                bounded.WritePackedInodeRangeForMaintenance(0, 64, Stream.Null));
        }
    }

    private static ErofsOptions PlainOptions() => new()
    {
        BlockSize = BlockSize,
        Compress = false,
        SuperblockChecksum = false,
        Uuid = new byte[16],
        BuildTime = PinnedBuildTime,
    };

    private static byte[] Compressible(int length)
    {
        var payload = new byte[length];
        var position = 0;
        for (var i = 0; position < payload.Length; i++)
        {
            var line = Encoding.ASCII.GetBytes($"UotanStudio EROFS packed range probe line {i:D8}\n");
            var count = Math.Min(line.Length, payload.Length - position);
            line.AsSpan(0, count).CopyTo(payload.AsSpan(position));
            position += count;
        }

        return payload;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}