using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Verifies that the extraction manifest is the authority for everything except a name and a regular file's content:
/// the persisted document records each entry's kind, ownership, permissions, timestamp, link target, device number,
/// extended attributes and hard-link group, and a preserved rebuild restores them even when the host refuses to
/// represent the entry kind at all.
/// <para>校验解包清单除名称与常规文件内容之外的一切权威性：持久化文档记录每个条目的类型、属主、权限、时间戳、链接目标、
/// 设备号、扩展属性与硬链接分组，并验证保留式重建即使在宿主完全无法表示该条目类型时仍还原它们。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class ErofsManifestRoundTripTests : IDisposable
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;

    private readonly string root = Path.Combine(Path.GetTempPath(), "uotan-manifest-" + Guid.NewGuid().ToString("N"));
    private readonly IDisposable scope = RepackMetadata.UseContext(RepackMetadataContext.LocalDirectory);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ErofsManifestRoundTripTests() => Directory.CreateDirectory(root);

    [Fact]
    public async Task Manifest_RecordsKindIdentityTimestampTargetAndHardlinkGroup()
    {
        var source = Path.Combine(root, "source");
        WriteLinkedFixture(source);
        var image = Path.Combine(root, "source.img");
        Build(image, source);

        var tree = Path.Combine(root, "tree");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(image, tree, cancellationToken: Token)).Success);

        var entries = ManifestEntries(tree);
        var file = entries["data.bin"];
        Assert.Equal("RegularFile", (string)file["entryType"]!);
        Assert.Equal(0x1A4, (int)file["mode"]! & 0xFFF);
        Assert.Equal(1000u, (uint)file["uid"]!);
        Assert.Equal(2000u, (uint)file["gid"]!);
        Assert.Equal((long)BuildTime, (long)file["metadata"]!["modificationTime"]!["seconds"]!);
        Assert.Equal("Directory", (string)entries["a"]!["entryType"]!);
        Assert.Null(entries["a"]!["hardlinkGroup"]);

        var link = entries["link-to-data"];
        Assert.Equal("Symlink", (string)link["entryType"]!);
        Assert.Equal("data.bin", (string)link["symlinkTarget"]!);

        var first = entries["data.bin"];
        var second = entries["hard-data.bin"];
        Assert.NotNull(first["hardlinkGroup"]);
        Assert.Equal((int)first["hardlinkGroup"]!, (int)second["hardlinkGroup"]!);
        Assert.Equal("first", Encoding.UTF8.GetString(Convert.FromBase64String(
            (string)first["xattrs"]!["user.erofs.test"]!)));
    }

    [Fact]
    public async Task PreservedRebuild_HostWithoutLinkSupport_RestoresTheRecordedSymlink()
    {
        var source = Path.Combine(root, "source-link");
        WriteLinkedFixture(source);
        var image = Path.Combine(root, "source-link.img");
        Build(image, source);

        var tree = Path.Combine(root, "tree-link");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(image, tree, cancellationToken: Token)).Success);
        var linkHost = Path.Combine(tree, "link-to-data");
        if (new FileInfo(linkHost).LinkTarget is not null)
        {
            File.Delete(linkHost);
        }

        // A host without symbolic-link support stores the target text in a placeholder file, which is exactly what
        // extraction writes; the manifest, not that placeholder, has to decide the rebuilt entry's kind.
        // 不支持符号链接的宿主把目标文本存进占位文件，正是解包写出的形态；决定重建条目类型的必须是清单而不是该占位文件。
        await File.WriteAllTextAsync(linkHost, "data.bin", Token);

        var rebuilt = Path.Combine(root, "rebuilt-link.img");
        Dictionary<string, string>? report = null;
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token,
            rebuildReport: captured => report = new Dictionary<string, string>(captured, StringComparer.Ordinal)));
        Assert.NotNull(report);
        Assert.Equal("Planner", report["ErofsLayoutEngine"]);

        using var parser = new ErofsParser(rebuilt);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.True(entries["link-to-data"].IsSymlink);
        Assert.Equal("data.bin", entries["link-to-data"].SymlinkTarget);
        Assert.Equal("payload", Encoding.UTF8.GetString(parser.ReadFileBytes("data.bin")));
    }

    [Fact]
    public async Task PreservedRebuild_WithHostLinkSupport_KeepsTheRecordedSymlinkThroughThePlanner()
    {
        var source = Path.Combine(root, "source-linked");
        WriteSymlinkFixture(source);
        var image = Path.Combine(root, "source-linked.img");
        Build(image, source);

        var tree = Path.Combine(root, "tree-linked");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(image, tree, cancellationToken: Token)).Success);
        if (new FileInfo(Path.Combine(tree, "link-to-data")).LinkTarget is null)
        {
            File.CreateSymbolicLink(Path.Combine(tree, "link-to-data"), "data.bin");
        }

        var rebuilt = Path.Combine(root, "rebuilt-linked.img");
        Dictionary<string, string>? report = null;
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token,
            rebuildReport: captured => report = new Dictionary<string, string>(captured, StringComparer.Ordinal)));
        Assert.NotNull(report);
        Assert.Equal("Planner", report["ErofsLayoutEngine"]);

        using var parser = new ErofsParser(rebuilt);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.True(entries["link-to-data"].IsSymlink);
        Assert.Equal("data.bin", entries["link-to-data"].SymlinkTarget);
    }

    [Fact]
    public async Task PreservedRebuild_HardlinkedSource_RestoresOneInodeForBothPaths()
    {
        var source = Path.Combine(root, "source-hard");
        WriteLinkedFixture(source);
        var image = Path.Combine(root, "source-hard.img");
        Build(image, source);

        var tree = Path.Combine(root, "tree-hard");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(image, tree, cancellationToken: Token)).Success);
        var rebuilt = Path.Combine(root, "rebuilt-hard.img");
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token));

        using var parser = new ErofsParser(rebuilt);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal(entries["data.bin"].Nid, entries["hard-data.bin"].Nid);
        Assert.Equal(2UL, entries["data.bin"].LinkCount);
    }

    [Fact]
    public void SourceEntry_ContradictoryKind_IsRefused()
    {
        var mismatched = new FileSystemSourceEntry
        {
            Path = "a/b",
            Kind = FileSystemSourceEntryKind.Symlink,
            Mode = 0x81A4,
            SymlinkTarget = "target",
        };
        Assert.Throws<InvalidDataException>(mismatched.Validate);

        var deviceWithoutRdev = new FileSystemSourceEntry
        {
            Path = "dev/null",
            Kind = FileSystemSourceEntryKind.CharacterDevice,
            Mode = 0x21B6,
        };
        Assert.Throws<InvalidDataException>(deviceWithoutRdev.Validate);

        var absolute = new FileSystemSourceEntry
        {
            Path = "/a",
            Kind = FileSystemSourceEntryKind.RegularFile,
            Mode = 0x81A4,
        };
        Assert.Throws<InvalidDataException>(absolute.Validate);
    }

    private static void Build(string image, string source)
    {
        var builder = new ErofsBuilder();
        builder.Build(source, image, new ErofsOptions
        {
            BlockSize = BlockSize,
            Uuid = new byte[16],
            BuildTime = BuildTime,
            VolumeName = "manifest",
            FsConfig = new Dictionary<string, FsConfigEntry>(StringComparer.Ordinal)
            {
                [""] = new(0, 0, 0x1ED),
                ["a"] = new(0, 0, 0x1ED),
                ["a/b"] = new(0, 0, 0x1ED),
                ["data.bin"] = new(1000, 2000, 0x1A4),
                ["hard-data.bin"] = new(1000, 2000, 0x1A4),
                ["link-to-data"] = new(0, 0, 0x1FF),
            },
            FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
            {
                ["data.bin"] = [new ErofsXattrEntry { Name = "user.erofs.test", Value = "first"u8.ToArray() }],
                ["hard-data.bin"] = [new ErofsXattrEntry { Name = "user.erofs.test", Value = "first"u8.ToArray() }],
            },
        });
    }

    private static Dictionary<string, JsonObject> ManifestEntries(string tree)
    {
        var document = JsonNode.Parse(File.ReadAllText(Path.Combine(tree, RepackMetadata.FileName)))!.AsObject();
        var payload = document["fileSystemPreservation"]!.AsObject();
        var result = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var entry in payload["parsedEntries"]!.AsArray())
        {
            var node = entry!.AsObject();
            result[((string)node["path"]!).Trim('/') is var path && path == "." ? "" : path] = node;
        }

        return result;
    }

    private static void WriteSymlinkFixture(string source)
    {
        Directory.CreateDirectory(source);
        File.WriteAllText(Path.Combine(source, "data.bin"), "payload");
        File.CreateSymbolicLink(Path.Combine(source, "link-to-data"), "data.bin");
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;
        File.SetLastWriteTimeUtc(Path.Combine(source, "data.bin"), pinned);
        Directory.SetLastWriteTimeUtc(source, pinned);
    }

    private static void WriteLinkedFixture(string source)
    {
        Directory.CreateDirectory(Path.Combine(source, "a", "b"));
        File.WriteAllText(Path.Combine(source, "data.bin"), "payload");
        Assert.True(CreateHardLink(Path.Combine(source, "hard-data.bin"), Path.Combine(source, "data.bin")));
        File.CreateSymbolicLink(Path.Combine(source, "link-to-data"), "data.bin");
        File.SetLastWriteTimeUtc(Path.Combine(source, "data.bin"), DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime);
        Directory.SetLastWriteTimeUtc(Path.Combine(source, "a"), DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime);
        Directory.SetLastWriteTimeUtc(source, DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime);
    }

    private static bool CreateHardLink(string fileName, string existingFileName)
        => OperatingSystem.IsWindows()
            ? CreateHardLinkWindows(fileName, existingFileName, IntPtr.Zero)
            : Link(existingFileName, fileName) == 0;

    [DllImport("Kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLinkWindows(string fileName, string existingFileName, IntPtr linkAttribute);

    [DllImport("libc", SetLastError = true, EntryPoint = "link")]
    private static extern int Link(string oldPath, string newPath);

    public void Dispose()
    {
        scope.Dispose();
        try { Directory.Delete(root, true); } catch (IOException) { }
    }
}