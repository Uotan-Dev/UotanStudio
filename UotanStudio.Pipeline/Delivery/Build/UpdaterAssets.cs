namespace UotanStudio.Pipeline.Delivery.Build;

/// <summary>
/// Resolves the native arm64 Edify updater that DAT card flashing needs. It is no longer embedded in the application:
/// the <c>delivery</c> bundle is fetched from the asset repository into the delivery tool cache, verified against the
/// catalog length and SHA-256, and published atomically under a stable path.
/// <para>解析 DAT 卡刷所需的原生 arm64 Edify 更新器。它不再随应用内置：<c>delivery</c> 资源包从资源仓库取到交付工具
/// 缓存，按目录记录的长度与 SHA-256 校验后原子发布到稳定路径。</para>
/// </summary>
internal static class UpdaterAssets
{
    /// <summary>
    /// Returns the verified native updater, downloading it into the tool cache on first use.
    /// <para>返回已校验的原生更新器；首次使用时下载到工具缓存。</para>
    /// </summary>
    /// <param name="tools">The tool service that owns the updater download.
    /// <para>持有更新器下载的工具服务。</para></param>
    /// <param name="cancellationToken">Cancels the download. <para>取消下载。</para></param>
    /// <returns>Absolute path of the executable updater in the tool cache.
    /// <para>工具缓存中可执行更新器的绝对路径。</para></returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="tools"/> is <see langword="null"/>.
    /// <para><paramref name="tools"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="UotanStudio.Assets.AssetSyncException">The download or verification failed.
    /// <para>下载或校验失败。</para></exception>
    internal static Task<string> AcquireAsync(IDeliveryTools tools, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return tools.ResolveUpdaterAsync(cancellationToken);
    }
}