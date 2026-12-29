using System.Numerics;
using System.Text.RegularExpressions;

namespace UotanStudio.FileSystem.Erofs.Planner;

internal readonly record struct ErofsCompressHint(int PclusterBlocks, uint ConfigurationIndex)
{
    internal bool Disabled => PclusterBlocks == 0;
}

internal sealed class ErofsCompressHintTable
{
    private const int MaxCompressConfigurations = 4;

    private readonly Rule[] _rules;

    private ErofsCompressHintTable(Rule[] rules, int maximumPclusterBlocks)
    {
        _rules = rules;
        MaximumPclusterBlocks = maximumPclusterBlocks;
    }

    internal static ErofsCompressHintTable Empty { get; } = new([], 0);

    internal bool IsEmpty => _rules.Length == 0;

    internal int MaximumPclusterBlocks { get; }

    /// <summary>
    /// Parses and compiles the requested rule lines.
    /// <para>解析并编译请求的规则行。</para>
    /// </summary>
    /// <param name="lines">One rule line per entry, or <see langword="null"/> for none.
    /// <para>每条一项的规则行；无则为 <see langword="null"/>。</para></param>
    /// <param name="options">Options whose build warnings receive every rejected rule and whose block size decides
    /// the physical cluster geometry. <para>接收每条被拒规则的构建期警告、并提供决定物理簇几何的块大小的选项。</para>
    /// </param>
    /// <param name="currentPclusterBlocks">Build maximum pcluster in blocks before the rules, which the warning
    /// about a raise compares against (<c>params-&gt;pclusterblks_max</c>).
    /// <para>规则生效前的构建最大 pcluster 块数，提升警告以它作比较（<c>params-&gt;pclusterblks_max</c>）。</para>
    /// </param>
    /// <param name="configuredConfigurations">Number of compression configurations the build configured, which is
    /// the count a rule's index must stay below (<c>params-&gt;z_paramsets</c>).
    /// <para>本次构建已配置的压缩配置数量，规则下标必须小于它（<c>params-&gt;z_paramsets</c>）。</para></param>
    /// <param name="table">The compiled table, or <see cref="Empty"/> when no rule was accepted.
    /// <para>编译后的表；没有规则被接受时为 <see cref="Empty"/>。</para></param>
    /// <returns><see cref="ErofsPlannerStatus.Success"/>, or <see cref="ErofsPlannerStatus.InvalidArgument"/> when a
    /// line names no pattern or an unconfigured compression configuration, which also fails the build.
    /// <para><see cref="ErofsPlannerStatus.Success"/>；某行未给出模式或指名未配置的压缩配置时为
    /// <see cref="ErofsPlannerStatus.InvalidArgument"/>，这两种情况都会让构建失败。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.
    /// <para><paramref name="options"/> 为 <see langword="null"/>。</para></exception>
    internal static int Load(IReadOnlyList<string>? lines, ErofsOptions options, int currentPclusterBlocks,
        int configuredConfigurations, out ErofsCompressHintTable table)
    {
        table = Empty;
        if (lines is not { Count: > 0 })
        {
            return ErofsPlannerStatus.Success;
        }

        ArgumentNullException.ThrowIfNull(options);
        var blockSize = options.BlockSize;
        if (blockSize <= 0 || (1 << BitOperations.Log2((uint)blockSize)) != blockSize)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        var blockBits = BitOperations.Log2((uint)blockSize);
        var rules = new List<Rule>();
        var maximum = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index] ?? string.Empty;
            if (IsSkipped(line))
            {
                continue;
            }

            var lineNumber = index + 1;
            var position = 0;
            var sizeText = NextToken(line, ref position, "\t ");
            if (sizeText is null)
            {
                continue;
            }

            var algorithmText = NextToken(line, ref position, "\n\t ");
            var pattern = NextToken(line, ref position, "\n");
            if (pattern is null)
            {
                pattern = algorithmText;
                algorithmText = null;
            }

            if (string.IsNullOrEmpty(pattern))
            {
                options.AddBuildWarning(
                    $"EROFS compress hint at line {lineNumber} names no match pattern, so the hints file cannot be "
                    + "loaded.");
                return ErofsPlannerStatus.NotSupported;
            }

            uint configurationIndex = 0;
            if (!string.IsNullOrEmpty(algorithmText))
            {
                configurationIndex = unchecked((uint)Atoi(algorithmText));
                if (configurationIndex >= MaxCompressConfigurations
                    || configurationIndex >= (uint)configuredConfigurations)
                {
                    options.AddBuildWarning(
                        $"EROFS compress hint at line {lineNumber} names compression configuration "
                        + $"'{algorithmText}', which this build does not configure.");
                    return ErofsPlannerStatus.NotSupported;
                }
            }

            var pclusterSize = unchecked((uint)Atoi(sizeText));
            if (pclusterSize % (uint)blockSize != 0)
            {
                options.AddBuildWarning(
                    $"EROFS compress hint at line {lineNumber} names a {pclusterSize}-byte physical cluster size "
                    + $"that is not a multiple of the {blockSize}-byte block size; the entry was skipped.");
                continue;
            }

            Regex compiled;
            try
            {
                compiled = new Regex(ErofsExclusions.TranslatePosixPattern(pattern),
                    RegexOptions.CultureInvariant);
            }
            catch (ArgumentException error)
            {
                options.AddBuildWarning(
                    $"EROFS compress hint at line {lineNumber} has pattern '{pattern}' that is not a usable regular "
                    + $"expression: {error.Message} The entry was skipped.");
                continue;
            }

            var pclusterBlocks = (int)(pclusterSize >> blockBits);
            rules.Add(new Rule(compiled, pclusterBlocks, configurationIndex));
            if (pclusterBlocks > maximum)
            {
                maximum = pclusterBlocks;
            }
        }

        if (maximum > currentPclusterBlocks)
        {
            options.AddBuildWarning(
                $"EROFS compress hints update the maximum pcluster size to {maximum} blocks.");
        }

        table = rules.Count == 0
            ? new ErofsCompressHintTable([], maximum)
            : new ErofsCompressHintTable([.. rules], maximum);
        return ErofsPlannerStatus.Success;
    }

    /// <summary>
    /// Reports whether any rule matches one image-relative path and returns the first match.
    /// <para>判断是否有规则命中某个镜像内相对路径并返回首个命中。</para>
    /// </summary>
    /// <param name="imagePath">Image-relative path: no leading slash,
    /// <c>/</c> separators, or <see langword="null"/> for an unknown path.
    /// <para>镜像内相对路径：没有前导斜杠、以 <c>/</c> 分隔；未知路径为
    /// <see langword="null"/>。</para></param>
    /// <param name="hint">The first matching rule's outcome, or the default value when none matches.
    /// <para>首个命中规则的结果；无命中时为默认值。</para></param>
    /// <returns><see langword="true"/> when a rule matched.
    /// <para>有规则命中时为 <see langword="true"/>。</para></returns>
    internal bool TryMatch(string? imagePath, out ErofsCompressHint hint)
    {
        hint = default;
        var path = imagePath ?? string.Empty;
        foreach (var rule in _rules)
        {
            if (rule.Pattern.IsMatch(path))
            {
                hint = new ErofsCompressHint(rule.PclusterBlocks, rule.ConfigurationIndex);
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a line is skipped without being parsed: empty, a comment, or a newline-only line.
    /// <para>该行是否不经解析就被跳过：空行、注释行或仅换行的行。</para></summary>
    private static bool IsSkipped(string line)
        => line.Length == 0 || line[0] == '#' || line[0] == '\n' || line == "\r";

    /// <summary>
    /// Returns the next token, advancing the saved position: delimiters are skipped, the token ends at the
    /// next delimiter, and the position resumes one character past it so a shorter delimiter set in the
    /// following call does not re-skip that character.
    /// <para>返回下一个记号并推进保存位置：跳过分隔符，记号在下一个分隔符处结束，位置从该字符之后继续，
    /// 因此后续调用使用更短的分隔符集时不会再次跳过该字符。</para>
    /// </summary>
    /// <param name="text">Line being tokenized. <para>待切分的行。</para></param>
    /// <param name="position">Saved position; set past the returned token or to the line end when none remains.
    /// <para>保存位置；返回记号之后更新，无记号时更新为行尾。</para></param>
    /// <param name="delimiters">Characters that separate this token. <para>分隔本记号集的字符。</para></param>
    /// <returns>The token, or <see langword="null"/> when no token remains.
    /// <para>记号；没有剩余记号时为 <see langword="null"/>。</para></returns>
    private static string? NextToken(string text, ref int position, ReadOnlySpan<char> delimiters)
    {
        if (position < 0 || position >= text.Length)
        {
            position = text.Length;
            return null;
        }

        var index = position;
        while (index < text.Length && delimiters.IndexOf(text[index]) >= 0)
        {
            index++;
        }

        if (index >= text.Length)
        {
            position = text.Length;
            return null;
        }

        var start = index;
        while (index < text.Length && delimiters.IndexOf(text[index]) < 0)
        {
            index++;
        }

        var token = text[start..index];
        position = index < text.Length ? index + 1 : text.Length;
        return token;
    }

    /// <summary>
    /// Reads the leading integer of a field: optional blanks and sign, then digits, stopping at the first other
    /// character and saturating instead of overflowing.
    /// <para>读取字段开头的整数：可选空白与符号，随后是数字，遇到其他字符即停止，并在溢出处饱和而不回绕。</para>
    /// </summary>
    /// <param name="text">Field text. <para>字段文本。</para></param>
    /// <returns>The parsed value, or zero when the field starts with no digit.
    /// <para>解析结果；字段开头没有数字时为零。</para></returns>
    private static int Atoi(string text)
    {
        var index = 0;
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        var negative = false;
        if (index < text.Length && text[index] is '+' or '-')
        {
            negative = text[index] == '-';
            index++;
        }

        var limit = negative ? (long)int.MaxValue + 1 : int.MaxValue;
        var value = 0L;
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            value = Math.Min((value * 10) + (text[index] - '0'), limit);
            index++;
        }

        return (int)(negative ? -value : value);
    }

    private sealed class Rule
    {
        /// <summary>Creates one rule from its compiled pattern and selected settings.
        /// <para>由已编译模式与选定设置创建一条规则。</para></summary>
        internal Rule(Regex pattern, int pclusterBlocks, uint configurationIndex)
        {
            Pattern = pattern;
            PclusterBlocks = pclusterBlocks;
            ConfigurationIndex = configurationIndex;
        }

        internal Regex Pattern { get; }

        internal int PclusterBlocks { get; }

        internal uint ConfigurationIndex { get; }
    }
}