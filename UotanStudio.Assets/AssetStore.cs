using UotanStudio.Paths;

namespace UotanStudio.Assets;

/// <summary>
/// Reads, materializes and extracts the bundled binary assets described by the embedded manifest.
/// <para>按内嵌清单读取、物化与抽取随包的二进制资源。</para>
/// </summary>
/// <remarks>
/// Reads verify the payload length and SHA-256. An installed <see cref="AssetOverlay"/> takes precedence;
/// only entries absent from the overlay use the embedded frame. Materialization uses a per-bundle cache
/// under <c>PathRoots.TempRoot</c>.
/// <para>读取时校验负载长度与 SHA-256。已装入的 <see cref="AssetOverlay"/> 优先，仅未覆盖的条目使用内嵌帧。
/// 物化时在 <c>PathRoots.TempRoot</c> 下按资源包缓存。</para>
/// </remarks>
public static class AssetStore
{
    private static readonly Lazy<AssetStoreInstance> Shared =
        new(CreateShared, LazyThreadSafetyMode.ExecutionAndPublication);

    private static AssetOverlay? _overlay;

    /// <summary>Installs a verified runtime overlay, or clears it with <see langword="null"/>.
    /// <para>装入已校验的运行期覆盖层；传入 <see langword="null"/> 清除。</para>
    /// </summary>
    /// <param name="overlay">Overlay loaded from a committed payload directory, or <see langword="null"/> to return to
    /// embedded-only reads. <para>从已提交负载目录装载的覆盖层；为 <see langword="null"/> 时恢复只读内嵌帧。</para></param>
    /// <remarks>
    /// The host owns the overlay lifetime and calls this explicitly after <see cref="AssetOverlay.Load(string, string)"/>
    /// succeeds; loading or checking for updates never installs an overlay by itself.
    /// <para>覆盖层生命周期由宿主持有，宿主只在 <see cref="AssetOverlay.Load(string, string)"/> 成功之后显式调用本方法；
    /// 装载覆盖层与检查更新本身都不会自动安装覆盖层。</para>
    /// </remarks>
    public static void SetOverlay(AssetOverlay? overlay) => Volatile.Write(ref _overlay, overlay);

    /// <summary>The installed overlay, or <see langword="null"/> when reads use only the embedded frames.
    /// <para>当前装入的覆盖层；只读内嵌帧时为 <see langword="null"/>。</para>
    /// </summary>
    public static AssetOverlay? Overlay => Volatile.Read(ref _overlay);

    /// <summary>Decodes one asset into a fresh array after checking its length and SHA-256.
    /// <para>校验长度与 SHA-256 后把一个资源解码到新数组。</para>
    /// </summary>
    /// <param name="entry">Entry taken from <see cref="AssetCatalog"/>.
    /// <para>取自 <see cref="AssetCatalog"/> 的条目。</para></param>
    /// <returns>The verified payload; callers own the array. <para>已校验的负载；数组由调用方持有。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.
    /// <para><paramref name="entry"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The frame or the installed overlay file is missing, truncated, corrupt, or
    /// does not match its recorded length and digest. <para>帧或已装入的覆盖层文件缺失、被截断、损坏，或与记录的
    /// 长度、摘要不符。</para></exception>
    public static byte[] Read(AssetEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var overlay = Volatile.Read(ref _overlay);
        return overlay is not null && overlay.TryRead(entry.Bundle, entry.Path, out var payload)
            ? payload
            : Shared.Value.Read(entry);
    }

    /// <summary>Decodes one named file of a bundle into a fresh array.
    /// <para>把一个资源包中的指定文件解码到新数组。</para>
    /// </summary>
    /// <param name="bundle">Bundle taken from <see cref="AssetCatalog"/>.
    /// <para>取自 <see cref="AssetCatalog"/> 的资源包。</para></param>
    /// <param name="path">File name inside the bundle. <para>资源包内的文件名。</para></param>
    /// <returns>The verified payload; callers own the array. <para>已校验的负载；数组由调用方持有。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is <see langword="null"/>.
    /// <para><paramref name="bundle"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="KeyNotFoundException">The bundle has no such file.
    /// <para>资源包中没有该文件。</para></exception>
    /// <exception cref="InvalidDataException">The frame or the installed overlay file is missing, truncated, corrupt, or
    /// does not match its recorded length and digest. <para>帧或已装入的覆盖层文件缺失、被截断、损坏，或与记录的
    /// 长度、摘要不符。</para></exception>
    public static byte[] Read(AssetBundle bundle, string path)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var overlay = Volatile.Read(ref _overlay);
        return overlay is not null && overlay.TryRead(bundle.Key, path, out var payload)
            ? payload
            : Shared.Value.Read(bundle[path]);
    }

    /// <summary>Writes every file of a bundle into its cache directory and returns that directory.
    /// <para>把资源包的每个文件写入其缓存目录并返回该目录。</para>
    /// </summary>
    /// <param name="bundle">Bundle taken from <see cref="AssetCatalog"/>.
    /// <para>取自 <see cref="AssetCatalog"/> 的资源包。</para></param>
    /// <param name="cancellationToken">Cancels the loop between entries.
    /// <para>在条目之间取消循环。</para></param>
    /// <returns>The absolute cache directory. Reuse requires matching lengths and, for overlay files, matching SHA-256.
    /// <para>缓存目录的绝对路径。复用要求文件长度匹配，覆盖层文件还须匹配 SHA-256。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is <see langword="null"/>.
    /// <para><paramref name="bundle"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidOperationException">Neither the embedded bundle nor the overlay contains entries.
    /// <para>内嵌资源包与覆盖层均无条目。</para></exception>
    /// <exception cref="InvalidDataException">A frame is missing, truncated, corrupt, or does not match the
    /// manifest length and digest. <para>某个帧缺失、被截断、损坏，或与清单中的长度、摘要不符。</para></exception>
    public static string Materialize(AssetBundle bundle, CancellationToken cancellationToken = default) =>
        Shared.Value.Materialize(bundle, cancellationToken, Volatile.Read(ref _overlay));

    /// <summary>Writes every file of a bundle into an existing directory and returns embedded names followed by overlay-only names.
    /// <para>把资源包的每个文件写入必须已存在的目录，并按内嵌清单顺序再追加覆盖层独有文件，返回文件名。</para>
    /// </summary>
    /// <param name="bundle">Bundle taken from <see cref="AssetCatalog"/>.
    /// <para>取自 <see cref="AssetCatalog"/> 的资源包。</para></param>
    /// <param name="destinationDirectory">Directory that receives the files; it must already exist.
    /// <para>接收文件的目录；必须已存在。</para></param>
    /// <param name="cancellationToken">Cancels the loop between entries.
    /// <para>在条目之间取消循环。</para></param>
    /// <returns>The written file names, for example <c>MiSansVF.ttf</c>.
    /// <para>已写入的文件名，例如 <c>MiSansVF.ttf</c>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="bundle"/> is <see langword="null"/>.
    /// <para><paramref name="bundle"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destinationDirectory"/> is empty or white space.
    /// <para><paramref name="destinationDirectory"/> 为空或空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException"><paramref name="destinationDirectory"/> does not exist.
    /// <para><paramref name="destinationDirectory"/> 不存在。</para></exception>
    /// <exception cref="InvalidOperationException">Neither the embedded bundle nor the overlay contains entries.
    /// <para>内嵌资源包与覆盖层均无条目。</para></exception>
    /// <exception cref="InvalidDataException">A frame is missing, truncated, corrupt, or does not match the
    /// manifest length and digest. <para>某个帧缺失、被截断、损坏，或与清单中的长度、摘要不符。</para></exception>
    public static IReadOnlyList<string> Extract(AssetBundle bundle, string destinationDirectory,
        CancellationToken cancellationToken = default) =>
        Shared.Value.Extract(bundle, destinationDirectory, cancellationToken, Volatile.Read(ref _overlay));

    private static AssetStoreInstance CreateShared()
    {
        var assembly = typeof(AssetStore).Assembly;
        return new AssetStoreInstance(
            BundledManifest.Bundles,
            new EmbeddedAssetPayloadSource(assembly),
            Path.Combine(PathRoots.TempRoot, "UotanStudio", "assets"));
    }
}