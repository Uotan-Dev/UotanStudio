namespace UotanStudio.FileSystem.Metadata;

internal enum SelinuxLookupStatus
{
    /// <summary>A rule matched and produced a security context.
    /// <para>规则命中并产生了安全上下文。</para></summary>
    Found,

    /// <summary>No rule matched; the result carries <c>ENOENT</c>.
    /// <para>没有规则命中；结果携带 <c>ENOENT</c>。</para></summary>
    NoMatch,

    /// <summary>The winning rule carries <c>&lt;&lt;none&gt;&gt;</c>; the result carries <c>ENOENT</c>.
    /// <para>命中的规则携带 <c>&lt;&lt;none&gt;&gt;</c>；结果携带 <c>ENOENT</c>。</para></summary>
    Excluded,

    /// <summary>The key is null or empty; the result carries <c>EINVAL</c>.
    /// <para>键为 null 或空串；结果携带 <c>EINVAL</c>。</para></summary>
    InvalidKey,

    /// <summary>The regular expression could not be compiled (<c>EINVAL</c>) or the match engine timed out
    /// (<c>ENOENT</c>).
    /// <para>正则在命中该规则时无法编译（<c>EINVAL</c>），或匹配引擎超时（<c>ENOENT</c>）。</para></summary>
    Error,
}

internal readonly record struct SelinuxLookupResult
{
    internal const int Enoent = 2;

    internal const int Einval = 22;

    private SelinuxLookupResult(SelinuxLookupStatus status, string? label, int errno, string? diagnostic)
    {
        Status = status;
        Label = label;
        Errno = errno;
        Diagnostic = diagnostic;
    }

    internal SelinuxLookupStatus Status { get; }

    internal string? Label { get; }

    internal int Errno { get; }

    internal string? Diagnostic { get; }

    internal bool IsFound => Status == SelinuxLookupStatus.Found;

    /// <summary>Creates a found result. <para>创建命中结果。</para></summary>
    /// <param name="label">Winning context. <para>命中的上下文。</para></param>
    /// <returns>The result. <para>结果。</para></returns>
    internal static SelinuxLookupResult Found(string label) => new(SelinuxLookupStatus.Found, label, 0, null);

    /// <summary>Creates a miss result. <para>创建未命中结果。</para></summary>
    /// <returns>The result. <para>结果。</para></returns>
    internal static SelinuxLookupResult NoMatch() => new(SelinuxLookupStatus.NoMatch, null, Enoent, null);

    /// <summary>Creates an excluded (<c>&lt;&lt;none&gt;&gt;</c>) result. <para>创建排除（<c>&lt;&lt;none&gt;&gt;</c>）结果。</para></summary>
    /// <returns>The result. <para>结果。</para></returns>
    internal static SelinuxLookupResult Excluded() => new(SelinuxLookupStatus.Excluded, null, Enoent, null);

    /// <summary>Creates an invalid-key result. <para>创建非法键结果。</para></summary>
    /// <returns>The result. <para>结果。</para></returns>
    internal static SelinuxLookupResult InvalidKey() => new(SelinuxLookupStatus.InvalidKey, null, Einval, null);

    /// <summary>Creates a match-engine error result. <para>创建匹配引擎错误结果。</para></summary>
    /// <param name="diagnostic">Failure description. <para>失败描述。</para></param>
    /// <param name="errno">Error number; <c>EINVAL</c> for a compile failure and <c>ENOENT</c> for a match timeout.
    /// <para>错误号；编译失败为 <c>EINVAL</c>，匹配超时为 <c>ENOENT</c>。</para></param>
    /// <returns>The result. <para>结果。</para></returns>
    internal static SelinuxLookupResult Error(string diagnostic, int errno = Enoent) => new(SelinuxLookupStatus.Error, null, errno, diagnostic);
}