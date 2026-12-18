namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Parses filename encoding text of the form <c>encoding[:flag,...]</c> into <c>s_encoding</c> and <c>s_encoding_flags</c> values.
/// <para>把 <c>encoding[:flag,...]</c> 形式的文件名编码文本解析为 <c>s_encoding</c> 与 <c>s_encoding_flags</c> 取值。</para>
/// </summary>
internal static class F2fsPlannerEncoding
{
    /// <summary>The only supported encoding: <c>utf8</c> (id 1). <para>唯一支持的编码：<c>utf8</c>（id 1）。</para></summary>
    internal const ushort Utf8 = F2fsPlannerConstants.EncodingUtf8;

    /// <summary>The <c>strict</c> flag (<c>F2FS_ENC_STRICT_MODE_FL</c> = 1). <para><c>strict</c> 标志（<c>F2FS_ENC_STRICT_MODE_FL</c> = 1）。</para></summary>
    internal const ushort StrictModeFlag = F2fsPlannerConstants.EncodingStrictModeFlag;

    /// <summary>
    /// Parses <c>utf8</c> or <c>utf8:strict[,nostrict...]</c> into the encoding id and flags.
    /// <para>把 <c>utf8</c> 或 <c>utf8:strict[,nostrict...]</c> 解析为编码 id 与标志。</para>
    /// </summary>
    /// <param name="text">Encoding text such as <c>utf8</c> or <c>utf8:strict</c>. <para>编码文本，例如 <c>utf8</c> 或 <c>utf8:strict</c>。</para></param>
    /// <returns>The encoding id and the resolved flag word. <para>编码 id 与解析后的标志字。</para></returns>
    /// <exception cref="FileSystemUnsupportedFeatureException">The encoding name or one of the flags is unknown.
    /// <para>编码名称或某个标志未知。</para></exception>
    internal static (ushort Encoding, ushort Flags) Parse(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var separator = text.IndexOf(':');
        var name = separator < 0 ? text : text[..separator];
        if (!string.Equals(name, "utf8", StringComparison.Ordinal))
        {
            throw new FileSystemUnsupportedFeatureException($"Unknown F2FS filename encoding '{name}'.");
        }

        var flags = (ushort)0;
        if (separator >= 0 && separator + 1 < text.Length)
        {
            foreach (var token in text[(separator + 1)..].Split([',', ':'], StringSplitOptions.RemoveEmptyEntries))
            {
                var negate = token.StartsWith("no", StringComparison.Ordinal);
                var flagName = negate ? token[2..] : token;
                if (!string.Equals(flagName, "strict", StringComparison.Ordinal))
                {
                    throw new FileSystemUnsupportedFeatureException($"Unknown F2FS filename encoding flag '{flagName}'.");
                }

                if (negate)
                {
                    flags &= unchecked((ushort)~StrictModeFlag);
                }
                else
                {
                    flags |= StrictModeFlag;
                }
            }
        }

        return (Utf8, flags);
    }
}