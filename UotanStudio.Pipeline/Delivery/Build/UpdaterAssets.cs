namespace UotanStudio.Pipeline.Delivery.Build;

internal static class UpdaterAssets
{
    /// <summary>
    /// Resolves the native updater through the supplied tool service.
    /// <para>通过指定工具服务解析原生更新器。</para>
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