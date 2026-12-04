namespace UotanStudio.Assets;

/// <summary>
/// Locates the remote asset repository and bounds every transfer that <see cref="AssetSyncService"/> performs.
/// <para>描述远程资源仓库的位置，并约束 <see cref="AssetSyncService"/> 执行的每次传输。</para>
/// </summary>
/// <remarks>
/// Defaults target <c>uotan-dev/uotanstudio.assets</c> at <c>main</c> with the catalog at <c>index.json</c>.
/// <see cref="Validate"/> is idempotent; the synchronization service and the HTTP transport call it before any
/// request leaves the process.
/// <para>默认指向 <c>uotan-dev/uotanstudio.assets</c> 的 <c>main</c> 分支，目录文件为 <c>index.json</c>。
/// <see cref="Validate"/> 可重复调用；同步服务与 HTTP 传输在发出任何请求之前都会调用它。</para>
/// </remarks>
public sealed class AssetSourceOptions
{
    private const long DefaultMaxCatalogBytes = 4L * 1024 * 1024;

    private const long DefaultMaxFrameBytes = 256L * 1024 * 1024;

    private const long MaximumCatalogBytes = 16L * 1024 * 1024;

    private const long MaximumFrameBytes = 1024L * 1024 * 1024;

    private const int MaximumRepositorySegmentLength = 100;

    private const int MaximumRefLength = 256;

    private const int MaximumRelativePathLength = 512;

    private const int MaximumRelativePathSegmentLength = 128;

    private const int MaximumVersionLength = 64;

    /// <summary>GitHub owner or organization hosting the asset repository.
    /// <para>托管资源仓库的 GitHub 用户或组织。</para>
    /// </summary>
    public string Owner { get; set; } = "uotan-dev";

    /// <summary>Repository name below <see cref="Owner"/>. <para><see cref="Owner"/> 下的仓库名。</para></summary>
    public string Repository { get; set; } = "uotanstudio.assets";

    /// <summary>Branch, tag or commit the catalog and frames are read from.
    /// <para>读取目录与帧所用分支、标签或提交。</para>
    /// </summary>
    public string Ref { get; set; } = "main";

    /// <summary>Path of the catalog inside the repository, for example <c>index.json</c>.
    /// <para>目录文件在仓库内的路径，例如 <c>index.json</c>。</para>
    /// </summary>
    public string IndexPath { get; set; } = "index.json";

    /// <summary>Inclusive cap on the catalog response, in bytes; the default is 4 MiB.
    /// <para>目录响应的含上限字节数；默认为 4 MiB。</para>
    /// </summary>
    public long MaxCatalogBytes { get; set; } = DefaultMaxCatalogBytes;

    /// <summary>Inclusive cap on one frame response, in bytes; the default is 256 MiB.
    /// <para>单个帧响应的含上限字节数；默认为 256 MiB。</para>
    /// </summary>
    public long MaxFrameBytes { get; set; } = DefaultMaxFrameBytes;

    /// <summary>Whether the transport may try the mirrors <c>UotanStudio.Net</c> enumerates before giving up.
    /// <para>传输实现是否可以在放弃之前尝试 <c>UotanStudio.Net</c> 枚举的镜像。</para>
    /// </summary>
    public bool EnableMirrors { get; set; } = true;

    /// <summary>Upper bound for one HTTP attempt, applied to each candidate source separately; the default is 30
    /// seconds. <para>单次 HTTP 尝试的上限，按每个候选源分别生效；默认为 30 秒。</para>
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Source version the caller expects, or <see langword="null"/> to accept any catalog version.
    /// <para>调用方期望的 sourceVersion；为 <see langword="null"/> 时接受任意目录版本。</para>
    /// </summary>
    public string? ExpectedSourceVersion { get; set; }

    /// <summary>Source revision the caller expects, or <see langword="null"/> to accept any catalog revision.
    /// <para>调用方期望的 sourceRevision；为 <see langword="null"/> 时接受任意目录修订。</para>
    /// </summary>
    public int? ExpectedSourceRevision { get; set; }

    /// <summary>Whether <see cref="AssetUpdateService"/> may replace a payload with an older remote version; the default
    /// keeps the newer local version. <para><see cref="AssetUpdateService"/> 是否可以用更旧的远程版本替换本地负载；
    /// 默认保留较新的本地版本。</para>
    /// </summary>
    public bool ForceDowngrade { get; set; }

    /// <summary>Checks every option and rejects values that cannot describe a safe remote read.
    /// <para>检查全部选项，拒绝无法描述安全远程读取的值。</para>
    /// </summary>
    /// <exception cref="ArgumentException">A name, ref, path or expected version is unusable.
    /// <para>名称、ref、路径或期望版本不可用。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A byte bound or the timeout lies outside its accepted range.
    /// <para>字节上限或超时超出可接受范围。</para></exception>
    public void Validate()
    {
        if (!IsUsableSegment(Owner, MaximumRepositorySegmentLength) || !IsUsableSegment(Repository, MaximumRepositorySegmentLength))
        {
            throw new ArgumentException(
                "AssetSourceOptions requires an owner and repository made of ASCII letters, digits, '-', '_' or '.'. "
                + "资源源选项的 owner 与 repository 只能由 ASCII 字母、数字、'-'、'_' 或 '.' 组成。");
        }

        if (!IsUsableRef(Ref))
        {
            throw new ArgumentException(
                "AssetSourceOptions requires a ref without empty segments, backslashes or '..'. "
                + "资源源选项的 ref 不能包含空段、反斜杠或 '..'。");
        }

        if (!IsUsableRelativePath(IndexPath))
        {
            throw new ArgumentException(
                "AssetSourceOptions requires a relative catalog path without '..', a drive or a rooted form. "
                + "资源源选项的目录路径必须是相对路径，且不含 '..'、盘符或根路径形式。");
        }

        if (MaxCatalogBytes is <= 0 or > MaximumCatalogBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxCatalogBytes), MaxCatalogBytes,
                $"MaxCatalogBytes must be positive and at most {MaximumCatalogBytes}. "
                + $"MaxCatalogBytes 必须为正且不超过 {MaximumCatalogBytes}。");
        }

        if (MaxFrameBytes is <= 0 or > MaximumFrameBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxFrameBytes), MaxFrameBytes,
                $"MaxFrameBytes must be positive and at most {MaximumFrameBytes}. "
                + $"MaxFrameBytes 必须为正且不超过 {MaximumFrameBytes}。");
        }

        if (RequestTimeout <= TimeSpan.Zero || RequestTimeout > TimeSpan.FromMinutes(10))
        {
            throw new ArgumentOutOfRangeException(nameof(RequestTimeout), RequestTimeout,
                "RequestTimeout must be positive and at most 10 minutes. RequestTimeout 必须为正且不超过 10 分钟。");
        }

        if (ExpectedSourceVersion is { } expectedVersion && !IsUsableVersion(expectedVersion))
        {
            throw new ArgumentException(
                "AssetSourceOptions requires ExpectedSourceVersion to be non-empty, at most 64 characters and free of control characters. "
                + "资源源选项的 ExpectedSourceVersion 必须非空、不超过 64 字符且不含控制字符。");
        }

        if (ExpectedSourceRevision is { } expectedRevision && expectedRevision < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ExpectedSourceRevision), expectedRevision,
                "ExpectedSourceRevision must be at least 1. ExpectedSourceRevision 至少为 1。");
        }
    }

    private static bool IsUsableSegment(string? value, int maximumLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maximumLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.'))
            {
                return false;
            }
        }

        return value is not ("." or "..");
    }

    private static bool IsUsableRef(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaximumRefLength
            || value[0] == '/' || value[^1] == '/'
            || value.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in value.Split('/'))
        {
            if (!IsUsableSegment(segment, MaximumRefLength) || segment is ".")
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUsableRelativePath(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaximumRelativePathLength
            || value[0] == '/' || value[^1] == '/'
            || value.Contains("//", StringComparison.Ordinal)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var segment in value.Split('/'))
        {
            if (segment.Length is 0 or > MaximumRelativePathSegmentLength || segment is "." or ".."
                || char.IsWhiteSpace(segment[0]) || char.IsWhiteSpace(segment[^1]))
            {
                return false;
            }

            foreach (var character in segment)
            {
                if (char.IsControl(character) || character is '<' or '>' or '"' or '|' or '?' or '*' or '\\')
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static bool IsUsableVersion(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumVersionLength || value != value.Trim())
        {
            return false;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }
}