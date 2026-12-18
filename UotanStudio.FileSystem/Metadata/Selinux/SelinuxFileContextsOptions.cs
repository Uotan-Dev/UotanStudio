namespace UotanStudio.FileSystem.Metadata;

/// <summary>
/// Options controlling how <see cref="SelinuxFileContexts"/> loads file-contexts files.
/// <para>控制 <see cref="SelinuxFileContexts"/> 加载 file_contexts 文件的选项。</para>
/// </summary>
internal sealed class SelinuxFileContextsOptions
{
    /// <summary>
    /// Gets a value indicating whether duplicate specifications and invalid regex syntax are rejected while
    /// loading. The same regex is a duplicate when both entries carry the same type mode or at least one leaves the
    /// type unrestricted.
    /// <para>指示加载时是否拒绝重复规则与非法正则。同一正则在两条规则类型相同或至少一条未限定类型时构成重复。</para>
    /// </summary>
    internal bool Validate { get; init; }

    /// <summary>
    /// Gets a value indicating whether the optional <c>.homedirs</c> and <c>.local</c> sidecars beside the first
    /// path are skipped; when disabled, sidecars that exist are loaded.
    /// <para>指示是否跳过首个路径旁可选的 <c>.homedirs</c> 与 <c>.local</c> 附属文件；关闭时加载存在的附属文件。</para>
    /// </summary>
    internal bool BaseOnly { get; init; }

    /// <summary>
    /// Gets an optional first-component prefix that silently discards rules whose fixed stem does not start with
    /// it. Rules without a fixed stem are always kept.
    /// <para>可选的路径首段前缀，静默丢弃固定前缀不匹配的规则；没有固定前缀的规则始终保留。</para>
    /// </summary>
    internal string? Subset { get; init; }
}