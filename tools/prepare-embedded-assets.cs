#:property ManagePackageVersionsCentrally=false
#:project ../UotanStudio.Assets/UotanStudio.Assets.csproj

using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UotanStudio.Assets;

const int MaximumEntries = 4096;
const int MaximumBundleKeyLength = 128;
const int MaximumPathLength = 128;
const long MaximumEntryBytes = 256L * 1024 * 1024;
const int MaximumReportedDifferences = 40;
const string ErrorCodeDataKey = "UotanStudio.Assets.ErrorCode";
const string DefaultRef = "main";

return await Run(args);

async Task<int> Run(string[] arguments)
{
    try
    {
        return await RunCore(arguments);
    }
    catch (ToolFailure failure)
    {
        Console.Error.WriteLine($"error {failure.Code}: {failure.Message}");
        return failure.ExitCode;
    }
    catch (AssetSyncException error)
    {
        Console.Error.WriteLine($"error {error.ErrorCode}: {error.Message}");
        return 3;
    }
    catch (OperationCanceledException)
    {
        Console.Error.WriteLine("error Assets.Prepare.Canceled: the synchronization was cancelled.");
        return 130;
    }
    catch (IOException error)
    {
        Console.Error.WriteLine($"error Assets.Prepare.IoFailed: {error.Message}");
        return 4;
    }
    catch (UnauthorizedAccessException error)
    {
        Console.Error.WriteLine($"error Assets.Prepare.IoFailed: {error.Message}");
        return 4;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"error Assets.Prepare.Unexpected: {error.GetType().Name}: {error.Message}");
        Console.Error.WriteLine(error);
        return 4;
    }
}

async Task<int> RunCore(string[] arguments)
{
    if (Has(arguments, "--help") || Has(arguments, "-h"))
    {
        PrintUsage(Console.Out);
        return 0;
    }

    var knownOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "--check", "--offline", "--ref", "--source", "--help", "-h",
    };
    for (var index = 0; index < arguments.Length; index++)
    {
        var argument = arguments[index];
        if (!knownOptions.Contains(argument))
        {
            throw new ToolFailure("Assets.Prepare.Usage", $"unknown argument '{argument}'.", 2);
        }

        if (argument is "--check" or "--offline" or "--help" or "-h")
        {
            continue;
        }

        if (index + 1 >= arguments.Length || arguments[index + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ToolFailure("Assets.Prepare.Usage", $"'{argument}' requires a value.", 2);
        }

        index++;
    }

    var checkOnly = Has(arguments, "--check");
    var offline = Has(arguments, "--offline");
    var refOverride = ReadOption(arguments, "--ref");
    var sourceDirectory = ReadOption(arguments, "--source");
    if (refOverride is not null && string.IsNullOrWhiteSpace(refOverride))
    {
        throw new ToolFailure("Assets.Prepare.Usage", "--ref requires a non-empty branch, tag or commit.", 2);
    }

    if (sourceDirectory is not null && string.IsNullOrWhiteSpace(sourceDirectory))
    {
        throw new ToolFailure("Assets.Prepare.Usage", "--source requires a repository directory.", 2);
    }

    if (sourceDirectory is not null && offline)
    {
        throw new ToolFailure("Assets.Prepare.Usage",
            "--source and --offline are mutually exclusive; --source never uses the network.", 2);
    }

    if (sourceDirectory is not null && refOverride is not null)
    {
        throw new ToolFailure("Assets.Prepare.Usage",
            "--source imports the ref recorded by the source repository; do not combine it with --ref.", 2);
    }

    var root = FindRepositoryRoot();
    var lockPath = Path.Combine(root, "tools", "embedded-assets-source.json");
    var sourceLock = ReadLock(lockPath);
    var reference = refOverride ?? sourceLock.Ref ?? DefaultRef;
    var refSource = refOverride is not null ? "--ref" : sourceLock.Ref is not null ? "lock" : "default";
    var options = CreateOptions(sourceLock, reference);
    var cacheRoot = Path.Combine(root, "UotanStudio.Assets", "obj", "embedded-assets",
        NormalizeRefForDirectory(reference));
    var snapshotPath = Path.Combine(cacheRoot, "index.json");
    var statePath = Path.Combine(cacheRoot, "state.json");
    var manifestPath = Path.Combine(cacheRoot, "manifest.tsv");
    var localManifestPath = Path.Combine(root, "UotanStudio.Assets", "Assets", "manifest.tsv");
    var mode = sourceDirectory is not null
        ? "source (local repository, no network)"
        : offline ? "offline (no network)" : "online";

    Console.WriteLine($"lock:       {Path.GetRelativePath(root, lockPath)}");
    Console.WriteLine($"source:     {sourceLock.Owner}/{sourceLock.RepositoryName} @ {reference} "
        + $"({sourceLock.IndexPath}, ref from {refSource})");
    Console.WriteLine($"mirrors:    {(sourceLock.Mirrors.Count == 0 ? "<none>" : string.Join(", ", sourceLock.Mirrors))} "
        + "(routing is owned by UotanStudio.Net; EnableMirrors=true)");
    Console.WriteLine($"cache:      {Path.GetRelativePath(root, cacheRoot)}");
    Console.WriteLine($"mode:       {mode}");

    if (!File.Exists(localManifestPath))
    {
        throw new ToolFailure("Assets.Prepare.LocalManifestMissing", $"'{localManifestPath}' is missing.", 3);
    }

    var localRows = ReadManifest(localManifestPath).ToArray();
    if (localRows.Length == 0)
    {
        throw new ToolFailure("Assets.Prepare.LocalManifestEmpty",
            $"'{localManifestPath}' declares no row, so the merged manifest would lose the local payloads.", 3);
    }

    foreach (var row in localRows)
    {
        if (!IsLocalBundle(row.Bundle))
        {
            throw new ToolFailure("Assets.Prepare.UnsupportedBundle",
                $"'{localManifestPath}' declares bundle '{row.Bundle}', which is not a local bundle; local rows are "
                + "limited to fonts and firmware/magic.", 3);
        }
    }

    using var cancellation = new CancellationTokenSource();
    ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        cancellation.Cancel();
    };
    Console.CancelKeyPress += cancelHandler;
    try
    {
        if (sourceDirectory is not null)
        {
            return RunSource(root, sourceDirectory, cacheRoot, snapshotPath, manifestPath, checkOnly, localRows);
        }

        if (offline)
        {
            return RunOffline(root, cacheRoot, snapshotPath, statePath, manifestPath, checkOnly, localRows);
        }

        return await RunOnlineAsync(options, root, cacheRoot, snapshotPath, statePath, manifestPath, checkOnly,
            localRows, cancellation.Token);
    }
    finally
    {
        Console.CancelKeyPress -= cancelHandler;
    }
}

int RunSource(string root, string sourceDirectory, string cacheRoot, string snapshotPath, string manifestPath,
    bool checkOnly, ManifestRow[] localRows)
{
    var fullSource = Path.GetFullPath(sourceDirectory);
    if (!Directory.Exists(fullSource))
    {
        throw new ToolFailure("Assets.Prepare.SourceMissing",
            $"the source repository '{fullSource}' does not exist.", 3);
    }

    var sourceIndexPath = Path.Combine(fullSource, "index.json");
    if (!File.Exists(sourceIndexPath))
    {
        throw new ToolFailure("Assets.Prepare.SourceInvalid", $"'{sourceIndexPath}' is missing.", 3);
    }

    var sourceIndexBytes = File.ReadAllBytes(sourceIndexPath);
    var indexSha256 = Sha256Hex(sourceIndexBytes);
    var catalog = ParseCatalog(sourceIndexBytes);
    var entries = SelectedEntries(catalog);
    var merged = Merge(catalog, localRows);
    var manifestText = BuildManifestText(merged);
    var framesRoot = Path.Combine(cacheRoot, "frames");

    Console.WriteLine($"source dir: {fullSource}");
    Console.WriteLine($"index:      {Describe(catalog)}, sha256 {indexSha256[..12]}...");

    if (checkOnly)
    {
        var differences = new List<string>();
        CollectSourceDifferences(cacheRoot, entries, indexSha256, manifestText, differences);
        ReportDifferences(differences);
        if (differences.Count > 0)
        {
            Console.Error.WriteLine($"prepare check: {differences.Count} difference(s) against '{fullSource}'");
            return 1;
        }

        Console.WriteLine($"prepare check: {entries.Count} frames and {merged.Count} manifest rows match "
            + "the source");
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

        var sourceFramePath = ResolveUnder(fullSource, entry.FramePath);
        if (!File.Exists(sourceFramePath))
        {
            throw new ToolFailure(AssetErrorCodes.FrameMissing,
                $"the source frame '{sourceFramePath}' of '{entry.Bundle}/{entry.Path}' is missing.", 3);
        }

        var frame = File.ReadAllBytes(sourceFramePath);
        var digest = Sha256Hex(frame);
        if (!string.Equals(digest, entry.FrameSha256, StringComparison.Ordinal))
        {
            throw new ToolFailure(AssetErrorCodes.DigestMismatch,
                $"the source frame '{entry.FramePath}' hashes to {digest} instead of {entry.FrameSha256}.", 3);
        }

        WriteBytes(targetPath, frame);
        if (existed)
        {
            updated++;
        }
        else
        {
            added++;
        }
    }

    var pruned = PruneTree(framesRoot, entries, stripZstSuffix: true);
    var indexWritten = WriteBytesIfChanged(snapshotPath, sourceIndexBytes);
    var manifestWritten = WriteIfChanged(manifestPath, manifestText);

    Console.WriteLine($"frames:     {added} added, {updated} updated, {unchanged} unchanged"
        + (pruned > 0 ? $", {pruned} orphan(s) removed" : string.Empty));
    Console.WriteLine($"manifest:   {merged.Count} rows ({entries.Count} remote + {localRows.Length} local) -> "
        + $"{Path.GetRelativePath(root, manifestPath)} ({(manifestWritten ? "written" : "unchanged")})");
    Console.WriteLine($"index.json: {(indexWritten ? "written" : "unchanged")}");
    Console.WriteLine("prepare:    OK (source import)");
    return 0;
}

int RunOffline(string root, string cacheRoot, string snapshotPath, string statePath, string manifestPath,
    bool checkOnly, ManifestRow[] localRows)
{
    if (!File.Exists(snapshotPath))
    {
        throw new ToolFailure(AssetErrorCodes.CatalogUnavailable,
            $"no cached catalog at '{snapshotPath}'; run 'dotnet run tools/prepare-embedded-assets.cs' once without "
            + "--offline to populate the cache.", 3);
    }

    var catalog = ParseCatalog(File.ReadAllBytes(snapshotPath));
    var entries = SelectedEntries(catalog);
    var state = ReadState(statePath);
    var (payloadBytes, frameBytes, elapsed) = VerifyCacheContent(entries, cacheRoot);
    Console.WriteLine($"cached:     {Describe(catalog)}");
    Console.WriteLine($"state:      {DescribeState(state)}");
    Console.WriteLine($"sync:       offline, 0 added, 0 updated, {entries.Count} unchanged, 0 skipped, "
        + $"{entries.Count}/{entries.Count} payloads and "
        + $"{entries.Count}/{entries.Count} frames match, {payloadBytes:N0} payload bytes + "
        + $"{frameBytes:N0} frame bytes, host <none>, {elapsed.TotalSeconds:F2} s");

    var merged = Merge(catalog, localRows);
    if (checkOnly)
    {
        Console.WriteLine($"manifest:   {merged.Count} rows ({entries.Count} remote + {localRows.Length} local); "
            + "not written (--check)");
        Console.WriteLine($"prepare:    OK ({payloadBytes + frameBytes:N0} bytes verified, --check)");
        return 0;
    }

    var written = WriteIfChanged(manifestPath, BuildManifestText(merged));
    Console.WriteLine($"manifest:   {merged.Count} rows ({entries.Count} remote + {localRows.Length} local) -> "
        + $"{Path.GetRelativePath(root, manifestPath)} ({(written ? "written" : "unchanged")})");
    Console.WriteLine($"prepare:    OK ({payloadBytes + frameBytes:N0} bytes verified)");
    return 0;
}

async Task<int> RunOnlineAsync(AssetSourceOptions options, string root, string cacheRoot, string snapshotPath,
    string statePath, string manifestPath, bool checkOnly, ManifestRow[] localRows, CancellationToken cancellationToken)
{
    if (!checkOnly)
    {
        RecoverCache(cacheRoot);
    }

    using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("UotanStudio-PrepareEmbeddedAssets/1.0");
    var transport = new HttpAssetSourceTransport(httpClient);
    var catalogBytes = await transport.GetCatalogAsync(options, cancellationToken).ConfigureAwait(false);
    var indexSha256 = Sha256Hex(catalogBytes);
    var catalog = ParseCatalog(catalogBytes);
    var entries = SelectedEntries(catalog);
    var state = ReadState(statePath);
    // state.json records the index digest that produced the cache; the cached snapshot carries the same fact, so
    // accepting either lets a deleted or stale state.json be repaired without re-downloading every frame. The
    // payload and frame digests keep a partially cleaned or --source-imported cache from being reported as current.
    var snapshotMatches = File.Exists(snapshotPath)
        && string.Equals(Sha256Hex(File.ReadAllBytes(snapshotPath)), indexSha256, StringComparison.Ordinal);
    var stateMatches = state is not null
        && string.Equals(state.IndexSha256, indexSha256, StringComparison.Ordinal);
    var upToDate = snapshotMatches && PayloadsMatch(entries, cacheRoot) && FramesMatch(entries, cacheRoot);

    Console.WriteLine($"remote:     {Describe(catalog)}, index sha256 {indexSha256[..12]}...");
    Console.WriteLine($"state:      {DescribeState(state)}");

    if (upToDate)
    {
        Console.WriteLine($"up to date: {Describe(catalog)}");
        if (checkOnly)
        {
            Console.WriteLine("prepare check: up to date");
            return 0;
        }

        if (!stateMatches)
        {
            WriteText(statePath, BuildStateJson(new CacheState(indexSha256, catalog.SourceVersion,
                catalog.SourceRevision, catalog.SourceCommit)));
            Console.WriteLine("state:      stale state.json rewritten");
        }

        var merged = Merge(catalog, localRows);
        var written = WriteIfChanged(manifestPath, BuildManifestText(merged));
        Console.WriteLine($"manifest:   {merged.Count} rows ({entries.Count} remote + {localRows.Length} local) -> "
            + $"{Path.GetRelativePath(root, manifestPath)} ({(written ? "written" : "unchanged")})");
        Console.WriteLine("prepare:    OK (up to date)");
        return 0;
    }

    Console.WriteLine($"update detected: {DescribeState(state)} -> {Describe(catalog)}");
    if (checkOnly)
    {
        Console.Error.WriteLine("prepare check: the cache is behind the remote (drift is not an error)");
        return 1;
    }

    var mergedManifest = Merge(catalog, localRows);
    var manifestText = BuildManifestText(mergedManifest);
    var newState = new CacheState(indexSha256, catalog.SourceVersion, catalog.SourceRevision,
        catalog.SourceCommit);
    var outcome = await SyncAndPromoteAsync(transport, options, cacheRoot, catalogBytes, manifestText, newState,
        entries, cancellationToken).ConfigureAwait(false);
    var report = outcome.Report;
    Console.WriteLine($"sync:       added {report.Added}, updated {report.Updated}, unchanged {report.Unchanged}, "
        + $"skipped {report.Skipped}, written {report.TotalBytes:N0} bytes, host {report.UsedHost ?? "<none>"}, "
        + $"{report.Duration.TotalSeconds:F2} s");
    Console.WriteLine($"frames:     {outcome.FramesAdded} added, {outcome.FramesUpdated} updated, "
        + $"{outcome.FramesUnchanged} unchanged"
        + (outcome.Pruned > 0 ? $", {outcome.Pruned} orphan(s) removed" : string.Empty));
    Console.WriteLine($"manifest:   {mergedManifest.Count} rows ({entries.Count} remote + "
        + $"{localRows.Length} local) -> {Path.GetRelativePath(root, manifestPath)}");
    Console.WriteLine("prepare:    OK");
    return 0;
}

async Task<SyncOutcome> SyncAndPromoteAsync(IAssetSourceTransport transport, AssetSourceOptions options,
    string cacheRoot, byte[] catalogBytes, string manifestText, CacheState state,
    IReadOnlyList<AssetSourceEntry> entries, CancellationToken cancellationToken)
{
    var parent = Path.GetDirectoryName(cacheRoot)
        ?? throw new ToolFailure("Assets.Prepare.CachePathRejected",
            $"the cache path '{cacheRoot}' has no parent directory.", 3);
    Directory.CreateDirectory(parent);
    var stagingRoot = cacheRoot + ".staging-" + Guid.NewGuid().ToString("N");
    try
    {
        // Every payload and frame lands in a staging directory first; the live cache is replaced only after the whole
        // set has been verified and its metadata written, so a failed transfer never exposes a half-updated cache.
        // Seeding from the live cache lets the transport and the frame pass skip files whose digest already matches.
        SeedFromCache(cacheRoot, stagingRoot);
        var payloadRoot = Path.Combine(stagingRoot, "payload");
        var service = new AssetSyncService(new SeededCatalogTransport(transport, catalogBytes), options);
        var report = await service.SynchronizeAsync(payloadRoot, SelectedBundles(entries), cancellationToken)
            .ConfigureAwait(false);
        var frames = await SyncFramesAsync(transport, options, stagingRoot, entries, cancellationToken)
            .ConfigureAwait(false);
        var pruned = PruneTree(payloadRoot, entries, stripZstSuffix: false)
            + PruneTree(Path.Combine(stagingRoot, "frames"), entries, stripZstSuffix: true);
        Directory.CreateDirectory(stagingRoot);
        WriteBytes(Path.Combine(stagingRoot, "index.json"), catalogBytes);
        WriteText(Path.Combine(stagingRoot, "state.json"), BuildStateJson(state));
        WriteText(Path.Combine(stagingRoot, "manifest.tsv"), manifestText);
        PromoteCache(stagingRoot, cacheRoot);
        return new SyncOutcome(report, frames.Added, frames.Updated, frames.Unchanged, pruned);
    }
    catch
    {
        TryDeleteDirectory(stagingRoot);
        throw;
    }
}

async Task<FrameSyncCounts> SyncFramesAsync(IAssetSourceTransport transport, AssetSourceOptions options,
    string stagingRoot, IReadOnlyList<AssetSourceEntry> entries, CancellationToken cancellationToken)
{
    var framesRoot = Path.Combine(stagingRoot, "frames");
    var added = 0;
    var updated = 0;
    var unchanged = 0;
    foreach (var entry in entries)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetPath = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
        var existed = File.Exists(targetPath);
        if (existed && string.Equals(HashFile(targetPath), entry.FrameSha256, StringComparison.Ordinal))
        {
            unchanged++;
            continue;
        }

        var frame = await transport.GetFrameAsync(options, entry, cancellationToken).ConfigureAwait(false);
        if (frame is null || frame.Length == 0)
        {
            throw new ToolFailure(AssetErrorCodes.FrameMissing,
                $"the transport returned an empty frame for '{entry.Bundle}/{entry.Path}'.", 3);
        }

        if (frame.LongLength > options.MaxFrameBytes)
        {
            throw new ToolFailure(AssetErrorCodes.DownloadFailed,
                $"the frame '{entry.FramePath}' is {frame.LongLength} bytes, which exceeds the configured bound of "
                + $"{options.MaxFrameBytes} bytes.", 3);
        }

        var digest = Sha256Hex(frame);
        if (!string.Equals(digest, entry.FrameSha256, StringComparison.Ordinal))
        {
            throw new ToolFailure(AssetErrorCodes.DigestMismatch,
                $"the frame '{entry.FramePath}' hashes to {digest} instead of {entry.FrameSha256}.", 3);
        }

        WriteBytes(targetPath, frame);
        if (existed)
        {
            updated++;
        }
        else
        {
            added++;
        }
    }

    return new FrameSyncCounts(added, updated, unchanged);
}

static void SeedFromCache(string cacheRoot, string stagingRoot)
{
    foreach (var name in new[] { "payload", "frames" })
    {
        var source = Path.Combine(cacheRoot, name);
        if (!Directory.Exists(source))
        {
            continue;
        }

        var destination = Path.Combine(stagingRoot, name);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }
}

static int PruneTree(string root, IReadOnlyList<AssetSourceEntry> entries, bool stripZstSuffix)
{
    if (!Directory.Exists(root))
    {
        return 0;
    }

    var expected = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in entries)
    {
        expected.Add(entry.Bundle + '\0' + entry.Path);
    }

    var removed = 0;
    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToArray())
    {
        var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
        var segments = relative.Split('/');
        string? key = null;
        if (segments.Length >= 2)
        {
            var name = segments[^1];
            if (!stripZstSuffix || name.EndsWith(".zst", StringComparison.Ordinal))
            {
                var bundle = string.Join('/', segments[..^1]);
                var path = stripZstSuffix ? name[..^4] : name;
                key = bundle + '\0' + path;
            }
        }

        if (key is null || !expected.Contains(key))
        {
            File.Delete(file);
            removed++;
        }
    }

    return removed;
}

static void PromoteCache(string stagingRoot, string cacheRoot)
{
    var backupRoot = cacheRoot + ".old-" + Guid.NewGuid().ToString("N");
    var backedUp = false;
    try
    {
        if (Directory.Exists(cacheRoot))
        {
            Directory.Move(cacheRoot, backupRoot);
            backedUp = true;
        }

        Directory.Move(stagingRoot, cacheRoot);
    }
    catch
    {
        if (backedUp && !Directory.Exists(cacheRoot) && Directory.Exists(backupRoot))
        {
            try
            {
                Directory.Move(backupRoot, cacheRoot);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        throw;
    }

    if (backedUp)
    {
        TryDeleteDirectory(backupRoot);
    }
}

static void RecoverCache(string cacheRoot)
{
    var parent = Path.GetDirectoryName(cacheRoot);
    if (parent is null || !Directory.Exists(parent))
    {
        return;
    }

    var name = Path.GetFileName(cacheRoot);
    foreach (var staging in Directory.EnumerateDirectories(parent, name + ".staging-*"))
    {
        TryDeleteDirectory(staging);
    }

    if (Directory.Exists(cacheRoot))
    {
        foreach (var backup in Directory.EnumerateDirectories(parent, name + ".old-*"))
        {
            TryDeleteDirectory(backup);
        }

        return;
    }

    var backups = Directory.EnumerateDirectories(parent, name + ".old-*").ToArray();
    if (backups.Length == 1)
    {
        try
        {
            Directory.Move(backups[0], cacheRoot);
            Console.WriteLine("cache:      restored the previous cache after an interrupted update");
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

static void TryDeleteDirectory(string path)
{
    try
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
    catch (IOException)
    {
    }
    catch (UnauthorizedAccessException)
    {
    }
}

SourceLock ReadLock(string path)
{
    if (!File.Exists(path))
    {
        throw new ToolFailure("Assets.Prepare.LockMissing", $"the lock file '{path}' is missing.", 3);
    }

    JsonDocument document;
    try
    {
        document = JsonDocument.Parse(File.ReadAllBytes(path));
    }
    catch (JsonException error)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' is not valid JSON: {error.Message}", 3);
    }

    using (document)
    {
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' must contain a JSON object.", 3);
        }

        foreach (var legacy in new[] { "sourceVersion", "sourceRevision", "sourceCommit" })
        {
            if (root.TryGetProperty(legacy, out _))
            {
                throw new ToolFailure("Assets.Prepare.LockInvalid",
                    $"'{path}' still declares '{legacy}'; version locking was removed and the tools follow the ref "
                    + "instead.", 3);
            }
        }

        var repository = RequiredString(root, "repository", path);
        var indexPath = RequiredString(root, "indexPath", path);
        var reference = OptionalString(root, "ref", path);
        var mirrors = RequiredStringArray(root, "mirrors", path);
        var (owner, repositoryName) = ParseRepository(repository, path);
        foreach (var mirror in mirrors)
        {
            if (!Uri.TryCreate(mirror, UriKind.Absolute, out var mirrorUri)
                || !string.Equals(mirrorUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ToolFailure("Assets.Prepare.LockInvalid",
                    $"'{path}': mirror '{mirror}' must be an absolute https URL.", 3);
            }
        }

        return new SourceLock(repository, owner, repositoryName, reference, indexPath, mirrors);
    }
}

static AssetSourceOptions CreateOptions(SourceLock sourceLock, string reference)
{
    var options = new AssetSourceOptions
    {
        Owner = sourceLock.Owner,
        Repository = sourceLock.RepositoryName,
        Ref = reference,
        IndexPath = sourceLock.IndexPath,
        ExpectedSourceVersion = null,
        ExpectedSourceRevision = null,
        EnableMirrors = true,
        RequestTimeout = TimeSpan.FromSeconds(30),
    };
    try
    {
        options.Validate();
    }
    catch (ArgumentException error)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"the lock file yields unusable asset source options: {error.Message}", 3);
    }

    return options;
}

static string NormalizeRefForDirectory(string reference)
{
    var text = new StringBuilder(reference.Length);
    foreach (var character in reference)
    {
        text.Append(char.IsControl(character) || character is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?'
            or '*'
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

static CacheState? ReadState(string path)
{
    if (!File.Exists(path))
    {
        return null;
    }

    try
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var indexSha256 = Text(root, "indexSha256");
        var sourceVersion = Text(root, "sourceVersion");
        var sourceCommit = Text(root, "sourceCommit");
        var sourceRevision = Number(root, "sourceRevision");
        if (indexSha256 is null || !IsSha256Hex(indexSha256) || sourceVersion is null || sourceRevision is null
            || sourceCommit is null)
        {
            return null;
        }

        return new CacheState(indexSha256, sourceVersion, (int)sourceRevision.Value, sourceCommit);
    }
    catch (JsonException)
    {
        return null;
    }
    catch (IOException)
    {
        return null;
    }
}

static string BuildStateJson(CacheState state)
{
    var text = new StringBuilder();
    text.Append("{\n");
    text.Append("  \"indexSha256\": ").Append(Quote(state.IndexSha256)).Append(",\n");
    text.Append("  \"sourceVersion\": ").Append(Quote(state.SourceVersion)).Append(",\n");
    text.Append("  \"sourceRevision\": ").Append(state.SourceRevision.ToString(CultureInfo.InvariantCulture))
        .Append(",\n");
    text.Append("  \"sourceCommit\": ").Append(Quote(state.SourceCommit)).Append('\n');
    text.Append("}\n");
    return text.ToString();
}

static string Describe(AssetSourceCatalog catalog) =>
    $"{catalog.SourceVersion}#{catalog.SourceRevision} ({CommitText(catalog.SourceCommit)})";

static string DescribeState(CacheState? state) => state is null
    ? "none"
    : $"{state.SourceVersion}#{state.SourceRevision} ({CommitText(state.SourceCommit)})";

static string CommitText(string commit) => commit.Length == 0 ? "-" : commit;

static bool PayloadsMatch(IReadOnlyList<AssetSourceEntry> entries, string cacheRoot)
{
    var payloadRoot = Path.Combine(cacheRoot, "payload");
    foreach (var entry in entries)
    {
        var path = CombineUnder(payloadRoot, entry.Bundle, entry.Path);
        if (!File.Exists(path) || new FileInfo(path).Length != entry.UncompressedLength
            || !string.Equals(HashFile(path), entry.Sha256, StringComparison.Ordinal))
        {
            return false;
        }
    }

    return true;
}

static bool FramesMatch(IReadOnlyList<AssetSourceEntry> entries, string cacheRoot)
{
    var framesRoot = Path.Combine(cacheRoot, "frames");
    foreach (var entry in entries)
    {
        var path = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
        if (!File.Exists(path) || !string.Equals(HashFile(path), entry.FrameSha256, StringComparison.Ordinal))
        {
            return false;
        }
    }

    return true;
}

static (long PayloadBytes, long FrameBytes, TimeSpan Elapsed) VerifyCacheContent(
    IReadOnlyList<AssetSourceEntry> entries, string cacheRoot)
{
    var started = Stopwatch.GetTimestamp();
    var payloadRoot = Path.Combine(cacheRoot, "payload");
    var framesRoot = Path.Combine(cacheRoot, "frames");
    var missing = new List<string>();
    var lengthMismatches = new List<string>();
    var digestMismatches = new List<string>();
    var payloadBytes = 0L;
    var frameBytes = 0L;
    foreach (var entry in entries)
    {
        var payloadPath = CombineUnder(payloadRoot, entry.Bundle, entry.Path);
        if (!File.Exists(payloadPath))
        {
            missing.Add($"{entry.Bundle}/{entry.Path} (payload)");
        }
        else if (new FileInfo(payloadPath).Length != entry.UncompressedLength)
        {
            lengthMismatches.Add($"{entry.Bundle}/{entry.Path} (payload)");
        }
        else if (!string.Equals(HashFile(payloadPath), entry.Sha256, StringComparison.Ordinal))
        {
            digestMismatches.Add($"{entry.Bundle}/{entry.Path} (payload)");
        }
        else
        {
            payloadBytes += entry.UncompressedLength;
        }

        var framePath = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
        if (!File.Exists(framePath))
        {
            missing.Add($"{entry.Bundle}/{entry.Path} (frame)");
        }
        else if (!string.Equals(HashFile(framePath), entry.FrameSha256, StringComparison.Ordinal))
        {
            digestMismatches.Add($"{entry.Bundle}/{entry.Path} (frame)");
        }
        else
        {
            frameBytes += new FileInfo(framePath).Length;
        }
    }

    if (missing.Count > 0)
    {
        throw new ToolFailure(AssetErrorCodes.FrameMissing,
            $"{missing.Count} cached file(s) are missing below '{cacheRoot}': {Sample(missing)}; run once "
            + "without --offline to populate the cache.", 3);
    }

    if (lengthMismatches.Count > 0)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"{lengthMismatches.Count} cached payload(s) have the wrong length: {Sample(lengthMismatches)}; delete "
            + "the cache and run once without --offline.", 3);
    }

    if (digestMismatches.Count > 0)
    {
        throw new ToolFailure(AssetErrorCodes.DigestMismatch,
            $"{digestMismatches.Count} cached file(s) have the wrong sha256: {Sample(digestMismatches)}; delete "
            + "the cache and run once without --offline.", 3);
    }

    return (payloadBytes, frameBytes, Stopwatch.GetElapsedTime(started));
}

static void CollectSourceDifferences(string cacheRoot, IReadOnlyList<AssetSourceEntry> entries, string indexSha256,
    string manifestText, List<string> differences)
{
    var framesRoot = Path.Combine(cacheRoot, "frames");
    var expected = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in entries)
    {
        expected.Add(entry.Bundle + '\0' + entry.Path);
        var targetPath = CombineUnder(framesRoot, entry.Bundle, entry.Path + ".zst");
        if (!File.Exists(targetPath))
        {
            differences.Add($"missing frame '{entry.FramePath}'");
            continue;
        }

        var digest = HashFile(targetPath);
        if (!string.Equals(digest, entry.FrameSha256, StringComparison.Ordinal))
        {
            differences.Add($"frame '{entry.FramePath}' hashes to {digest} instead of {entry.FrameSha256}");
        }
    }

    if (Directory.Exists(framesRoot))
    {
        foreach (var file in Directory.EnumerateFiles(framesRoot, "*.zst", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(framesRoot, file).Replace('\\', '/');
            var segments = relative.Split('/');
            if (segments.Length < 2 || !expected.Contains(
                    string.Join('/', segments[..^1]) + '\0' + segments[^1][..^4]))
            {
                differences.Add($"unexpected frame 'frames/{relative}' (not in the source index)");
            }
        }
    }

    var manifestPath = Path.Combine(cacheRoot, "manifest.tsv");
    if (!File.Exists(manifestPath))
    {
        differences.Add("manifest.tsv is missing from the cache");
    }
    else
    {
        var actualText = ReadText(manifestPath);
        if (!string.Equals(actualText, manifestText, StringComparison.Ordinal))
        {
            var actual = ParseManifest(actualText.Split('\n'), "cache manifest.tsv");
            var expectedRows = ParseManifest(manifestText.Split('\n'), "source manifest");
            differences.AddRange(CompareManifestRows(actual, expectedRows));
        }
    }

    var snapshotPath = Path.Combine(cacheRoot, "index.json");
    if (!File.Exists(snapshotPath))
    {
        differences.Add("index.json snapshot is missing from the cache");
    }
    else if (!string.Equals(Sha256Hex(File.ReadAllBytes(snapshotPath)), indexSha256, StringComparison.Ordinal))
    {
        differences.Add("the cached index.json snapshot differs from the source index.json");
    }
}

static List<string> CompareManifestRows(IReadOnlyList<ManifestRow> actual, IReadOnlyList<ManifestRow> expected)
{
    var actualByKey = new Dictionary<string, ManifestRow>(StringComparer.Ordinal);
    foreach (var row in actual)
    {
        actualByKey[row.Bundle + '\0' + row.Path] = row;
    }

    var expectedByKey = new Dictionary<string, ManifestRow>(StringComparer.Ordinal);
    foreach (var row in expected)
    {
        expectedByKey[row.Bundle + '\0' + row.Path] = row;
    }

    var differences = new List<string>();
    foreach (var (key, row) in expectedByKey)
    {
        if (!actualByKey.TryGetValue(key, out var existing))
        {
            differences.Add($"manifest row '{row.Bundle}/{row.Path}' is missing");
            continue;
        }

        if (existing.Length != row.Length)
        {
            differences.Add($"manifest row '{row.Bundle}/{row.Path}': length is {existing.Length} instead of "
                + $"{row.Length}");
        }

        if (!string.Equals(existing.Sha256, row.Sha256, StringComparison.Ordinal))
        {
            differences.Add($"manifest row '{row.Bundle}/{row.Path}': sha256 is '{existing.Sha256}' instead of "
                + $"'{row.Sha256}'");
        }

        if (!string.Equals(existing.Origin, row.Origin, StringComparison.Ordinal))
        {
            differences.Add($"manifest row '{row.Bundle}/{row.Path}': origin is '{existing.Origin}' instead of "
                + $"'{row.Origin}'");
        }
    }

    foreach (var (key, row) in actualByKey)
    {
        if (!expectedByKey.ContainsKey(key))
        {
            differences.Add($"manifest row '{row.Bundle}/{row.Path}' is unexpected");
        }
    }

    return differences;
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

static List<ManifestRow> Merge(AssetSourceCatalog catalog, ManifestRow[] localRows)
{
    var entries = SelectedEntries(catalog);
    foreach (var entry in entries)
    {
        if (IsLocalBundle(entry.Bundle))
        {
            throw new ToolFailure("Assets.Prepare.UnsupportedBundle",
                $"the remote catalog ships bundle '{entry.Bundle}', which is merged from the local manifest; remove "
                + "it from the remote index.", 3);
        }
    }

    var merged = new List<ManifestRow>(entries.Count + localRows.Length);
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in entries)
    {
        var key = entry.Bundle + '\0' + entry.Path;
        if (!seen.Add(key))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the remote catalog declares '{entry.Bundle}/{entry.Path}' more than once.", 3);
        }

        merged.Add(new ManifestRow(entry.Bundle, entry.Path, entry.UncompressedLength, entry.Sha256, entry.Origin));
    }

    foreach (var row in localRows)
    {
        var key = row.Bundle + '\0' + row.Path;
        if (!seen.Add(key))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the remote catalog and the local manifest both declare '{row.Bundle}/{row.Path}'.", 3);
        }

        merged.Add(row);
    }

    return merged;
}

static bool IsLocalBundle(string bundle) => bundle is "fonts" or "firmware/magic";

static bool IsRemoteBundle(string bundle) => bundle is "ohos/device" or "delivery" or "scrcpy";

static List<AssetSourceEntry> SelectedEntries(AssetSourceCatalog catalog) =>
    [.. catalog.Entries.Where(static entry => IsRemoteBundle(entry.Bundle))];

static string[] SelectedBundles(IReadOnlyList<AssetSourceEntry> entries) =>
    [.. entries.Select(static entry => entry.Bundle).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

static string BuildManifestText(IReadOnlyList<ManifestRow> rows)
{
    var text = new StringBuilder(rows.Count * 160 + 256);
    text.Append("# Generated by tools/prepare-embedded-assets.cs from the locked remote source; do not edit by hand.\n");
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

static List<ManifestRow> ReadManifest(string path) => ParseManifest(File.ReadLines(path, Encoding.UTF8), path);

static List<ManifestRow> ParseManifest(IEnumerable<string> lines, string origin)
{
    var rows = new List<ManifestRow>();
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var lineNumber = 0;
    foreach (var rawLine in lines)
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
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: expected 6 tab-separated columns, found {columns.Length}.", 3);
        }

        var bundle = columns[0];
        var fileName = columns[1];
        if (!IsUsableBundleKey(bundle))
        {
            throw new ToolFailure("Assets.Prepare.PathRejected",
                $"{origin}:{lineNumber}: the bundle '{bundle}' is not a usable asset bundle key.", 3);
        }

        if (!IsUsableFileName(fileName))
        {
            throw new ToolFailure("Assets.Prepare.PathRejected",
                $"{origin}:{lineNumber}: the path '{fileName}' is not a usable asset file name.", 3);
        }

        if (!long.TryParse(columns[2], NumberStyles.None, CultureInfo.InvariantCulture, out var length)
            || length <= 0 || length > MaximumEntryBytes)
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the length '{columns[2]}' must be positive and at most {MaximumEntryBytes}.", 3);
        }

        if (!IsSha256Hex(columns[3]))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the SHA-256 must be 64 lowercase hexadecimal characters.", 3);
        }

        if (!string.Equals(columns[4], "zstd", StringComparison.Ordinal))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the encoding must be 'zstd'.", 3);
        }

        if (columns[5] is not ("source" or "generated"))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the origin must be 'source' or 'generated'.", 3);
        }

        if (!seen.Add(bundle + '\0' + fileName))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"{origin}:{lineNumber}: '{bundle}/{fileName}' is declared more than once.", 3);
        }

        rows.Add(new ManifestRow(bundle, fileName, length, columns[3], columns[5]));
    }

    if (rows.Count > MaximumEntries)
    {
        throw new ToolFailure("Assets.Prepare.ManifestInvalid",
            $"{origin}: the manifest declares {rows.Count} entries, while the maximum is {MaximumEntries}.", 3);
    }

    return rows;
}

static AssetSourceCatalog ParseCatalog(byte[] bytes)
{
    try
    {
        return AssetSourceCatalog.Parse(bytes);
    }
    catch (InvalidDataException error)
    {
        var code = error.Data[ErrorCodeDataKey] as string ?? AssetErrorCodes.CatalogInvalid;
        throw new ToolFailure(code, error.Message, 3);
    }
}

static string RequiredString(JsonElement element, string name, string path)
{
    if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' must declare the string '{name}'.", 3);
    }

    var value = property.GetString() ?? string.Empty;
    if (value.Length == 0)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' declares an empty '{name}'.", 3);
    }

    return value;
}

static string? OptionalString(JsonElement element, string name, string path)
{
    if (!element.TryGetProperty(name, out var property))
    {
        return null;
    }

    if (property.ValueKind != JsonValueKind.String)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' must declare the string '{name}'.", 3);
    }

    var value = property.GetString();
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' declares an empty '{name}'.", 3);
    }

    return value;
}

static string[] RequiredStringArray(JsonElement element, string name, string path)
{
    if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Array)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}' must declare the array '{name}'.", 3);
    }

    var values = new List<string>();
    foreach (var item in property.EnumerateArray())
    {
        if (item.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(item.GetString()))
        {
            throw new ToolFailure("Assets.Prepare.LockInvalid",
                $"'{path}': every '{name}' element must be a non-empty string.", 3);
        }

        values.Add(item.GetString()!);
    }

    return [.. values];
}

static (string Owner, string RepositoryName) ParseRepository(string repository, string path)
{
    if (!Uri.TryCreate(repository, UriKind.Absolute, out var uri))
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"'{path}': repository '{repository}' is not an absolute URL.", 3);
    }

    if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid", $"'{path}': repository '{repository}' must use https.", 3);
    }

    if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"'{path}': repository '{repository}' must point at github.com.", 3);
    }

    if (uri.Query.Length > 0 || uri.Fragment.Length > 0)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"'{path}': repository '{repository}' must not carry a query or fragment.", 3);
    }

    var segments = uri.AbsolutePath.Trim('/').Split('/');
    if (segments.Length != 2 || segments[0].Length == 0)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"'{path}': repository '{repository}' must be https://github.com/<owner>/<repository>.", 3);
    }

    var name = segments[1];
    if (name.EndsWith(".git", StringComparison.Ordinal))
    {
        name = name[..^4];
    }

    if (name.Length == 0)
    {
        throw new ToolFailure("Assets.Prepare.LockInvalid",
            $"'{path}': repository '{repository}' names no repository.", 3);
    }

    return (segments[0], name);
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

static string Sample(IReadOnlyList<string> entries)
{
    var sample = string.Join(", ", entries.Take(5));
    return entries.Count > 5 ? sample + $", ... ({entries.Count} total)" : sample;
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
        throw new ToolFailure("Assets.Prepare.PathRejected",
            $"the asset path '{bundle}/{fileName}' resolves outside '{fullRoot}'.", 3);
    }

    return fullPath;
}

static string ResolveUnder(string root, string relativePath)
{
    var fullRoot = Path.GetFullPath(root);
    var path = fullRoot;
    foreach (var segment in relativePath.Split('/'))
    {
        path = Path.Combine(path, segment);
    }

    var fullPath = Path.GetFullPath(path);
    var prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
        ? fullRoot
        : fullRoot + Path.DirectorySeparatorChar;
    var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    if (!fullPath.StartsWith(prefix, comparison))
    {
        throw new ToolFailure("Assets.Prepare.PathRejected",
            $"the source path '{relativePath}' resolves outside '{fullRoot}'.", 3);
    }

    return fullPath;
}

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

static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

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

static bool WriteIfChanged(string path, string text)
{
    if (File.Exists(path) && string.Equals(ReadText(path), text, StringComparison.Ordinal))
    {
        return false;
    }

    WriteText(path, text);
    return true;
}

static bool WriteBytesIfChanged(string path, byte[] bytes)
{
    if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
    {
        return false;
    }

    WriteBytes(path, bytes);
    return true;
}

static void WriteBytes(string path, byte[] bytes)
{
    var directory = Path.GetDirectoryName(path);
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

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

static void WriteText(string path, string text)
{
    var directory = Path.GetDirectoryName(path);
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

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

    throw new ToolFailure("Assets.Prepare.RepositoryRootMissing",
        "run this script from inside the UotanStudio repository (UotanStudio.slnx not found).", 3);
}

static void PrintUsage(TextWriter output)
{
    output.WriteLine("Synchronizes the embedded asset frames from the ref named by tools/embedded-assets-source.json into");
    output.WriteLine("UotanStudio.Assets/obj/embedded-assets/<ref>/ and writes the merged manifest.tsv (remote entries plus");
    output.WriteLine("the local rows, i.e. fonts and firmware/magic). Only the ohos/device, delivery and optional");
    output.WriteLine("scrcpy bundles are imported from the remote catalog; fonts and firmware/magic stay local. The cache");
    output.WriteLine("holds index.json, state.json, manifest.tsv,");
    output.WriteLine("frames/<bundle>/<path>.zst and payload/<bundle>/<path>; the remote index.json SHA-256 is compared with");
    output.WriteLine("the cached state.json, so an unchanged remote skips every frame download.");
    output.WriteLine();
    output.WriteLine("Usage: dotnet run tools/prepare-embedded-assets.cs -- [options]");
    output.WriteLine();
    output.WriteLine("Options:");
    output.WriteLine("  --source <dir>  import frames and manifest.tsv from a local asset repository checkout (no network)");
    output.WriteLine("  --check         verify the cache against the remote or --source and exit 1 on drift; write nothing");
    output.WriteLine("  --offline       never touch the network; verify the cached payloads and frames, then rebuild the manifest");
    output.WriteLine("  --ref <ref>     override the branch, tag or commit from the lock file");
    output.WriteLine("  --help, -h      show this help");
    output.WriteLine();
    output.WriteLine("Exit codes: 0 success, 1 --check found drift, 2 usage, 3 validation or sync failure, 4 I/O, 130 cancelled.");
}

internal sealed record SourceLock(string Repository, string Owner, string RepositoryName, string? Ref,
    string IndexPath, IReadOnlyList<string> Mirrors);

internal sealed record ManifestRow(string Bundle, string Path, long Length, string Sha256, string Origin);

internal sealed record CacheState(string IndexSha256, string SourceVersion, int SourceRevision, string SourceCommit);

internal sealed record SyncOutcome(AssetSyncReport Report, int FramesAdded, int FramesUpdated, int FramesUnchanged,
    int Pruned);

internal sealed record FrameSyncCounts(int Added, int Updated, int Unchanged);

internal sealed class SeededCatalogTransport(IAssetSourceTransport inner, byte[] catalogBytes) : IAssetSourceTransport
{
    public string? UsedHost => inner.UsedHost;

    public Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(catalogBytes);
    }

    public Task<byte[]> GetFrameAsync(AssetSourceOptions options, AssetSourceEntry entry,
        CancellationToken cancellationToken) => inner.GetFrameAsync(options, entry, cancellationToken);
}

internal sealed class ToolFailure(string code, string message, int exitCode) : Exception(message)
{
    internal string Code { get; } = code;

    internal int ExitCode { get; } = exitCode;
}