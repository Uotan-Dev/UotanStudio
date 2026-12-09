#:property ManagePackageVersionsCentrally=false
#:project ../UotanStudio.Compress/UotanStudio.Compress.csproj

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using UotanStudio.Compress.Packs;

const string ManifestFileName = "manifest.tsv";
const string PacksFileName = "packs.tsv";
const long MaximumEntryBytes = 256L * 1024 * 1024;

var arguments = args;
var checkOnly = arguments.Contains("--check", StringComparer.Ordinal);
var root = FindRepositoryRoot();
var assetsRoot = Path.Combine(root, "UotanStudio.Assets", "Assets");
var framesRoot = Path.Combine(assetsRoot, "frames");
var fontsSource = ReadOption("--fonts-source") ?? Path.Combine(root, "reference", "resource", "fonts-source");

// 本地只保留三个资源包，每个资源包恰好产出一个 zst 帧（包内是存储式 ZIP，整包再包进一个 zstd 帧）：
// 字体两个包，源文件取自 reference/resource/fonts-source/（--fonts-source 可指向别处）；firmware/magic 的
// 负载由 UotanStudio.Firmware.MagicGen 写进 Assets/firmware/magic/CompiledMagicData.zst，本脚本解出该帧的
// 负载后重新打成资源包。remote 的 mirroring 包由 tools/prepare-embedded-assets.cs 重打包进缓存。
// Three local bundles, each producing exactly one zst frame: the two font packs, compressed from the source TTFs
// below reference/, and firmware/magic, whose payload UotanStudio.Firmware.MagicGen writes as a zstd frame that this
// script decodes before repacking it. The remote mirroring pack is built by tools/prepare-embedded-assets.cs.

var specs = new BundleSpec[]
{
    // 随包可变字体 MiSansVF（界面）；宿主按请求字重固定其 wght 轴。
    // Ship the MiSansVF (UI) variable font; the host pins its wght axis to the requested weight.
    new(
        Bundle: "fonts/misans",
        SourceDirectory: fontsSource,
        Files: [new PayloadSource("MiSansVF.ttf", Path.Combine("MiSans", "可变字体", "MiSansVF.ttf"))]),

    // JetBrains Mono VF 正体与斜体（等宽，代码/日志/终端）。
    // The upright and italic JetBrains Mono VF faces used by the monospace views.
    new(
        Bundle: "fonts/jetbrains-mono",
        SourceDirectory: fontsSource,
        Files:
        [
            new PayloadSource("JetBrainsMonoVF.ttf",
                Path.Combine("JetBrainsMono", "fonts", "variable", "JetBrainsMono[wght].ttf")),
            new PayloadSource("JetBrainsMonoItalicVF.ttf",
                Path.Combine("JetBrainsMono", "fonts", "variable", "JetBrainsMono-Italic[wght].ttf")),
        ]),

    // firmware/magic 的负载由 MagicGen 以 zstd 帧写进 Assets/firmware/magic；本脚本解出负载后重打包，
    // 清单行与条目记 origin=generated。
    // MagicGen writes the firmware/magic payload as a zstd frame; this script decodes and repacks it, recording
    // the manifest row and the pack entry as origin=generated.
    new(
        Bundle: "firmware/magic",
        SourceDirectory: assetsRoot,
        Files: [new PayloadSource("CompiledMagicData", Path.Combine("firmware", "magic", "CompiledMagicData.zst"))],
        Generated: true),
};

var rows = new List<ManifestRow>();
var packs = new List<PackRow>();
var failures = 0;
var fileCount = 0;
var payloadBytes = 0L;
var frameBytes = 0L;

Directory.CreateDirectory(framesRoot);

foreach (var spec in specs)
{
    failures += ProcessBundle(spec);
}

var manifestPath = Path.Combine(assetsRoot, ManifestFileName);
var packsPath = Path.Combine(assetsRoot, PacksFileName);
if (checkOnly)
{
    failures += VerifyTextFile(manifestPath, BuildManifestText());
    failures += VerifyTextFile(packsPath, BuildPacksText());
    failures += StaleFrames(remove: false);
}
else
{
    WriteText(manifestPath, BuildManifestText());
    WriteText(packsPath, BuildPacksText());
    failures += StaleFrames(remove: true);
    failures += RemoveLegacyFrames();
}

if (packs.Count > 0)
{
    Console.WriteLine($"{packs.Count} bundle(s), {fileCount} file(s): {payloadBytes:N0} payload bytes -> "
        + $"{frameBytes:N0} frame bytes ({frameBytes * 100.0 / payloadBytes:F1}%)");
}

Console.WriteLine(failures == 0
    ? (checkOnly ? "asset manifest check: OK" : "asset compression: OK")
    : $"asset manifest: {failures} failure(s)");
return failures == 0 ? 0 : 1;

int ProcessBundle(BundleSpec spec)
{
    var files = new List<AssetPackFile>();
    var bundleRows = new List<ManifestRow>();
    var declaredNames = new HashSet<string>(StringComparer.Ordinal);
    var bundlePayloadBytes = 0L;
    foreach (var declared in spec.Files)
    {
        if (!declaredNames.Add(declared.Name))
        {
            Console.Error.WriteLine($"{spec.Bundle}: the entry '{declared.Name}' is declared more than once");
            return 1;
        }

        var sourcePath = Path.Combine(spec.SourceDirectory, declared.SourcePath);
        if (!File.Exists(sourcePath))
        {
            if (spec.Optional)
            {
                Console.WriteLine($"{spec.Bundle}: skipped (payload source '{declared.SourcePath}' is missing)");
                return 0;
            }

            Console.Error.WriteLine($"{spec.Bundle}: payload source '{Path.GetRelativePath(root, sourcePath)}' "
                + "is missing");
            return 1;
        }

        byte[] payload;
        try
        {
            payload = ReadPayload(sourcePath, spec.Generated);
        }
        catch (InvalidDataException error)
        {
            Console.Error.WriteLine($"{spec.Bundle}: '{Path.GetRelativePath(root, sourcePath)}' is unusable: "
                + error.Message);
            return 1;
        }

        if (payload.Length == 0)
        {
            Console.Error.WriteLine($"{spec.Bundle}: the payload '{declared.Name}' is empty");
            return 1;
        }

        if (payload.LongLength > MaximumEntryBytes)
        {
            Console.Error.WriteLine($"{spec.Bundle}: the payload '{declared.Name}' is {payload.LongLength} bytes, "
                + $"above {MaximumEntryBytes}");
            return 1;
        }

        bundlePayloadBytes += payload.LongLength;
        files.Add(new AssetPackFile(declared.Name, payload));
        bundleRows.Add(new ManifestRow(spec.Bundle, declared.Name, payload.LongLength,
            Convert.ToHexStringLower(SHA256.HashData(payload)), spec.Generated ? "generated" : "source"));
    }

    var framePath = Path.Combine(framesRoot, spec.Bundle + ".zst");
    byte[] frame;
    if (checkOnly)
    {
        if (!File.Exists(framePath))
        {
            Console.Error.WriteLine($"{spec.Bundle}: frame '{Path.GetRelativePath(root, framePath)}' is missing");
            return 1;
        }

        frame = File.ReadAllBytes(framePath);
        if (!VerifyBundleFrame(spec, files, frame, framesRoot, out var cachedZipLength))
        {
            return 1;
        }

        rows.AddRange(bundleRows);
        packs.Add(new PackRow(spec.Bundle, cachedZipLength, Convert.ToHexStringLower(SHA256.HashData(frame))));
        fileCount += files.Count;
        payloadBytes += bundlePayloadBytes;
        frameBytes += frame.LongLength;
        Console.WriteLine($"{spec.Bundle,-22} {files.Count,2} file(s) {bundlePayloadBytes,12:N0} -> "
            + $"{frame.LongLength,12:N0} frame, zip {cachedZipLength,12:N0} (verified)");
        return 0;
    }

    frame = AssetPack.CreateFrame(files);
    if (!VerifyBundleFrame(spec, files, frame, framesRoot, out var zipLength))
    {
        Console.Error.WriteLine($"{spec.Bundle}: the freshly packed frame failed its round trip");
        return 1;
    }

    WriteBytes(framePath, frame);
    rows.AddRange(bundleRows);
    packs.Add(new PackRow(spec.Bundle, zipLength, Convert.ToHexStringLower(SHA256.HashData(frame))));
    fileCount += files.Count;
    payloadBytes += bundlePayloadBytes;
    frameBytes += frame.LongLength;
    Console.WriteLine($"{spec.Bundle,-22} {files.Count,2} file(s) {bundlePayloadBytes,12:N0} -> "
        + $"{frame.LongLength,12:N0} frame ({frame.LongLength * 100.0 / bundlePayloadBytes,5:F1}%), "
        + $"zip {zipLength,12:N0}");
    return 0;
}

byte[] ReadPayload(string path, bool generatedFrame)
{
    var bytes = File.ReadAllBytes(path);
    if (!generatedFrame)
    {
        return bytes;
    }

    if (!ZstandardDecoder.TryGetMaxDecompressedLength(bytes, out var declared)
        || declared is <= 0 or > int.MaxValue)
    {
        throw new InvalidDataException(
            $"'{Path.GetRelativePath(root, path)}' does not declare a decodable zstd content size");
    }

    var payload = GC.AllocateUninitializedArray<byte>(checked((int)declared));
    if (!ZstandardDecoder.TryDecompress(bytes, payload, out var written) || written != payload.Length)
    {
        throw new InvalidDataException(
            $"'{Path.GetRelativePath(root, path)}' is not a zstd frame that decodes to {declared} bytes");
    }

    return payload;
}

bool VerifyBundleFrame(BundleSpec spec, IReadOnlyList<AssetPackFile> files, byte[] frame, string frameRoot,
    out int zipLength)
{
    zipLength = 0;
    var relative = Path.GetRelativePath(root, Path.Combine(frameRoot, spec.Bundle + ".zst"));
    if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var declared)
        || declared is <= 0 or > int.MaxValue)
    {
        Console.Error.WriteLine($"{spec.Bundle}: frame '{relative}' does not declare a decodable zstd content size");
        return false;
    }

    zipLength = checked((int)declared);
    IReadOnlyList<AssetPackFile> opened;
    try
    {
        opened = AssetPack.OpenFrame(frame, zipLength);
    }
    catch (Exception error) when (error is InvalidDataException or ArgumentException or NotSupportedException)
    {
        Console.Error.WriteLine($"{spec.Bundle}: frame '{relative}' does not hold a readable asset pack: "
            + error.Message);
        return false;
    }

    if (opened.Count != files.Count)
    {
        Console.Error.WriteLine($"{spec.Bundle}: frame '{relative}' holds {opened.Count} entry/entries while "
            + $"{files.Count} are expected; re-run without --check to repack it");
        return false;
    }

    var byName = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    foreach (var entry in opened)
    {
        byName[entry.Path] = entry.Payload;
    }

    foreach (var file in files)
    {
        if (!byName.TryGetValue(file.Path, out var payload))
        {
            Console.Error.WriteLine($"{spec.Bundle}: frame '{relative}' has no entry '{file.Path}'; re-run "
                + "without --check to repack it");
            return false;
        }

        if (!payload.AsSpan().SequenceEqual(file.Payload))
        {
            Console.Error.WriteLine($"{spec.Bundle}: frame '{relative}' entry '{file.Path}' decodes to sha256 "
                + $"{Convert.ToHexStringLower(SHA256.HashData(payload))}, while the source is "
                + $"{Convert.ToHexStringLower(SHA256.HashData(file.Payload))}; re-run without --check to repack it");
            return false;
        }
    }

    return true;
}

int StaleFrames(bool remove)
{
    var expected = new HashSet<string>(
        packs.Select(static pack => pack.Bundle + ".zst"), StringComparer.Ordinal);
    var failures = 0;
    foreach (var file in Directory.EnumerateFiles(framesRoot, "*.zst", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(framesRoot, file).Replace('\\', '/');
        if (expected.Contains(relative))
        {
            continue;
        }

        if (!remove)
        {
            Console.Error.WriteLine($"frames/{relative} is not declared by any bundle; re-run without --check to "
                + "remove it");
            failures++;
            continue;
        }

        Console.WriteLine($"removing stale frame 'frames/{relative}'");
        File.Delete(file);
    }

    return failures;
}

int RemoveLegacyFrames()
{
    // 只清理旧的逐文件字体帧目录。Assets/firmware/magic 下的 CompiledMagicData.zst 是 MagicGen 的产物，
    // 同时是 firmware/magic 包的源，永不删除；任何被某个包声明为源的路径同样受保护。
    // Only the legacy per-file font frame directory is pruned. The CompiledMagicData.zst below
    // Assets/firmware/magic is the MagicGen output and the source of the firmware/magic pack, so it is never
    // deleted, and neither is any path some bundle already declares as its source.
    var protectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var spec in specs)
    {
        foreach (var declared in spec.Files)
        {
            protectedPaths.Add(Path.GetFullPath(Path.Combine(spec.SourceDirectory, declared.SourcePath)));
        }
    }

    var legacy = Path.Combine(assetsRoot, "fonts");
    if (!Directory.Exists(legacy))
    {
        return 0;
    }

    var failures = 0;
    foreach (var file in Directory.EnumerateFiles(legacy, "*.zst"))
    {
        if (protectedPaths.Contains(Path.GetFullPath(file)))
        {
            continue;
        }

        Console.WriteLine($"removing legacy per-file frame '{Path.GetRelativePath(root, file)}'");
        try
        {
            File.Delete(file);
        }
        catch (IOException error)
        {
            Console.Error.WriteLine($"'{Path.GetRelativePath(root, file)}': {error.Message}");
            failures++;
        }
    }

    return failures;
}

int VerifyTextFile(string path, string expected)
{
    var relative = Path.GetRelativePath(root, path);
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"'{relative}' is missing");
        return 1;
    }

    if (!string.Equals(File.ReadAllText(path, new UTF8Encoding(false)), expected, StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"{relative} is out of date; re-run without --check to regenerate it");
        return 1;
    }

    Console.WriteLine($"{relative} is up to date");
    return 0;
}

void WriteText(string path, string text)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
    try
    {
        File.WriteAllText(temporaryPath, text, new UTF8Encoding(false));
        File.Move(temporaryPath, path, overwrite: true);
    }
    finally
    {
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }
    }

    Console.WriteLine($"wrote {Path.GetRelativePath(root, path)}");
}

void WriteBytes(string path, byte[] bytes)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
    try
    {
        File.WriteAllBytes(temporaryPath, bytes);
        File.Move(temporaryPath, path, overwrite: true);
    }
    finally
    {
        if (File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
        }
    }
}

string BuildManifestText()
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

string BuildPacksText()
{
    var text = new StringBuilder();
    text.Append("# Generated by tools/compress-embedded-assets.cs; do not edit by hand.\n");
    text.Append("# <bundle>\t<zipLength>\t<frameSha256>\n");
    foreach (var pack in packs.OrderBy(static pack => pack.Bundle, StringComparer.Ordinal))
    {
        text.Append(pack.Bundle).Append('\t')
            .Append(pack.ZipLength.ToString(CultureInfo.InvariantCulture)).Append('\t')
            .Append(pack.FrameSha256).Append('\n');
    }

    return text.ToString();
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
    string Bundle,
    string SourceDirectory,
    IReadOnlyList<PayloadSource> Files,
    bool Generated = false,
    bool Optional = false);

internal sealed record PayloadSource(string Name, string SourcePath);

internal sealed record ManifestRow(string Bundle, string Path, long Length, string Sha256, string Origin);

internal sealed record PackRow(string Bundle, int ZipLength, string FrameSha256);