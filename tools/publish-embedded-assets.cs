#:property ManagePackageVersionsCentrally=false
#:project ../UotanStudio.Compress/UotanStudio.Compress.csproj

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UotanStudio.Compress.Packs;

const int SupportedSchemaVersion = 1;
const int MaximumEntries = 4096;
const int MaximumBundleKeyLength = 128;
const int MaximumPathLength = 128;
const long MaximumEntryBytes = 256L * 1024 * 1024;
const int MaximumCommitLength = 128;
const int MaximumReportedDifferences = 40;
const string RepositoryEnvironmentVariable = "UOTAN_ASSET_REPOSITORY";

return Run(args);

int Run(string[] arguments)
{
    try
    {
        return RunCore(arguments);
    }
    catch (ToolFailure failure)
    {
        Console.Error.WriteLine($"error {failure.Code}: {failure.Message}");
        return failure.ExitCode;
    }
    catch (IOException error)
    {
        Console.Error.WriteLine($"error Assets.Publish.IoFailed: {error.Message}");
        return 4;
    }
    catch (UnauthorizedAccessException error)
    {
        Console.Error.WriteLine($"error Assets.Publish.IoFailed: {error.Message}");
        return 4;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"error Assets.Publish.Unexpected: {error.GetType().Name}: {error.Message}");
        Console.Error.WriteLine(error);
        return 4;
    }
}

int RunCore(string[] arguments)
{
    if (Has(arguments, "--help") || Has(arguments, "-h"))
    {
        PrintUsage(Console.Out);
        return 0;
    }

    var knownOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--repository", "--version", "--revision", "--commit", "--generated-at", "--check", "--help", "-h",
    };
    for (var index = 0; index < arguments.Length; index++)
    {
        var argument = arguments[index];
        if (!knownOptions.Contains(argument))
        {
            throw new ToolFailure("Assets.Publish.Usage", $"unknown argument '{argument}'.", 2);
        }

        if (argument is "--check" or "--help" or "-h")
        {
            continue;
        }

        if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ToolFailure("Assets.Publish.Usage", $"'{argument}' requires a value.", 2);
        }

        index++;
    }

    var checkOnly = Has(arguments, "--check");
    var repositoryPath = ReadOption(arguments, "--repository")
        ?? Environment.GetEnvironmentVariable(RepositoryEnvironmentVariable)
        ?? throw new ToolFailure("Assets.Publish.Usage",
            $"--repository <dir> or {RepositoryEnvironmentVariable} is required.", 2);
    var repositoryRoot = Path.GetFullPath(repositoryPath);
    var version = ReadOption(arguments, "--version")
        ?? throw new ToolFailure("Assets.Publish.Usage", "--version <YYYY.MM.DD> is required.", 2);
    if (!DateOnly.TryParseExact(version, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
    {
        throw new ToolFailure("Assets.Publish.Usage", $"--version '{version}' is not a YYYY.MM.DD date.", 2);
    }

    var revision = 1;
    if (ReadOption(arguments, "--revision") is { } revisionText
        && (!int.TryParse(revisionText, NumberStyles.None, CultureInfo.InvariantCulture, out revision) || revision < 1))
    {
        throw new ToolFailure("Assets.Publish.Usage", $"--revision '{revisionText}' must be a positive integer.", 2);
    }

    var sourceCommit = ReadOption(arguments, "--commit") ?? "pending";
    if (sourceCommit.Length is 0 or > MaximumCommitLength || ContainsControlCharacter(sourceCommit))
    {
        throw new ToolFailure("Assets.Publish.Usage",
            $"--commit must be 1..{MaximumCommitLength} characters without control characters.", 2);
    }

    var pinnedGeneratedAt = ReadOption(arguments, "--generated-at");
    string generatedAt;
    if (pinnedGeneratedAt is null)
    {
        generatedAt = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
    else
    {
        if (!DateTimeOffset.TryParseExact(pinnedGeneratedAt, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsedGeneratedAt))
        {
            throw new ToolFailure("Assets.Publish.Usage",
                "--generated-at must be an ISO 8601 UTC timestamp such as 2026-12-03T00:00:00Z.", 2);
        }

        generatedAt = parsedGeneratedAt.ToUniversalTime()
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    var root = FindRepositoryRoot();
    var cacheRoot = ResolveCacheRoot(root);
    var manifestPath = Path.Combine(cacheRoot, "manifest.tsv");
    var cacheFramesRoot = Path.Combine(cacheRoot, "frames");
    if (!File.Exists(manifestPath) || !Directory.Exists(cacheFramesRoot))
    {
        throw new ToolFailure("Assets.Publish.CacheMissing",
            $"the prepared asset cache '{cacheRoot}' has no manifest.tsv or frames directory; run "
            + "'dotnet run tools/prepare-embedded-assets.cs -- --source <asset-repository-checkout>' first.", 3);
    }

    if (!Directory.Exists(repositoryRoot))
    {
        throw new ToolFailure("Assets.Publish.RepositoryMissing",
            $"the target repository '{repositoryRoot}' does not exist; create it or pass --repository.", 3);
    }

    EnsureRepositoryIsSeparate(root, cacheRoot, repositoryRoot);

    // 缓存清单里只有 mirroring 一个来源包的行；三个本地包（fonts/misans、fonts/jetbrains-mono、firmware/magic）
    // 由版本库维护，永不发布。资源仓库仍是逐文件帧布局，所以这里从镜像包里取出每个条目的字节、按条目重新
    // 生成独立的逐文件帧。
    // Only the mirroring source bundle contributes rows to the cache manifest; the three local bundles are kept in
    // this repository and are never published. The asset repository is still a per-file frame layout, so each entry
    // is read out of the mirroring pack and republished as its own frame.
    var sourceBundles = ReadSourceBundles(Path.Combine(cacheRoot, "index.json"));
    var rows = ReadManifest(manifestPath)
        .Select(row => sourceBundles.TryGetValue(row.Path, out var source)
            ? row with { OriginBundle = source }
            : null)
        .OfType<ManifestRow>()
        .ToArray();
    if (rows.Length == 0)
    {
        throw new ToolFailure("Assets.Publish.EmptySelection",
            "the prepared cache declares no mirroring row; fonts/misans, fonts/jetbrains-mono and firmware/magic are "
            + "local bundles and are never published. Run 'dotnet run tools/prepare-embedded-assets.cs' first.", 3);
    }

    var mirroringPacks = ReadPacks(Path.Combine(cacheRoot, "packs.tsv"));
    var mirroringPack = mirroringPacks.FirstOrDefault(pack => pack.Bundle == "mirroring")
        ?? throw new ToolFailure("Assets.Publish.FrameMissing",
            $"the prepared cache '{cacheRoot}/packs.tsv' declares no mirroring pack; run "
            + "'dotnet run tools/prepare-embedded-assets.cs -- --source <asset-repository-checkout>' first.", 3);
    var mirroringFramePath = Path.Combine(cacheFramesRoot, "mirroring.zst");
    if (!File.Exists(mirroringFramePath))
    {
        throw new ToolFailure("Assets.Publish.FrameMissing",
            $"the mirroring frame '{mirroringFramePath}' is missing; run 'dotnet run tools/prepare-embedded-assets.cs "
            + "-- --source <asset-repository-checkout>' to refresh the cache.", 3);
    }

    var mirroringFrame = File.ReadAllBytes(mirroringFramePath);
    var mirroringFrameSha256 = Convert.ToHexStringLower(SHA256.HashData(mirroringFrame));
    if (!string.Equals(mirroringFrameSha256, mirroringPack.FrameSha256, StringComparison.Ordinal))
    {
        throw new ToolFailure("Assets.Publish.ManifestStale",
            $"the mirroring frame hashes to {mirroringFrameSha256} while packs.tsv records {mirroringPack.FrameSha256}; "
            + "run 'dotnet run tools/prepare-embedded-assets.cs -- --source <asset-repository-checkout>' to refresh "
            + "the cache.", 3);
    }

    IReadOnlyList<AssetPackFile> packedFiles;
    try
    {
        packedFiles = AssetPack.OpenFrame(mirroringFrame, mirroringPack.ZipLength);
    }
    catch (Exception error) when (error is InvalidDataException or ArgumentException)
    {
        throw new ToolFailure("Assets.Publish.FrameInvalid",
            $"the mirroring frame is not a readable asset pack: {error.Message}", 3);
    }

    var packed = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    foreach (var file in packedFiles)
    {
        packed[file.Path] = file.Payload;
    }

    var entries = new List<IndexFile>(rows.Length);
    var totalPayloadBytes = 0L;
    var totalFrameBytes = 0L;
    foreach (var row in rows.OrderBy(static row => row.Path, StringComparer.Ordinal))
    {
        if (!packed.TryGetValue(row.Path, out var payload))
        {
            throw new ToolFailure("Assets.Publish.ManifestStale",
                $"the mirroring pack holds no entry '{row.Path}'; run 'dotnet run tools/prepare-embedded-assets.cs "
                + "-- --source <asset-repository-checkout>' to refresh the cache.", 3);
        }

        VerifyPayload(payload, row, mirroringFramePath);
        var sourceBundle = row.OriginBundle!;
        var framePath = $"frames/{sourceBundle}/{row.Path}.zst";
        var standalone = CreateStandaloneFrame(payload);
        entries.Add(new IndexFile(sourceBundle, row.Path, framePath, "zstd", row.Origin, row.Length, row.Sha256,
            Convert.ToHexStringLower(SHA256.HashData(standalone)), LicenseFor(sourceBundle)));
        totalPayloadBytes += row.Length;
        totalFrameBytes += standalone.LongLength;
    }

    // delivery 与可选的 scrcpy 不进入内嵌缓存，但仍留在资源仓库供运行期同步：这里把它们按现有 index.json 的
    // 声明原样带上，既不重写也不删除。
    // delivery and the optional scrcpy bundle are not embedded any more but stay in the asset repository for runtime
    // synchronization, so their existing index.json entries are carried through untouched.
    var carried = ReadCarriedEntries(Path.Combine(repositoryRoot, "index.json"),
        new HashSet<string>(rows.Select(static row => row.Path), StringComparer.Ordinal));
    if (carried.Count > 0)
    {
        entries.AddRange(carried);
        Console.WriteLine($"carried:    {carried.Count} repository-only entr(y/ies) kept as index.json declares them "
            + $"({string.Join(", ", carried.Select(static entry => entry.Bundle).Distinct(StringComparer.Ordinal))})");
    }

    // index.json orders bundles and then paths by ordinal comparison, as UotanStudio.Assets/AGENTS.md and the asset
    // repository README require; ordinal order is independent of the culture and the ICU collation version, so the
    // file stays byte-reproducible.
    var groups = entries.GroupBy(static entry => entry.Bundle, StringComparer.Ordinal)
        .OrderBy(static group => group.Key, StringComparer.Ordinal)
        .ToArray();
    var expectedText = BuildIndexJson(groups);
    var indexPath = Path.Combine(repositoryRoot, "index.json");
    var framesRoot = Path.Combine(repositoryRoot, "frames");

    Console.WriteLine($"repository: {repositoryRoot}");
    Console.WriteLine($"version:    {version} r{revision} (sourceCommit {sourceCommit})");
    Console.WriteLine($"bundles:    {groups.Length} ({entries.Count} entries, {totalPayloadBytes:N0} payload bytes, "
        + $"{totalFrameBytes:N0} frame bytes)");
    foreach (var group in groups)
    {
        Console.WriteLine($"  {group.Key,-32} {group.Count(),3} entries");
    }

    if (checkOnly)
    {
        var differences = new List<string>();
        string? existingGeneratedAt = null;
        if (!File.Exists(indexPath))
        {
            differences.Add($"index.json is missing at '{indexPath}'");
        }
        else
        {
            var existingText = ReadText(indexPath);
            existingGeneratedAt = CompareIndex(existingText, differences);
            if (pinnedGeneratedAt is not null && differences.Count == 0
                && !string.Equals(existingText, expectedText, StringComparison.Ordinal))
            {
                differences.Add("index.json differs from the canonical serialization (field order, spacing or "
                    + "line endings).");
            }
        }

        CompareFrames(framesRoot, differences);
        ReportDifferences(differences);
        if (existingGeneratedAt is not null && pinnedGeneratedAt is null)
        {
            Console.WriteLine($"generatedAt: existing '{existingGeneratedAt}', this run would write '{generatedAt}' "
                + "(not compared by --check; pin it with --generated-at)");
        }

        if (differences.Count > 0)
        {
            Console.Error.WriteLine($"publish check: {differences.Count} difference(s) against '{repositoryRoot}'");
            return 1;
        }

        Console.WriteLine($"publish check: {entries.Count} entries match index.json and frames/");
        Console.WriteLine("asset publish: OK");
        return 0;
    }

    var added = 0;
    var updated = 0;
    var unchanged = 0;
    foreach (var entry in entries)
    {
        var targetPath = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
        var existed = File.Exists(targetPath);
        if (existed && string.Equals(HashFile(targetPath), entry.FrameSha256, StringComparison.Ordinal))
        {
            unchanged++;
            continue;
        }

        if (!packed.TryGetValue(entry.Path, out var payload))
        {
            throw new ToolFailure("Assets.Publish.ManifestStale",
                $"the mirroring pack holds no entry '{entry.Path}'.", 3);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var temporaryPath = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, CreateStandaloneFrame(payload));
            if (!string.Equals(HashFile(temporaryPath), entry.FrameSha256, StringComparison.Ordinal))
            {
                throw new ToolFailure("Assets.Publish.CopyCorrupted",
                    $"the written frame for '{entry.Bundle}/{entry.Path}' does not match its digest.", 4);
            }

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        if (existed)
        {
            updated++;
        }
        else
        {
            added++;
        }
    }

    Console.WriteLine($"frames:     {added} added, {updated} updated, {unchanged} unchanged");

    var currentText = File.Exists(indexPath) ? ReadText(indexPath) : null;
    if (string.Equals(currentText, expectedText, StringComparison.Ordinal))
    {
        Console.WriteLine("index.json: unchanged");
    }
    else
    {
        WriteText(indexPath, expectedText);
        Console.WriteLine("index.json: written");
    }

    var staleFrames = FindUnexpectedFrames(framesRoot, entries);
    if (staleFrames.Count > 0)
    {
        Console.Error.WriteLine($"warning: {staleFrames.Count} frame(s) in the published bundles are not in "
            + "manifest.tsv and were left untouched:");
        foreach (var stale in staleFrames.Take(MaximumReportedDifferences))
        {
            Console.Error.WriteLine($"  {stale}");
        }

        if (staleFrames.Count > MaximumReportedDifferences)
        {
            Console.Error.WriteLine($"  ... and {staleFrames.Count - MaximumReportedDifferences} more");
        }
    }

    Console.WriteLine("asset publish: OK");
    return 0;

    void CompareFrames(string framesRoot, List<string> differences)
    {
        foreach (var entry in entries)
        {
            var targetPath = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
            var relative = Path.GetRelativePath(Path.GetDirectoryName(framesRoot)!, targetPath);
            if (!File.Exists(targetPath))
            {
                differences.Add($"missing frame '{relative}'");
                continue;
            }

            var actual = HashFile(targetPath);
            if (!string.Equals(actual, entry.FrameSha256, StringComparison.Ordinal))
            {
                differences.Add($"frame '{relative}' hashes to {actual} instead of {entry.FrameSha256}");
            }
        }

        foreach (var stale in FindUnexpectedFrames(framesRoot, entries))
        {
            differences.Add($"unexpected frame '{stale}' (not in index.json)");
        }
    }

    string? CompareIndex(string existingText, List<string> differences)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(existingText);
        }
        catch (JsonException error)
        {
            differences.Add($"index.json is not valid JSON: {error.Message}");
            return null;
        }

        using (document)
        {
            var indexRoot = document.RootElement;
            if (indexRoot.ValueKind != JsonValueKind.Object)
            {
                differences.Add("index.json is not a JSON object.");
                return null;
            }

            CompareNumber(indexRoot, "schemaVersion", SupportedSchemaVersion, differences);
            CompareText(indexRoot, "sourceVersion", version, differences);
            CompareNumber(indexRoot, "sourceRevision", revision, differences);
            CompareText(indexRoot, "sourceCommit", sourceCommit, differences);
            if (pinnedGeneratedAt is not null)
            {
                CompareText(indexRoot, "generatedAt", generatedAt, differences);
            }

            var existingGeneratedAt = Text(indexRoot, "generatedAt");
            var existing = new Dictionary<string, IndexFile>(StringComparer.Ordinal);
            if (!indexRoot.TryGetProperty("bundles", out var bundles) || bundles.ValueKind != JsonValueKind.Array)
            {
                differences.Add("index.json has no bundles array.");
                return existingGeneratedAt;
            }

            foreach (var bundleElement in bundles.EnumerateArray())
            {
                if (bundleElement.ValueKind != JsonValueKind.Object)
                {
                    differences.Add("index.json has a bundles element that is not an object.");
                    continue;
                }

                var bundle = Text(bundleElement, "bundle");
                if (bundle is null)
                {
                    differences.Add("index.json has a bundle without a key.");
                    continue;
                }

                if (!bundleElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                {
                    differences.Add($"index.json bundle '{bundle}' has no files array.");
                    continue;
                }

                foreach (var file in files.EnumerateArray())
                {
                    if (file.ValueKind != JsonValueKind.Object)
                    {
                        differences.Add($"index.json bundle '{bundle}' has a file element that is not an object.");
                        continue;
                    }

                    var path = Text(file, "path");
                    if (path is null)
                    {
                        differences.Add($"index.json bundle '{bundle}' has a file without a path.");
                        continue;
                    }

                    var entry = new IndexFile(bundle, path, Text(file, "framePath") ?? string.Empty,
                        Text(file, "encoding") ?? string.Empty, Text(file, "origin") ?? string.Empty,
                        Number(file, "uncompressedLength") ?? 0, Text(file, "sha256") ?? string.Empty,
                        Text(file, "frameSha256") ?? string.Empty, Text(file, "license") ?? string.Empty);
                    if (!existing.TryAdd(bundle + '\0' + path, entry))
                    {
                        differences.Add($"index.json declares '{bundle}/{path}' more than once.");
                    }
                }
            }

            var expected = new Dictionary<string, IndexFile>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                expected[entry.Bundle + '\0' + entry.Path] = entry;
            }

            foreach (var (key, entry) in expected)
            {
                if (!existing.TryGetValue(key, out var actual))
                {
                    differences.Add($"missing entry '{entry.Bundle}/{entry.Path}'");
                    continue;
                }

                CompareEntry(actual, entry, differences);
            }

            foreach (var (key, entry) in existing)
            {
                if (!expected.ContainsKey(key))
                {
                    differences.Add($"unexpected entry '{entry.Bundle}/{entry.Path}'");
                }
            }

            return existingGeneratedAt;
        }
    }

    string BuildIndexJson(IGrouping<string, IndexFile>[] groups)
    {
        var text = new StringBuilder(entries.Count * 420 + 512);
        text.Append("{\n");
        text.Append("  \"schemaVersion\": ").Append(SupportedSchemaVersion.ToString(CultureInfo.InvariantCulture))
            .Append(",\n");
        text.Append("  \"sourceVersion\": ").Append(Quote(version)).Append(",\n");
        text.Append("  \"sourceRevision\": ").Append(revision.ToString(CultureInfo.InvariantCulture)).Append(",\n");
        text.Append("  \"sourceCommit\": ").Append(Quote(sourceCommit)).Append(",\n");
        text.Append("  \"generatedAt\": ").Append(Quote(generatedAt)).Append(",\n");
        text.Append("  \"bundles\": [\n");
        for (var bundleIndex = 0; bundleIndex < groups.Length; bundleIndex++)
        {
            var group = groups[bundleIndex];
            text.Append("    {\n");
            text.Append("      \"bundle\": ").Append(Quote(group.Key)).Append(",\n");
            text.Append("      \"files\": [\n");
            var files = group.OrderBy(static entry => entry.Path, StringComparer.Ordinal).ToArray();
            for (var fileIndex = 0; fileIndex < files.Length; fileIndex++)
            {
                var file = files[fileIndex];
                text.Append("        {\n");
                text.Append("          \"path\": ").Append(Quote(file.Path)).Append(",\n");
                text.Append("          \"framePath\": ").Append(Quote(file.FramePath)).Append(",\n");
                text.Append("          \"encoding\": ").Append(Quote(file.Encoding)).Append(",\n");
                text.Append("          \"origin\": ").Append(Quote(file.Origin)).Append(",\n");
                text.Append("          \"uncompressedLength\": ")
                    .Append(file.UncompressedLength.ToString(CultureInfo.InvariantCulture)).Append(",\n");
                text.Append("          \"sha256\": ").Append(Quote(file.Sha256)).Append(",\n");
                text.Append("          \"frameSha256\": ").Append(Quote(file.FrameSha256)).Append(",\n");
                text.Append("          \"license\": ").Append(Quote(file.License)).Append('\n');
                text.Append("        }").Append(fileIndex == files.Length - 1 ? "\n" : ",\n");
            }

            text.Append("      ]\n");
            text.Append("    }").Append(bundleIndex == groups.Length - 1 ? "\n" : ",\n");
        }

        text.Append("  ]\n");
        text.Append("}\n");
        return text.ToString();
    }
}

static void CompareEntry(IndexFile actual, IndexFile expected, List<string> differences)
{
    var name = $"{expected.Bundle}/{expected.Path}";
    if (!string.Equals(actual.FramePath, expected.FramePath, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': framePath is '{actual.FramePath}' instead of '{expected.FramePath}'");
    }

    if (!string.Equals(actual.Encoding, expected.Encoding, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': encoding is '{actual.Encoding}' instead of '{expected.Encoding}'");
    }

    if (!string.Equals(actual.Origin, expected.Origin, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': origin is '{actual.Origin}' instead of '{expected.Origin}'");
    }

    if (actual.UncompressedLength != expected.UncompressedLength)
    {
        differences.Add($"'{name}': uncompressedLength is {actual.UncompressedLength} instead of "
            + $"{expected.UncompressedLength}");
    }

    if (!string.Equals(actual.Sha256, expected.Sha256, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': sha256 is '{actual.Sha256}' instead of '{expected.Sha256}'");
    }

    if (!string.Equals(actual.FrameSha256, expected.FrameSha256, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': frameSha256 is '{actual.FrameSha256}' instead of '{expected.FrameSha256}'");
    }

    if (!string.Equals(actual.License, expected.License, StringComparison.Ordinal))
    {
        differences.Add($"'{name}': license is '{actual.License}' instead of '{expected.License}'");
    }
}

static void CompareText(JsonElement element, string name, string expected, List<string> differences)
{
    var actual = Text(element, name);
    if (!string.Equals(actual, expected, StringComparison.Ordinal))
    {
        differences.Add($"{name} is '{actual ?? "<missing>"}' instead of '{expected}'");
    }
}

static void CompareNumber(JsonElement element, string name, long expected, List<string> differences)
{
    var actual = Number(element, name);
    if (actual != expected)
    {
        differences.Add($"{name} is {actual?.ToString(CultureInfo.InvariantCulture) ?? "<missing>"} instead of "
            + $"{expected.ToString(CultureInfo.InvariantCulture)}");
    }
}

static string? Text(JsonElement element, string name)
{
    return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
        ? property.GetString()
        : null;
}

static long? Number(JsonElement element, string name)
{
    if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Number)
    {
        return null;
    }

    return property.TryGetInt64(out var value) ? value : null;
}

static List<ManifestRow> ReadManifest(string path)
{
    var rows = new List<ManifestRow>();
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var lineNumber = 0;
    foreach (var rawLine in File.ReadLines(path, Encoding.UTF8))
    {
        lineNumber++;
        var line = rawLine.EndsWith('\r') ? rawLine[..^1] : rawLine;
        if (line.Length == 0 || line.TrimStart().StartsWith('#'))
        {
            continue;
        }

        var columns = line.Split('\t');
        if (columns.Length != 6)
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: expected 6 tab-separated columns, found {columns.Length}.", 3);
        }

        var bundle = columns[0];
        var fileName = columns[1];
        if (!IsUsableBundleKey(bundle))
        {
            throw new ToolFailure("Assets.Publish.PathRejected",
                $"{path}:{lineNumber}: the bundle '{bundle}' is not a usable asset bundle key.", 3);
        }

        if (!IsUsableFileName(fileName))
        {
            throw new ToolFailure("Assets.Publish.PathRejected",
                $"{path}:{lineNumber}: the path '{fileName}' is not a usable asset file name.", 3);
        }

        if (!long.TryParse(columns[2], NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            || length <= 0 || length > MaximumEntryBytes)
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the length '{columns[2]}' must be positive and at most {MaximumEntryBytes}.", 3);
        }

        if (!IsSha256Hex(columns[3]))
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the SHA-256 must be 64 lowercase hexadecimal characters.", 3);
        }

        if (!string.Equals(columns[4], "zstd", StringComparison.Ordinal))
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the encoding must be 'zstd'.", 3);
        }

        if (columns[5] is not ("source" or "generated"))
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the origin must be 'source' or 'generated'.", 3);
        }

        if (!seen.Add(bundle + '\0' + fileName))
        {
            throw new ToolFailure("Assets.Publish.DuplicateEntry",
                $"{path}:{lineNumber}: '{bundle}/{fileName}' is declared more than once.", 3);
        }

        rows.Add(new ManifestRow(bundle, fileName, length, columns[3], columns[5]));
    }

    if (rows.Count > MaximumEntries)
    {
        throw new ToolFailure("Assets.Publish.ManifestInvalid",
            $"the manifest declares {rows.Count} entries, while the maximum is {MaximumEntries}.", 3);
    }

    return rows;
}

static void VerifyPayload(byte[] payload, ManifestRow row, string mirroringFramePath)
{
    if (payload.LongLength != row.Length)
    {
        throw new ToolFailure("Assets.Publish.ManifestStale",
            $"the entry '{row.Path}' of '{mirroringFramePath}' is {payload.LongLength} bytes while manifest.tsv "
            + $"records {row.Length}; run 'dotnet run tools/prepare-embedded-assets.cs -- --source "
            + "<asset-repository-checkout>' to refresh the cache.", 3);
    }

    var digest = Convert.ToHexStringLower(SHA256.HashData(payload));
    if (!string.Equals(digest, row.Sha256, StringComparison.Ordinal))
    {
        throw new ToolFailure("Assets.Publish.ManifestStale",
            $"the entry '{row.Path}' of '{mirroringFramePath}' hashes to {digest} while manifest.tsv records "
            + $"{row.Sha256}; run 'dotnet run tools/prepare-embedded-assets.cs -- --source "
            + "<asset-repository-checkout>' to refresh the cache.", 3);
    }
}

static void EnsureRepositoryIsSeparate(string root, string sourceRoot, string repositoryRoot)
{
    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    var projectRoot = Path.Combine(root, "UotanStudio.Assets");
    if (IsSameOrUnder(repositoryRoot, sourceRoot, comparison) || IsSameOrUnder(repositoryRoot, projectRoot, comparison))
    {
        throw new ToolFailure("Assets.Publish.RepositoryRejected",
            $"the target repository '{repositoryRoot}' overlaps the prepared asset cache '{sourceRoot}'.", 3);
    }

    if (IsSameOrUnder(sourceRoot, repositoryRoot, comparison))
    {
        throw new ToolFailure("Assets.Publish.RepositoryRejected",
            $"the target repository '{repositoryRoot}' contains the prepared asset cache '{sourceRoot}'.", 3);
    }
}

static bool IsSameOrUnder(string path, string parent, StringComparison comparison)
{
    var fullPath = Path.GetFullPath(path);
    var fullParent = Path.GetFullPath(parent);
    if (string.Equals(fullPath, fullParent, comparison))
    {
        return true;
    }

    var prefix = fullParent.EndsWith(Path.DirectorySeparatorChar)
        ? fullParent
        : fullParent + Path.DirectorySeparatorChar;
    return fullPath.StartsWith(prefix, comparison);
}

static string CombineUnder(string root, string bundle, string fileName)
{
    var fullRoot = Path.GetFullPath(root);
    var path = fullRoot;
    foreach (var segment in bundle.Split('/'))
    {
        path = Path.Combine(path, segment);
    }

    var fullPath = Path.GetFullPath(Path.Combine(path, fileName));
    var prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
        ? fullRoot
        : fullRoot + Path.DirectorySeparatorChar;
    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    if (!fullPath.StartsWith(prefix, comparison))
    {
        throw new ToolFailure("Assets.Publish.PathRejected",
            $"the asset path '{bundle}/{fileName}' resolves outside '{fullRoot}'.", 3);
    }

    return fullPath;
}

static List<string> FindUnexpectedFrames(string framesRoot, IReadOnlyList<IndexFile> expected)
{
    var expectedKeys = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in expected)
    {
        expectedKeys.Add(entry.Bundle + '\0' + entry.Path);
    }

    var unexpected = new List<string>();
    if (!Directory.Exists(framesRoot))
    {
        return unexpected;
    }

    foreach (var framePath in Directory.EnumerateFiles(framesRoot, "*.zst", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(Path.GetDirectoryName(framesRoot)!, framePath).Replace('\\', '/');
        if (!relative.StartsWith("frames/", StringComparison.Ordinal))
        {
            continue;
        }

        var segments = relative["frames/".Length..].Split('/');
        if (segments.Length < 2)
        {
            continue;
        }

        var bundle = string.Join('/', segments[..^1]);
        var fileName = segments[^1];
        if (!fileName.EndsWith(".zst", StringComparison.Ordinal) || !IsSelectedBundle(bundle))
        {
            continue;
        }

        if (!expectedKeys.Contains(bundle + '\0' + fileName[..^4]))
        {
            unexpected.Add(relative);
        }
    }

    unexpected.Sort(StringComparer.Ordinal);
    return unexpected;
}

static void ReportDifferences(List<string> differences)
{
    foreach (var difference in differences.Take(MaximumReportedDifferences))
    {
        Console.Error.WriteLine($"  {difference}");
    }

    if (differences.Count > MaximumReportedDifferences)
    {
        Console.Error.WriteLine($"  ... and {differences.Count - MaximumReportedDifferences} more");
    }
}

static bool IsSelectedBundle(string bundle) => bundle is "ohos/device" or "delivery" or "scrcpy";

// 资源仓库仍是逐文件帧布局：每个条目重新包成一个只含该条目的资源包帧。编码参数由 AssetPack 的默认值
// （level 22、windowLog 23）决定，与运行期解码一致。
// The asset repository stays a per-file frame layout, so each entry is repacked into a pack frame holding only
// itself. The encoder parameters come from the AssetPack defaults (level 22, windowLog 23), matching the decoder
// the runtime uses.
static byte[] CreateStandaloneFrame(byte[] payload) => AssetPack.CreateFrame([new AssetPackFile("payload", payload)]);

// mirroring 的条目来自 ohos/device 与可选 scrcpy 两个来源 bundle；帧路径里的 bundle 段必须还原成来源包，
// 否则资源仓库的帧目录与 index.json 的 framePath 不再一致。
// A mirroring entry originates from ohos/device or the optional scrcpy bundle; the frame path must name that source
// bundle again, or the repository's frame directories and the index.json framePath would disagree.
static Dictionary<string, string> ReadSourceBundles(string snapshotPath)
{
    if (!File.Exists(snapshotPath))
    {
        throw new ToolFailure("Assets.Publish.CacheMissing",
            $"the prepared cache '{snapshotPath}' is missing; run 'dotnet run tools/prepare-embedded-assets.cs -- "
            + "--source <asset-repository-checkout>' first.", 3);
    }

    var bundles = new Dictionary<string, string>(StringComparer.Ordinal);
    var sourceBundles = new Dictionary<string, string>(StringComparer.Ordinal);
    using var document = JsonDocument.Parse(File.ReadAllBytes(snapshotPath));
    if (!document.RootElement.TryGetProperty("bundles", out var array) || array.ValueKind != JsonValueKind.Array)
    {
        throw new ToolFailure("Assets.Publish.LockInvalid",
            $"the cached index.json '{snapshotPath}' has no bundles array.", 3);
    }

    foreach (var bundleElement in array.EnumerateArray())
    {
        var bundle = Text(bundleElement, "bundle");
        if (bundle is null || !bundleElement.TryGetProperty("files", out var files)
            || files.ValueKind != JsonValueKind.Array)
        {
            continue;
        }

        foreach (var file in files.EnumerateArray())
        {
            var filePath = Text(file, "path");
            if (filePath is not null && IsSelectedBundle(bundle))
            {
                sourceBundles[filePath] = bundle;
            }
        }
    }

    return sourceBundles;
}

static List<IndexFile> ReadCarriedEntries(string indexPath, IReadOnlySet<string> publishedPaths)
{
    var carried = new List<IndexFile>();
    if (!File.Exists(indexPath))
    {
        return carried;
    }

    using var document = JsonDocument.Parse(File.ReadAllBytes(indexPath));
    if (!document.RootElement.TryGetProperty("bundles", out var array) || array.ValueKind != JsonValueKind.Array)
    {
        return carried;
    }

    foreach (var bundleElement in array.EnumerateArray())
    {
        var bundle = Text(bundleElement, "bundle");
        if (bundle is null || !IsSelectedBundle(bundle)
            || !bundleElement.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
        {
            continue;
        }

        foreach (var file in files.EnumerateArray())
        {
            var filePath = Text(file, "path");
            if (filePath is null || publishedPaths.Contains(filePath))
            {
                continue;
            }

            carried.Add(new IndexFile(bundle, filePath, Text(file, "framePath") ?? string.Empty,
                Text(file, "encoding") ?? string.Empty, Text(file, "origin") ?? string.Empty,
                Number(file, "uncompressedLength") ?? 0, Text(file, "sha256") ?? string.Empty,
                Text(file, "frameSha256") ?? string.Empty, Text(file, "license") ?? string.Empty));
        }
    }

    return carried;
}

static List<PackRow> ReadPacks(string path)
{
    if (!File.Exists(path))
    {
        throw new ToolFailure("Assets.Publish.CacheMissing",
            $"the prepared cache '{path}' is missing; run 'dotnet run tools/prepare-embedded-assets.cs -- --source "
            + "<asset-repository-checkout>' first.", 3);
    }

    var packs = new List<PackRow>();
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var lineNumber = 0;
    foreach (var rawLine in File.ReadLines(path, Encoding.UTF8))
    {
        lineNumber++;
        var line = rawLine.EndsWith('\r') ? rawLine[..^1] : rawLine;
        if (line.Length == 0 || line.TrimStart().StartsWith('#'))
        {
            continue;
        }

        var columns = line.Split('\t');
        if (columns.Length != 3)
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: expected 3 tab-separated columns, found {columns.Length}.", 3);
        }

        if (!int.TryParse(columns[1], NumberStyles.None, CultureInfo.InvariantCulture, out var zipLength)
            || zipLength <= 0)
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the zipLength '{columns[1]}' must be a positive integer.", 3);
        }

        if (!IsSha256Hex(columns[2]))
        {
            throw new ToolFailure("Assets.Publish.ManifestInvalid",
                $"{path}:{lineNumber}: the frameSha256 must be 64 lowercase hexadecimal characters.", 3);
        }

        if (!seen.Add(columns[0]))
        {
            throw new ToolFailure("Assets.Publish.DuplicateEntry",
                $"{path}:{lineNumber}: the pack '{columns[0]}' is declared more than once.", 3);
        }

        packs.Add(new PackRow(columns[0], zipLength, columns[2]));
    }

    return packs;
}

static string LicenseFor(string bundle) => bundle switch
{
    "ohos/device" => "deveco",
    "delivery" => "aosp-edify",
    "scrcpy" => "apache-2.0",
    _ => throw new ToolFailure("Assets.Publish.UnsupportedBundle",
        $"the bundle '{bundle}' has no license identifier; add it to LicenseFor.", 3),
};

static bool IsUsableBundleKey(string bundle)
{
    if (bundle.Length is 0 or > MaximumBundleKeyLength || bundle[0] == '/' || bundle[^1] == '/'
        || bundle.Contains("//", StringComparison.Ordinal))
    {
        return false;
    }

    foreach (var segment in bundle.Split('/'))
    {
        if (!IsUsableFileName(segment))
        {
            return false;
        }
    }

    return true;
}

static bool IsUsableFileName(string name)
{
    if (name.Length is 0 or > MaximumPathLength || name is "." or "..")
    {
        return false;
    }

    if (char.IsWhiteSpace(name[0]) || char.IsWhiteSpace(name[^1]))
    {
        return false;
    }

    foreach (var character in name)
    {
        if (char.IsControl(character)
            || character is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*')
        {
            return false;
        }
    }

    return true;
}

static bool IsSha256Hex(string value)
{
    if (value.Length != 64)
    {
        return false;
    }

    foreach (var character in value)
    {
        if (character is not (>= '0' and <= '9') && character is not (>= 'a' and <= 'f'))
        {
            return false;
        }
    }

    return true;
}

static bool ContainsControlCharacter(string value)
{
    foreach (var character in value)
    {
        if (char.IsControl(character))
        {
            return true;
        }
    }

    return false;
}

static string HashFile(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexStringLower(SHA256.HashData(stream));
}

static string ReadText(string path)
{
    var bytes = File.ReadAllBytes(path);
    var text = Encoding.UTF8.GetString(bytes);
    return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
}

static void WriteText(string path, string text)
{
    var temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
    try
    {
        File.WriteAllText(temporaryPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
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

static string Quote(string value)
{
    var text = new StringBuilder(value.Length + 2);
    text.Append('"');
    foreach (var character in value)
    {
        switch (character)
        {
            case '"':
                text.Append("\\\"");
                break;
            case '\\':
                text.Append("\\\\");
                break;
            case '\n':
                text.Append("\\n");
                break;
            case '\r':
                text.Append("\\r");
                break;
            case '\t':
                text.Append("\\t");
                break;
            case '\b':
                text.Append("\\b");
                break;
            case '\f':
                text.Append("\\f");
                break;
            default:
                if (character < ' ')
                {
                    text.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    text.Append(character);
                }

                break;
        }
    }

    text.Append('"');
    return text.ToString();
}

static bool Has(string[] arguments, string name) => arguments.Contains(name, StringComparer.Ordinal);

static string? ReadOption(string[] arguments, string name)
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

    throw new ToolFailure("Assets.Publish.RepositoryRootMissing",
        "run this script from inside the UotanStudio repository (UotanStudio.slnx not found).", 3);
}

static string ResolveCacheRoot(string root)
{
    var lockPath = Path.Combine(root, "tools", "embedded-assets-source.json");
    var reference = ReadLockReference(lockPath) ?? "main";
    return Path.Combine(root, "UotanStudio.Assets", "obj", "embedded-assets",
        NormalizeRefForDirectory(reference));
}

static string? ReadLockReference(string lockPath)
{
    if (!File.Exists(lockPath))
    {
        return null;
    }

    try
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(lockPath));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ToolFailure("Assets.Publish.LockInvalid", $"'{lockPath}' must contain a JSON object.", 3);
        }

        return root.TryGetProperty("ref", out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
    }
    catch (JsonException error)
    {
        throw new ToolFailure("Assets.Publish.LockInvalid", $"'{lockPath}' is not valid JSON: {error.Message}", 3);
    }
}

static string NormalizeRefForDirectory(string reference)
{
    var text = new StringBuilder(reference.Length);
    foreach (var character in reference)
    {
        text.Append(char.IsControl(character) || character is '<' or '>' or ':' or '"' or '/' or '\\'
            or '|' or '?' or '*'
            ? '_'
            : character);
    }

    var normalized = text.ToString().TrimEnd('.', ' ');
    if (normalized.Length == 0)
    {
        normalized = "_";
    }

    var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };
    return reserved.Contains(normalized) ? "_" + normalized : normalized;
}

static void PrintUsage(TextWriter output)
{
    output.WriteLine("Publishes the asset frames of the mirroring sources (ohos/device, delivery and optional scrcpy) to");
    output.WriteLine("the remote asset repository and regenerates its index.json; fonts/misans, fonts/jetbrains-mono and");
    output.WriteLine("firmware/magic are local bundles and stay in this repository. Input is the prepared cache");
    output.WriteLine("UotanStudio.Assets/obj/embedded-assets/<ref>/ (its packs.tsv, manifest.tsv, index.json and the");
    output.WriteLine("mirroring frame), so run tools/prepare-embedded-assets.cs before publishing or checking.");
    output.WriteLine("The cache keeps ONE frame per bundle, while the repository keeps one frame per file: every mirroring");
    output.WriteLine("entry is read out of that pack and republished as its own frame under the bundle it came from.");
    output.WriteLine();
    output.WriteLine("Usage: dotnet run tools/publish-embedded-assets.cs -- [options]");
    output.WriteLine();
    output.WriteLine("Options:");
    output.WriteLine($"  --repository <dir>      target repository checkout (required, or {RepositoryEnvironmentVariable})");
    output.WriteLine("  --version <YYYY.MM.DD>  sourceVersion to publish (required)");
    output.WriteLine("  --revision <n>          sourceRevision, at least 1 (default: 1)");
    output.WriteLine("  --commit <text>         sourceCommit label (default: pending)");
    output.WriteLine("  --generated-at <time>   pin generatedAt, for example 2026-12-03T00:00:00Z");
    output.WriteLine("  --check                 compare the repository with the manifest without writing anything");
    output.WriteLine("  --help, -h              show this help");
    output.WriteLine();
    output.WriteLine("Exit codes: 0 success, 1 --check found differences, 2 usage, 3 validation, 4 I/O.");
}

internal sealed record ManifestRow(string Bundle, string Path, long Length, string Sha256, string Origin,
    string? OriginBundle = null);

internal sealed record PackRow(string Bundle, int ZipLength, string FrameSha256);

internal sealed record IndexFile(string Bundle, string Path, string FramePath, string Encoding, string Origin,
    long UncompressedLength, string Sha256, string FrameSha256, string License);

internal sealed class ToolFailure(string code, string message, int exitCode) : Exception(message)
{
    internal string Code { get; } = code;

    internal int ExitCode { get; } = exitCode;
}