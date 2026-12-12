using System.Text;

using UotanStudio.Assets;
using UotanStudio.Compress;
using UotanStudio.Compress.Application.Packs;
using UotanStudio.Compress.Models.Definitions;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Tests.Assets;

/// <summary>
/// Builds the single-frame pack layout the shipped bundles use, so a test can declare entries and get back the frame,
/// the two manifest fragments and the <see cref="AssetBundle"/> the store resolves against.
/// <para>构造随包资源包使用的单帧布局：测试声明条目后即可拿到帧、两个清单片段与存储层解析的 <see cref="AssetBundle"/>。</para>
/// </summary>
internal static class AssetPackTestHarness
{
    internal const string ManifestHeader = "# <bundle>\t<path>\t<length>\t<sha256>\t<encoding>\t<origin>";

    internal const string PacksHeader = "# <bundle>\t<zipLength>\t<frameSha256>";

    internal static string Sha256Of(string payload) => Sha256.ComputeHexLower(Encoding.UTF8.GetBytes(payload));

    internal static long LengthOf(string payload) => Encoding.UTF8.GetByteCount(payload);

    internal static byte[] BuildFrame(params (string Path, string Payload)[] files) => AssetPack.CreateFrame(
        files.Select(static file => new AssetPackFile(file.Path, Encoding.UTF8.GetBytes(file.Payload))));

    internal static long ZipLength(byte[] frame) => CompressionService.Decompress(frame, CompressionFormat.Zstd).LongLength;

    internal static AssetPackInfo DeclarePack(string bundle, byte[] frame) => AssetPackManifest.Parse(Encoding.UTF8.GetBytes(
        string.Join('\n', PacksHeader, $"{bundle}\t{ZipLength(frame)}\t{Sha256.ComputeHexLower(frame)}")))[bundle];

    internal static AssetBundle BuildBundle(string bundle, params (string Path, string Payload)[] files) =>
        Declare(bundle, withPack: true, files);

    internal static AssetBundle DeclareWithoutPack(string bundle, params (string Path, string Payload)[] files) =>
        Declare(bundle, withPack: false, files);

    private static AssetBundle Declare(string bundle, bool withPack, (string Path, string Payload)[] files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var lines = new List<string> { ManifestHeader };
        foreach (var (path, payload) in files)
        {
            lines.Add($"{bundle}\t{path}\t{LengthOf(payload)}\t{Sha256Of(payload)}\tzstd\tsource");
        }

        var text = string.Join('\n', lines);
        if (!withPack)
        {
            return AssetManifest.Parse(Encoding.UTF8.GetBytes(text))[bundle];
        }

        var packs = new Dictionary<string, AssetPackInfo>(StringComparer.Ordinal) { [bundle] = DeclarePack(bundle, BuildFrame(files)) };
        return AssetManifest.Parse(Encoding.UTF8.GetBytes(text), packs)[bundle];
    }

    internal static AssetBundle BuildBundleDeclaringMoreEntries(string bundle,
        (string Path, string Payload)[] frameFiles, (string Path, string Payload)[] manifestFiles)
    {
        ArgumentNullException.ThrowIfNull(frameFiles);
        ArgumentNullException.ThrowIfNull(manifestFiles);
        var lines = new List<string> { ManifestHeader };
        foreach (var (path, payload) in manifestFiles)
        {
            lines.Add($"{bundle}\t{path}\t{LengthOf(payload)}\t{Sha256Of(payload)}\tzstd\tsource");
        }

        var packs = new Dictionary<string, AssetPackInfo>(StringComparer.Ordinal)
        {
            [bundle] = DeclarePack(bundle, BuildFrame(frameFiles)),
        };
        return AssetManifest.Parse(Encoding.UTF8.GetBytes(string.Join('\n', lines)), packs)[bundle];
    }

    internal static Dictionary<string, AssetBundle> BuildStoreMap(string bundle, params (string Path, string Payload)[] files) =>
        new(StringComparer.Ordinal) { [bundle] = BuildBundle(bundle, files) };

    internal static string FrameResourceName(string bundleKey) => $"assets/{bundleKey}.zst";
}