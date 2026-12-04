using System.Collections.Concurrent;
using System.Text;
using UotanStudio.Compress;
using UotanStudio.Compress.Codecs.Zstd;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Assets;

internal sealed class AssetStoreInstance
{
    private const int DirectoryHashLength = 16;

    private readonly IReadOnlyDictionary<string, AssetBundle> _bundles;
    private readonly IAssetPayloadSource _source;
    private readonly string _cacheRoot;
    private readonly ConcurrentDictionary<string, Lock> _gates = new(StringComparer.Ordinal);

    internal AssetStoreInstance(
        IReadOnlyDictionary<string, AssetBundle> bundles,
        IAssetPayloadSource source,
        string cacheRoot)
    {
        ArgumentNullException.ThrowIfNull(bundles);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRoot);
        _bundles = bundles;
        _source = source;
        _cacheRoot = cacheRoot;
    }

    internal AssetBundle Resolve(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _bundles.TryGetValue(key, out var bundle) ? bundle : AssetBundle.Empty(key);
    }

    internal byte[] Read(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var resourceName = ResourceName(entry);
        var frame = _source.Read(resourceName);
        byte[] payload;
        try
        {
            payload = ZstdBlockCodec.Decompress(frame, checked((int)entry.Length));
        }
        catch (CompressionException error)
        {
            throw new InvalidDataException(
                $"The asset frame '{resourceName}' is not a zstd frame that decodes to {entry.Length} bytes. "
                + $"资源帧 '{resourceName}' 不是可解出 {entry.Length} 字节的 zstd 帧。", error);
        }

        if (payload.Length != entry.Length)
        {
            throw new InvalidDataException(
                $"The asset frame '{resourceName}' decoded to {payload.Length} bytes while the manifest declares "
                + $"{entry.Length}. 资源帧 '{resourceName}' 解出 {payload.Length} 字节，与清单声明的 {entry.Length} 不符。");
        }

        var digest = Sha256.ComputeHexLower(payload);
        if (!string.Equals(digest, entry.Sha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"The asset '{resourceName}' hashes to {digest} instead of {entry.Sha256}. "
                + $"资源 '{resourceName}' 摘要为 {digest}，与清单记录的 {entry.Sha256} 不符。");
        }

        return payload;
    }

    internal string Materialize(AssetBundle bundle, CancellationToken cancellationToken, AssetOverlay? overlay = null)
    {
        EnsurePresent(bundle, overlay);
        var gate = _gates.GetOrAdd(bundle.Key, static _ => new Lock());
        lock (gate)
        {
            var directory = CacheDirectory(bundle, overlay);
            Directory.CreateDirectory(directory);
            foreach (var item in ResolveEntries(bundle, overlay))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var targetPath = Path.Combine(directory, item.Path);
                var target = new FileInfo(targetPath);
                if (target.Exists && target.Length == item.Length
                    && (item.Overlay is null || MatchesDigest(targetPath, item.Sha256)))
                {
                    continue;
                }

                WriteResolvedEntry(item, targetPath, overlay);
            }

            return directory;
        }
    }

    internal IReadOnlyList<string> Extract(AssetBundle bundle, string destinationDirectory,
        CancellationToken cancellationToken, AssetOverlay? overlay = null)
    {
        EnsurePresent(bundle, overlay);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);
        if (!Directory.Exists(destinationDirectory))
        {
            throw new DirectoryNotFoundException(
                $"The asset destination '{destinationDirectory}' does not exist. 资源目标目录 '{destinationDirectory}' 不存在。");
        }

        var items = ResolveEntries(bundle, overlay);
        var names = new List<string>(items.Count);
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteResolvedEntry(item, Path.Combine(destinationDirectory, item.Path), overlay);
            names.Add(item.Path);
        }

        return names;
    }

    private static List<ResolvedAsset> ResolveEntries(AssetBundle bundle, AssetOverlay? overlay)
    {
        var resolved = new List<ResolvedAsset>(bundle.Entries.Count);
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in bundle.Entries)
        {
            resolved.Add(overlay is not null && overlay.TryGetEntry(entry.Bundle, entry.Path, out var overlayEntry)
                ? new ResolvedAsset(null, overlayEntry)
                : new ResolvedAsset(entry, null));
            covered.Add(entry.Path);
        }

        if (overlay is not null)
        {
            foreach (var overlayEntry in overlay.EntriesFor(bundle.Key))
            {
                if (covered.Add(overlayEntry.Path))
                {
                    resolved.Add(new ResolvedAsset(null, overlayEntry));
                }
            }
        }

        return resolved;
    }

    private static void EnsurePresent(AssetBundle bundle, AssetOverlay? overlay)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        if (!bundle.IsPresent && (overlay is null || overlay.EntriesFor(bundle.Key).Count == 0))
        {
            throw new InvalidOperationException(
                $"The asset bundle '{bundle.Key}' is not shipped in this build. 本次构建未随包资源 '{bundle.Key}'。");
        }
    }

    private static string ResourceName(AssetEntry entry) => $"assets/{entry.Bundle}/{entry.Path}.zst";

    private string CacheDirectory(AssetBundle bundle, AssetOverlay? overlay)
    {
        var directory = _cacheRoot;
        foreach (var segment in bundle.Key.Split('/'))
        {
            directory = Path.Combine(directory, segment);
        }

        var digest = bundle.Digest;
        if (digest.Length < DirectoryHashLength)
        {
            IEnumerable<string> rows = overlay is null
                ? Array.Empty<string>()
                : overlay.EntriesFor(bundle.Key).Select(static entry => $"{entry.Path}\t{entry.Length}\t{entry.Sha256}");
            digest = Sha256.ComputeHexLower(Encoding.UTF8.GetBytes(bundle.Key + '\n' + string.Join('\n', rows)));
        }

        return Path.Combine(directory, digest[..DirectoryHashLength]);
    }

    private void WriteResolvedEntry(ResolvedAsset item, string targetPath, AssetOverlay? overlay)
    {
        if (item.Overlay is { } overlayEntry)
        {
            WritePayload(overlay!.ReadEntry(overlayEntry), targetPath);
            return;
        }

        WritePayload(Read(item.Embedded!), targetPath);
    }

    private static void WritePayload(byte[] payload, string targetPath)
    {
        var temporaryPath = targetPath + ".tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, payload);
            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        finally
        {
            Array.Clear(payload);
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static bool MatchesDigest(string path, string expectedSha256)
    {
        using var stream = File.OpenRead(path);
        var digest = Convert.ToHexStringLower(Sha256.ComputeHash(stream));
        return string.Equals(digest, expectedSha256, StringComparison.Ordinal);
    }

    private readonly record struct ResolvedAsset(AssetEntry? Embedded, AssetOverlayEntry? Overlay)
    {
        internal string Path => Overlay?.Path ?? Embedded!.Path;

        internal long Length => Overlay?.Length ?? Embedded!.Length;

        internal string Sha256 => Overlay?.Sha256 ?? Embedded!.Sha256;
    }
}