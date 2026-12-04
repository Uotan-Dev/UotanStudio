using System.Collections.ObjectModel;

namespace UotanStudio.Assets;

/// <summary>
/// The outcome of one <see cref="AssetSyncService.SynchronizeAsync"/> run: the catalog version that was applied, how each
/// entry was classified, the bytes actually written, the elapsed time and the host that served the transfers.
/// <para>一次 <see cref="AssetSyncService.SynchronizeAsync"/> 的结果：应用的目录版本、每个条目的归类、实际写入的字节、
/// 耗时，以及为传输提供服务的主机。</para>
/// </summary>
public sealed class AssetSyncReport
{
    private readonly IReadOnlyList<string> _requestedBundles;

    internal AssetSyncReport(string sourceVersion, int sourceRevision, IReadOnlyList<string> requestedBundles, int added,
        int updated, int unchanged, int skipped, long totalBytes, TimeSpan duration, string? usedHost)
    {
        SourceVersion = sourceVersion;
        SourceRevision = sourceRevision;
        _requestedBundles = new ReadOnlyCollection<string>([.. requestedBundles]);
        Added = added;
        Updated = updated;
        Unchanged = unchanged;
        Skipped = skipped;
        TotalBytes = totalBytes;
        Duration = duration;
        UsedHost = usedHost;
    }

    /// <summary>Publisher version label recorded by the applied catalog.
    /// <para>所应用目录记录的发布方版本标签。</para>
    /// </summary>
    public string SourceVersion { get; }

    /// <summary>Publisher revision number recorded by the applied catalog.
    /// <para>所应用目录记录的发布方修订号。</para>
    /// </summary>
    public int SourceRevision { get; }

    /// <summary>Bundle filter passed by the caller, sorted and de-duplicated; empty means every bundle was requested.
    /// <para>调用方传入的资源包过滤条件，已排序并去重；为空表示请求了全部资源包。</para>
    /// </summary>
    public IReadOnlyList<string> RequestedBundles => _requestedBundles;

    /// <summary>Entries written to a path that did not exist before.
    /// <para>写入到此前不存在路径的条目数。</para>
    /// </summary>
    public int Added { get; }

    /// <summary>Entries that replaced an existing file whose bytes differed.
    /// <para>替换了字节不同的既有文件的条目数。</para>
    /// </summary>
    public int Updated { get; }

    /// <summary>Entries whose existing file already matched the catalog length and digest.
    /// <para>既有文件的长度与摘要已与目录一致的条目数。</para>
    /// </summary>
    public int Unchanged { get; }

    /// <summary>Entries excluded by the bundle filter. <para>被资源包过滤条件排除的条目数。</para></summary>
    public int Skipped { get; }

    /// <summary>Decoded bytes written by <see cref="Added"/> and <see cref="Updated"/> entries.
    /// <para><see cref="Added"/> 与 <see cref="Updated"/> 条目实际写入的解码字节数。</para>
    /// </summary>
    public long TotalBytes { get; }

    /// <summary>Wall-clock time spent fetching the catalog and synchronizing entries.
    /// <para>获取目录与同步条目所用的墙钟时间。</para>
    /// </summary>
    public TimeSpan Duration { get; }

    /// <summary>Host that served the last successful transfer, or <see langword="null"/> when no transfer succeeded or the
    /// transport is not network-backed. <para>最后一次成功传输所用的主机；没有成功传输或传输实现不基于网络时为
    /// <see langword="null"/>。</para>
    /// </summary>
    public string? UsedHost { get; }
}