namespace UotanStudio.FileSystem.F2fs.Planner;

internal static class F2fsPlannerEncoding
{
    internal const ushort Utf8 = F2fsPlannerConstants.EncodingUtf8;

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