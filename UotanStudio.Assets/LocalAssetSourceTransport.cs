namespace UotanStudio.Assets;

/// <summary>
/// Reads the catalog and frames from an asset repository working copy on disk, so a build or a test can synchronize
/// without the network. <para>从磁盘上的资源仓库工作副本读取目录与帧，使构建或测试无需网络即可同步。</para>
/// </summary>
/// <remarks>
/// The catalog is <c>index.json</c> at the repository root and every frame is the <c>framePath</c> the catalog records,
/// resolved below that same root; a path that escapes the root is rejected rather than followed.
/// <para>目录是仓库根下的 <c>index.json</c>，每个帧是目录记录的 <c>framePath</c>，在同一根下解析；越出该根的路径会被拒绝
/// 而不是被跟随。</para>
/// </remarks>
public sealed class LocalAssetSourceTransport : IAssetSourceTransport
{
    private const int StreamBufferBytes = 64 * 1024;

    private readonly string _root;

    /// <summary>Creates a transport over a repository working copy.
    /// <para>基于一个资源仓库工作副本创建传输实现。</para>
    /// </summary>
    /// <param name="repositoryDirectory">Root of the working copy; it must contain <c>index.json</c>.
    /// <para>工作副本的根目录；必须包含 <c>index.json</c>。</para></param>
    /// <exception cref="ArgumentException"><paramref name="repositoryDirectory"/> is empty or white space.
    /// <para><paramref name="repositoryDirectory"/> 为空或空白。</para></exception>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist.
    /// <para>目录不存在。</para></exception>
    public LocalAssetSourceTransport(string repositoryDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryDirectory);
        var root = Path.GetFullPath(repositoryDirectory);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException(
                $"The asset repository working copy '{root}' does not exist. 资源仓库工作副本 '{root}' 不存在。");
        }

        _root = root;
    }

    /// <summary>Always <see langword="null"/>: this transport never uses a network host.
    /// <para>恒为 <see langword="null"/>：本传输实现从不使用网络主机。</para>
    /// </summary>
    public string? UsedHost => null;

    /// <summary>Reads <c>index.json</c> from the working copy. <para>从工作副本读取 <c>index.json</c>。</para>
    /// </summary>
    /// <param name="options">Source bounds; only <see cref="AssetSourceOptions.MaxCatalogBytes"/> applies.
    /// <para>源上限；只有 <see cref="AssetSourceOptions.MaxCatalogBytes"/> 生效。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>The catalog bytes. <para>目录字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="AssetSyncException">The catalog is missing or unreadable.
    /// <para>目录缺失或不可读。</para></exception>
    public async Task<byte[]> GetCatalogAsync(AssetSourceOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        var path = Path.Combine(_root, "index.json");
        if (!File.Exists(path))
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogUnavailable,
                $"The asset repository working copy '{_root}' has no index.json. "
                + $"资源仓库工作副本 '{_root}' 没有 index.json。");
        }

        var info = new FileInfo(path);
        if (info.Length > options.MaxCatalogBytes)
        {
            throw new AssetSyncException(AssetErrorCodes.CatalogInvalid,
                $"The catalog is {info.Length} bytes, above the {options.MaxCatalogBytes} byte bound. "
                + $"目录为 {info.Length} 字节，超过 {options.MaxCatalogBytes} 字节上限。");
        }

        return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads one frame of the working copy. <para>读取工作副本中的一个帧。</para>
    /// </summary>
    /// <param name="options">Source bounds; only <see cref="AssetSourceOptions.MaxFrameBytes"/> applies.
    /// <para>源上限；只有 <see cref="AssetSourceOptions.MaxFrameBytes"/> 生效。</para></param>
    /// <param name="entry">Entry naming the frame to read. <para>指定要读取的帧的条目。</para></param>
    /// <param name="cancellationToken">Cancels the read. <para>取消读取。</para></param>
    /// <returns>The frame bytes exactly as stored. <para>与存储一致的帧字节。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="entry"/> is
    /// <see langword="null"/>. <para><paramref name="options"/> 或 <paramref name="entry"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="AssetSyncException">The frame is missing, escapes the root, or exceeds the frame bound.
    /// <para>帧缺失、超出根目录，或超过帧上限。</para></exception>
    public async Task<byte[]> GetFrameAsync(AssetSourceOptions options, AssetSourceEntry entry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(entry);
        var path = Path.GetFullPath(Path.Combine(_root, entry.FramePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = _root.EndsWith(Path.DirectorySeparatorChar) ? _root : _root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.StartsWith(prefix, comparison))
        {
            throw new AssetSyncException(AssetErrorCodes.PathRejected,
                $"The frame path '{entry.FramePath}' resolves outside '{_root}'. "
                + $"帧路径 '{entry.FramePath}' 解析后落在 '{_root}' 之外。");
        }

        if (!File.Exists(path))
        {
            throw new AssetSyncException(AssetErrorCodes.FrameMissing,
                $"The frame '{entry.FramePath}' of '{entry.Bundle}/{entry.Path}' is missing. "
                + $"资源 '{entry.Bundle}/{entry.Path}' 的帧 '{entry.FramePath}' 缺失。");
        }

        var info = new FileInfo(path);
        if (info.Length > options.MaxFrameBytes)
        {
            throw new AssetSyncException(AssetErrorCodes.DownloadFailed,
                $"The frame '{entry.FramePath}' is {info.Length} bytes, above the {options.MaxFrameBytes} byte bound. "
                + $"帧 '{entry.FramePath}' 为 {info.Length} 字节，超过 {options.MaxFrameBytes} 字节上限。");
        }

        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            StreamBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = new byte[checked((int)info.Length)];
        await input.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
        return bytes;
    }
}