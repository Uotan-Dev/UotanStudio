using System.Text;
using UotanStudio.FileSystem;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class ErofsBuildIncrementalTests
{
    private const ulong PinnedBuildTime = 1_700_000_000UL;
    private static readonly byte[] PinnedUuid = Enumerable.Range(0, 16).Select(i => (byte)(0x30 + i)).ToArray();
    private static readonly DateTime PinnedSourceTime = DateTimeOffset.FromUnixTimeSeconds(1_600_000_000).UtcDateTime;

    private static ErofsOptions Options() => new()
    {
        Compress = false,
        Uuid = PinnedUuid,
        BuildTime = PinnedBuildTime,
        TimestampPolicy = ErofsTimestampPolicy.None,
    };

    private static ErofsOptions OverlayOptions(bool stripOverlayMetadata = true)
    {
        var options = Options();
        options.AufsWhiteouts = true;
        options.StripOverlayMetadata = stripOverlayMetadata;
        return options;
    }

    private static void FixTreeTimes(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, PinnedSourceTime);
        }

        foreach (var subdirectory in Directory.EnumerateDirectories(directory, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(subdirectory, PinnedSourceTime);
        }

        Directory.SetLastWriteTimeUtc(directory, PinnedSourceTime);
    }

    private static string CreateBaseTree(TempDirectory temp)
    {
        var baseDirectory = System.IO.Path.Combine(temp.Path, "base");
        Directory.CreateDirectory(baseDirectory);
        File.WriteAllText(System.IO.Path.Combine(baseDirectory, "keep.txt"), "keep", new UTF8Encoding(false));
        File.WriteAllText(System.IO.Path.Combine(baseDirectory, "replace.txt"), "old", new UTF8Encoding(false));
        File.WriteAllText(System.IO.Path.Combine(baseDirectory, "drop.txt"), "drop", new UTF8Encoding(false));
        Directory.CreateDirectory(System.IO.Path.Combine(baseDirectory, "dir"));
        File.WriteAllText(System.IO.Path.Combine(baseDirectory, "dir", "child.txt"), "child", new UTF8Encoding(false));
        Directory.CreateDirectory(System.IO.Path.Combine(baseDirectory, "dir2"));
        File.WriteAllText(System.IO.Path.Combine(baseDirectory, "dir2", "other.txt"), "other", new UTF8Encoding(false));
        FixTreeTimes(baseDirectory);
        return baseDirectory;
    }

    private static string CreateOverlayTree(TempDirectory temp)
    {
        var overlay = System.IO.Path.Combine(temp.Path, "overlay");
        Directory.CreateDirectory(overlay);
        File.WriteAllText(System.IO.Path.Combine(overlay, "new.txt"), "new", new UTF8Encoding(false));
        File.WriteAllText(System.IO.Path.Combine(overlay, "replace.txt"), "replacement", new UTF8Encoding(false));
        File.WriteAllText(System.IO.Path.Combine(overlay, ".wh.drop.txt"), "", new UTF8Encoding(false));
        Directory.CreateDirectory(System.IO.Path.Combine(overlay, "dir"));
        Directory.CreateDirectory(System.IO.Path.Combine(overlay, "dir", "empty"));
        File.WriteAllText(System.IO.Path.Combine(overlay, "dir", ".wh..wh..opq"), "", new UTF8Encoding(false));
        File.WriteAllText(System.IO.Path.Combine(overlay, "dir", "added.txt"), "added", new UTF8Encoding(false));
        FixTreeTimes(overlay);
        return overlay;
    }

    private static Dictionary<string, ErofsFileEntry> Entries(byte[] image)
    {
        using var parser = new ErofsParser(image);
        return parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
    }

    [Fact]
    public void BuildIncremental_OverlayDirectory_MergesReplacesDeletesAndKeepsMetadata()
    {
        using var temp = new TempDirectory();
        var baseDirectory = CreateBaseTree(temp);
        var imagePath = System.IO.Path.Combine(temp.Path, "image.erofs");
        new ErofsBuilder().Build(baseDirectory, imagePath, Options());
        var baseImage = File.ReadAllBytes(imagePath);
        var baseEntry = Entries(baseImage)["keep.txt"];
        var overlay = CreateOverlayTree(temp);

        new ErofsBuilder().BuildIncremental(overlay, imagePath, OverlayOptions());

        var image = File.ReadAllBytes(imagePath);
        using var parser = new ErofsParser(image);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal("keep", Encoding.UTF8.GetString(parser.ReadFileBytes("keep.txt")));
        Assert.Equal("new", Encoding.UTF8.GetString(parser.ReadFileBytes("new.txt")));
        Assert.Equal("replacement", Encoding.UTF8.GetString(parser.ReadFileBytes("replace.txt")));
        Assert.Equal("added", Encoding.UTF8.GetString(parser.ReadFileBytes("dir/added.txt")));
        Assert.Equal("other", Encoding.UTF8.GetString(parser.ReadFileBytes("dir2/other.txt")));
        Assert.True(entries.ContainsKey("dir/empty"));
        Assert.False(entries.ContainsKey("drop.txt"));
        Assert.False(entries.ContainsKey("dir/child.txt"));
        Assert.False(entries.ContainsKey("dir/.wh..wh..opq"));
        Assert.Equal(baseEntry.Mode, entries["keep.txt"].Mode);
        Assert.Equal(baseEntry.Uid, entries["keep.txt"].Uid);
        Assert.Equal(baseEntry.Gid, entries["keep.txt"].Gid);
        Assert.Equal(baseEntry.MTime, entries["keep.txt"].MTime);
        Assert.Equal(baseEntry.MTimeNanoseconds, entries["keep.txt"].MTimeNanoseconds);
        Assert.DoesNotContain(entries.Values.SelectMany(entry => entry.Xattrs ?? []),
            attribute => attribute.Name.StartsWith("trusted.overlay.", StringComparison.Ordinal));
    }

    [Fact]
    public void BuildIncremental_SameBaseAndOverlay_ProducesDeterministicBytes()
    {
        using var temp = new TempDirectory();
        var baseDirectory = CreateBaseTree(temp);
        var firstPath = System.IO.Path.Combine(temp.Path, "first.erofs");
        var secondPath = System.IO.Path.Combine(temp.Path, "second.erofs");
        new ErofsBuilder().Build(baseDirectory, firstPath, Options());
        new ErofsBuilder().Build(baseDirectory, secondPath, Options());
        var overlay = CreateOverlayTree(temp);

        new ErofsBuilder().BuildIncremental(overlay, firstPath, OverlayOptions());
        new ErofsBuilder().BuildIncremental(overlay, secondPath, OverlayOptions());

        Assert.Equal(File.ReadAllBytes(firstPath), File.ReadAllBytes(secondPath));
    }

    [Fact]
    public void BuildIncremental_WhiteoutWithoutStrip_PublishesWhiteoutAndOriginAttribute()
    {
        using var temp = new TempDirectory();
        var baseDirectory = CreateBaseTree(temp);
        var imagePath = System.IO.Path.Combine(temp.Path, "image.erofs");
        new ErofsBuilder().Build(baseDirectory, imagePath, Options());
        var overlay = System.IO.Path.Combine(temp.Path, "overlay");
        Directory.CreateDirectory(overlay);
        File.WriteAllText(System.IO.Path.Combine(overlay, ".wh.drop.txt"), "", new UTF8Encoding(false));
        FixTreeTimes(overlay);

        new ErofsBuilder().BuildIncremental(overlay, imagePath, OverlayOptions(stripOverlayMetadata: false));

        var entries = Entries(File.ReadAllBytes(imagePath));
        Assert.True(entries["drop.txt"].IsCharacterDevice);
        Assert.Equal(0u, entries["drop.txt"].DeviceId);
        Assert.Contains(entries["."].Xattrs!, x => x.Name == "trusted.overlay.origin" && x.Value.Length == 0);
        Assert.True(entries.ContainsKey("keep.txt"));
    }

    [Fact]
    public void BuildIncremental_MissingInputsOrUnsupportedImage_AreRejected()
    {
        using var temp = new TempDirectory();
        var baseDirectory = CreateBaseTree(temp);
        var imagePath = System.IO.Path.Combine(temp.Path, "image.erofs");
        new ErofsBuilder().Build(baseDirectory, imagePath, Options());
        var overlay = CreateOverlayTree(temp);

        Assert.Throws<FileNotFoundException>(() =>
            new ErofsBuilder().BuildIncremental(overlay, System.IO.Path.Combine(temp.Path, "missing.erofs"), Options()));
        Assert.Throws<DirectoryNotFoundException>(() =>
            new ErofsBuilder().BuildIncremental(System.IO.Path.Combine(temp.Path, "missing-dir"), imagePath, Options()));

        var optionsWithManifest = Options();
        optionsWithManifest.SourceEntries = new Dictionary<string, FileSystemSourceEntry>(StringComparer.Ordinal);
        Assert.Throws<ArgumentException>(() =>
            new ErofsBuilder().BuildIncremental(overlay, imagePath, optionsWithManifest));

        var multiDevicePath = System.IO.Path.Combine(temp.Path, "multi.erofs");
        var multiOptions = Options();
        multiOptions.ExtraDeviceCount = 1;
        multiOptions.ExtraDeviceImages = [new ErofsDeviceSpec("blob", 4096)];
        new ErofsBuilder().Build(baseDirectory, multiDevicePath, multiOptions);
        Assert.Throws<FileSystemUnsupportedFeatureException>(() =>
            new ErofsBuilder().BuildIncremental(overlay, multiDevicePath, Options()));
    }
}