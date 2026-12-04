using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Hash.Digests;
using UotanStudio.Tests.Architecture;
using UotanStudio.Tests.Firmware.Architecture;
using Xunit;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Checks the checked-in manifest fragment against the frames on disk. The repository keeps the font bundle and the
/// generated <c>firmware/magic</c> rule frame, so the declared rows and the <c>*.zst</c> files under
/// <c>UotanStudio.Assets/Assets</c> are exactly the three variable font faces plus the compiled magic table, and every
/// frame decodes to the length and SHA-256 its row records. The HarmonyOS device and delivery frames are served by the
/// remote asset repository, reach the assembly through the prepare cache and are asserted through
/// <see cref="AssetCatalog"/> in <see cref="AssetCatalogIntegrityTests"/>; vendor driver packages were removed and
/// must not reappear under <c>Assets/</c>.
/// <para>校验入库清单片段与磁盘上的帧。仓库保留字体资源包与生成的 <c>firmware/magic</c> 规则帧，因此声明的行与
/// <c>UotanStudio.Assets/Assets</c> 下的 <c>*.zst</c> 文件恰好是三个可变字体面加编译型魔数规则表，且每个帧解出的
/// 长度与 SHA-256 与其清单行一致。鸿蒙设备库与 delivery 的帧由远程资源仓库提供，经 prepare 缓存进入程序集，
/// 并由 <see cref="AssetCatalogIntegrityTests"/> 通过 <see cref="AssetCatalog"/> 校验；厂商驱动包已移除，不得再出现在
/// <c>Assets/</c> 下。</para>
/// </summary>
public class AssetsManifestFileTests
{
    private const string AssetsPath = "UotanStudio.Assets/Assets";

    private const string ManifestPath = "UotanStudio.Assets/Assets/manifest.tsv";

    [Fact]
    public void Manifest_RepositoryFragment_DeclaresTheFontFacesAndTheGeneratedMagicRule()
    {
        var declared = DeclaredEntries();

        string[] expected =
        [
            $"{AssetNames.Bundles.Fonts}/{AssetNames.Fonts.Variable}",
            $"{AssetNames.Bundles.Fonts}/{AssetNames.Fonts.Monospace}",
            $"{AssetNames.Bundles.Fonts}/{AssetNames.Fonts.MonospaceItalic}",
            $"{AssetNames.Bundles.MagicRules}/{AssetNames.Magic.Rules}",
        ];

        Assert.Equal(
            expected.Order(StringComparer.Ordinal).ToArray(),
            declared.Select(static entry => $"{entry.Bundle}/{entry.Path}").Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("generated", OriginOf(AssetNames.Bundles.MagicRules, AssetNames.Magic.Rules));
        Assert.All(
            declared.Where(static entry => entry.Bundle == AssetNames.Bundles.Fonts),
            static entry => Assert.Equal("source", OriginOf(entry.Bundle, entry.Path)));
    }

    [Fact]
    public void Manifest_DeclaredRowsAndFramesOnDisk_AreInBijection()
    {
        var declared = DeclaredEntries()
            .Select(static entry => $"{entry.Bundle}/{entry.Path}.zst")
            .Order(StringComparer.Ordinal)
            .ToArray();

        var onDisk = FramesOnDisk();

        Assert.Equal(declared, onDisk);
    }

    [Fact]
    public void Manifest_EveryDeclaredRow_DecodesToDeclaredLengthAndDigest()
    {
        var assetsDirectory = AssetsDirectory();
        var failures = new List<string>();
        foreach (var entry in DeclaredEntries())
        {
            var framePath = Path.Combine(
                assetsDirectory,
                entry.Bundle.Replace('/', Path.DirectorySeparatorChar),
                entry.Path + ".zst");
            if (!File.Exists(framePath))
            {
                failures.Add(
                    $"{entry.Bundle}/{entry.Path}: no frame at '{framePath}'. "
                    + $"清单行 '{entry.Bundle}/{entry.Path}' 在 '{framePath}' 没有对应帧。");
                continue;
            }

            var payload = CompressionService.Decompress(File.ReadAllBytes(framePath), CompressionFormat.Zstd);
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

        Assert.True(failures.Count == 0, "Manifest rows must match their frames:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void Repository_AssetsTree_KeepsTheLocalPayloadsAndDropsTheMigratedOnes()
    {
        var assetsDirectory = AssetsDirectory();

        Assert.Equal(3, Directory.GetFiles(Path.Combine(assetsDirectory, "fonts"), "*.zst").Length);
        Assert.True(File.Exists(Path.Combine(assetsDirectory, "ohos", "README.md")));

        var magicDirectory = Path.Combine(assetsDirectory, "firmware", "magic");
        Assert.Equal(
            [AssetNames.Magic.Rules + ".zst"],
            Directory.GetFiles(magicDirectory, "*", SearchOption.AllDirectories)
                .Select(static path => Path.GetFileName(path)).ToArray());

        Assert.False(Directory.Exists(Path.Combine(assetsDirectory, "drivers")));
        var migratedDirectories = Directory.EnumerateDirectories(assetsDirectory)
            .Where(static directory => Path.GetFileName(directory) is "delivery")
            .ToArray();
        Assert.All(migratedDirectories, static directory =>
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories)));

        var ohosDevice = Path.Combine(assetsDirectory, "ohos", "device");
        var devicePayloads = Directory.Exists(ohosDevice)
            ? Directory.GetFiles(ohosDevice, "*", SearchOption.AllDirectories)
            : [];
        Assert.Empty(devicePayloads);
    }

    private static AssetEntry[] DeclaredEntries()
    {
        var manifestPath = Path.Combine(RepositoryRoot(), ManifestPath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(
            File.Exists(manifestPath),
            $"The repository manifest fragment '{ManifestPath}' is missing. 仓库清单片段 '{ManifestPath}' 缺失。");

        var bundles = AssetManifest.Parse(File.ReadAllBytes(manifestPath));
        return [.. bundles.Values.SelectMany(static bundle => bundle.Entries)];
    }

    private static string OriginOf(string bundle, string path)
    {
        var manifestPath = Path.Combine(RepositoryRoot(), ManifestPath.Replace('/', Path.DirectorySeparatorChar));
        foreach (var line in File.ReadLines(manifestPath))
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
        var frames = Directory.EnumerateFiles(assetsDirectory, "*.zst", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(assetsDirectory, path).Replace("\\", "/"))
            .OrderBy(static name => name, StringComparer.Ordinal);
        return [.. frames];
    }

    private static string AssetsDirectory()
    {
        var assetsDirectory = Path.Combine(RepositoryRoot(), AssetsPath.Replace('/', Path.DirectorySeparatorChar));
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