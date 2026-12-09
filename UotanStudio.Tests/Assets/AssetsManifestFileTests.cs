using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Compress.Packs;
using UotanStudio.Hash.Digests;
using UotanStudio.Tests.Architecture;
using UotanStudio.Tests.Firmware.Architecture;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Checks the two checked-in manifest fragments against the frames on disk. The repository keeps the two font packs and
/// the generated <c>firmware/magic</c> rule pack, so <c>Assets/manifest.tsv</c> (file rows) and <c>Assets/packs.tsv</c>
/// (pack rows) describe exactly those three bundles, every frame decodes to the length and digest its pack row records,
/// and every entry the file rows declare is present in that frame. Coverage runs both ways: the file rows cover every
/// entry of every declared pack, and the pack rows cover every bundle the file rows mention. The HarmonyOS device runtime
/// and the delivery updater are served by the remote asset repository and reach the assembly only through the prepare
/// cache; they are asserted through <see cref="AssetCatalog"/> in <see cref="AssetCatalogIntegrityTests"/>.
/// <para>校验入库的两个清单片段与磁盘上的帧。仓库保留两个字体资源包与生成的 <c>firmware/magic</c> 规则包，因此
/// <c>Assets/manifest.tsv</c>（文件行）与 <c>Assets/packs.tsv</c>（包行）恰好描述这三个资源包，每个帧解出的长度与摘要
/// 与其包行一致，且文件行声明的每个条目都存在于该帧内。覆盖是双向的：文件行覆盖每个声明资源包的全部条目，包行覆盖
/// 文件行出现的每个资源包。鸿蒙设备运行时与交付更新器由远程资源仓库提供，只经 prepare 缓存进入程序集，由
/// <see cref="AssetCatalogIntegrityTests"/> 通过 <see cref="AssetCatalog"/> 校验。</para>
/// </summary>
public class AssetsManifestFileTests
{
    private const string AssetsPath = "UotanStudio.Assets/Assets";

    private const string ManifestPath = "UotanStudio.Assets/Assets/manifest.tsv";

    private const string PacksPath = "UotanStudio.Assets/Assets/packs.tsv";

    [Fact]
    public void Manifest_RepositoryFragment_DeclaresTheFontFacesAndTheGeneratedMagicRule()
    {
        var declared = DeclaredEntries();

        string[] expected =
        [
            $"{AssetNames.Bundles.MiSansFonts}/{AssetNames.Fonts.Variable}",
            $"{AssetNames.Bundles.JetBrainsMonoFonts}/{AssetNames.Fonts.Monospace}",
            $"{AssetNames.Bundles.JetBrainsMonoFonts}/{AssetNames.Fonts.MonospaceItalic}",
            $"{AssetNames.Bundles.MagicRules}/{AssetNames.Magic.Rules}",
        ];

        Assert.Equal(
            expected.Order(StringComparer.Ordinal).ToArray(),
            declared.Select(static entry => $"{entry.Bundle}/{entry.Path}").Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("generated", OriginOf(AssetNames.Bundles.MagicRules, AssetNames.Magic.Rules));
        Assert.All(
            declared.Where(static entry => entry.Bundle != AssetNames.Bundles.MagicRules),
            entry => Assert.Equal("source", OriginOf(entry.Bundle, entry.Path)));
    }

    [Fact]
    public void Packs_RepositoryFragment_DeclaresOneRowForEveryLocalBundle()
    {
        var packs = DeclaredPacks();

        string[] expected =
        [
            AssetNames.Bundles.MagicRules,
            AssetNames.Bundles.JetBrainsMonoFonts,
            AssetNames.Bundles.MiSansFonts,
        ];

        Assert.Equal(expected, packs.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.All(packs.Values, static pack =>
        {
            Assert.True(pack.ZipLength > 0);
            Assert.Equal(64, pack.FrameSha256.Length);
        });
    }

    [Fact]
    public void Packs_FileRowsAndPackRows_CoverEachOtherInBothDirections()
    {
        var entries = DeclaredEntries();
        var packs = DeclaredPacks();

        var bundlesInFileRows = entries.Select(static entry => entry.Bundle).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToArray();
        var bundlesInPackRows = packs.Keys.Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(bundlesInPackRows, bundlesInFileRows);
    }

    [Fact]
    public void Packs_EveryFileRow_ResolvesToAnEntryInsideItsDeclaredFrame()
    {
        var assetsDirectory = AssetsDirectory();
        var packs = DeclaredPacks();
        var entries = DeclaredEntries();
        var failures = new List<string>();
        foreach (var group in entries.GroupBy(static entry => entry.Bundle, StringComparer.Ordinal))
        {
            if (!packs.TryGetValue(group.Key, out var pack))
            {
                failures.Add($"'{group.Key}' has file rows but no pack row. 资源包 '{group.Key}' 有文件行但没有包行。");
                continue;
            }

            var framePath = FramePathOf(assetsDirectory, group.Key);
            if (!File.Exists(framePath))
            {
                failures.Add($"'{group.Key}': no frame at '{framePath}'. 资源包 '{group.Key}' 在 '{framePath}' 没有帧。");
                continue;
            }

            var frame = File.ReadAllBytes(framePath);
            using var reader = TryOpenReader(frame, pack, group.Key, failures);
            if (reader is null)
            {
                continue;
            }

            foreach (var entry in group)
            {
                if (!reader.Paths.Contains(entry.Path, StringComparer.Ordinal))
                {
                    failures.Add($"'{group.Key}/{entry.Path}' is declared but absent from the pack frame. "
                        + $"文件行 '{group.Key}/{entry.Path}' 已声明，但资源包帧内没有该条目。");
                    continue;
                }

                if (reader.GetLength(entry.Path) != entry.Length)
                {
                    failures.Add($"'{group.Key}/{entry.Path}': {entry.Length} declared, "
                        + $"{reader.GetLength(entry.Path)} packed. 文件行声明 {entry.Length} 字节，帧内为 "
                        + $"{reader.GetLength(entry.Path)} 字节。");
                }
            }

        }

        Assert.True(failures.Count == 0, "Pack frames must match both manifest fragments:\n" + string.Join('\n', failures));
    }

    [Fact]
    public void Packs_EveryDeclaredFrame_DecodesToItsZipLengthAndFrameDigest()
    {
        var assetsDirectory = AssetsDirectory();
        var failures = new List<string>();
        foreach (var (bundle, pack) in DeclaredPacks())
        {
            var framePath = FramePathOf(assetsDirectory, bundle);
            if (!File.Exists(framePath))
            {
                failures.Add($"'{bundle}': no frame at '{framePath}'. 资源包 '{bundle}' 在 '{framePath}' 没有帧。");
                continue;
            }

            var frame = File.ReadAllBytes(framePath);
            var digest = Sha256.ComputeHexLower(frame);
            if (!string.Equals(digest, pack.FrameSha256, StringComparison.Ordinal))
            {
                failures.Add($"'{bundle}': {pack.FrameSha256} recorded, {digest} on disk. "
                    + $"包行记录 {pack.FrameSha256}，磁盘上为 {digest}。");
                continue;
            }

            var archive = CompressionService.Decompress(frame, CompressionFormat.Zstd);
            if (archive.LongLength != pack.ZipLength)
            {
                failures.Add($"'{bundle}': {pack.ZipLength} bytes declared, {archive.LongLength} decoded. "
                    + $"包行声明解出 {pack.ZipLength} 字节，实际 {archive.LongLength} 字节。");
            }
        }

        Assert.True(failures.Count == 0, "Pack rows must match their frames:\n" + string.Join('\n', failures));
    }

    [Fact]
    public void Manifest_EveryDeclaredRow_DecodesToDeclaredLengthAndDigest()
    {
        var assetsDirectory = AssetsDirectory();
        var packs = DeclaredPacks();
        var failures = new List<string>();
        foreach (var entry in DeclaredEntries())
        {
            var framePath = FramePathOf(assetsDirectory, entry.Bundle);
            if (!File.Exists(framePath) || !packs.TryGetValue(entry.Bundle, out var pack))
            {
                failures.Add($"{entry.Bundle}/{entry.Path}: no usable frame. 没有可用的帧。");
                continue;
            }

            var frame = File.ReadAllBytes(framePath);
            byte[] payload;
            try
            {
                payload = AssetPack.ReadFile(frame, checked((int)pack.ZipLength), entry.Path);
            }
            catch (Exception error) when (error is InvalidDataException or KeyNotFoundException)
            {
                failures.Add($"{entry.Bundle}/{entry.Path}: {error.Message}");
                continue;
            }

            if (payload.LongLength != entry.Length)
            {
                failures.Add(
                    $"{entry.Bundle}/{entry.Path}: {entry.Length} bytes declared, {payload.LongLength} decoded. "
                    + $"清单声明 {entry.Length} 字节，实际解出 {payload.LongLength} 字节。");
                continue;
            }

            var digest = Sha256.ComputeHexLower(payload);
            if (!string.Equals(digest, entry.Sha256, StringComparison.Ordinal))
            {
                failures.Add(
                    $"{entry.Bundle}/{entry.Path}: {entry.Sha256} recorded, {digest} decoded. "
                    + $"清单记录 {entry.Sha256}，实际 {digest}。");
            }
        }

        Assert.True(failures.Count == 0, "Manifest rows must match their frames:\n" + string.Join('\n', failures));
    }

    [Fact]
    public void Repository_AssetsTree_KeepsOneFramePerLocalBundleAndDropsTheMigratedOnes()
    {
        var assetsDirectory = AssetsDirectory();

        Assert.Equal(
            [
                "frames/firmware/magic.zst",
                "frames/fonts/jetbrains-mono.zst",
                "frames/fonts/misans.zst",
            ],
            FramesOnDisk());
        Assert.True(File.Exists(Path.Combine(assetsDirectory, "ohos", "README.md")));
        Assert.Equal(
            [AssetNames.Magic.Rules + ".zst"],
            Directory.GetFiles(Path.Combine(assetsDirectory, "firmware", "magic"), "*", SearchOption.AllDirectories)
                .Select(static path => Path.GetFileName(path)).ToArray());
        Assert.False(Directory.Exists(Path.Combine(assetsDirectory, "drivers")));
        Assert.Empty(Directory.GetFiles(Path.Combine(assetsDirectory, "fonts"), "*.zst", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(assetsDirectory, "fonts", "NOTICE.md")));
    }

    private static AssetPackReader? TryOpenReader(byte[] frame, AssetPackInfo pack, string bundle, List<string> failures)
    {
        try
        {
            return AssetPackReader.Open(frame, checked((int)pack.ZipLength));
        }
        catch (InvalidDataException error)
        {
            failures.Add($"'{bundle}': {error.Message}");
            return null;
        }
    }

    private static string FramePathOf(string assetsDirectory, string bundle) => Path.Combine(assetsDirectory, "frames",
        bundle.Replace('/', Path.DirectorySeparatorChar) + ".zst");

    private static AssetEntry[] DeclaredEntries()
    {
        var segments = AssetManifest.Parse(File.ReadAllBytes(FragmentPath(ManifestPath)));
        return [.. segments.Values.SelectMany(static bundle => bundle.Entries)];
    }

    private static Dictionary<string, AssetPackInfo> DeclaredPacks() =>
        AssetPackManifest.Parse(File.ReadAllBytes(FragmentPath(PacksPath)))
            .ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);

    private static string OriginOf(string bundle, string path)
    {
        foreach (var line in File.ReadLines(FragmentPath(ManifestPath)))
        {
            if (line.Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            var columns = line.Split('\t');
            if (columns.Length == 6 && columns[0] == bundle && columns[1] == path)
            {
                return columns[5];
            }
        }

        return string.Empty;
    }

    private static string[] FramesOnDisk()
    {
        var assetsDirectory = AssetsDirectory();
        var frames = Directory.EnumerateFiles(Path.Combine(assetsDirectory, "frames"), "*.zst", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(assetsDirectory, path).Replace('\\', '/'))
            .OrderBy(static name => name, StringComparer.Ordinal);
        return [.. frames];
    }

    private static string FragmentPath(string relativePath) => Path.Combine(RepositoryRoot(),
        relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static string AssetsDirectory()
    {
        var assetsDirectory = FragmentPath(AssetsPath);
        Assert.True(
            Directory.Exists(assetsDirectory),
            $"The asset directory '{AssetsPath}' is missing. 资源目录 '{AssetsPath}' 缺失。");

        return assetsDirectory;
    }

    private static string RepositoryRoot()
    {
        var found = FirmwareContextDependencyScanner.TryFindRepositoryRoot(AppContext.BaseDirectory, out var located);
        Assert.True(
            found && located is not null,
            "The test host is not running inside a UotanStudio.slnx checkout, so the asset manifest fragment is not on disk.");

        return RepositoryLayout.LocateRoot();
    }
}