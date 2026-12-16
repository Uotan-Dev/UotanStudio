using System.Security.Cryptography;
using System.Text;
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
/// Gates the preserved rebuild of an EROFS image against recorded reference images: every case must equal, byte for
/// byte, the image produced from an attribute-equivalent host tree with the options the rebuild restored. The reference
/// images were produced from the same tree content, ownership, permissions and extended attributes, and their SHA-256
/// digests are recorded here; an attributed tree is simulated in-process because the test host cannot set ownership or
/// <c>security.selinux</c> labels itself.
/// <para>把 EROFS 镜像的保留式重建钉在记录的基准镜像上：每个用例都必须与对属性等价宿主树、以重建所还原的选项产出
/// 的镜像逐字节相同。基准镜像由同一份树内容、属主、权限与扩展属性产出，其 SHA-256 记录于此；测试宿主自身无法设置
/// 属主或 <c>security.selinux</c> 标签，因此属性等价的宿主树在进程内模拟。</para>
/// </summary>
[Collection("Workspace state")]
public sealed class ErofsPreservedRebuildEquivalenceTests : IDisposable
{
    private const int BlockSize = 4096;
    private const ulong BuildTime = 1_700_000_000UL;
    private const string ManifestXattrName = "user.erofs.test";

    private static readonly byte[] FixedUuid = Enumerable.Repeat((byte)0x42, 16).ToArray();

    private readonly string root = Path.Combine(Path.GetTempPath(), "uotan-preserved-equivalence-" + Guid.NewGuid().ToString("N"));
    private readonly IDisposable scope = RepackMetadata.UseContext(RepackMetadataContext.LocalDirectory);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ErofsPreservedRebuildEquivalenceTests() => Directory.CreateDirectory(root);

    [Fact]
    public async Task PreservedRebuild_PlainSource_MatchesOfficialMkfsForEveryEditKind()
    {
        var sourceImage = BuildSource("plain", compress: false);

        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "plain-roundtrip", "plain",
            "37800FFDFB6C1DA5972D9F39ACF325A1AA677F6ACC9B6CFDA71BC8A30766CAA5");
        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "plain-content", "plain",
            "B3E0170658488EEFA2F82803BEA4FB4BD399B1C850393F10779C23DFEFEE5F31",
            edit: async (tree, _) => await File.WriteAllTextAsync(Path.Combine(tree, "text", "readme.txt"),
                "hello erofs preserved, edited\n", Token));
        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "plain-attrs", "plain",
            "C07EE3BF280D703DA5C3A36CE3F204E3454E7139019DEE5B8B54EBD9B2452562",
            attributeEdits: [new FileSystemAttributeEdit("/text/readme.txt", 4321, 8765, 0x1E0)]);
        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "plain-xattr", "plain",
            "A5F8C1281C2736896271AA27830D1AB517FB7D287DA379670E53243BAD2A1BC9",
            xattrEdits: [new FileSystemXattrEdit("/data/block.bin", "user.patch", [1, 2, 3], true)]);
    }

    [Fact]
    public async Task PreservedRebuild_Lz4Source_MatchesOfficialMkfs()
    {
        var sourceImage = BuildSource("lz4", compress: true);

        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "lz4-roundtrip", "lz4",
            "B1D10E5D89E0CDC94732F9F64D107E9D9C0E12ED800C7A5AFDB18B28B1B5C258");
        await AssertRebuildMatchesOfficialHashAsync(sourceImage, "lz4-content", "lz4",
            "BF57BDEDC76C7B2E31A760AF771F7E949B3EA4444525318A9D9FA13D37257784",
            edit: async (tree, _) => await File.WriteAllTextAsync(Path.Combine(tree, "text", "readme.txt"),
                "hello erofs preserved, edited\n", Token));
    }

    [Fact]
    public async Task PreservedRebuild_EditedContent_KeepsManifestAttributesAndPlannerLayout()
    {
        var sourceImage = BuildSource("assert", compress: false);
        var tree = Path.Combine(root, "tree-assert");
        var rebuilt = Path.Combine(root, "rebuilt-assert.img");
        Assert.True((await new ErofsFormatHandler().UnpackAsync(sourceImage, tree, cancellationToken: Token)).Success);
        await File.WriteAllTextAsync(Path.Combine(tree, "text", "readme.txt"),
            "hello erofs preserved, edited\n", Token);

        Dictionary<string, string>? report = null;
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token,
            rebuildReport: captured => report = new Dictionary<string, string>(captured, StringComparer.Ordinal)));

        Assert.NotNull(report);
        Assert.Equal("Planner", report["ErofsLayoutEngine"]);
        Assert.Equal("hello erofs preserved, edited\n", Encoding.UTF8.GetString(ReadFile(rebuilt, "text/readme.txt")));
        using var parser = new ErofsParser(rebuilt);
        var entries = parser.EnumerateEntries().ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        Assert.Equal(1000u, entries["text/readme.txt"].Uid);
        Assert.Equal(2000u, entries["text/readme.txt"].Gid);
        Assert.Equal(0x81A0, entries["text/readme.txt"].Mode);
        Assert.Equal(0x41ED, entries["data"].Mode);
        Assert.Equal("first", Encoding.UTF8.GetString(
            entries["data/block.bin"].Xattrs!.Single(attribute => attribute.Name == ManifestXattrName).Value));
        Assert.Equal(0x41ED, entries["."].Mode);
    }

    private async Task AssertRebuildMatchesOfficialHashAsync(string sourceImage, string name, string sourceName,
        string officialHash, Func<string, object?, Task>? edit = null,
        IReadOnlyList<FileSystemAttributeEdit>? attributeEdits = null,
        IReadOnlyList<FileSystemXattrEdit>? xattrEdits = null)
    {
        var tree = Path.Combine(root, "tree-" + name);
        Assert.True((await new ErofsFormatHandler().UnpackAsync(sourceImage, tree, cancellationToken: Token)).Success);
        if (edit is not null)
        {
            await edit(tree, null);
        }

        var rebuilt = Path.Combine(root, "rebuilt-" + name + ".img");
        Dictionary<string, string>? report = null;
        Assert.True(FileSystemPreservation.TryRestore(tree, rebuilt, "EROFS", Token,
            rebuildReport: captured => report = new Dictionary<string, string>(captured, StringComparer.Ordinal),
            attributeEdits: attributeEdits, xattrEdits: xattrEdits));
        Assert.NotNull(report);
        Assert.Equal("Planner", report["ErofsLayoutEngine"]);
        Assert.Equal(officialHash, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(rebuilt, Token))));
        _ = sourceName;
    }

    private string BuildSource(string name, bool compress)
    {
        var source = Path.Combine(root, "source-" + name);
        WriteFixture(source);
        var image = Path.Combine(root, "source-" + name + ".img");
        var builder = new ErofsBuilder();
        builder.Build(source, image, new ErofsOptions
        {
            BlockSize = BlockSize,
            Uuid = FixedUuid,
            BuildTime = BuildTime,
            VolumeName = string.Empty,
            FsConfig = FixtureFsConfig(),
            FileXattrs = FixtureXattrs(),
            Compress = compress,
            Algorithm = ErofsCompressionAlgorithm.Lz4,
            MaxPclusterSize = BlockSize,
        });
        return image;
    }

    private static Dictionary<string, FsConfigEntry> FixtureFsConfig() => new(StringComparer.Ordinal)
    {
        [""] = new(0, 0, 0x1ED),
        ["text"] = new(0, 0, 0x1ED),
        ["data"] = new(0, 0, 0x1ED),
        ["dir"] = new(0, 0, 0x1ED),
        ["dir/sub"] = new(0, 0, 0x1ED),
        ["tiny"] = new(0, 0, 0x1ED),
        ["emptydir"] = new(0, 0, 0x1ED),
        ["empty.bin"] = new(0, 0, 0x1A4),
        ["text/readme.txt"] = new(1000, 2000, 0x1A0),
        ["data/block.bin"] = new(0, 0, 0x1A4),
        ["compressible.txt"] = new(0, 0, 0x1A4),
        ["dir/sub/inner.txt"] = new(0, 0, 0x1A4),
        ["dir/one-block.bin"] = new(0, 0, 0x1A4),
        ["tiny/one.txt"] = new(0, 0, 0x1A4),
    };

    private static Dictionary<string, IReadOnlyList<ErofsXattrEntry>> FixtureXattrs() => new(StringComparer.Ordinal)
    {
        ["data/block.bin"] = [new ErofsXattrEntry { Name = ManifestXattrName, Value = "first"u8.ToArray() }],
        ["compressible.txt"] = [new ErofsXattrEntry { Name = ManifestXattrName, Value = "first"u8.ToArray() }],
    };

    private static void WriteFixture(string source)
    {
        Directory.CreateDirectory(source);
        File.WriteAllBytes(Path.Combine(source, "empty.bin"), []);
        Directory.CreateDirectory(Path.Combine(source, "text"));
        File.WriteAllText(Path.Combine(source, "text", "readme.txt"), "hello erofs preserved\n");
        Directory.CreateDirectory(Path.Combine(source, "data"));
        File.WriteAllBytes(Path.Combine(source, "data", "block.bin"), Deterministic(BlockSize));
        File.WriteAllText(Path.Combine(source, "compressible.txt"), Compressible(96 * 1024));
        Directory.CreateDirectory(Path.Combine(source, "dir", "sub"));
        File.WriteAllText(Path.Combine(source, "dir", "sub", "inner.txt"), "inner\n");
        File.WriteAllBytes(Path.Combine(source, "dir", "one-block.bin"), Deterministic(BlockSize));
        Directory.CreateDirectory(Path.Combine(source, "tiny"));
        File.WriteAllText(Path.Combine(source, "tiny", "one.txt"), "t\n");
        Directory.CreateDirectory(Path.Combine(source, "emptydir"));
    }

    private static byte[] ReadFile(string image, string path)
    {
        using var parser = new ErofsParser(image);
        return parser.ReadFileBytes(path);
    }

    private static byte[] Deterministic(int length, int seed = 0)
    {
        var payload = new byte[length];
        for (var i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)((i * 31 + i / 7 + seed * 13) & 0xFF);
        }

        return payload;
    }

    private static string Compressible(int length)
    {
        var builder = new StringBuilder(length);
        while (builder.Length < length)
        {
            builder.Append("the quick brown fox jumps over the lazy dog 0123456789\n");
        }

        return builder.ToString(0, length);
    }

    public void Dispose()
    {
        scope.Dispose();
        try { Directory.Delete(root, true); } catch (IOException) { }
    }
}