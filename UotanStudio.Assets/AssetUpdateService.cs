using System.Globalization;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Assets;

/// <summary>
/// Checks a remote asset catalog without pinning its version and applies a newer catalog over an existing payload
/// directory. It wraps <see cref="AssetSyncService"/> and commits a <see cref="AssetUpdateState"/> plus an
/// <c>index.json</c> snapshot only after every frame of the new catalog has been verified and moved into place.
/// <para>在不锁定版本的前提下检查远程资源目录，并把较新的目录应用到既有负载目录。它包装
/// <see cref="AssetSyncService"/>，只有在新目录的每个帧都已校验并落位后才提交 <see cref="AssetUpdateState"/> 与
/// <c>index.json</c> 快照。</para>
/// </summary>
/// <remarks>
/// The check is driven by the catalog digest: when the downloaded catalog hashes to the digest recorded in
/// <c>state.json</c>, the call returns <see cref="AssetUpdateOutcome.UpToDate"/> before any frame is requested. A remote
/// version that compares older than the local date version and revision is also reported as up to date unless
/// <see cref="AssetSourceOptions.ForceDowngrade"/> is set. The service never sets
/// <see cref="AssetSourceOptions.ExpectedSourceVersion"/> or <see cref="AssetSourceOptions.ExpectedSourceRevision"/>.
/// <para>检查由目录摘要驱动：下载的目录与 <c>state.json</c> 记录的摘要一致时，在请求任何帧之前返回
/// <see cref="AssetUpdateOutcome.UpToDate"/>。远程版本按日期版本与修订号比较后更旧时，也报告为已最新，除非设置了
/// <see cref="AssetSourceOptions.ForceDowngrade"/>。本服务从不设置
/// <see cref="AssetSourceOptions.ExpectedSourceVersion"/> 或 <see cref="AssetSourceOptions.ExpectedSourceRevision"/>。</para>
/// </remarks>
public sealed class AssetUpdateService
{
    internal const string SnapshotFileName = "index.json";

    private const string VersionFormat = "yyyy.MM.dd";

    private readonly IAssetSourceTransport _transport;

    private readonly AssetSourceOptions _options;

    private readonly AssetSyncService _synchronization;

    /// <summary>Creates the update service over a transport and explicit options.
    /// <para>基于一个传输实现与显式选项创建更新服务。</para>
    /// </summary>
    /// <param name="transport">Transport that supplies catalog and frame bytes.
    /// <para>提供目录与帧字节的传输实现。</para></param>
    /// <param name="options">Source location and bounds, kept by reference for the lifetime of the service.
    /// <para>源位置与上限，服务生命周期内按引用保留。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="transport"/> or <paramref name="options"/> is
    /// <see langword="null"/>. <para><paramref name="transport"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> is not usable.
    /// <para><paramref name="options"/> 不可用。</para></exception>
    public AssetUpdateService(IAssetSourceTransport transport, AssetSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _transport = transport;
        _options = options;
        _synchronization = new AssetSyncService(transport, options);
    }

    /// <summary>Creates the update service over HTTP with the caller's source options.
    /// <para>基于 HTTP 与调用方的资源选项创建更新服务。</para>
    /// </summary>
    /// <param name="client">HTTP client used by the produced <see cref="HttpAssetSourceTransport"/>; it stays owned by the
    /// caller. <para>供生成的 <see cref="HttpAssetSourceTransport"/> 使用的 HTTP 客户端；仍由调用方持有。</para></param>
    /// <param name="options">Source location and bounds. <para>源位置与上限。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="options"/> is
    /// <see langword="null"/>. <para><paramref name="client"/> 或 <paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> is not usable.
    /// <para><paramref name="options"/> 不可用。</para></exception>
    public AssetUpdateService(HttpClient client, AssetSourceOptions options)
        : this(new HttpAssetSourceTransport(client), options)
    {
    }

    /// <summary>The options this service applies to every transfer; the instance stays owned by the caller.
    /// <para>本服务对每次传输应用的选项；实例仍由调用方持有。</para>
    /// </summary>
    public AssetSourceOptions Options => _options;

    /// <summary>Checks the remote catalog and, when it changed, synchronizes every frame over
    /// <paramref name="payloadDirectory"/> before committing the new state and snapshot.
    /// <para>检查远程目录；发生变化时先把每个帧同步到 <paramref name="payloadDirectory"/>，再提交新状态与快照。</para>
    /// </summary>
    /// <param name="payloadDirectory">Root directory that receives <c>&lt;bundle&gt;/&lt;path&gt;</c> files; it is created
    /// when missing. Each verified file is published independently.
    /// <para>接收 <c>&lt;bundle&gt;/&lt;path&gt;</c> 文件的根目录；不存在时创建。各文件校验后独立发布。</para></param>
    /// <param name="stateDirectory">Directory that receives <c>state.json</c> and the <c>index.json</c> snapshot; it is
    /// created when missing. <para>接收 <c>state.json</c> 与 <c>index.json</c> 快照的目录；不存在时创建。</para></param>
    /// <param name="cancellationToken">Cancels the catalog download, the synchronization and the state commit.
    /// <para>取消目录下载、同步与状态提交。</para></param>
    /// <returns>The outcome plus the previous and current state and, when a sync ran, its report.
    /// <para>结局、前后状态，以及执行同步时的报告。</para></returns>
    /// <exception cref="ArgumentException">A directory argument is empty or white space.
    /// <para>某个目录参数为空或空白。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    /// <exception cref="InvalidDataException">The persisted state is malformed. <para>持久化的状态格式错误。</para></exception>
    /// <exception cref="AssetSyncException">The catalog is unavailable or invalid, a frame is missing, or a frame, length
    /// or digest check failed. Files already published are not rolled back.
    /// <para>目录不可获取或无效、帧缺失，或帧、长度、摘要校验失败。已发布的文件不会回滚。</para></exception>
    public async Task<AssetUpdateResult> CheckAndUpdateAsync(string payloadDirectory, string stateDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        var statePath = Path.Combine(stateDirectory, AssetUpdateState.FileName);
        var snapshotPath = Path.Combine(stateDirectory, SnapshotFileName);
        var previousState = AssetUpdateState.Load(statePath);

        var catalogBytes = await _transport.GetCatalogAsync(_options, cancellationToken).ConfigureAwait(false);
        if (catalogBytes is null || catalogBytes.Length == 0)
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogInvalid,
                "The asset catalog is empty. 资源目录为空。");
        }

        if (catalogBytes.LongLength > _options.MaxCatalogBytes)
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogInvalid,
                $"The asset catalog is {catalogBytes.LongLength} bytes, which exceeds the configured bound of "
                + $"{_options.MaxCatalogBytes} bytes. 资源目录为 {catalogBytes.LongLength} 字节，超过配置的 "
                + $"{_options.MaxCatalogBytes} 字节上限。");
        }

        var indexSha256 = Sha256.ComputeHexLower(catalogBytes);
        var catalog = ParseCatalog(catalogBytes);
        if (previousState is not null
            && string.Equals(previousState.IndexSha256, indexSha256, StringComparison.Ordinal))
        {
            return new AssetUpdateResult(AssetUpdateOutcome.UpToDate, previousState, previousState, null,
                catalog.SourceVersion, catalog.SourceRevision);
        }

        if (previousState is not null && !_options.ForceDowngrade && IsOlder(catalog, previousState))
        {
            return new AssetUpdateResult(AssetUpdateOutcome.UpToDate, previousState, previousState, null,
                catalog.SourceVersion, catalog.SourceRevision);
        }

        var report = await _synchronization.SynchronizeAsync(payloadDirectory, null, cancellationToken)
            .ConfigureAwait(false);
        var currentState = new AssetUpdateState
        {
            SourceVersion = catalog.SourceVersion,
            SourceRevision = catalog.SourceRevision,
            SourceCommit = catalog.SourceCommit,
            IndexSha256 = indexSha256,
            SyncedAt = DateTimeOffset.UtcNow,
        };

        AssetAtomicFile.Write(snapshotPath, catalogBytes);
        AssetUpdateState.Save(statePath, currentState);
        return new AssetUpdateResult(AssetUpdateOutcome.Updated, previousState, currentState, report,
            catalog.SourceVersion, catalog.SourceRevision);
    }

    private static AssetSourceCatalog ParseCatalog(byte[] catalogBytes)
    {
        try
        {
            return AssetSourceCatalog.Parse(catalogBytes);
        }
        catch (InvalidDataException error)
        {
            throw new AssetSyncException(AssetSourceErrors.ResolveErrorCode(error, AssetErrorCodes.CatalogInvalid),
                error.Message, error);
        }
    }

    private static bool IsOlder(AssetSourceCatalog catalog, AssetUpdateState localState)
    {
        var comparison = CompareVersions(catalog.SourceVersion, localState.SourceVersion);
        return comparison < 0 || (comparison == 0 && catalog.SourceRevision < localState.SourceRevision);
    }

    private static int CompareVersions(string left, string right)
    {
        if (DateOnly.TryParseExact(left, VersionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var leftDate)
            && DateOnly.TryParseExact(right, VersionFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var rightDate))
        {
            return leftDate.CompareTo(rightDate);
        }

        return string.CompareOrdinal(left, right);
    }
}