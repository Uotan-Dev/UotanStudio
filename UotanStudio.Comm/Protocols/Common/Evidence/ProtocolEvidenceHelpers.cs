namespace UotanStudio.Comm.Protocols.Common.Evidence;

/// <summary>
/// Factory and redaction helpers that keep evidence records bounded and free of secrets before they are stored,
/// serialised or written to a log.
/// <para>证据记录写入、序列化或写日志前，用本工厂与脱敏辅助器限制其长度并移除秘密，避免泄露敏感信息或放大日志。</para>
/// </summary>
/// <remarks>
/// Each bound is enforced on the original text: oversized input is cut to the first allowed characters and a visible
/// marker is appended. A redaction placeholder therefore survives a later truncation of a text that is already near
/// the bound. None of these helpers throws for null or oversized input; a null detail or summary stays null.
/// <para>每个上限都基于原始文本执行：超长输入截取允许的前缀并追加可见标记，因此接近上限文本中的脱敏占位符在后续
/// 截断时仍会保留。辅助器对 null 与超长输入都不抛异常；null 的详情或摘要保持 null。</para>
/// </remarks>
public static class ProtocolEvidenceHelpers
{
    /// <summary>Maximum number of characters retained in a bounded detail string.<para>有界详情字符串保留的最大字符数。</para></summary>
    public const int MaxDetailCharacters = 512;

    /// <summary>Maximum number of characters retained in a bounded raw response hex string.<para>有界原始响应十六进制字符串保留的最大字符数。</para></summary>
    public const int MaxRawResponseHexCharacters = 256;

    /// <summary>Maximum number of characters retained in a redacted command summary.<para>脱敏命令摘要保留的最大字符数。</para></summary>
    public const int MaxCommandSummaryCharacters = 256;

    /// <summary>Placeholder that replaces a detected secret in a redacted command summary.<para>脱敏命令摘要中用于替换检测到的秘密的占位符。</para></summary>
    public const string RedactionPlaceholder = "***";

    private const string TruncationMarker = "...[truncated]";

    private static readonly string[] SecretArguments =
    [
        "--password",
        "-p",
        "--token",
        "--secret",
        "--key",
        "--api-key",
        "--auth",
        "--signature",
        "--sign"
    ];

    /// <summary>
    /// Creates a <see cref="ProtocolEvidence"/> record whose detail and raw response hex are bounded to
    /// <paramref name="maxDetailCharacters"/> and <paramref name="maxRawResponseHexCharacters"/> characters.
    /// <para>创建 <see cref="ProtocolEvidence"/> 记录，其详情与原始响应十六进制分别被限制在
    /// <paramref name="maxDetailCharacters"/> 与 <paramref name="maxRawResponseHexCharacters"/> 个字符以内。</para>
    /// </summary>
    /// <param name="protocol">Protocol identifier stored verbatim.<para>原样存储的协议标识。</para></param>
    /// <param name="phase">Phase name stored verbatim.<para>原样存储的阶段名。</para></param>
    /// <param name="outcome">Observed outcome of the phase.<para>该阶段的观测结果。</para></param>
    /// <param name="detail">Optional unbounded detail text; a null value stays null.
    /// <para>可选的不限长详情文本；null 值保持 null。</para></param>
    /// <param name="rawResponseHex">Optional unbounded hex response; a null value stays null.
    /// <para>可选的不限长十六进制响应；null 值保持 null。</para></param>
    /// <param name="maxDetailCharacters">Maximum detail characters; must be at least <c>1</c>.
    /// <para>详情最大字符数；必须至少为 <c>1</c>。</para></param>
    /// <param name="maxRawResponseHexCharacters">Maximum hex characters; must be at least <c>1</c>.
    /// <para>十六进制最大字符数；必须至少为 <c>1</c>。</para></param>
    /// <returns>A bounded evidence record; when a value is truncated its tail carries <c>...[truncated]</c>.
    /// <para>有界证据记录；值被截断时其尾部带有 <c>...[truncated]</c> 标记。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException">A maximum is less than <c>1</c>.
    /// <para>某个最大值小于 <c>1</c>。</para></exception>
    public static ProtocolEvidence CreateBounded(
        string protocol,
        string phase,
        CommandOutcomeKind outcome,
        string? detail = null,
        string? rawResponseHex = null,
        int maxDetailCharacters = MaxDetailCharacters,
        int maxRawResponseHexCharacters = MaxRawResponseHexCharacters)
    {
        ValidateBound(maxDetailCharacters, nameof(maxDetailCharacters));
        ValidateBound(maxRawResponseHexCharacters, nameof(maxRawResponseHexCharacters));

        return new ProtocolEvidence
        {
            Protocol = protocol,
            Phase = phase,
            Outcome = outcome,
            Detail = Truncate(detail, maxDetailCharacters),
            RawResponseHex = Truncate(rawResponseHex, maxRawResponseHexCharacters)
        };
    }

    /// <summary>
    /// Produces a bounded, loc-neutral command summary: arguments that carry credentials are replaced before the
    /// text is cut to <paramref name="maxChars"/>.
    /// <para>生成有界的本地化无关命令摘要：先替换携带凭据的参数，再把文本截断到 <paramref name="maxChars"/> 个字符。</para>
    /// </summary>
    /// <param name="command">Untrusted command text; a null value returns <see langword="null"/>.
    /// <para>不可信的命令文本；null 时返回 <see langword="null"/>。</para></param>
    /// <param name="maxChars">Maximum retained characters; must be at least <c>1</c>.
    /// <para>保留的最大字符数；必须至少为 <c>1</c>。</para></param>
    /// <returns>A redacted and bounded summary, or <see langword="null"/> when <paramref name="command"/> is null.
    /// <para>脱敏且有界的摘要；<paramref name="command"/> 为 null 时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxChars"/> is less than <c>1</c>.
    /// <para><paramref name="maxChars"/> 小于 <c>1</c>。</para></exception>
    public static string? RedactCommandSummary(string? command, int maxChars = MaxCommandSummaryCharacters)
    {
        if (command is null)
        {
            return null;
        }

        ValidateBound(maxChars, nameof(maxChars));
        return Truncate(ReplaceSecrets(command), maxChars);
    }

    private static void ValidateBound(int max, string parameterName)
    {
        if (max < 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, max, "The bound must be at least 1. 上限必须至少为 1。");
        }
    }

    private static string ReplaceSecrets(string command)
    {
        var tokens = command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < tokens.Length; i++)
        {
            foreach (var secret in SecretArguments)
            {
                if (string.Equals(tokens[i], secret, StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < tokens.Length)
                    {
                        tokens[i + 1] = RedactionPlaceholder;
                    }

                    tokens[i] = RedactionPlaceholder;
                    break;
                }

                if (tokens[i].StartsWith(secret + "=", StringComparison.OrdinalIgnoreCase))
                {
                    tokens[i] = string.Concat(secret, "=", RedactionPlaceholder);
                    break;
                }
            }
        }

        return string.Join(' ', tokens);
    }

    private static string? Truncate(string? value, int max)
    {
        if (value is null || value.Length <= max)
        {
            return value;
        }

        if (max <= TruncationMarker.Length)
        {
            return TruncationMarker[..max];
        }

        return string.Concat(value.AsSpan(0, max - TruncationMarker.Length), TruncationMarker);
    }
}