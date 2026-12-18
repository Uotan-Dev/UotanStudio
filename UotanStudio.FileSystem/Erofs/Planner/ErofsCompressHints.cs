using System.Numerics;
using System.Text.RegularExpressions;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// One match of the compress-hints table: the physical cluster size in blocks the first matching rule
/// selects, and the compression-configuration index that rule names.
/// <para>提示表的一次命中：首个命中规则选定的物理簇块数，以及该规则指名的压缩配置下标
/// 。</para>
/// </summary>
/// <param name="PclusterBlocks">Physical cluster size in blocks; zero keeps the file unencoded.
/// <para>以块计的物理簇大小；为零表示该文件不压缩。</para></param>
/// <param name="ConfigurationIndex">Compression-configuration index the rule names (the configuration record
/// number). <para>规则指名的压缩配置下标（配置记录编号）。</para></param>
internal readonly record struct ErofsCompressHint(int PclusterBlocks, uint ConfigurationIndex)
{
    /// <summary>Whether the matching rule keeps the file out of the compression module.
    /// <para>命中的规则是否让该文件不进入压缩模块。</para></summary>
    /// <value><see langword="true"/> when the rule named a zero physical cluster size, which is how
    /// an uncompressible file is reported.
    /// <para>规则给出的物理簇大小为零时为 <see langword="true"/>，这正是报告文件不可压缩的方式。</para></value>
    internal bool Disabled => PclusterBlocks == 0;
}

/// <summary>
/// The compiled compress-hint rules and their per-file lookup. <see cref="Load"/> parses one rule per line into an
/// ordered list and reports the largest size any accepted rule names, which the image builder then raises the build
/// maximum pcluster to; <see cref="TryMatch"/> returns the first rule whose POSIX extended regular expression matches
/// a file's image-relative path, which decides that file's pcluster size and configuration, and a zero size means the
/// file is not compressed at all.
/// <para>已编译的压缩提示规则及其逐文件查找。<see cref="Load"/> 按行解析成有序规则表，并报告任何被接受规则指名的
/// 最大尺寸，由装配层据此提升本次构建的最大 pcluster；<see cref="TryMatch"/> 返回首个 POSIX 扩展正则命中文件
/// 镜像内相对路径的规则，它决定该文件的 pcluster 大小与压缩配置，而大小为零表示该文件完全不压缩。</para>
/// </summary>
/// <remarks>
/// <para>The line grammar is a blank-delimited one: a line whose first byte is <c>#</c> or a newline is skipped, the
/// first blank-delimited field is the physical cluster size, an optional second field is the
/// compression-configuration index, and the rest of the line is the pattern. Trailing blanks therefore stay part of
/// the pattern, and the last field is what the pattern list is matched against. A rule whose pattern is missing or
/// whose configuration index is not configured fails the load; a rule whose physical cluster size is not a multiple
/// of the block size or whose pattern the engine rejects is recorded as a build warning and skipped, and the
/// remaining rules still apply.</para>
/// <para>行文法即按空白切分字段的文法：首个字节为 <c>#</c> 或换行的行被跳过，首个空白分隔字段是物理簇大小，
/// 可选的第二字段是压缩配置下标，行的其余部分是模式。因此行尾空白仍是模式的一部分，而模式所比较的正是最后这个
/// 字段。模式缺失或压缩配置下标未被配置的规则让载入失败；物理簇大小不是块大小整数倍、或模式被引擎拒绝的规则记为
/// 构建期警告并跳过，其余规则继续生效。</para>
/// <para>The table takes lines, not a file: the caller delivers one entry per input line, so chunking of a very long
/// line by a fixed read buffer is outside its scope. A line made only of blanks is skipped because it has no first
/// field to parse.</para>
/// <para>本表接收行而不是文件：调用方按输入行逐条给出，因此超长行被固定读取缓冲切分的形态不在其范围内。
/// 仅由空白组成的行没有首个字段可解析，因此被跳过。</para>
/// </remarks>
internal sealed class ErofsCompressHintTable
{
    /// <summary>Largest number of compression configurations the format names.
    /// <para>格式能够表明的最大压缩配置数量。</para></summary>
    private const int MaxCompressConfigurations = 4;

    private readonly Rule[] _rules;

    private ErofsCompressHintTable(Rule[] rules, int maximumPclusterBlocks)
    {
        _rules = rules;
        MaximumPclusterBlocks = maximumPclusterBlocks;
    }

    /// <summary>A table without rules, usable where no hint was requested.
    /// <para>不含规则的表，在没有请求提示时使用。</para></summary>
    internal static ErofsCompressHintTable Empty { get; } = new([], 0);

    /// <summary>Whether no usable rule was supplied.
    /// <para>是否没有提供任何可用规则。</para></summary>
    /// <value><see langword="true"/> when every line was skipped or none was supplied.
    /// <para>所有行都被跳过或未提供任何行时为 <see langword="true"/>。</para></value>
    internal bool IsEmpty => _rules.Length == 0;

    /// <summary>Largest physical cluster size in blocks any accepted rule names, or zero without rules.
    /// <para>任何被接受规则指名的最大物理簇块数；没有规则时为零。</para></summary>
    /// <value>The build maximum pcluster is raised to this value when it exceeds the configured one, which is what
    /// makes the configuration records and the big-pcluster feature bit follow the hints.
    /// <para>该值超过已配置值时，本次构建的最大 pcluster 会被提升到它，配置记录与 big-pcluster 特性位因此跟随
    /// 提示变化。</para></value>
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
                // A line of blanks has no first field at all, so it is treated as blank instead of failing.
                // 仅由空白的行完全没有字段，因此被当作空行而不是失败。
                continue;
            }

            var algorithmText = NextToken(line, ref position, "\n\t ");
            var pattern = NextToken(line, ref position, "\n");
            if (pattern is null)
            {
                // A line that carries only one field after the size names a pattern without a configuration.
                // 大小之后只有一个字段的行给出模式而不给出压缩配置。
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
            // Warn when a matching rule raises the maximum pcluster size.
            // 命中规则抬高最大 pcluster 大小时发出警告。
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

    /// <summary>One compiled rule, evaluated in file order.
    /// <para>一条编译后的规则，按文件顺序求值。</para></summary>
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

        /// <summary>Compiled match pattern. <para>编译后的匹配模式。</para></summary>
        internal Regex Pattern { get; }

        /// <summary>Physical cluster size in blocks; zero keeps the file unencoded.
        /// <para>以块计的物理簇大小；为零表示该文件不压缩。</para></summary>
        internal int PclusterBlocks { get; }

        /// <summary>Compression-configuration index the rule names.
        /// <para>规则指名的压缩配置下标。</para></summary>
        internal uint ConfigurationIndex { get; }
    }
}