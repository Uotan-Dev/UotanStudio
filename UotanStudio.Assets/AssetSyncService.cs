using System.Diagnostics;
using UotanStudio.Compress;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Assets;

/// <summary>
/// Explicitly fetches a remote asset catalog and materializes its verified payloads below a caller directory. Nothing in
/// this library triggers it implicitly: <see cref="AssetCatalog"/> and <see cref="AssetStore"/> keep reading only the
/// embedded frames, so a build that never constructs this service performs no network I/O.
/// <para>显式获取远程资源目录，并把已校验的负载物化到调用方目录。本库不会隐式触发它：<see cref="AssetCatalog"/> 与
/// <see cref="AssetStore"/> 仍只读取内嵌帧，因此从不构造本服务的构建不会产生任何网络 I/O。</para>
/// </summary>
/// <remarks>
/// The synchronization order is fixed: fetch the catalog, validate its schema and version metadata, filter by bundle,
/// then handle entries one by one. The asset repository keeps one frame per file, so each entry downloads its own
/// frame, checks <see cref="AssetSourceEntry.FrameSha256"/>, decodes the zstd frame with
/// <see cref="CompressionService"/>, checks the decoded length and <see cref="AssetSourceEntry.Sha256"/>, writes a
/// temporary file in the target directory and replaces the destination with one move. A failure at any point leaves an
/// existing destination byte-identical and removes the temporary file.
/// <para>同步顺序固定：取目录、校验架构与版本元数据、按资源包过滤，再逐条处理。资源仓库保持每个文件一个帧，因此每个
/// 条目下载它自己的帧、校验 <see cref="AssetSourceEntry.FrameSha256"/>，经 <see cref="CompressionService"/> 解压该 zstd
/// 帧、校验解码长度与 <see cref="AssetSourceEntry.Sha256"/>，在目标目录写出临时文件后一次移动替换目标。任一步失败都会让
/// 既有目标保持逐字节不变，并删除临时文件。</para>
/// <remarks>
/// This is the remote layout, not the embedded one: the assembly embeds one frame per bundle, and
/// <c>tools/prepare-embedded-assets.cs</c> is the only place that converts per-file frames into that per-bundle
/// layout. <para>这是远程布局，不是内嵌布局：程序集为每个资源包只内嵌一个帧，而把逐文件帧转换成该逐包布局只发生在
/// <c>tools/prepare-embedded-assets.cs</c> 里。</para>
/// </remarks>
/// </remarks>
public sealed class AssetSyncService
{
    private const int StreamBufferBytes = 64 * 1024;

    private readonly IAssetSourceTransport _transport;

    private readonly AssetSourceOptions _options;

    /// <summary>Creates the service over a transport and the default options.
    /// <para>基于一个传输实现与默认选项创建服务。</para>
    /// </summary>
    /// <param name="transport">Transport that supplies catalog and frame bytes.
    /// <para>提供目录与帧字节的传输实现。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> is <see langword="null"/>.
    /// <para><paramref name="transport"/> 为 <see langword="null"/>。</para></exception>
    public AssetSyncService(IAssetSourceTransport transport) : this(transport, new AssetSourceOptions())
    {
    }

    /// <summary>Creates the service over HTTP with the caller's source options.
    /// <para>基于 HTTP 与调用方的资源选项创建服务。</para>
    /// </summary>
    /// <param name="client">HTTP client used by the produced <see cref="HttpAssetSourceTransport"/>; it stays owned by the
    /// caller. <para>供生成的 <see cref="HttpAssetSourceTransport"/> 使用的 HTTP 客户端；仍由调用方持有。</para></param>
    /// <param name="options">Source location and bounds. <para>源位置与上限。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="options"/> is
    /// <see langword="null"/>. <para><paramref name="client"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> is not usable.
    /// <para><paramref name="options"/> 不可用。</para></exception>
    public AssetSyncService(HttpClient client, AssetSourceOptions options)
        : this(new HttpAssetSourceTransport(client), options)
    {
    }

    /// <summary>Creates the service over a transport and explicit options.
    /// <para>基于一个传输实现与显式选项创建服务。</para>
    /// </summary>
    /// <param name="transport">Transport that supplies catalog and frame bytes.
    /// <para>提供目录与帧字节的传输实现。</para></param>
    /// <param name="options">Source location and bounds, kept by reference for the lifetime of the service.
    /// <para>源位置与上限，服务生命周期内按引用保留。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> or <paramref name="options"/> is
    /// <see langword="null"/>. <para><paramref name="transport"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> is not usable.
    /// <para><paramref name="options"/> 不可用。</para></exception>
    public AssetSyncService(IAssetSourceTransport transport, AssetSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _transport = transport;
        _options = options;
    }

    /// <summary>The options this service applies to every transfer; the instance stays owned by the caller.
    /// <para>本服务对每次传输应用的选项；实例仍由调用方持有。</para>
    /// </summary>
    public AssetSourceOptions Options => _options;

    /// <summary>Downloads and validates the catalog without touching the file system.
    /// <para>下载并校验目录，不触碰文件系统。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the download and parsing.
    /// <para>取消下载与解析。</para></param>
    /// <returns>The validated catalog. <para>已校验的目录。</para></returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="AssetSyncException">The catalog is empty, oversized, unavailable or violates the catalog contract.
    /// <para>目录为空、超出上限、不可获取或违反目录契约。</para></exception>
    public async Task<AssetSourceCatalog> FetchCatalogAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = await _transport.GetCatalogAsync(_options, cancellationToken).ConfigureAwait(false);
        if (bytes is null || bytes.Length == 0)
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogInvalid,
                "The asset catalog is empty. 资源目录为空。");
        }

        if (bytes.LongLength > _options.MaxCatalogBytes)
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogInvalid,
                $"The asset catalog is {bytes.LongLength} bytes, which exceeds the configured bound of "
                + $"{_options.MaxCatalogBytes} bytes. 资源目录为 {bytes.LongLength} 字节，超过配置的 {_options.MaxCatalogBytes} 字节上限。");
        }

        try
        {
            return AssetSourceCatalog.Parse(bytes);
        }
        catch (InvalidDataException error)
        {
            throw new AssetSyncException(AssetSourceErrors.ResolveErrorCode(error, AssetErrorCodes.CatalogInvalid),
                error.Message, error);
        }
    }

    /// <summary>Fetches the catalog and synchronizes the selected entries below <paramref name="targetDirectory"/>.
    /// <para>获取目录并把选中的条目同步到 <paramref name="targetDirectory"/> 之下。</para>
    /// </summary>
    /// <param name="targetDirectory">Root directory that receives <c>&lt;bundle&gt;/&lt;path&gt;</c> files; it is created
    /// when missing. <para>接收 <c>&lt;bundle&gt;/&lt;path&gt;</c> 文件的根目录；不存在时创建。</para></param>
    /// <param name="bundles">Bundle keys to synchronize, or <see langword="null"/> or empty to synchronize every bundle.
    /// <para>要同步的资源包键；为 <see langword="null"/> 或空时同步全部资源包。</para></param>
    /// <param name="cancellationToken">Cancels between entries and during transfers.
    /// <para>在条目之间以及传输过程中取消。</para></param>
    /// <returns>The counts, bytes, elapsed time and serving host of this run.
    /// <para>本次运行的数量、字节、耗时与提供服务的主机。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="targetDirectory"/> is empty or white space.
    /// <para><paramref name="targetDirectory"/> 为空或空白。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="AssetSyncException">The catalog is unavailable or invalid, the version differs from the expected
    /// one, a path is unsafe, a frame is missing, or a frame, length or digest check failed. The destination never
    /// receives unverified bytes. <para>目录不可获取或无效、版本与期望不一致、路径不安全、帧缺失，或帧、长度、摘要校验
    /// 失败。目标绝不会收到未校验的字节。</para></exception>
    public async Task<AssetSyncReport> SynchronizeAsync(string targetDirectory,
        IReadOnlyCollection<string>? bundles = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        var catalog = await FetchCatalogAsync(cancellationToken).ConfigureAwait(false);
        EnsureExpectedVersion(catalog);
        var requestedBundles = NormalizeBundles(bundles);
        var root = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(root);
        var added = 0;
        var updated = 0;
        var unchanged = 0;
        var skipped = 0;
        var totalBytes = 0L;
        foreach (var entry in catalog.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requestedBundles.Length > 0 && !requestedBundles.Contains(entry.Bundle, StringComparer.Ordinal))
            {
                skipped++;
                continue;
            }

            var targetPath = ResolveTargetPath(root, entry);
            var existed = File.Exists(targetPath);
            if (existed && await MatchesTargetAsync(targetPath, entry, cancellationToken).ConfigureAwait(false))
            {
                unchanged++;
                continue;
            }

            var frame = await _transport.GetFrameAsync(_options, entry, cancellationToken).ConfigureAwait(false);
            ValidateFrame(entry, frame);
            await WriteEntryAsync(targetPath, entry, frame, cancellationToken).ConfigureAwait(false);

            if (existed)
            {
                updated++;
            }
            else
            {
                added++;
            }

            totalBytes += entry.UncompressedLength;
        }

        return new AssetSyncReport(catalog.SourceVersion, catalog.SourceRevision, requestedBundles, added, updated,
            unchanged, skipped, totalBytes, Stopwatch.GetElapsedTime(started), _transport.UsedHost);
    }

    private void EnsureExpectedVersion(AssetSourceCatalog catalog)
    {
        if (_options.ExpectedSourceVersion is { } expectedVersion
            && !string.Equals(expectedVersion, catalog.SourceVersion, StringComparison.Ordinal))
        {
            throw new AssetSyncException(AssetErrorCodes.VersionMismatch,
                $"The asset catalog declares sourceVersion '{catalog.SourceVersion}', while the caller expects "
                + $"'{expectedVersion}'. 资源目录声明的 sourceVersion 为 '{catalog.SourceVersion}'，调用方期望 '{expectedVersion}'。");
        }

        if (_options.ExpectedSourceRevision is { } expectedRevision && expectedRevision != catalog.SourceRevision)
        {
            throw new AssetSyncException(AssetErrorCodes.VersionMismatch,
                $"The asset catalog declares sourceRevision {catalog.SourceRevision}, while the caller expects "
                + $"{expectedRevision}. 资源目录声明的 sourceRevision 为 {catalog.SourceRevision}，调用方期望 {expectedRevision}。");
        }
    }

    private static string[] NormalizeBundles(IReadOnlyCollection<string>? bundles)
    {
        if (bundles is null || bundles.Count == 0)
        {
            return [];
        }

        var normalized = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var bundle in bundles)
        {
            if (!string.IsNullOrWhiteSpace(bundle))
            {
                normalized.Add(bundle.Trim());
            }
        }

        return [.. normalized];
    }

    private static string ResolveTargetPath(string root, AssetSourceEntry entry)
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
            throw new AssetSyncException(AssetErrorCodes.PathRejected,
                $"The asset path '{entry.Bundle}/{entry.Path}' resolves outside '{root}'. "
                + $"资源路径 '{entry.Bundle}/{entry.Path}' 解析后落在 '{root}' 之外。");
        }

        return fullPath;
    }

    private static async Task<bool> MatchesTargetAsync(string targetPath, AssetSourceEntry entry,
        CancellationToken cancellationToken)
    {
        var info = new FileInfo(targetPath);
        if (!info.Exists || info.Length != entry.UncompressedLength)
        {
            return false;
        }

        var digest = await ComputeFileDigestAsync(targetPath, cancellationToken).ConfigureAwait(false);
        return string.Equals(digest, entry.Sha256, StringComparison.Ordinal);
    }

    private void ValidateFrame(AssetSourceEntry entry, byte[]? frame)
    {
        if (frame is null || frame.Length == 0)
        {
            throw new AssetSyncException(AssetErrorCodes.FrameMissing,
                $"The frame '{entry.FramePath}' of '{entry.Bundle}/{entry.Path}' is empty. "
                + $"资源 '{entry.Bundle}/{entry.Path}' 的帧 '{entry.FramePath}' 为空。");
        }

        if (frame.LongLength > _options.MaxFrameBytes)
        {
            throw new AssetSyncException(AssetErrorCodes.DownloadFailed,
                $"The frame '{entry.FramePath}' is {frame.LongLength} bytes, which exceeds the configured bound of "
                + $"{_options.MaxFrameBytes} bytes. 帧 '{entry.FramePath}' 为 {frame.LongLength} 字节，超过配置的 "
                + $"{_options.MaxFrameBytes} 字节上限。");
        }

        var digest = Sha256.ComputeHexLower(frame);
        if (!string.Equals(digest, entry.FrameSha256, StringComparison.Ordinal))
        {
            throw new AssetSyncException(AssetErrorCodes.DigestMismatch,
                $"The frame '{entry.FramePath}' hashes to {digest} instead of {entry.FrameSha256}. "
                + $"帧 '{entry.FramePath}' 的摘要为 {digest}，与目录记录的 {entry.FrameSha256} 不符。");
        }
    }

    private static async Task WriteEntryAsync(string targetPath, AssetSourceEntry entry, byte[] frame,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(targetPath)
            ?? throw new AssetSyncException(AssetErrorCodes.PathRejected,
                $"The asset target '{targetPath}' has no parent directory. 资源目标 '{targetPath}' 没有父目录。");
        Directory.CreateDirectory(directory);
        var temporaryPath = targetPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, StreamBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                using var input = new MemoryStream(frame, writable: false);
                try
                {
                    CompressionService.Decompress(input, output, CompressionFormat.Zstd, entry.UncompressedLength,
                        cancellationToken);
                }
                catch (CompressionException error)
                {
                    throw new AssetSyncException(AssetErrorCodes.LengthMismatch,
                        $"The frame of '{entry.Bundle}/{entry.Path}' is not a zstd frame that decodes to "
                        + $"{entry.UncompressedLength} bytes. 资源 '{entry.Bundle}/{entry.Path}' 的帧不是可解出 "
                        + $"{entry.UncompressedLength} 字节的 zstd 帧。", error);
                }
                catch (IOException error)
                {
                    throw new AssetSyncException(AssetErrorCodes.LengthMismatch,
                        $"The frame of '{entry.Bundle}/{entry.Path}' did not decode to exactly "
                        + $"{entry.UncompressedLength} bytes. 资源 '{entry.Bundle}/{entry.Path}' 的帧没有恰好解出 "
                        + $"{entry.UncompressedLength} 字节。", error);
                }
            }

            var decodedLength = new FileInfo(temporaryPath).Length;
            if (decodedLength != entry.UncompressedLength)
            {
                throw new AssetSyncException(AssetErrorCodes.LengthMismatch,
                    $"The frame of '{entry.Bundle}/{entry.Path}' decoded to {decodedLength} bytes while the catalog "
                    + $"declares {entry.UncompressedLength}. 资源 '{entry.Bundle}/{entry.Path}' 的帧解出 "
                    + $"{decodedLength} 字节，与目录声明的 {entry.UncompressedLength} 不符。");
            }

            var digest = await ComputeFileDigestAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(digest, entry.Sha256, StringComparison.Ordinal))
            {
                throw new AssetSyncException(AssetErrorCodes.DigestMismatch,
                    $"The decoded asset '{entry.Bundle}/{entry.Path}' hashes to {digest} instead of {entry.Sha256}. "
                    + $"解码后的资源 '{entry.Bundle}/{entry.Path}' 摘要为 {digest}，与目录记录的 {entry.Sha256} 不符。");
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
    }

    private static async Task<string> ComputeFileDigestAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, StreamBufferBytes,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var digest = await Sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(digest);
    }
}