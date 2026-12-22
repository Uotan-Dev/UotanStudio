using System.Net;
using System.Text;
using UotanStudio.Net.Http;
using UotanStudio.Paths;

namespace UotanStudio.Assets;

/// <summary>
/// Production transport that reads the logical catalog and frame addresses from
/// <c>https://github.com/{owner}/{repository}/raw/{ref}/...</c> and downloads through
/// <see cref="HttpDownload"/>.
/// <para>生产传输实现：把目录与帧的逻辑地址定位到
/// <c>https://github.com/{owner}/{repository}/raw/{ref}/...</c>，并经 <see cref="HttpDownload"/> 下载。</para>
/// </summary>
/// <remarks>
/// The path shape is the one every prefix-proxy mirror rewrites: a mirror serves
/// <c>&lt;mirror&gt;/{owner}/{repository}/raw/{ref}/...</c>, so the origin, atomgit and the other sites share a single
/// rule instead of special-casing one raw host. When <see cref="AssetSourceOptions.EnableMirrors"/> is on, the candidate
/// list is <see cref="HttpDownload.EnumerateSources(Uri)"/> (origin first, then every enabled mirror, including the mirrors
/// <c>UotanStudio.Net</c> enumerates), tried in order. No speed probe runs: every frame would pay for it, so the origin
/// stays first and mirrors cover a failed origin instead.
/// <para>该路径形状正是所有前缀代理镜像共用的改写规则：镜像提供
/// <c>&lt;mirror&gt;/{owner}/{repository}/raw/{ref}/...</c>，因此源站、atomgit 与其它站点共用同一条规则，不必为某个
/// raw 主机特判。<see cref="AssetSourceOptions.EnableMirrors"/> 开启时，候选源为
/// <see cref="HttpDownload.EnumerateSources(Uri)"/>（源站优先，随后是全部启用镜像，包括 <c>UotanStudio.Net</c> 提供的
/// 镜像），按顺序尝试。这里不做测速：每个帧都要付出的测速成本不值得，因此源站保持优先，镜像只在源站失败时兜底。</para>
/// A source whose catalog response fails <c>AssetSourceCatalog.Parse</c> is skipped, and the failure reports every
/// rejected host.
/// <para>目录响应无法通过 <c>AssetSourceCatalog.Parse</c> 校验的源会被跳过，失败时列出全部被拒绝的主机。</para>
/// </remarks>
public sealed class HttpAssetSourceTransport : IAssetSourceTransport
{
    private const string GitHubHost = "https://github.com";

    private readonly HttpClient _client;

    private string? _usedHost;

    /// <summary>Creates the transport over a shared HTTP client that stays owned by the caller.
    /// <para>基于由调用方持有的共享 HTTP 客户端创建传输实现。</para>
    /// </summary>
    /// <param name="client">Client used for every request; it is never disposed here.
    /// <para>用于所有请求的客户端；本类型不会释放它。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is <see langword="null"/>.
    /// <para><paramref name="client"/> 为 <see langword="null"/>。</para></exception>
    public HttpAssetSourceTransport(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    /// <summary>Host of the last catalog or frame request; <see langword="null"/> when no request ran.
    /// <para>最近一次目录或帧请求使用的主机；没有请求时为 <see langword="null"/>。</para></summary>
    public string? UsedHost => Volatile.Read(ref _usedHost);

    /// <summary>Downloads and validates the catalog for the given options.
    /// <para>为给定选项下载并校验目录。</para></summary>
    /// <param name="options">Source options that select the host and bounds.
    /// <para>选择主机与上限的源选项。</para></param>
    /// <param name="cancellationToken">Cancels the request.
    /// <para>取消请求。</para></param>
    /// <returns>The catalog bytes. <para>目录字节。</para></returns>
    public Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        return DownloadAsync(options, BuildCatalogUri(options), options.MaxCatalogBytes,
            AssetErrorCodes.CatalogUnavailable, AssetErrorCodes.CatalogInvalid, catalogExpected: true,
            frameMayBeAbsent: false, cancellationToken);
    }

    /// <summary>Downloads the frame named by a catalog entry.
    /// <para>下载目录条目指定的帧。</para></summary>
    /// <param name="options">Source options that select the host and bounds.
    /// <para>选择主机与上限的源选项。</para></param>
    /// <param name="entry">Catalog entry whose frame is downloaded.
    /// <para>要下载帧的目录条目。</para></param>
    /// <param name="cancellationToken">Cancels the request.
    /// <para>取消请求。</para></param>
    /// <returns>The frame bytes. <para>帧字节。</para></returns>
    public Task<byte[]> GetFrameAsync(AssetSourceOptions options, AssetSourceEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(entry);
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        return DownloadAsync(options, BuildFrameUri(options, entry), options.MaxFrameBytes,
            AssetErrorCodes.DownloadFailed, AssetErrorCodes.DownloadFailed, catalogExpected: false,
            frameMayBeAbsent: true, cancellationToken);
    }

    private static Uri BuildCatalogUri(AssetSourceOptions options) => BuildUri(options, options.IndexPath);

    private static Uri BuildFrameUri(AssetSourceOptions options, AssetSourceEntry entry) => BuildUri(options, entry.FramePath);

    private static Uri BuildUri(AssetSourceOptions options, string relativePath)
    {
        var builder = new StringBuilder(GitHubHost).Append('/');
        AppendSegments(builder, options.Owner);
        builder.Append('/');
        AppendSegments(builder, options.Repository);
        builder.Append("/raw/");
        AppendSegments(builder, options.Ref);
        builder.Append('/');
        AppendSegments(builder, relativePath);
        return new Uri(builder.ToString(), UriKind.Absolute);
    }

    private static void AppendSegments(StringBuilder builder, string value)
    {
        var first = true;
        foreach (var segment in value.Split('/'))
        {
            if (!first)
            {
                builder.Append('/');
            }

            builder.Append(Uri.EscapeDataString(segment));
            first = false;
        }
    }

    private async Task<byte[]> DownloadAsync(AssetSourceOptions options, Uri logicalAddress, long maximumBytes,
        string failureCode, string sizeCode, bool catalogExpected, bool frameMayBeAbsent,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Uri> sources = options.EnableMirrors
            ? [.. HttpDownload.EnumerateSources(logicalAddress)]
            : [logicalAddress];
        List<string> errors = [];
        var frameWasAbsent = false;
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var temporaryPath = Path.Combine(PathRoots.TempRoot, "UotanStudio", "asset-source",
                Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(options.RequestTimeout);
                try
                {
                    await HttpDownload.DownloadSingleAsync(_client, source, temporaryPath, null, timeout.Token)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    errors.Add(source.Host + ": no response within " + options.RequestTimeout + ".");
                    continue;
                }

                if (!File.Exists(temporaryPath))
                {
                    errors.Add(source.Host + ": the download produced no file.");
                    continue;
                }

                var length = new FileInfo(temporaryPath).Length;
                if (length > maximumBytes)
                {
                    throw new AssetSyncException(sizeCode,
                        $"The response from '{source.Host}' is {length} bytes, which exceeds the configured bound of "
                        + $"{maximumBytes} bytes. 来自 '{source.Host}' 的响应为 {length} 字节，超过配置的 {maximumBytes} 字节上限。");
                }

                var bytes = await File.ReadAllBytesAsync(temporaryPath, cancellationToken).ConfigureAwait(false);
                if (catalogExpected)
                {
                    try
                    {
                        AssetSourceCatalog.Parse(bytes);
                    }
                    catch (InvalidDataException error)
                    {
                        errors.Add(source.Host + ": " + error.Message);
                        continue;
                    }
                }

                Volatile.Write(ref _usedHost, source.Host);
                return bytes;
            }
            catch (AssetSyncException)
            {
                throw;
            }
            catch (HttpRequestException error)
            {
                if (error.StatusCode == HttpStatusCode.NotFound)
                {
                    frameWasAbsent = true;
                }

                errors.Add(source.Host + ": " + error.Message);
            }
            catch (IOException error)
            {
                errors.Add(source.Host + ": " + error.Message);
            }
            catch (InvalidDataException error)
            {
                errors.Add(source.Host + ": " + error.Message);
            }
            finally
            {
                TryDelete(temporaryPath);
            }
        }

        if (frameMayBeAbsent && frameWasAbsent)
        {
            throw new AssetSyncException(AssetErrorCodes.FrameMissing,
                "The frame is absent from every source: " + logicalAddress + "\n" + string.Join("\n", errors));
        }

        var summary = catalogExpected
            ? "No source delivered a valid asset catalog for '" + logicalAddress
                + "'. 没有任何源提供有效的资源目录 '" + logicalAddress + "'。\n"
            : "No source delivered '" + logicalAddress + "'. 没有任何源成功送出 '" + logicalAddress + "'。\n";
        throw new AssetSyncException(failureCode, summary + string.Join("\n", errors));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}