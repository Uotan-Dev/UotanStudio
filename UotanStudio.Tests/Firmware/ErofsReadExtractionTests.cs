using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsReadExtractionTests : IDisposable
{
    private const int BlockSize = 4096;

    private const ulong PinnedBuildTime = 1_700_000_000UL;

    private readonly string _root = Path.Combine(Path.GetTempPath(),
        "uotan-erofs-read-extraction-" + Guid.NewGuid().ToString("N"));

    public ErofsReadExtractionTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void ExtractToDirectory_ManifestSymlinksIncludingAbsoluteTarget_RestoresLinksOrRecordsFallbacks()
    {
        using var host = new TempDirectory();
        host.WriteBytes("data.bin", "payload"u8.ToArray());
        host.Write("relative-link", "placeholder");
        host.Write("absolute-link", "placeholder");
        var manifest = Manifest(
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("relative-link", FileSystemSourceEntryKind.Symlink, 0xA1FF) with { SymlinkTarget = "data.bin" },
            Entry("absolute-link", FileSystemSourceEntryKind.Symlink, 0xA1FF) with { SymlinkTarget = "/absolute/target" });
        var image = BuildImage(host.Path, manifest);
        using var parser = new ErofsParser(image);
        var output = Path.Combine(_root, "extract-symlinks");

        parser.ExtractToDirectory(output);

        var expectedFallbacks = 0;
        AssertLinkOrFallback(Path.Combine(output, "relative-link"), "data.bin", ref expectedFallbacks);
        AssertLinkOrFallback(Path.Combine(output, "absolute-link"), "/absolute/target", ref expectedFallbacks);
        Assert.Equal(expectedFallbacks, parser.SymlinkFallbacks);
    }

    [Fact]
    public async Task FormatHandlerUnpack_AbsoluteSymlinkFallback_ReportsSymlinkFallbacksMetadata()
    {
        using var host = new TempDirectory();
        host.Write("absolute-link", "placeholder");
        var manifest = Manifest(
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("absolute-link", FileSystemSourceEntryKind.Symlink, 0xA1FF) with { SymlinkTarget = "/absolute/target" });
        var image = BuildImage(host.Path, manifest);
        var imagePath = Path.Combine(_root, "symlink-fallback.erofs");
        await File.WriteAllBytesAsync(imagePath, image, TestContext.Current.CancellationToken);
        var output = Path.Combine(_root, "extract-handler");

        var result = await new ErofsFormatHandler().UnpackAsync(
            imagePath, output, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        var linkPath = Path.Combine(output, "absolute-link");
        var linkTarget = new FileInfo(linkPath).LinkTarget;
        if (linkTarget is not null)
        {
            Assert.Equal("/absolute/target", linkTarget);
            Assert.False(result.Metadata.ContainsKey("SymlinkFallbacks"));
        }
        else
        {
            Assert.Equal("/absolute/target", File.ReadAllText(linkPath));
            Assert.Equal("1", result.Metadata["SymlinkFallbacks"]);
        }
    }

    [Fact]
    public void ExtractToDirectory_ManifestHardlinkGroup_RestoresHardLinksWhenHostSupportsOrCopies()
    {
        using var host = new TempDirectory();
        host.WriteBytes("first.bin", "shared"u8.ToArray());
        host.WriteBytes("second.bin", "shared"u8.ToArray());
        var manifest = Manifest(
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("first.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with { HardlinkGroup = 1 },
            Entry("second.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with { HardlinkGroup = 1 });
        var image = BuildImage(host.Path, manifest);
        using var parser = new ErofsParser(image);
        var output = Path.Combine(_root, "extract-hardlinks");

        parser.ExtractToDirectory(output);

        var first = Path.Combine(output, "first.bin");
        var second = Path.Combine(output, "second.bin");
        Assert.Equal("shared", File.ReadAllText(first));
        Assert.Equal("shared", File.ReadAllText(second));
        var linkSupported = HostSupportsHardLinks();
        File.WriteAllText(first, "changed");
        Assert.Equal(linkSupported ? "changed" : "shared", File.ReadAllText(second));
    }

    [Fact]
    public void ExtractToDirectory_ManifestSpecialEntries_RestoresHostNodesOrKeepsEmptyPlaceholders()
    {
        using var host = new TempDirectory();
        host.Write("dev/null", "placeholder");
        host.Write("run/pipe", "placeholder");
        host.Write("run/sock", "placeholder");
        var manifest = Manifest(
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("dev", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("dev/null", FileSystemSourceEntryKind.CharacterDevice, 0x21B6) with { Rdev = 0x103 },
            Entry("run", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("run/pipe", FileSystemSourceEntryKind.Fifo, 0x11A4),
            Entry("run/sock", FileSystemSourceEntryKind.Socket, 0xC1A4));
        var image = BuildImage(host.Path, manifest);
        using var parser = new ErofsParser(image);
        var output = Path.Combine(_root, "extract-special");

        parser.ExtractToDirectory(output);

        var entries = parser.EnumerateFiles().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.True(entries["dev/null"].IsCharacterDevice);
        Assert.Equal(0x21B6, entries["dev/null"].Mode);
        Assert.Equal(0x103u, entries["dev/null"].DeviceId);
        Assert.True(entries["run/pipe"].IsFifo);
        Assert.True(entries["run/sock"].IsSocket);
        foreach (var relative in new[] { "dev/null", "run/pipe", "run/sock" })
        {
            var path = Path.Combine(output, relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(path) || Directory.Exists(path), relative);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(0, new FileInfo(path).Length);
            }
        }
    }

    [Fact]
    public void ExtractToDirectory_ManifestMetadata_AppliesTimeAndPermissionsWithinHostCapabilities()
    {
        using var host = new TempDirectory();
        host.WriteBytes("sub/data.bin", "payload"u8.ToArray());
        const long fileSeconds = 1_700_000_123L;
        const uint fileNanoseconds = 400_000_000u;
        const long directorySeconds = 1_700_000_456L;
        var manifest = Manifest(
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED) with
            {
                MtimeSeconds = (long)PinnedBuildTime,
            },
            Entry("sub", FileSystemSourceEntryKind.Directory, 0x41E8) with
            {
                MtimeSeconds = directorySeconds,
            },
            Entry("sub/data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A0) with
            {
                MtimeSeconds = fileSeconds,
                MtimeNanoseconds = fileNanoseconds,
                Xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["user.color"] = "blue"u8.ToArray(),
                },
            });
        var image = BuildImage(host.Path, manifest);
        using var parser = new ErofsParser(image);
        var output = Path.Combine(_root, "extract-metadata");

        parser.ExtractToDirectory(output);

        var file = Path.Combine(output, "sub", "data.bin");
        var directory = Path.Combine(output, "sub");
        Assert.Equal("payload", File.ReadAllText(file));
        var expectedFileTime = DateTimeOffset.FromUnixTimeSeconds(fileSeconds).UtcDateTime
            .AddTicks(fileNanoseconds / 100);
        Assert.Equal(expectedFileTime, File.GetLastWriteTimeUtc(file));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(directorySeconds).UtcDateTime,
            Directory.GetLastWriteTimeUtc(directory));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((UnixFileMode)(0x81A0 & 0xFFF), File.GetUnixFileMode(file));
            Assert.Equal((UnixFileMode)(0x41E8 & 0xFFF), File.GetUnixFileMode(directory));
        }
    }

    private static byte[] BuildImage(string hostDirectory,
        IReadOnlyDictionary<string, FileSystemSourceEntry> manifest)
        => InMemoryImage.Erofs(hostDirectory, new ErofsOptions
        {
            BlockSize = BlockSize,
            Compress = false,
            SuperblockChecksum = false,
            Uuid = new byte[16],
            BuildTime = PinnedBuildTime,
            VolumeName = string.Empty,
            XattrNameFilter = true,
            TimestampPolicy = ErofsTimestampPolicy.None,
            SourceEntries = manifest,
        });

    private static IReadOnlyDictionary<string, FileSystemSourceEntry> Manifest(
        params FileSystemSourceEntry[] entries)
        => entries.ToDictionary(entry => entry.Path, StringComparer.Ordinal);

    private static FileSystemSourceEntry Entry(string path, FileSystemSourceEntryKind kind, ushort mode) => new()
    {
        Path = path,
        Kind = kind,
        Mode = mode,
        MtimeSeconds = (long)PinnedBuildTime,
    };

    private static void AssertLinkOrFallback(string path, string expectedTarget, ref int fallbacks)
    {
        var linkTarget = new FileInfo(path).LinkTarget;
        if (linkTarget is not null)
        {
            Assert.Equal(expectedTarget, linkTarget);
            return;
        }

        Assert.Equal(expectedTarget, File.ReadAllText(path));
        Assert.True(File.Exists(path));
        fallbacks++;
    }

    private bool HostSupportsHardLinks()
    {
        var probe = Path.Combine(_root, "hardlink-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(probe);
        try
        {
            var source = Path.Combine(probe, "a");
            File.WriteAllText(source, "probe");
            File.CreateHardLink(Path.Combine(probe, "b"), source);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }
}