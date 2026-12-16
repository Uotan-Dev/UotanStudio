using System.Security.Cryptography;
using System.Text;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Erofs.Planner;
using UotanStudio.FileSystem.Metadata;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Gates the manifest channel of the planner: a host that cannot represent a symbolic link, a device
/// node, a FIFO or a socket, and that writes every hard-link alias as its own file, still produces the same image
/// as an equivalent host with full feature support.
/// <para>规划器的清单通道：无法表示符号链接、设备节点、FIFO 或套接字、并把每个硬链接
/// 别名写成独立文件的宿主，仍产出与等价完整宿主相同的镜像。</para>
/// </summary>
public sealed class ErofsManifestPlannerTests : IDisposable
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;
    private const string OracleImageHash = "7A687B92A2AD90589778A1506FB4EB4D767C0659995CB40C4FDAB7AC6BD6A8E8";
    private const int OracleImageLength = 4096;
    private const string OracleNestedHash = "0E4BFEDD7E200ECD5732C0F694A7F517B8B7A99581697E2D9AEE9A3B57FAE34D";
    private const string ManifestXattrColor = "user.color";
    private const string ManifestXattrTag = "user.tag";

    private readonly string root = Path.Combine(Path.GetTempPath(),
        "uotan-erofs-manifest-" + Guid.NewGuid().ToString("N"));

    public ErofsManifestPlannerTests() => Directory.CreateDirectory(root);

    [Fact]
    public void Build_UnsupportingHostWithManifest_MatchesOfficialMkfsErofsImage()
    {
        var tree = Path.Combine(root, "simulated");
        WriteSimulatedHost(tree);

        var image = BuildPlanned(tree, SimulatedManifest(), null);

        Assert.Equal(OracleImageLength, image.Length);
        Assert.Equal(OracleImageHash, Convert.ToHexString(SHA256.HashData(image)));
        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.True(entries["link-to-data"].IsSymlink);
        Assert.Equal("data.bin", entries["link-to-data"].SymlinkTarget);
        Assert.Equal(8, entries["link-to-data"].Size);
        Assert.True(entries["dev/null"].IsCharacterDevice);
        Assert.Equal(0x21B6, entries["dev/null"].Mode);
        Assert.Equal(0, entries["dev/null"].Size);
        Assert.True(entries["run/pipe"].IsFifo);
        Assert.Equal(0x11A4, entries["run/pipe"].Mode);
        Assert.True(entries["run/sock"].IsSocket);
        Assert.Equal(0xC1A4, entries["run/sock"].Mode);
        Assert.True(entries["manifest-only"].IsDirectory);
        Assert.Equal(0x41ED, entries["manifest-only"].Mode);
        Assert.Equal(1000u, entries["data.bin"].Uid);
        Assert.Equal(2000u, entries["data.bin"].Gid);
        Assert.Equal(0x81A4, entries["data.bin"].Mode);
        Assert.Equal(entries["data.bin"].Nid, entries["hard-data.bin"].Nid);
        Assert.Equal(2UL, entries["data.bin"].LinkCount);
        Assert.Equal(BuildTime, entries["data.bin"].MTime);
        Assert.Equal("payload\n", Encoding.UTF8.GetString(parser.ReadFileBytes("data.bin")));
        Assert.Equal("a\n", Encoding.UTF8.GetString(parser.ReadFileBytes("dir2/a.txt")));
        var dataAttributes = entries["data.bin"].Xattrs;
        Assert.NotNull(dataAttributes);
        Assert.Equal(2, dataAttributes.Count);
        Assert.Equal("blue", Encoding.UTF8.GetString(
            dataAttributes.Single(attribute => attribute.Name == ManifestXattrColor).Value));
        Assert.Equal("alpha", Encoding.UTF8.GetString(
            dataAttributes.Single(attribute => attribute.Name == ManifestXattrTag).Value));
        var siblingAttributes = entries["dir2/a.txt"].Xattrs;
        Assert.NotNull(siblingAttributes);
        Assert.Equal(ManifestXattrColor, Assert.Single(siblingAttributes).Name);
        Assert.Equal("blue", Encoding.UTF8.GetString(Assert.Single(siblingAttributes).Value));
    }

    [Fact]
    public void Build_NestedManifestSubtreesOnUnsupportingHost_MatchesOfficialMkfsErofsImage()
    {
        var tree = Path.Combine(root, "nested");
        WriteNestedSimulatedHost(tree);

        var image = BuildPlanned(tree, NestedManifest(), null);

        Assert.Equal(OracleImageLength, image.Length);
        Assert.Equal(OracleNestedHash, Convert.ToHexString(SHA256.HashData(image)));
        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.True(entries["deep/x/y/leaf.pipe"].IsFifo);
        Assert.True(entries["dev2.tty"].IsCharacterDevice);
        Assert.True(entries["link-long"].IsSymlink);
        Assert.Equal("z/Unicode-name.txt", entries["link-long"].SymlinkTarget);
        Assert.Equal(18, entries["link-long"].Size);
        Assert.Equal(1234u, entries["z/Unicode-name.txt"].Uid);
        Assert.Equal(5678u, entries["z/Unicode-name.txt"].Gid);
        Assert.Equal("umlaut\n", Encoding.UTF8.GetString(parser.ReadFileBytes("z/\u00fcber.txt")));
    }

    [Fact]
    public void Build_ManifestOnlySubtree_PublishesEntriesTheHostNeverCarried()
    {
        var tree = Path.Combine(root, "absent");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "keep.txt"), "keep\n");
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("keep.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("ghost", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("ghost/child.sock", FileSystemSourceEntryKind.Socket, 0xC1A4),
            Entry("ghost/deep", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("ghost/deep/leaf.pipe", FileSystemSourceEntryKind.Fifo, 0x11A4),
        };

        var image = BuildPlanned(tree, ManifestOf(manifest), null);

        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.True(entries["ghost"].IsDirectory);
        Assert.True(entries["ghost/child.sock"].IsSocket);
        Assert.True(entries["ghost/deep"].IsDirectory);
        Assert.True(entries["ghost/deep/leaf.pipe"].IsFifo);
        Assert.Equal("keep\n", Encoding.UTF8.GetString(parser.ReadFileBytes("keep.txt")));
    }

    [Fact]
    public void Build_ManifestMtimeConflictsWithHost_PublishesManifestTimestamp()
    {
        var tree = Path.Combine(root, "mtime");
        Directory.CreateDirectory(tree);
        var file = Path.Combine(tree, "data.bin");
        File.WriteAllText(file, "payload\n");
        File.SetLastWriteTimeUtc(file, DateTimeOffset.FromUnixTimeSeconds(1_600_000_000L).UtcDateTime);
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                MtimeSeconds = 1_700_000_123L,
                MtimeNanoseconds = 400_000_000u,
            },
        };

        var image = BuildPlanned(tree, ManifestOf(manifest), ErofsTimestampPolicy.None);

        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.True(entries["data.bin"].HasModificationTime);
        Assert.Equal(1_700_000_123UL, entries["data.bin"].MTime);
        Assert.Equal(400_000_000u, entries["data.bin"].MTimeNanoseconds);
    }

    [Fact]
    public void Build_HostWithoutExtendedAttributes_PublishesManifestAttributes()
    {
        var tree = Path.Combine(root, "attributes");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "data.bin"), "payload\n");
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                Xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    [ManifestXattrColor] = "blue"u8.ToArray(),
                    [ManifestXattrTag] = "alpha"u8.ToArray(),
                },
            },
        };

        var image = BuildPlanned(tree, ManifestOf(manifest), null);

        using var parser = new ErofsParser(image);
        var attributes = Entries(parser)["data.bin"].Xattrs;
        Assert.NotNull(attributes);
        Assert.Equal(2, attributes.Count);
        Assert.Equal(ManifestXattrColor, attributes[0].Name);
        Assert.Equal("blue", Encoding.UTF8.GetString(attributes[0].Value));
        Assert.Equal(ManifestXattrTag, attributes[1].Name);
        Assert.Equal("alpha", Encoding.UTF8.GetString(attributes[1].Value));
    }

    [Fact]
    public void Build_ManifestHardlinkGroup_PublishesOneInodeForEveryAlias()
    {
        var tree = Path.Combine(root, "hardlinks");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "first.bin"), "payload\n");
        File.WriteAllText(Path.Combine(tree, "second.bin"), "payload\n");
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("first.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with { HardlinkGroup = 3 },
            Entry("second.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with { HardlinkGroup = 3 },
        };

        var image = BuildPlanned(tree, ManifestOf(manifest), null);

        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.Equal(entries["first.bin"].Nid, entries["second.bin"].Nid);
        Assert.Equal(2UL, entries["first.bin"].LinkCount);
        Assert.Equal("payload\n", Encoding.UTF8.GetString(parser.ReadFileBytes("second.bin")));
    }

    [Fact]
    public void Build_SymlinkPlaceholderDiffersFromTarget_PublishesManifestTarget()
    {
        var tree = Path.Combine(root, "placeholder");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "link-to-data"), "a placeholder body the host had to write instead");
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("link-to-data", FileSystemSourceEntryKind.Symlink, 0xA1FF) with { SymlinkTarget = "data.bin" },
        };

        var image = BuildPlanned(tree, ManifestOf(manifest), null);

        using var parser = new ErofsParser(image);
        var entry = Entries(parser)["link-to-data"];
        Assert.True(entry.IsSymlink);
        Assert.Equal("data.bin", entry.SymlinkTarget);
        Assert.Equal(8, entry.Size);
    }

    [Fact]
    public void Build_ManifestRegularFileWithoutHostContent_IsRefused()
    {
        var tree = Path.Combine(root, "incomplete");
        Directory.CreateDirectory(tree);
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4),
        };

        var failure = Assert.Throws<InvalidOperationException>(() =>
            BuildPlanned(tree, ManifestOf(manifest), null));
        Assert.Contains("-5", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_FsConfigContradictsManifest_PublishesManifestIdentity()
    {
        var tree = Path.Combine(root, "identity");
        Directory.CreateDirectory(tree);
        File.WriteAllText(Path.Combine(tree, "data.bin"), "payload\n");
        var manifest = new List<FileSystemSourceEntry>
        {
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with { Uid = 1000, Gid = 2000 },
        };
        var options = CreateOptions(ManifestOf(manifest), null);
        options.FsConfig = new Dictionary<string, FsConfigEntry>(StringComparer.Ordinal)
        {
            [""] = new FsConfigEntry(7, 8, 0x1ED),
            ["data.bin"] = new FsConfigEntry(7, 8, 0x1FF),
        };

        var image = BuildPlanned(tree, options);

        using var parser = new ErofsParser(image);
        var entries = Entries(parser);
        Assert.Equal(1000u, entries["data.bin"].Uid);
        Assert.Equal(2000u, entries["data.bin"].Gid);
        Assert.Equal(0x81A4, entries["data.bin"].Mode);
        Assert.Equal(0u, entries["."].Uid);
        Assert.Equal(0u, entries["."].Gid);
        Assert.Equal(0x41ED, entries["."].Mode);
    }

    private byte[] BuildPlanned(string tree, IReadOnlyDictionary<string, FileSystemSourceEntry> manifest,
        ErofsTimestampPolicy? timestampPolicy)
        => BuildPlanned(tree, CreateOptions(manifest, timestampPolicy));

    private byte[] BuildPlanned(string tree, ErofsOptions options)
    {
        var image = Path.Combine(root, "image-" + Guid.NewGuid().ToString("N") + ".erofs");
        new ErofsBuilder().Build(tree, image, options);
        return File.ReadAllBytes(image);
    }

    private static ErofsOptions CreateOptions(IReadOnlyDictionary<string, FileSystemSourceEntry> manifest,
        ErofsTimestampPolicy? timestampPolicy)
        => new()
        {
            BlockSize = BlockSize,
            Uuid = new byte[16],
            BuildTime = BuildTime,
            VolumeName = string.Empty,
            XattrNameFilter = true,
            Compress = false,
            TimestampPolicy = timestampPolicy,
            SourceEntries = manifest,
        };

    private static Dictionary<string, ErofsFileEntry> Entries(ErofsParser parser)
        => parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, FileSystemSourceEntry> ManifestOf(
        IEnumerable<FileSystemSourceEntry> entries)
        => entries.ToDictionary(entry => entry.Path, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, FileSystemSourceEntry> SimulatedManifest()
        => ManifestOf(
        [
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                Uid = 1000,
                Gid = 2000,
                HardlinkGroup = 7,
                Xattrs = SimulatedAttributes(),
            },
            Entry("hard-data.bin", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                Uid = 1000,
                Gid = 2000,
                HardlinkGroup = 7,
                Xattrs = SimulatedAttributes(),
            },
            Entry("dir2", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("dir2/a.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                Xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    [ManifestXattrColor] = "blue"u8.ToArray(),
                },
            },
            Entry("link-to-data", FileSystemSourceEntryKind.Symlink, 0xA1FF) with { SymlinkTarget = "data.bin" },
            Entry("dev", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("dev/null", FileSystemSourceEntryKind.CharacterDevice, 0x21B6) with { Rdev = 0x103 },
            Entry("run", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("run/pipe", FileSystemSourceEntryKind.Fifo, 0x11A4),
            Entry("run/sock", FileSystemSourceEntryKind.Socket, 0xC1A4),
            Entry("manifest-only", FileSystemSourceEntryKind.Directory, 0x41ED),
        ]);

    private static Dictionary<string, byte[]> SimulatedAttributes() => new(StringComparer.Ordinal)
    {
        [ManifestXattrColor] = "blue"u8.ToArray(),
        [ManifestXattrTag] = "alpha"u8.ToArray(),
    };

    private static FileSystemSourceEntry Entry(string path, FileSystemSourceEntryKind kind, ushort mode) => new()
    {
        Path = path,
        Kind = kind,
        Mode = mode,
        MtimeSeconds = (long)BuildTime,
    };

    private static void WriteSimulatedHost(string tree)
    {
        Directory.CreateDirectory(Path.Combine(tree, "dev"));
        Directory.CreateDirectory(Path.Combine(tree, "run"));
        Directory.CreateDirectory(Path.Combine(tree, "dir2"));
        File.WriteAllText(Path.Combine(tree, "data.bin"), "payload\n");
        File.WriteAllText(Path.Combine(tree, "hard-data.bin"), "payload\n");
        File.WriteAllText(Path.Combine(tree, "dir2", "a.txt"), "a\n");
        File.WriteAllText(Path.Combine(tree, "link-to-data"), "data.bin");
        File.WriteAllText(Path.Combine(tree, "dev", "null"), "placeholder for a device node");
        File.WriteAllText(Path.Combine(tree, "run", "pipe"), string.Empty);
        File.WriteAllText(Path.Combine(tree, "run", "sock"), "placeholder for a socket");
    }

    private static IReadOnlyDictionary<string, FileSystemSourceEntry> NestedManifest()
        => ManifestOf(
        [
            Entry(string.Empty, FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("z", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("z/Unicode-name.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4) with
            {
                Uid = 1234,
                Gid = 5678,
                Xattrs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["user.deep"] = "yes"u8.ToArray(),
                },
            },
            Entry("z/\u00fcber.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("A", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("A/upper.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("a.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("zz.txt", FileSystemSourceEntryKind.RegularFile, 0x81A4),
            Entry("link-long", FileSystemSourceEntryKind.Symlink, 0xA1FF) with
            {
                SymlinkTarget = "z/Unicode-name.txt",
            },
            Entry("dev2.tty", FileSystemSourceEntryKind.CharacterDevice, 0x21B6) with { Rdev = 0x500 },
            Entry("deep", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("deep/x", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("deep/x/y", FileSystemSourceEntryKind.Directory, 0x41ED),
            Entry("deep/x/y/leaf.pipe", FileSystemSourceEntryKind.Fifo, 0x11A4),
        ]);

    private static void WriteNestedSimulatedHost(string tree)
    {
        Directory.CreateDirectory(Path.Combine(tree, "z"));
        Directory.CreateDirectory(Path.Combine(tree, "A"));
        Directory.CreateDirectory(Path.Combine(tree, "deep"));
        File.WriteAllText(Path.Combine(tree, "z", "Unicode-name.txt"), "unicode\n");
        File.WriteAllText(Path.Combine(tree, "z", "\u00fcber.txt"), "umlaut\n");
        File.WriteAllText(Path.Combine(tree, "A", "upper.txt"), "upper\n");
        File.WriteAllText(Path.Combine(tree, "a.txt"), "alpha\n");
        File.WriteAllText(Path.Combine(tree, "zz.txt"), "zz\n");
        File.WriteAllText(Path.Combine(tree, "link-long"),
            "placeholder text that is not the link target at all");
        File.WriteAllText(Path.Combine(tree, "dev2.tty"), string.Empty);
    }

    public void Dispose()
    {
        try { Directory.Delete(root, true); } catch (IOException) { }
    }
}