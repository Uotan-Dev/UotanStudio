namespace UotanStudio.Assets;

/// <summary>
/// Moves catalog and frame bytes for <see cref="AssetSyncService"/> without prescribing where they come from; production
/// uses <see cref="HttpAssetSourceTransport"/> and tests use an in-memory implementation.
/// <para>为 <see cref="AssetSyncService"/> 传输目录与帧字节，但不规定来源；生产使用
/// <see cref="HttpAssetSourceTransport"/>，测试使用内存实现。</para>
/// </summary>
public interface IAssetSourceTransport
{
    /// <summary>Host that produced the most recent successful response, or <see langword="null"/> before the first
    /// success or when the implementation is not network-backed.
    /// <para>最近一次成功响应所用的主机；首次成功之前或实现不基于网络时为 <see langword="null"/>。</para>
    /// </summary>
    string? UsedHost { get; }

    /// <summary>Returns the complete catalog document after applying the configured catalog bound.
    /// <para>在应用配置的目录上限后返回完整目录文档。</para>
    /// </summary>
    /// <param name="options">Source location and bounds for this call.
    /// <para>本次调用的源位置与上限。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>The catalog bytes; callers parse them with <see cref="AssetSourceCatalog.Parse(ReadOnlySpan{byte})"/>.
    /// <para>目录字节；调用方用 <see cref="AssetSourceCatalog.Parse(ReadOnlySpan{byte})"/> 解析。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="AssetSyncException">The catalog could not be read; <see cref="AssetSyncException.ErrorCode"/> is
    /// one of the <see cref="AssetErrorCodes"/> tokens.
    /// <para>无法读取目录；<see cref="AssetSyncException.ErrorCode"/> 为 <see cref="AssetErrorCodes"/> 中的一个标记。</para></exception>
    Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken);

    /// <summary>Returns one compressed frame after applying the configured frame bound.
    /// <para>在应用配置的帧上限后返回一个压缩帧。</para>
    /// </summary>
    /// <param name="options">Source location and bounds for this call.
    /// <para>本次调用的源位置与上限。</para></param>
    /// <param name="entry">Entry that names the frame to read.
    /// <para>指定要读取的帧的条目。</para></param>
    /// <param name="cancellationToken">Cancels the transfer. <para>取消传输。</para></param>
    /// <returns>The frame bytes exactly as published; the service verifies the digest before decoding.
    /// <para>与发布一致的帧字节；服务在解码前校验摘要。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="entry"/> is
    /// <see langword="null"/>. <para><paramref name="options"/> 或 <paramref name="entry"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="AssetSyncException">The frame is absent or could not be read;
    /// <see cref="AssetSyncException.ErrorCode"/> is one of the <see cref="AssetErrorCodes"/> tokens.
    /// <para>帧缺失或无法读取；<see cref="AssetSyncException.ErrorCode"/> 为 <see cref="AssetErrorCodes"/> 中的一个标记。</para></exception>
    Task<byte[]> GetFrameAsync(AssetSourceOptions options, AssetSourceEntry entry, CancellationToken cancellationToken);
}