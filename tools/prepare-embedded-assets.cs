#:property ManagePackageVersionsCentrally=false
#:project ../UotanStudio.Assets/UotanStudio.Assets.csproj

using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using UotanStudio.Assets;
using UotanStudio.Compress.Packs;

const int MaximumEntries = 4096;
const int MaximumBundleKeyLength = 128;
const int MaximumPathLength = 128;
const long MaximumEntryBytes = 256L * 1024 * 1024;
const int MaximumReportedDifferences = 40;
const string ErrorCodeDataKey = "UotanStudio.Assets.ErrorCode";
const string DefaultRef = "main";
const string MirroringBundle = "mirroring";
const string MirroringFrameName = "mirroring.zst";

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
    var packsPath = Path.Combine(cacheRoot, "packs.tsv");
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

    var localRows = ReadLocalFragments(root, out var localPacks);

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
            return RunSource(root, sourceDirectory, cacheRoot, snapshotPath, manifestPath, packsPath, checkOnly,
                localRows, localPacks);
        }

        if (offline)
        {
            return RunOffline(root, cacheRoot, snapshotPath, statePath, manifestPath, packsPath, checkOnly,
                localRows, localPacks);
        }

        return await RunOnlineAsync(options, root, cacheRoot, snapshotPath, statePath, manifestPath, packsPath,
            checkOnly, localRows, localPacks, cancellation.Token);
    }
    finally
    {
        Console.CancelKeyPress -= cancelHandler;
    }
}

int RunSource(string root, string sourceDirectory, string cacheRoot, string snapshotPath, string manifestPath,
    string packsPath, bool checkOnly, ManifestRow[] localRows, PackRow[] localPacks)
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
    var entries = MirroringFiles(SelectedEntries(catalog));
    var framesRoot = Path.Combine(cacheRoot, "frames");
    var mirroringPath = Path.Combine(framesRoot, MirroringFrameName);

    Console.WriteLine($"source dir: {fullSource}");
    Console.WriteLine($"index:      {Describe(catalog)}, sha256 {indexSha256[..12]}...");

    var payloads = ReadSourcePayloads(fullSource, entries);
    var pack = BuildMirroringFrame(payloads);
    var mirroringRow = new PackRow(MirroringBundle, pack.ZipLength, Sha256Hex(pack.Frame));
    var rows = MergeMirroring(entries, localRows);
    var packs = MergePacks(mirroringRow, localPacks);
    var manifestText = BuildManifestText(rows);
    var packsText = BuildPacksText(packs);

    if (checkOnly)
    {
        var differences = new List<string>();
        if (!File.Exists(mirroringPath))
        {
            differences.Add($"missing frame 'frames/{MirroringFrameName}'");
        }
        else if (!File.ReadAllBytes(mirroringPath).AsSpan().SequenceEqual(pack.Frame))
        {
            differences.Add($"frames/{MirroringFrameName} differs from the pack rebuilt from the source frames");
        }

        CompareTextFile(Path.Combine(cacheRoot, "manifest.tsv"), manifestText, differences);
        CompareTextFile(Path.Combine(cacheRoot, "packs.tsv"), packsText, differences);
        CompareIndexSnapshot(cacheRoot, indexSha256, differences);
        ReportDifferences(differences);
        if (differences.Count > 0)
        {
            Console.Error.WriteLine($"prepare check: {differences.Count} difference(s) against '{fullSource}'");
            return 1;
        }

        Console.WriteLine($"prepare check: {entries.Count} mirroring file(s) and {rows.Count} manifest rows match "
            + "the source");
        return 0;
    }

    Directory.CreateDirectory(framesRoot);
    var pruned = PruneCacheFrames(framesRoot);
    var frameWritten = WriteBytesIfChanged(mirroringPath, pack.Frame);
    var manifestWritten = WriteIfChanged(manifestPath, manifestText);
    var packsWritten = WriteIfChanged(packsPath, packsText);
    var indexWritten = WriteBytesIfChanged(snapshotPath, sourceIndexBytes);

    Console.WriteLine($"mirroring:  {entries.Count} file(s) repacked into frames/{MirroringFrameName} "
        + $"({pack.Frame.LongLength:N0} frame bytes, zipLength {pack.ZipLength:N0})"
        + (pruned > 0 ? $", {pruned} stale cache file(s) removed" : string.Empty));
    Console.WriteLine($"frames:     {Path.GetRelativePath(root, mirroringPath)} ({(frameWritten ? "written" : "unchanged")})");
    Console.WriteLine($"manifest:   {rows.Count} rows ({entries.Count} mirroring + {localRows.Length} local) -> "
        + $"{Path.GetRelativePath(root, manifestPath)} ({(manifestWritten ? "written" : "unchanged")})");
    Console.WriteLine($"packs:      {packs.Count} rows ({1} mirroring + {localPacks.Length} local) -> "
        + $"{Path.GetRelativePath(root, packsPath)} ({(packsWritten ? "written" : "unchanged")})");
    Console.WriteLine($"index.json: {(indexWritten ? "written" : "unchanged")}");
    Console.WriteLine("prepare:    OK (source import)");
    return 0;
}

int RunOffline(string root, string cacheRoot, string snapshotPath, string statePath, string manifestPath,
    string packsPath, bool checkOnly, ManifestRow[] localRows, PackRow[] localPacks)
{
    if (!File.Exists(snapshotPath))
    {
        throw new ToolFailure(AssetErrorCodes.CatalogUnavailable,
            $"no cached catalog at '{snapshotPath}'; run 'dotnet run tools/prepare-embedded-assets.cs' once without "
            + "--offline to populate the cache.", 3);
    }

    var catalog = ParseCatalog(File.ReadAllBytes(snapshotPath));
    var entries = MirroringFiles(SelectedEntries(catalog));
    var state = ReadState(statePath);
    var cached = ReadCachedMirroring(entries, cacheRoot);
    var rows = MergeMirroring(entries, localRows);
    var packs = MergePacks(cached.Row, localPacks);
    Console.WriteLine($"cached:     {Describe(catalog)}");
    Console.WriteLine($"state:      {DescribeState(state)}");
    Console.WriteLine($"sync:       offline, {entries.Count} mirroring file(s), {cached.PayloadBytes:N0} payload bytes + "
        + $"{cached.FrameBytes:N0} frame bytes verified, {cached.Elapsed.TotalSeconds:F2} s");

    if (checkOnly)
    {
        var differences = new List<string>();
        CompareTextFile(manifestPath, BuildManifestText(rows), differences);
        CompareTextFile(packsPath, BuildPacksText(packs), differences);
        CompareIndexSnapshot(cacheRoot, Sha256Hex(File.ReadAllBytes(snapshotPath)), differences);
        ReportDifferences(differences);
        if (differences.Count > 0)
        {
            Console.Error.WriteLine($"prepare check: {differences.Count} difference(s) in '{cacheRoot}'");
            return 1;
        }

        Console.WriteLine($"manifests:  {rows.Count} row(s) and {packs.Count} pack row(s) are current");
        Console.WriteLine("prepare:    OK (--check)");
        return 0;
    }

    var manifestWritten = WriteIfChanged(manifestPath, BuildManifestText(rows));
    var packsWritten = WriteIfChanged(packsPath, BuildPacksText(packs));
    Console.WriteLine($"manifest:   {rows.Count} rows ({entries.Count} mirroring + {localRows.Length} local) -> "
        + $"{Path.GetRelativePath(root, manifestPath)} ({(manifestWritten ? "written" : "unchanged")})");
    Console.WriteLine($"packs:      {packs.Count} rows ({1} mirroring + {localPacks.Length} local) -> "
        + $"{Path.GetRelativePath(root, packsPath)} ({(packsWritten ? "written" : "unchanged")})");
    Console.WriteLine("prepare:    OK");
    return 0;
}

async Task<int> RunOnlineAsync(AssetSourceOptions options, string root, string cacheRoot, string snapshotPath,
    string statePath, string manifestPath, string packsPath, bool checkOnly, ManifestRow[] localRows,
    PackRow[] localPacks, CancellationToken cancellationToken)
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
    var entries = MirroringFiles(SelectedEntries(catalog));
    var state = ReadState(statePath);
    // state.json records the index digest that produced the cache; the cached snapshot carries the same fact, so
    // accepting either lets a deleted or stale state.json be repaired without re-downloading every frame.
    var snapshotMatches = File.Exists(snapshotPath)
        && string.Equals(Sha256Hex(File.ReadAllBytes(snapshotPath)), indexSha256, StringComparison.Ordinal);
    var stateMatches = state is not null
        && string.Equals(state.IndexSha256, indexSha256, StringComparison.Ordinal);
    var upToDate = snapshotMatches && CacheIsConsistent(entries, cacheRoot, localRows, localPacks);

    Console.WriteLine($"remote:     {Describe(catalog)}, index sha256 {indexSha256[..12]}...");
    Console.WriteLine($"state:      {DescribeState(state)}");

    if (upToDate)
    {
        var rows = MergeMirroring(entries, localRows);
        var packs = MergePacks(ReadCachedMirroring(entries, cacheRoot).Row, localPacks);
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

        var manifestWritten = WriteIfChanged(manifestPath, BuildManifestText(rows));
        var packsWritten = WriteIfChanged(packsPath, BuildPacksText(packs));
        Console.WriteLine($"manifest:   {rows.Count} rows ({entries.Count} mirroring + {localRows.Length} local) -> "
            + $"{Path.GetRelativePath(root, manifestPath)} ({(manifestWritten ? "written" : "unchanged")})");
        Console.WriteLine($"packs:      {packs.Count} rows ({1} mirroring + {localPacks.Length} local) -> "
            + $"{Path.GetRelativePath(root, packsPath)} ({(packsWritten ? "written" : "unchanged")})");
        Console.WriteLine("prepare:    OK (up to date)");
        return 0;
    }

    Console.WriteLine($"update detected: {DescribeState(state)} -> {Describe(catalog)}");
    if (checkOnly)
    {
        Console.Error.WriteLine("prepare check: the cache is behind the remote (drift is not an error)");
        return 1;
    }

    var newState = new CacheState(indexSha256, catalog.SourceVersion, catalog.SourceRevision, catalog.SourceCommit);
    var outcome = await SyncAndPromoteAsync(transport, options, cacheRoot, catalogBytes, entries, newState,
        localRows, localPacks, cancellationToken).ConfigureAwait(false);
    var report = outcome.Report;
    Console.WriteLine($"sync:       added {report.Added}, updated {report.Updated}, unchanged {report.Unchanged}, "
        + $"skipped {report.Skipped}, written {report.TotalBytes:N0} bytes, host {report.UsedHost ?? "<none>"}, "
        + $"{report.Duration.TotalSeconds:F2} s");
    Console.WriteLine($"mirroring:  {entries.Count} file(s) repacked into frames/{MirroringFrameName} "
        + $"({outcome.FrameBytes:N0} frame bytes, zipLength {outcome.ZipLength:N0})");
    Console.WriteLine($"manifest:   {outcome.ManifestRows} rows ({entries.Count} mirroring + "
        + $"{localRows.Length} local) -> {Path.GetRelativePath(root, manifestPath)}");
    Console.WriteLine($"packs:      {outcome.PackRows} rows ({1} mirroring + {localPacks.Length} local) -> "
        + $"{Path.GetRelativePath(root, packsPath)}");
    Console.WriteLine("prepare:    OK");
    return 0;
}

async Task<SyncOutcome> SyncAndPromoteAsync(IAssetSourceTransport transport, AssetSourceOptions options,
    string cacheRoot, byte[] catalogBytes, IReadOnlyList<AssetSourceEntry> entries, CacheState state,
    ManifestRow[] localRows, PackRow[] localPacks, CancellationToken cancellationToken)
{
    var parent = Path.GetDirectoryName(cacheRoot)
        ?? throw new ToolFailure("Assets.Prepare.CachePathRejected",
            $"the cache path '{cacheRoot}' has no parent directory.", 3);
    Directory.CreateDirectory(parent);
    var stagingRoot = cacheRoot + ".staging-" + Guid.NewGuid().ToString("N");
    try
    {
        // 每个来源文件帧先下载并校验 frameSha256，再由 CompressionService 解出负载、校验长度与 sha256；
        // 只有全部条目都通过后才打包成镜像帧，整个缓存也只在打包与元数据写完之后替换。
        // Every source frame is downloaded and checked against frameSha256, then decoded by CompressionService and
        // checked against its length and sha256. Only when every entry passes is the mirroring pack built, and the
        // live cache is replaced only after the pack and its metadata are written.
        // 目录已经取回；AssetSyncService 负责逐帧校验 frameSha256、解码并校验负载长度与 sha256，把负载写进
        // 暂存目录。随后这些负载被打包成一个 mirroring 帧，缓存只在打包与两个清单写完之后才替换。
        // The catalog is already fetched; AssetSyncService verifies every frameSha256 and decodes each payload
        // against its length and sha256 into the staging directory. Those payloads are then packed into one
        // mirroring frame, and the live cache is replaced only after the pack and both manifests are written.
        var payloadRoot = Path.Combine(stagingRoot, "payload");
        var service = new AssetSyncService(new SeededCatalogTransport(transport, catalogBytes), options);
        var report = await service.SynchronizeAsync(payloadRoot, SelectedBundles(entries), cancellationToken)
            .ConfigureAwait(false);
        var payloads = new List<AssetPackFile>(entries.Count);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var payloadPath = Path.Combine(payloadRoot, entry.Bundle.Replace('/', Path.DirectorySeparatorChar),
                entry.Path);
            if (!File.Exists(payloadPath))
            {
                throw new ToolFailure(AssetErrorCodes.FrameMissing,
                    $"the synchronization did not materialize '{entry.Bundle}/{entry.Path}'.", 3);
            }

            payloads.Add(new AssetPackFile(entry.Path, File.ReadAllBytes(payloadPath)));
        }

        var pack = BuildMirroringFrame(payloads);
        var framesRoot = Path.Combine(stagingRoot, "frames");
        Directory.CreateDirectory(framesRoot);
        WriteBytes(Path.Combine(framesRoot, MirroringFrameName), pack.Frame);
        var rows = MergeMirroring(entries, localRows);
        var packs = MergePacks(new PackRow(MirroringBundle, pack.ZipLength, Sha256Hex(pack.Frame)), localPacks);
        WriteBytes(Path.Combine(stagingRoot, "index.json"), catalogBytes);
        WriteText(Path.Combine(stagingRoot, "state.json"), BuildStateJson(state));
        WriteText(Path.Combine(stagingRoot, "manifest.tsv"), BuildManifestText(rows));
        WriteText(Path.Combine(stagingRoot, "packs.tsv"), BuildPacksText(packs));
        TryDeleteDirectory(payloadRoot);
        PromoteCache(stagingRoot, cacheRoot);
        return new SyncOutcome(report, pack.Frame.LongLength, pack.ZipLength, rows.Count, packs.Count);
    }
    catch
    {
        TryDeleteDirectory(stagingRoot);
        throw;
    }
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

static int PruneCacheFrames(string framesRoot)
{
    // 缓存只保留一个逐包帧；旧的逐文件帧与临时文件都删掉。
    // The cache keeps one frame per bundle; every legacy per-file frame and leftover temporary file is removed.
    var removed = 0;
    foreach (var file in Directory.EnumerateFiles(framesRoot, "*", SearchOption.AllDirectories).ToArray())
    {
        if (string.Equals(Path.GetFileName(file), MirroringFrameName, StringComparison.Ordinal))
        {
            continue;
        }

        File.Delete(file);
        removed++;
    }

    foreach (var directory in Directory.EnumerateDirectories(framesRoot, "*", SearchOption.AllDirectories)
                 .OrderByDescending(static path => path.Length).ToArray())
    {
        if (!Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    return removed;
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

static string FramePathOf(string cacheRoot) => Path.Combine(cacheRoot, "frames", MirroringFrameName);

IReadOnlyList<AssetPackFile> ReadSourcePayloads(string fullSource, IReadOnlyList<AssetSourceEntry> entries)
{
    var files = new List<AssetPackFile>(entries.Count);
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in entries)
    {
        var sourceFramePath = ResolveUnder(fullSource, entry.FramePath);
        if (!File.Exists(sourceFramePath))
        {
            throw new ToolFailure(AssetErrorCodes.FrameMissing,
                $"the source frame '{sourceFramePath}' of '{entry.Bundle}/{entry.Path}' is missing.", 3);
        }

        var frame = File.ReadAllBytes(sourceFramePath);
        if (frame.LongLength > AssetPack.MaximumFrameBytes)
        {
            throw new ToolFailure(AssetErrorCodes.LengthMismatch,
                $"the source frame '{entry.FramePath}' is {frame.LongLength} bytes, above the bound of "
                + $"{AssetPack.MaximumFrameBytes}.", 3);
        }

        var digest = Sha256Hex(frame);
        if (!string.Equals(digest, entry.FrameSha256, StringComparison.Ordinal))
        {
            throw new ToolFailure(AssetErrorCodes.DigestMismatch,
                $"the source frame '{entry.FramePath}' hashes to {digest} instead of {entry.FrameSha256}.", 3);
        }

        var payload = DecodeFrame(frame, entry.FramePath);
        ValidatePayload(entry, payload);
        if (!seen.Add(entry.Path))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the mirroring pack would carry '{entry.Path}' more than once.", 3);
        }

        files.Add(new AssetPackFile(entry.Path, payload));
    }

    return files;
}

static void ValidatePayload(AssetSourceEntry entry, byte[] payload)
{
    if (payload.LongLength != entry.UncompressedLength)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the frame '{entry.FramePath}' decoded to {payload.LongLength} bytes while the catalog declares "
            + $"{entry.UncompressedLength}.", 3);
    }

    var digest = Sha256Hex(payload);
    if (!string.Equals(digest, entry.Sha256, StringComparison.Ordinal))
    {
        throw new ToolFailure(AssetErrorCodes.DigestMismatch,
            $"the decoded asset '{entry.Bundle}/{entry.Path}' hashes to {digest} instead of {entry.Sha256}.", 3);
    }
}

static byte[] DecodeFrame(byte[] frame, string name)
{
    byte[] payload;
    try
    {
        if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var declared)
            || declared is <= 0 or > int.MaxValue)
        {
            throw new ToolFailure(AssetErrorCodes.LengthMismatch,
                $"the frame '{name}' does not declare a decodable zstd content size.", 3);
        }

        payload = GC.AllocateUninitializedArray<byte>(checked((int)declared));
        if (!ZstandardDecoder.TryDecompress(frame, payload, out var written) || written != payload.Length)
        {
            throw new ToolFailure(AssetErrorCodes.LengthMismatch,
                $"the frame '{name}' is not a zstd frame that decodes to {declared} bytes.", 3);
        }
    }
    catch (InvalidDataException error)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the frame '{name}' is not a usable zstd frame: {error.Message}", 3);
    }

    return payload;
}

static (byte[] Frame, int ZipLength) BuildMirroringFrame(IReadOnlyList<AssetPackFile> files)
{
    if (files.Count == 0)
    {
        throw new ToolFailure(AssetErrorCodes.CatalogInvalid,
            $"no file would enter the mirroring pack; the remote catalog is empty for "
            + $"{string.Join(", ", MirroringSources())}.", 3);
    }

    byte[] frame;
    try
    {
        frame = AssetPack.CreateFrame(files);
    }
    catch (Exception error) when (error is InvalidDataException or ArgumentException)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the mirroring pack could not be written: {error.Message}", 3);
    }

    if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var declared)
        || declared is <= 0 or > int.MaxValue)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            "the freshly packed mirroring frame does not declare a decodable zstd content size.", 3);
    }

    var zipLength = checked((int)declared);
    if (zipLength > AssetPack.MaximumFrameBytes)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the mirroring pack declares {zipLength} archive bytes, above {AssetPack.MaximumFrameBytes}.", 3);
    }

    VerifyPackRoundTrip(files, frame, zipLength);
    return (frame, zipLength);
}

static void VerifyPackRoundTrip(IReadOnlyList<AssetPackFile> files, byte[] frame, int zipLength)
{
    IReadOnlyList<AssetPackFile> opened;
    try
    {
        opened = AssetPack.OpenFrame(frame, zipLength);
    }
    catch (Exception error) when (error is InvalidDataException or ArgumentException)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the mirroring pack does not reopen: {error.Message}", 3);
    }

    if (opened.Count != files.Count)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the mirroring pack holds {opened.Count} entry/entries while {files.Count} were written.", 3);
    }

    var byName = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    foreach (var entry in opened)
    {
        byName[entry.Path] = entry.Payload;
    }

    foreach (var file in files)
    {
        if (!byName.TryGetValue(file.Path, out var payload) || !payload.AsSpan().SequenceEqual(file.Payload))
        {
            throw new ToolFailure(AssetErrorCodes.DigestMismatch,
                $"the mirroring pack entry '{file.Path}' does not decode to its source bytes.", 3);
        }
    }
}

static CachedPack ReadCachedMirroring(IReadOnlyList<AssetSourceEntry> entries, string cacheRoot)
{
    var started = Stopwatch.GetTimestamp();
    var framePath = FramePathOf(cacheRoot);
    if (!File.Exists(framePath))
    {
        throw new ToolFailure(AssetErrorCodes.FrameMissing,
            $"the cached frame '{framePath}' is missing; run once without --offline to populate the cache.", 3);
    }

    var frame = File.ReadAllBytes(framePath);
    var frameSha256 = Sha256Hex(frame);
    var zipLength = DeclaredLength(frame, framePath);
    IReadOnlyList<AssetPackFile> opened;
    try
    {
        opened = AssetPack.OpenFrame(frame, zipLength);
    }
    catch (Exception error) when (error is InvalidDataException or ArgumentException)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the cached frame '{framePath}' does not hold a readable asset pack: {error.Message}", 3);
    }

    var byName = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    foreach (var entry in opened)
    {
        if (!byName.TryAdd(entry.Path, entry.Payload))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the cached pack declares '{entry.Path}' more than once.", 3);
        }
    }

    var files = new List<AssetPackFile>(entries.Count);
    var missing = new List<string>();
    foreach (var entry in entries)
    {
        if (!byName.Remove(entry.Path, out var payload))
        {
            missing.Add(entry.Path);
            continue;
        }

        ValidatePayload(entry, payload);
        files.Add(new AssetPackFile(entry.Path, payload));
    }

    if (missing.Count > 0)
    {
        throw new ToolFailure(AssetErrorCodes.FrameMissing,
            $"{missing.Count} mirroring entry/entries are missing from the cached pack: {Sample(missing)}; run once "
            + "without --offline to repack it.", 3);
    }

    if (byName.Count > 0)
    {
        throw new ToolFailure(AssetErrorCodes.DigestMismatch,
            $"{byName.Count} cached pack entry/entries are not declared by the index: "
            + $"{Sample([.. byName.Keys])}; run once without --offline to repack it.", 3);
    }

    return new CachedPack(new PackRow(MirroringBundle, zipLength, frameSha256),
        files.Sum(static file => file.Payload.LongLength), frame.LongLength, Stopwatch.GetElapsedTime(started));
}

static int DeclaredLength(byte[] frame, string name)
{
    if (!ZstandardDecoder.TryGetMaxDecompressedLength(frame, out var declared) || declared is <= 0 or > int.MaxValue)
    {
        throw new ToolFailure(AssetErrorCodes.LengthMismatch,
            $"the frame '{name}' does not declare a decodable zstd content size.", 3);
    }

    return checked((int)declared);
}

static bool CacheIsConsistent(IReadOnlyList<AssetSourceEntry> entries, string cacheRoot, ManifestRow[] localRows,
    PackRow[] localPacks)
{
    CachedPack cached;
    try
    {
        cached = ReadCachedMirroring(entries, cacheRoot);
    }
    catch (ToolFailure failure)
    {
        Console.WriteLine($"cache:      stale ({failure.Message})");
        return false;
    }

    var manifestText = BuildManifestText(MergeMirroring(entries, localRows));
    var packsText = BuildPacksText(MergePacks(cached.Row, localPacks));
    var manifestPath = Path.Combine(cacheRoot, "manifest.tsv");
    var packsPath = Path.Combine(cacheRoot, "packs.tsv");
    if (!File.Exists(manifestPath) || !string.Equals(ReadText(manifestPath), manifestText, StringComparison.Ordinal))
    {
        Console.WriteLine("cache:      stale (manifest.tsv differs)");
        return false;
    }

    if (!File.Exists(packsPath) || !string.Equals(ReadText(packsPath), packsText, StringComparison.Ordinal))
    {
        Console.WriteLine("cache:      stale (packs.tsv differs)");
        return false;
    }

    return true;
}

static void CompareTextFile(string path, string expected, List<string> differences)
{
    if (!File.Exists(path))
    {
        differences.Add($"'{Path.GetFileName(path)}' is missing from the cache");
        return;
    }

    var actualText = ReadText(path);
    if (string.Equals(actualText, expected, StringComparison.Ordinal))
    {
        return;
    }

    if (string.Equals(Path.GetFileName(path), "packs.tsv", StringComparison.Ordinal))
    {
        differences.AddRange(CompareTextRows(actualText, expected, path, 3, "pack"));
        return;
    }

    var actual = ParseManifest(actualText.Split('\n'), "cache manifest.tsv");
    var expectedRows = ParseManifest(expected.Split('\n'), "expected manifest");
    differences.AddRange(CompareManifestRows(actual, expectedRows));
}

static List<string> CompareTextRows(string actualText, string expectedText, string path, int columns, string kind)
{
    var differences = new List<string>();
    var actual = ParseColumns(actualText.Split('\n'), path, columns);
    var expected = ParseColumns(expectedText.Split('\n'), "expected " + Path.GetFileName(path), columns);
    foreach (var (key, line) in expected)
    {
        if (!actual.TryGetValue(key, out var existing))
        {
            differences.Add($"{kind} row '{key}' is missing from {Path.GetFileName(path)}");
            continue;
        }

        if (!string.Equals(existing, line, StringComparison.Ordinal))
        {
            differences.Add($"row '{key}' is '{existing}' instead of '{line}' in {Path.GetFileName(path)}");
        }
    }

    foreach (var (key, _) in actual)
    {
        if (!expected.ContainsKey(key))
        {
            differences.Add($"row '{key}' is unexpected in {Path.GetFileName(path)}");
        }
    }

    return differences;
}

static Dictionary<string, string> ParseColumns(IEnumerable<string> lines, string origin, int columns)
{
    var rows = new Dictionary<string, string>(StringComparer.Ordinal);
    var lineNumber = 0;
    foreach (var rawLine in lines)
    {
        lineNumber++;
        var line = rawLine.EndsWith('\r') ? rawLine[..^1] : rawLine;
        if (line.Length == 0 || line.TrimStart().StartsWith('#'))
        {
            continue;
        }

        var values = line.Split('\t');
        if (values.Length != columns)
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: expected {columns} tab-separated columns, found {values.Length}.", 3);
        }

        if (!rows.TryAdd(values[0], line))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"{origin}:{lineNumber}: '{values[0]}' is declared more than once.", 3);
        }
    }

    return rows;
}

static void CompareIndexSnapshot(string cacheRoot, string indexSha256, List<string> differences)
{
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

static List<ManifestRow> MergeMirroring(IReadOnlyList<AssetSourceEntry> entries, ManifestRow[] localRows)
{
    var merged = new List<ManifestRow>(entries.Count + localRows.Length);
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in entries)
    {
        if (!seen.Add(entry.Bundle + '\0' + entry.Path))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the remote catalog declares '{entry.Bundle}/{entry.Path}' more than once.", 3);
        }

        merged.Add(new ManifestRow(MirroringBundle, entry.Path, entry.UncompressedLength, entry.Sha256,
            string.IsNullOrEmpty(entry.Origin) ? "source" : entry.Origin));
    }

    foreach (var row in localRows)
    {
        if (!seen.Add(row.Bundle + '\0' + row.Path))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the mirroring pack and the local manifest both declare '{row.Bundle}/{row.Path}'.", 3);
        }

        merged.Add(row);
    }

    return merged;
}

static List<PackRow> MergePacks(PackRow mirroring, IReadOnlyList<PackRow> localPacks)
{
    var merged = new List<PackRow>(localPacks.Count + 1) { mirroring };
    foreach (var pack in localPacks)
    {
        if (string.Equals(pack.Bundle, mirroring.Bundle, StringComparison.Ordinal))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the local packs fragment declares '{pack.Bundle}', which prepare builds from the source bundles.", 3);
        }

        merged.Add(pack);
    }

    return merged;
}

static bool IsLocalBundle(string bundle) => bundle is "fonts/misans" or "fonts/jetbrains-mono" or "firmware/magic";

static string[] MirroringSources() => ["ohos/device", "scrcpy"];

static bool IsMirroringSource(string bundle) => MirroringSources().Contains(bundle, StringComparer.Ordinal);

static List<AssetSourceEntry> SelectedEntries(AssetSourceCatalog catalog) =>
    [.. catalog.Entries.Where(static entry => IsMirroringSource(entry.Bundle))];

static IReadOnlyList<AssetSourceEntry> MirroringFiles(IReadOnlyList<AssetSourceEntry> selected)
{
    var files = new List<AssetSourceEntry>(selected.Count);
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var entry in selected)
    {
        if (!seen.Add(entry.Path))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"the remote catalog declares '{entry.Path}' in more than one mirroring source bundle.", 3);
        }

        files.Add(entry);
    }

    files.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
    return files;
}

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

static string BuildPacksText(IReadOnlyList<PackRow> packs)
{
    var text = new StringBuilder(packs.Count * 80 + 256);
    text.Append("# Generated by tools/prepare-embedded-assets.cs from the locked remote source; do not edit by hand.\n");
    text.Append("# <bundle>\t<zipLength>\t<frameSha256>\n");
    foreach (var pack in packs.OrderBy(static pack => pack.Bundle, StringComparer.Ordinal))
    {
        text.Append(pack.Bundle).Append('\t')
            .Append(pack.ZipLength.ToString(CultureInfo.InvariantCulture)).Append('\t')
            .Append(pack.FrameSha256).Append('\n');
    }

    return text.ToString();
}

ManifestRow[] ReadLocalFragments(string root, out PackRow[] localPacks)
{
    var assetsDirectory = Path.Combine(root, "UotanStudio.Assets", "Assets");
    var localManifestPath = Path.Combine(assetsDirectory, "manifest.tsv");
    var localPacksPath = Path.Combine(assetsDirectory, "packs.tsv");
    if (!File.Exists(localManifestPath))
    {
        throw new ToolFailure("Assets.Prepare.LocalManifestMissing", $"'{localManifestPath}' is missing.", 3);
    }

    if (!File.Exists(localPacksPath))
    {
        throw new ToolFailure("Assets.Prepare.LocalManifestMissing",
            $"'{localPacksPath}' is missing; run 'dotnet run tools/compress-embedded-assets.cs' to regenerate the "
            + "local fragments.", 3);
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
                + "limited to fonts/misans, fonts/jetbrains-mono and firmware/magic.", 3);
        }
    }

    localPacks = ReadPacks(localPacksPath).ToArray();
    var declaredBundles = new HashSet<string>(localRows.Select(static row => row.Bundle), StringComparer.Ordinal);
    var packBundles = new HashSet<string>(localPacks.Select(static pack => pack.Bundle), StringComparer.Ordinal);
    foreach (var pack in localPacks)
    {
        if (!IsLocalBundle(pack.Bundle))
        {
            throw new ToolFailure("Assets.Prepare.UnsupportedBundle",
                $"'{localPacksPath}' declares pack '{pack.Bundle}', which is not a local bundle.", 3);
        }

        if (!declaredBundles.Contains(pack.Bundle))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"'{localPacksPath}' declares pack '{pack.Bundle}', which has no row in '{localManifestPath}'.", 3);
        }
    }

    foreach (var bundle in declaredBundles)
    {
        if (!packBundles.Contains(bundle))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"'{localManifestPath}' declares bundle '{bundle}', which has no row in '{localPacksPath}'.", 3);
        }
    }

    return localRows;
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

static List<PackRow> ReadPacks(string path) => ParsePacks(File.ReadLines(path, Encoding.UTF8), path);

static List<PackRow> ParsePacks(IEnumerable<string> lines, string origin)
{
    var packs = new List<PackRow>();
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
        if (columns.Length != 3)
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: expected 3 tab-separated columns, found {columns.Length}.", 3);
        }

        if (!IsUsableBundleKey(columns[0]))
        {
            throw new ToolFailure("Assets.Prepare.PathRejected",
                $"{origin}:{lineNumber}: the bundle '{columns[0]}' is not a usable asset bundle key.", 3);
        }

        if (!int.TryParse(columns[1], NumberStyles.None, CultureInfo.InvariantCulture, out var zipLength)
            || zipLength <= 0 || zipLength > AssetPack.MaximumFrameBytes)
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the zipLength '{columns[1]}' must be positive and at most "
                + $"{AssetPack.MaximumFrameBytes}.", 3);
        }

        if (!IsSha256Hex(columns[2]))
        {
            throw new ToolFailure("Assets.Prepare.ManifestInvalid",
                $"{origin}:{lineNumber}: the frameSha256 must be 64 lowercase hexadecimal characters.", 3);
        }

        if (!seen.Add(columns[0]))
        {
            throw new ToolFailure("Assets.Prepare.DuplicateEntry",
                $"{origin}:{lineNumber}: the pack '{columns[0]}' is declared more than once.", 3);
        }

        packs.Add(new PackRow(columns[0], zipLength, columns[2]));
    }

    return packs;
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
        if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
        {
            return false;
        }
    }

    return true;
}

static string Sha256Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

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
    output.WriteLine("Repacks the remote asset bundles into the embedded per-bundle frames and merges both manifests.");
    output.WriteLine();
    output.WriteLine("The asset repository still publishes one frame per file under frames/<bundle>/<path>.zst. This tool");
    output.WriteLine("decodes the frames of the mirroring sources (ohos/device and the optional scrcpy bundle from the");
    output.WriteLine("remote index.json), verifies each decoded payload against the catalog, packs them into ONE mirroring");
    output.WriteLine("frame and writes it to UotanStudio.Assets/obj/embedded-assets/<ref>/frames/mirroring.zst. The delivery");
    output.WriteLine("bundle stays in the asset repository for runtime synchronization and is never embedded.");
    output.WriteLine();
    output.WriteLine("The cache holds index.json, state.json, frames/mirroring.zst, manifest.tsv and packs.tsv:");
    output.WriteLine("  manifest.tsv  the mirroring file rows plus every row of UotanStudio.Assets/Assets/manifest.tsv");
    output.WriteLine("  packs.tsv     the mirroring pack row plus every row of UotanStudio.Assets/Assets/packs.tsv");
    output.WriteLine();
    output.WriteLine("Usage: dotnet run tools/prepare-embedded-assets.cs -- [options]");
    output.WriteLine();
    output.WriteLine("Options:");
    output.WriteLine("  --source <dir>  repack from a local asset repository checkout (no network)");
    output.WriteLine("  --check         verify the cache against the remote or --source and exit 1 on drift; write nothing");
    output.WriteLine("  --offline       never touch the network; verify the cached frame and both manifests");
    output.WriteLine("  --ref <ref>     override the branch, tag or commit from the lock file");
    output.WriteLine("  --help, -h      show this help");
    output.WriteLine();
    output.WriteLine("Exit codes: 0 success, 1 --check found drift, 2 usage, 3 validation or sync failure, 4 I/O, 130 cancelled.");
}

internal sealed record SourceLock(string Repository, string Owner, string RepositoryName, string? Ref,
    string IndexPath, IReadOnlyList<string> Mirrors);

internal sealed record ManifestRow(string Bundle, string Path, long Length, string Sha256, string Origin);

internal sealed record PackRow(string Bundle, int ZipLength, string FrameSha256);

internal sealed record CacheState(string IndexSha256, string SourceVersion, int SourceRevision, string SourceCommit);

internal sealed record SyncOutcome(AssetSyncReport Report, long FrameBytes, int ZipLength, int ManifestRows, int PackRows);

internal sealed record CachedPack(PackRow Row, long PayloadBytes, long FrameBytes, TimeSpan Elapsed);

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