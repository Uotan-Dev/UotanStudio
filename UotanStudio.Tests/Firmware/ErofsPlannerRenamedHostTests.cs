using System.Security.Cryptography;
using System.Text;
using UotanStudio.Core.Repacking;
using UotanStudio.FileSystem.Erofs;
using UotanStudio.FileSystem.Erofs.Builder;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Parser;
using UotanStudio.FileSystem.Metadata;
using UotanStudio.FileSystem.Rebuilding;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

/// <summary>
/// Guards preserved rebuilds whose extraction had to rename host entries: the edit plan's encoded host names are
/// resolved back to their image paths and image names through the ported planner, which publishes the recorded
/// contents and attributes under the original image names.
/// <para>守护解包不得不重命名宿主条目的保留式重建：编辑计划编码的宿主名经规划器还原为镜像路径与镜像名，并按原
/// 镜像名发布记录的内容与属性。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class ErofsPlannerRenamedHostTests : IDisposable
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;
    private const string FileImageName = "uotan-name-renamed.txt";
    private const string DirectoryImageName = "uotan-name-renamed-dir";

    private readonly TempDirectory root = new();
    private readonly IDisposable scope = RepackMetadata.UseContext(RepackMetadataContext.LocalDirectory);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TryRestore_HostEncodedNames_RebuildsWithPlannerAndImageNames()
    {
        var source = Path.Combine(root.Path, "source");
        Directory.CreateDirectory(Path.Combine(source, DirectoryImageName));
        File.WriteAllText(Path.Combine(source, FileImageName), "renamed payload\n");
        File.WriteAllText(Path.Combine(source, DirectoryImageName, "child.txt"), "child payload\n");
        PinTimestamps(source);
        var image = Path.Combine(root.Path, "source.img");
        new ErofsBuilder().Build(source, image, CreateOptions());

        var tree = Path.Combine(root.Path, "tree");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(image, tree, cancellationToken: Token)).Success);
        var encodedFile = HostName(FileImageName);
        var encodedDirectory = HostName(DirectoryImageName);
        Assert.NotEqual(FileImageName, encodedFile);
        Assert.True(File.Exists(Path.Combine(tree, encodedFile)));
        Assert.True(Directory.Exists(Path.Combine(tree, encodedDirectory)));
        Assert.True(File.Exists(Path.Combine(tree, encodedDirectory, "child.txt")));
        Assert.False(File.Exists(Path.Combine(tree, FileImageName)));
        Assert.False(Directory.Exists(Path.Combine(tree, DirectoryImageName)));

        var rebuilt = Path.Combine(root.Path, "rebuilt.img");
        Dictionary<string, string>? report = null;
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token,
            rebuildReport: captured => report = new Dictionary<string, string>(captured, StringComparer.Ordinal)));
        Assert.NotNull(report);
        Assert.Equal("Planner", report["ErofsLayoutEngine"]);

        using var parser = new ErofsParser(rebuilt);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.True(entries.ContainsKey(FileImageName));
        Assert.False(entries.ContainsKey(encodedFile));
        Assert.True(entries[DirectoryImageName].IsDirectory);
        Assert.False(entries.ContainsKey(encodedDirectory));
        var file = entries[FileImageName];
        Assert.Equal(4321u, file.Uid);
        Assert.Equal(8765u, file.Gid);
        Assert.Equal(0x1A0, file.Mode & 0xFFF);
        Assert.Equal(BuildTime, file.MTime);
        var fileXattr = Assert.Single(file.Xattrs!);
        Assert.Equal("user.erofs.renamed", fileXattr.Name);
        Assert.Equal("kept", Encoding.UTF8.GetString(fileXattr.Value));
        Assert.Equal("renamed payload\n"u8.ToArray(), parser.ReadFileBytes(FileImageName));
        var directory = entries[DirectoryImageName];
        Assert.Equal(0x1ED, directory.Mode & 0xFFF);
        var child = entries[DirectoryImageName + "/child.txt"];
        Assert.Equal(1234u, child.Uid);
        Assert.Equal(5678u, child.Gid);
        Assert.Equal(0x1A4, child.Mode & 0xFFF);
        Assert.Equal(BuildTime, child.MTime);
        var childXattr = Assert.Single(child.Xattrs!);
        Assert.Equal("user.erofs.child", childXattr.Name);
        Assert.Equal("also", Encoding.UTF8.GetString(childXattr.Value));
        Assert.Equal("child payload\n"u8.ToArray(), parser.ReadFileBytes(DirectoryImageName + "/child.txt"));
    }

    private static string HostName(string imageName)
        => "uotan-name-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(imageName)));

    private static ErofsOptions CreateOptions() => new()
    {
        BlockSize = BlockSize,
        Uuid = new byte[16],
        BuildTime = BuildTime,
        VolumeName = "renamed",
        FsConfig = new Dictionary<string, FsConfigEntry>(StringComparer.Ordinal)
        {
            [""] = new(0, 0, 0x1ED),
            [DirectoryImageName] = new(0, 0, 0x1ED),
            [DirectoryImageName + "/child.txt"] = new(1234, 5678, 0x1A4),
            [FileImageName] = new(4321, 8765, 0x1A0),
        },
        FileXattrs = new Dictionary<string, IReadOnlyList<ErofsXattrEntry>>(StringComparer.Ordinal)
        {
            [FileImageName] = [new ErofsXattrEntry { Name = "user.erofs.renamed", Value = "kept"u8.ToArray() }],
            [DirectoryImageName + "/child.txt"] =
                [new ErofsXattrEntry { Name = "user.erofs.child", Value = "also"u8.ToArray() }],
        },
    };

    private static void PinTimestamps(string source)
    {
        var pinned = DateTimeOffset.FromUnixTimeSeconds((long)BuildTime).UtcDateTime;
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, pinned);
        }

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            Directory.SetLastWriteTimeUtc(directory, pinned);
        }

        Directory.SetLastWriteTimeUtc(source, pinned);
    }

    public void Dispose()
    {
        scope.Dispose();
        root.Dispose();
    }
}