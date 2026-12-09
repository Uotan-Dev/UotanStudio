using System.Globalization;
using System.Text;

namespace UotanStudio.Assets;

/// <summary>
/// The bundle-level manifest: one row per shipped bundle recording the decoded length of its single frame and the
/// digest of that frame file. <para>资源包级清单：每个随包资源包一行，记录其唯一帧的解码长度与该帧文件的摘要。</para>
/// </summary>
internal static class AssetPackManifest
{
    internal const string ManifestResourceName = "assets/packs.tsv";

    private const int ColumnCount = 3;

    internal static IReadOnlyDictionary<string, AssetPackInfo> Parse(ReadOnlySpan<byte> manifest)
    {
        if (manifest.Length is 0 or > AssetLimits.MaximumManifestBytes)
        {
            throw new InvalidDataException(
                $"The asset pack manifest is {manifest.Length} bytes, which is outside the accepted range. "
                + $"资源包清单为 {manifest.Length} 字节，超出可接受范围。");
        }

        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(manifest);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("The asset pack manifest is not valid UTF-8. 资源包清单不是合法 UTF-8。", error);
        }

        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var packs = new Dictionary<string, AssetPackInfo>(StringComparer.Ordinal);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var pack = ParseRow(line);
            if (!packs.TryAdd(pack.Bundle, pack))
            {
                throw new InvalidDataException(
                    $"The asset pack manifest declares '{pack.Bundle}' more than once. "
                    + $"资源包清单重复声明了 '{pack.Bundle}'。");
            }

            if (packs.Count > AssetLimits.MaximumEntries)
            {
                throw new InvalidDataException(
                    $"The asset pack manifest declares more than {AssetLimits.MaximumEntries} bundles. "
                    + $"资源包清单声明的资源包超过 {AssetLimits.MaximumEntries} 个。");
            }
        }

        return packs;
    }

    private static AssetPackInfo ParseRow(string line)
    {
        var fields = line.Split('\t');
        if (fields.Length != ColumnCount)
        {
            throw new InvalidDataException(
                $"The asset pack manifest line '{line}' does not have {ColumnCount} tab-separated fields. "
                + $"资源包清单行 '{line}' 不是 {ColumnCount} 个制表符分隔的字段。");
        }

        var bundle = fields[0];
        if (!AssetManifest.IsUsableBundleKey(bundle))
        {
            throw new InvalidDataException(
                $"The asset pack manifest line '{line}' names an unusable bundle '{bundle}'. "
                + $"资源包清单行 '{line}' 给出了不可用的资源包 '{bundle}'。");
        }

        if (!long.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var zipLength)
            || zipLength is <= 0 or > AssetLimits.MaximumEntryBytes)
        {
            throw new InvalidDataException(
                $"The asset pack manifest records an unusable decoded length '{fields[1]}' for '{bundle}'. "
                + $"资源包清单为 '{bundle}' 记录了不可用的解码长度 '{fields[1]}'。");
        }

        var digest = fields[2];
        if (!AssetManifest.IsSha256Hex(digest))
        {
            throw new InvalidDataException(
                $"The asset pack manifest records an unusable frame SHA-256 '{digest}' for '{bundle}'. "
                + $"资源包清单为 '{bundle}' 记录了不可用的帧 SHA-256 '{digest}'。");
        }

        return new AssetPackInfo(bundle, zipLength, digest);
    }
}