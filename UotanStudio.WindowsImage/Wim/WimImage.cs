namespace UotanStudio.WindowsImage.Wim;

/// <summary>Describes a WIM or ESD image index. <para>描述 WIM 或 ESD 映像索引。</para></summary>
public sealed record WimImageInfo
{
    /// <summary>Gets the one-based image index. <para>获取从一开始的映像索引。</para></summary>
    public required int Index { get; init; }
    /// <summary>Gets the display name. <para>获取显示名称。</para></summary>
    public string? Name { get; init; }
    /// <summary>Gets the image description. <para>获取映像描述。</para></summary>
    public string? Description { get; init; }
    /// <summary>Gets the localized display name. <para>获取本地化显示名称。</para></summary>
    public string? DisplayName { get; init; }
    /// <summary>Gets the localized display description. <para>获取本地化显示描述。</para></summary>
    public string? DisplayDescription { get; init; }
    /// <summary>Gets the Windows edition identifier. <para>获取 Windows 版本标识。</para></summary>
    public string? EditionId { get; init; }
    /// <summary>Gets the processor architecture identifier. <para>获取处理器架构标识。</para></summary>
    public string? Architecture { get; init; }
    /// <summary>Gets the Windows build number. <para>获取 Windows 内部版本号。</para></summary>
    public int? Build { get; init; }
    /// <summary>Gets the primary language. <para>获取主要语言。</para></summary>
    public string? Language { get; init; }
    /// <summary>Gets the uncompressed image size. <para>获取未压缩映像大小。</para></summary>
    public long? Size { get; init; }
}

/// <summary>Defines bounded WIM image access. <para>定义有界 WIM 映像访问。</para></summary>
public interface IWimImage : IAsyncDisposable
{
    /// <summary>Gets whether this is an ESD container. <para>获取是否为 ESD 容器。</para></summary>
    bool IsEsd { get; }
    /// <summary>Lists image indexes without loading image contents. <para>列出映像索引且不加载映像内容。</para></summary>
    IAsyncEnumerable<WimImageInfo> EnumerateImagesAsync(CancellationToken cancellationToken = default);
}
