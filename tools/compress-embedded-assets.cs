#:property ManagePackageVersionsCentrally=false

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

const int Level = 19;

var arguments = args;
var checkOnly = arguments.Contains("--check");
var root = FindRepositoryRoot();
var fontsSource = ReadOption("--fonts-source") ?? Path.Combine(root, "reference", "resource", "fonts-source");
var assetsRoot = Path.Combine(root, "UotanStudio.Assets", "Assets");

// 版本库内保存两类负载：字体帧由本脚本从 reference/ 的源 TTF 压缩得到；firmware/magic 的帧由
// UotanStudio.Firmware.MagicGen 直接产出，本脚本只索引、不重新压缩。ohos/device、delivery 与可选 scrcpy
// 已经迁到远程资源仓库 uotan-dev/uotanstudio.assets，构建前由 tools/prepare-embedded-assets.cs 展开到
// obj/embedded-assets/<ref>，不在本脚本的范围内。
// Two payloads stay in the repository: the font frames, which this script compresses from the source TTFs below
// reference/, and the firmware/magic rule frame, which UotanStudio.Firmware.MagicGen writes directly and this
// script only indexes. The ohos/device, delivery and optional scrcpy bundles live in the remote asset repository
// and are materialized by tools/prepare-embedded-assets.cs before the build, so this script ignores them.

var specs = new BundleSpec[]
{
    // 随包可变字体 MiSansVF（界面）与 JetBrains Mono VF（正体 + 斜体，等宽）；宿主按请求字重固定其 wght 轴。
    // Ship the MiSansVF (UI) and JetBrains Mono VF (upright + italic, monospace) variable fonts; the host
    // pins their wght axis to the requested weight.
    new("fonts", Path.Combine(assetsRoot, "fonts"), fontsSource, "*.ttf", Generated: false, Optional: false,
        [
            new("MiSansVF.ttf", Path.Combine("MiSans", "可变字体", "MiSansVF.ttf")),
            new("JetBrainsMonoVF.ttf", Path.Combine("JetBrainsMono", "fonts", "variable", "JetBrainsMono[wght].ttf")),
            new("JetBrainsMonoItalicVF.ttf", Path.Combine("JetBrainsMono", "fonts", "variable", "JetBrainsMono-Italic[wght].ttf")),
        ]),

    // firmware/magic 的帧由 UotanStudio.Firmware.MagicGen 直接写进 Assets/firmware/magic，本脚本只读取并索引，
    // 不重新压缩；清单行记 origin=generated。
    // UotanStudio.Firmware.MagicGen writes the firmware/magic frame into Assets/firmware/magic; this script only
    // indexes it (origin=generated) and never recompresses it.
    new("firmware/magic", Path.Combine(assetsRoot, "firmware", "magic"), null, "*.zst", Generated: true, Optional: false),
};

var rows = new List<Row>();
var failures = 0;

foreach (var spec in specs)
{
    failures += ProcessBundle(spec);
}

var manifestPath = Path.Combine(assetsRoot, "manifest.tsv");
if (checkOnly)
{
    failures += VerifyManifest(manifestPath, rows);
}
else
{
    WriteManifest(manifestPath, rows);
}

Console.WriteLine(failures == 0
    ? (checkOnly ? "asset manifest check: OK" : "asset compression: OK")
    : $"asset manifest: {failures} failure(s)");
return failures == 0 ? 0 : 1;

int ProcessBundle(BundleSpec spec)
{
    var failures = 0;
    var sourceDirectory = spec.SourceDirectory ?? spec.TargetDirectory;
    Directory.CreateDirectory(spec.TargetDirectory);

    var names = new List<string>();
    if (spec.Generated)
    {
        foreach (var frame in Directory.EnumerateFiles(spec.TargetDirectory, spec.Pattern))
        {
            if (frame.EndsWith(".zst", StringComparison.OrdinalIgnoreCase))
            {
                names.Add(Path.GetFileName(frame)[..^4]);
            }
        }
    }
    else if (spec.Payloads is { } declared)
    {
        foreach (var payload in declared)
        {
            names.Add(payload.PayloadName);
        }
    }
    else if (Directory.Exists(sourceDirectory))
    {
        foreach (var payloadPath in Directory.EnumerateFiles(sourceDirectory, spec.Pattern))
        {
            if (payloadPath.EndsWith(".zst", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            names.Add(Path.GetFileName(payloadPath));
        }
    }

    names.Sort(StringComparer.Ordinal);
    if (names.Count == 0)
    {
        if (spec.Optional)
        {
            Console.WriteLine($"{spec.Key,-18} skipped (no payload)");
            if (!checkOnly)
            {
                RemoveStaleFrames(spec, []);
            }

            return 0;
        }

        if (checkOnly && Directory.Exists(spec.TargetDirectory)
            && Directory.EnumerateFiles(spec.TargetDirectory, "*.zst").Any())
        {
            foreach (var frame in Directory.EnumerateFiles(spec.TargetDirectory, "*.zst"))
            {
                names.Add(Path.GetFileName(frame)[..^4]);
            }

            names.Sort(StringComparer.Ordinal);
        }
        else
        {
            Console.Error.WriteLine($"{spec.Key}: no payload matched '{spec.Pattern}' in '{sourceDirectory}'");
            return 1;
        }
    }

    foreach (var name in names)
    {
        var framePath = Path.Combine(spec.TargetDirectory, name + ".zst");
        byte[] payload;
        if (spec.Generated)
        {
            if (!File.Exists(framePath))
            {
                Console.Error.WriteLine($"{spec.Key}: generated frame '{framePath}' is missing");
                failures++;
                continue;
            }

            payload = Unwrap(File.ReadAllBytes(framePath), framePath);
            rows.Add(Row(spec.Key, name, payload.Length, payload, "generated"));
            continue;
        }

        var declaredSource = spec.Payloads?.FirstOrDefault(
            payload => string.Equals(payload.PayloadName, name, StringComparison.Ordinal));
        var source = TryReadPayload(sourceDirectory, name, declaredSource);
        if (source is not null)
        {
            if (checkOnly)
            {
                if (!File.Exists(framePath))
                {
                    Console.Error.WriteLine($"{spec.Key}: frame '{framePath}' is missing");
                    failures++;
                    continue;
                }

                var decoded = Unwrap(File.ReadAllBytes(framePath), framePath);
                if (!decoded.AsSpan().SequenceEqual(source))
                {
                    Console.Error.WriteLine($"{spec.Key}: frame '{framePath}' does not decode to '{name}'");
                    failures++;
                    continue;
                }
            }
            else
            {
                var frameBuffer = new byte[ZstandardEncoder.GetMaxCompressedLength(source.LongLength)];
                if (!ZstandardEncoder.TryCompress(source, frameBuffer, out var frameLength, Level,
                        ZstandardCompressionOptions.DefaultWindowLog2))
                {
                    Console.Error.WriteLine($"{spec.Key}: compression failed for '{name}'");
                    failures++;
                    continue;
                }

                var compressed = frameBuffer[..frameLength];
                var roundTrip = Unwrap(compressed, framePath);
                if (!roundTrip.AsSpan().SequenceEqual(source))
                {
                    Console.Error.WriteLine($"{spec.Key}: round trip mismatch for '{name}'");
                    failures++;
                    continue;
                }

                File.WriteAllBytes(framePath, compressed);
                Console.WriteLine(
                    $"{spec.Key}/{name,-38} {source.Length,10:N0} -> {compressed.Length,10:N0} ({compressed.Length * 100.0 / source.Length,5:F1}%)");
                rows.Add(Row(spec.Key, name, source.Length, source, "source"));
                continue;
            }
        }
        else if (checkOnly && File.Exists(framePath))
        {
            Console.WriteLine($"{spec.Key}/{name}: payload source missing, verifying the frame only");
            source = Unwrap(File.ReadAllBytes(framePath), framePath);
        }
        else
        {
            Console.Error.WriteLine($"{spec.Key}: payload source '{name}' is missing");
            failures++;
            continue;
        }

        rows.Add(Row(spec.Key, name, source.Length, source, "source"));
    }

    if (!checkOnly)
    {
        RemoveStaleFrames(spec, names);
    }

    return failures;
}

byte[]? TryReadPayload(string sourceDirectory, string name, PayloadSource? declared)
{
    var relativePath = declared?.SourcePath ?? name;
    var path = Path.Combine(sourceDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
    return File.Exists(path) ? File.ReadAllBytes(path) : null;
}

void RemoveStaleFrames(BundleSpec spec, List<string> names)
{
    foreach (var frame in Directory.EnumerateFiles(spec.TargetDirectory, "*.zst"))
    {
        var name = Path.GetFileName(frame)[..^4];
        if (!names.Contains(name, StringComparer.Ordinal))
        {
            Console.WriteLine($"{spec.Key}: removing stale frame '{Path.GetFileName(frame)}'");
            File.Delete(frame);
        }
    }
}

int VerifyManifest(string manifestPath, List<Row> rows)
{
    if (!File.Exists(manifestPath))
    {
        Console.Error.WriteLine($"manifest '{manifestPath}' is missing");
        return 1;
    }

    var expected = BuildManifestText(rows);
    var actual = File.ReadAllText(manifestPath, new UTF8Encoding(false));
    if (!string.Equals(expected, actual, StringComparison.Ordinal))
    {
        Console.Error.WriteLine("manifest.tsv is out of date; re-run without --check to regenerate it");
        return 1;
    }

    Console.WriteLine("manifest.tsv is up to date");
    return 0;
}

void WriteManifest(string manifestPath, List<Row> rows)
{
    File.WriteAllText(manifestPath, BuildManifestText(rows), new UTF8Encoding(false));
    Console.WriteLine($"wrote {Path.GetRelativePath(root, manifestPath)}");
}

string BuildManifestText(List<Row> rows)
{
    var text = new StringBuilder();
    text.Append("# Generated by tools/compress-embedded-assets.cs; do not edit by hand.\n");
    text.Append("# <bundle>\t<path>\t<uncompressedLength>\t<lowercaseSha256>\t<encoding>\t<origin>\n");
    foreach (var row in rows.OrderBy(static row => row.Bundle, StringComparer.Ordinal)
                 .ThenBy(static row => row.Path, StringComparer.Ordinal))
    {
        text.Append(row.Bundle).Append('\t')
            .Append(row.Path).Append('\t')
            .Append(row.Length.ToString(CultureInfo.InvariantCulture)).Append('\t')
            .Append(row.Sha256).Append('\t')
            .Append("zstd").Append('\t')
            .Append(row.Origin).Append('\n');
    }

    return text.ToString();
}

Row Row(string bundle, string path, long length, byte[] payload, string origin) =>
    new(bundle, path, length, Convert.ToHexStringLower(SHA256.HashData(payload)), origin);

byte[] Unwrap(byte[] frame, string framePath)
{
    try
    {
        if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var length) || length is < 0 or > int.MaxValue)
        {
            throw new InvalidOperationException($"'{framePath}' does not declare a decodable zstd content size.");
        }

        var decoded = new byte[length];
        if (!ZstandardDecoder.TryDecompress(frame, decoded, out var written) || written != length)
        {
            throw new InvalidOperationException($"'{framePath}' is not a valid zstd frame.");
        }

        return decoded;
    }
    catch (InvalidOperationException)
    {
        throw;
    }
    catch (Exception error)
    {
        throw new InvalidOperationException($"'{framePath}' is not a zstd frame: {error.Message}", error);
    }
}

string? ReadOption(string name)
{
    for (var index = 0; index < arguments.Length - 1; index++)
    {
        if (string.Equals(arguments[index], name, StringComparison.Ordinal))
        {
            return arguments[index + 1];
        }
    }

    return null;
}

static string FindRepositoryRoot()
{
    var directory = new DirectoryInfo(Environment.CurrentDirectory);
    while (directory is not null)
    {
        if (File.Exists(Path.Combine(directory.FullName, "UotanStudio.slnx")))
        {
            return directory.FullName;
        }

        directory = directory.Parent;
    }

    throw new InvalidOperationException(
        "Run this script from inside the UotanStudio repository (UotanStudio.slnx not found).");
}

internal sealed record BundleSpec(
    string Key,
    string TargetDirectory,
    string? SourceDirectory,
    string Pattern,
    bool Generated,
    bool Optional,
    IReadOnlyList<PayloadSource>? Payloads = null);

internal sealed record PayloadSource(string PayloadName, string SourcePath);

internal sealed record Row(string Bundle, string Path, long Length, string Sha256, string Origin);
