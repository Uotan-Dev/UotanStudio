using UotanStudio.Hash.Digests;

namespace UotanStudio.Assets;

/// <summary>
/// A verified view over a synchronized payload directory, loaded from a committed
/// <see cref="AssetUpdateState"/> plus the matching catalog snapshot.
/// <para>已同步负载目录的已校验视图，由已提交的 <see cref="AssetUpdateState"/> 与匹配的目录快照装载。</para>
/// </summary>
/// <remarks>
/// <see cref="Load(string, string)"/> returns <see langword="null"/> when the state is missing, the snapshot is missing,
/// the snapshot digest differs from <see cref="AssetUpdateState.IndexSha256"/>, or the snapshot records a different
/// version. Every <see cref="TryRead"/> then checks the claimed length and SHA-256 before returning bytes; a wrong value
/// throws <see cref="InvalidDataException"/> instead of falling back to the embedded frame. The overlay never owns a
/// payload file: it reads the files the synchronization service already verified and moved into place.
/// <para>状态缺失、快照缺失、快照摘要与 <see cref="AssetUpdateState.IndexSha256"/> 不符，或快照记录了不同版本时，
/// <see cref="Load(string, string)"/> 返回 <see langword="null"/>。之后每次 <see cref="TryRead"/> 都在返回字节前校验声明的
/// 长度与 SHA-256；不符时抛出 <see cref="InvalidDataException"/>，绝不回落到内嵌帧。覆盖层不拥有负载文件，只读取同步服务
/// 已校验并落位的文件。</para>
/// </remarks>
public sealed class AssetOverlay
{
    private readonly Dictionary<string, AssetOverlayEntry> _entries;

    private AssetOverlay(string payloadDirectory, AssetUpdateState state, IEnumerable<AssetOverlayEntry> entries)
    {
        PayloadDirectory = payloadDirectory;
        State = state;
        var ordered = entries.OrderBy(static entry => entry.Bundle, StringComparer.Ordinal)
            .ThenBy(static entry => entry.Path, StringComparer.Ordinal)
            .ToArray();
        Entries = Array.AsReadOnly(ordered);
        _entries = new Dictionary<string, AssetOverlayEntry>(ordered.Length, StringComparer.Ordinal);
        foreach (var entry in ordered)
        {
            _entries[Key(entry.Bundle, entry.Path)] = entry;
        }
    }

    /// <summary>Absolute root directory the overlay entries are read from.
    /// <para>覆盖层条目的读取根目录的绝对路径。</para>
    /// </summary>
    public string PayloadDirectory { get; }

    /// <summary>The committed state the snapshot was validated against.
    /// <para>用于校验快照的已提交状态。</para>
    /// </summary>
    public AssetUpdateState State { get; }

    /// <summary>Every entry of the applied catalog, sorted by bundle then path.
    /// <para>所应用目录的全部条目，按资源包再按路径排序。</para>
    /// </summary>
    public IReadOnlyList<AssetOverlayEntry> Entries { get; }

    /// <summary>Loads the overlay for a payload directory committed with a state and snapshot.
    /// <para>为已由状态与快照提交的负载目录装载覆盖层。</para>
    /// </summary>
    /// <param name="payloadDirectory">Root that holds <c>&lt;bundle&gt;/&lt;path&gt;</c> files written by
    /// <see cref="AssetSyncService"/>. <para>保存 <see cref="AssetSyncService"/> 写出的
    /// <c>&lt;bundle&gt;/&lt;path&gt;</c> 文件的根目录。</para></param>
    /// <param name="stateDirectory">Directory that holds <c>state.json</c> and the <c>index.json</c> snapshot.
    /// <para>保存 <c>state.json</c> 与 <c>index.json</c> 快照的目录。</para></param>
    /// <returns>The overlay, or <see langword="null"/> when the state or snapshot is missing, the snapshot digest differs,
    /// or the snapshot version differs from the state. <para>覆盖层；状态或快照缺失、快照摘要不符，或快照版本与状态不一致时
    /// 返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException">A directory argument is empty or white space.
    /// <para>某个目录参数为空或空白。</para></exception>
    /// <exception cref="InvalidDataException">The state file or the snapshot is malformed; the message is bilingual.
    /// <para>状态文件或快照格式错误；消息中英双语。</para></exception>
    public static AssetOverlay? Load(string payloadDirectory, string stateDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        var state = AssetUpdateState.Load(Path.Combine(stateDirectory, AssetUpdateState.FileName));
        if (state is null)
        {
            return null;
        }

        var snapshotPath = Path.Combine(stateDirectory, AssetUpdateService.SnapshotFileName);
        if (!File.Exists(snapshotPath))
        {
            return null;
        }

        var snapshot = File.ReadAllBytes(snapshotPath);
        if (!string.Equals(Sha256.ComputeHexLower(snapshot), state.IndexSha256, StringComparison.Ordinal))
        {
            return null;
        }

        AssetSourceCatalog catalog;
        try
        {
            catalog = AssetSourceCatalog.Parse(snapshot);
        }
        catch (InvalidDataException error)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.UpdateStateInvalid,
                $"The asset overlay snapshot '{snapshotPath}' is not a valid catalog. "
                + $"资源覆盖层快照 '{snapshotPath}' 不是合法目录。", error);
        }

        if (!string.Equals(catalog.SourceVersion, state.SourceVersion, StringComparison.Ordinal)
            || catalog.SourceRevision != state.SourceRevision
            || !string.Equals(catalog.SourceCommit, state.SourceCommit, StringComparison.Ordinal))
        {
            return null;
        }

        var root = Path.GetFullPath(payloadDirectory);
        if (!Directory.Exists(root))
        {
            return null;
        }

        var entries = new List<AssetOverlayEntry>(catalog.Entries.Count);
        foreach (var entry in catalog.Entries)
        {
            entries.Add(new AssetOverlayEntry(entry.Bundle, entry.Path, entry.UncompressedLength, entry.Sha256,
                ResolveLocalPath(root, entry)));
        }

        return new AssetOverlay(root, state, entries);
    }

    /// <summary>Reads one overlay file after checking its recorded length and digest.
    /// <para>在检查记录的长度与摘要后读取一个覆盖层文件。</para>
    /// </summary>
    /// <param name="bundle">Bundle key, for example <c>fonts</c>. <para>资源包键，例如 <c>fonts</c>。</para></param>
    /// <param name="path">File name inside the bundle. <para>资源包内的文件名。</para></param>
    /// <param name="payload">The verified bytes when the method returns <see langword="true"/>; otherwise an empty array.
    /// <para>方法返回 <see langword="true"/> 时为已校验的字节；否则为空数组。</para></param>
    /// <returns><see langword="true"/> when the overlay covers the pair; <see langword="false"/> when it does not and the
    /// caller should use the embedded frame. <para>覆盖层覆盖该组合时为 <see langword="true"/>；不覆盖、调用方应使用内嵌帧
    /// 时为 <see langword="false"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="bundle"/> or <paramref name="path"/> is empty or white space.
    /// <para><paramref name="bundle"/> 或 <paramref name="path"/> 为空或空白。</para></exception>
    /// <exception cref="InvalidDataException">The file is missing, its length differs, or its SHA-256 differs from the
    /// catalog; the overlay never falls back in this case. <para>文件缺失、长度不符，或其 SHA-256 与目录不符；此情况下
    /// 覆盖层绝不回落。</para></exception>
    public bool TryRead(string bundle, string path, out byte[] payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundle);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!_entries.TryGetValue(Key(bundle, path), out var entry))
        {
            payload = [];
            return false;
        }

        payload = ReadEntry(entry);
        return true;
    }

    internal bool TryGetEntry(string bundle, string path, out AssetOverlayEntry entry) =>
        _entries.TryGetValue(Key(bundle, path), out entry!);

    internal IReadOnlyList<AssetOverlayEntry> EntriesFor(string bundle)
    {
        List<AssetOverlayEntry> matches = [];
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Bundle, bundle, StringComparison.Ordinal))
            {
                matches.Add(entry);
            }
        }

        return matches;
    }

    internal byte[] ReadEntry(AssetOverlayEntry entry)
    {
        if (!File.Exists(entry.LocalPath))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.OverlayPayloadInvalid,
                $"The overlay payload '{entry.LocalPath}' for '{entry.Bundle}/{entry.Path}' is missing. "
                + $"资源覆盖层中 '{entry.Bundle}/{entry.Path}' 的负载 '{entry.LocalPath}' 缺失。");
        }

        var payload = File.ReadAllBytes(entry.LocalPath);
        if (payload.LongLength != entry.Length)
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.OverlayPayloadInvalid,
                $"The overlay payload '{entry.LocalPath}' is {payload.LongLength} bytes while the catalog declares "
                + $"{entry.Length}. 覆盖层负载 '{entry.LocalPath}' 为 {payload.LongLength} 字节，与目录声明的 "
                + $"{entry.Length} 不符。");
        }

        var digest = Sha256.ComputeHexLower(payload);
        if (!string.Equals(digest, entry.Sha256, StringComparison.Ordinal))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.OverlayPayloadInvalid,
                $"The overlay payload '{entry.LocalPath}' hashes to {digest} instead of {entry.Sha256}. "
                + $"覆盖层负载 '{entry.LocalPath}' 的摘要为 {digest}，与目录记录的 {entry.Sha256} 不符。");
        }

        return payload;
    }

    private static string Key(string bundle, string path) => bundle + '\0' + path;

    private static string ResolveLocalPath(string root, AssetSourceEntry entry)
    {
        var path = root;
        foreach (var segment in entry.Bundle.Split('/'))
        {
            path = Path.Combine(path, segment);
        }

        path = Path.Combine(path, entry.Path);
        var fullPath = Path.GetFullPath(path);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(prefix, comparison))
        {
            throw AssetSourceErrors.Invalid(AssetErrorCodes.PathRejected,
                $"The overlay path '{entry.Bundle}/{entry.Path}' resolves outside '{root}'. "
                + $"覆盖层路径 '{entry.Bundle}/{entry.Path}' 解析后落在 '{root}' 之外。");
        }

        return fullPath;
    }
}

/// <summary>
/// One file of an <see cref="AssetOverlay"/>: its catalog identity plus the absolute path of the committed payload.
/// <para><see cref="AssetOverlay"/> 中的一个文件：目录身份，以及已提交负载的绝对路径。</para>
/// </summary>
public sealed class AssetOverlayEntry
{
    internal AssetOverlayEntry(string bundle, string path, long length, string sha256, string localPath)
    {
        Bundle = bundle;
        Path = path;
        Length = length;
        Sha256 = sha256;
        LocalPath = localPath;
    }

    /// <summary>Bundle key that owns the entry, for example <c>drivers/rockusb</c>.
    /// <para>拥有该条目的资源包键，例如 <c>drivers/rockusb</c>。</para>
    /// </summary>
    public string Bundle { get; }

    /// <summary>File name inside the bundle; it never contains a separator.
    /// <para>资源包内的文件名；不含任何分隔符。</para>
    /// </summary>
    public string Path { get; }

    /// <summary>Decoded length in bytes. <para>解码后的字节长度。</para></summary>
    public long Length { get; }

    /// <summary>Lowercase hexadecimal SHA-256 of the decoded bytes.
    /// <para>解码字节的小写十六进制 SHA-256。</para>
    /// </summary>
    public string Sha256 { get; }

    /// <summary>Absolute path of the committed payload below the payload directory.
    /// <para>已提交负载在负载目录下的绝对路径。</para>
    /// </summary>
    public string LocalPath { get; }
}