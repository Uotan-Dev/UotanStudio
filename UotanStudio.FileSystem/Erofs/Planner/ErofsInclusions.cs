using System.Text.RegularExpressions;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Compiled image-relative inclusion rules for the EROFS writer. When at least one rule is present, an entry is kept
/// only when its image path matches a literal rule, lies beneath a literal directory rule, matches a regular
/// expression, or is an ancestor directory needed to reach a kept entry. Exclusions are applied before inclusion, so
/// an excluded path is never resurrected by an include rule.
/// <para>EROFS 写入方的镜像内相对路径包含规则。存在至少一条规则时，条目只有在其镜像路径命中字面规则、位于字面目录规则
/// 之下、命中正则表达式，或是到达保留条目所必需的祖先目录时才保留。排除在包含之前应用，因此被排除的路径绝不会被包含
/// 规则恢复。</para>
/// </summary>
internal sealed class ErofsInclusions
{
    private readonly string[] literalPaths;
    private readonly Regex[] regexes;
    private readonly string? problem;
    private readonly string? problemParameter;

    /// <summary>Compiles the requested include rules. Construction records an unusable entry for
    /// <see cref="Validate"/> instead of throwing, so the caller decides when to fail the build.
    /// <para>编译请求的包含规则。构造过程把不可用条目记录下来交给 <see cref="Validate"/>，而不是直接抛出，
    /// 由调用方决定何时使构建失败。</para></summary>
    /// <param name="literalPaths">Image-relative literal paths to include with their descendants, or
    /// <see langword="null"/> for none. <para>要连同后代一起包含的镜像内字面路径；无则为 <see langword="null"/>。</para></param>
    /// <param name="regexes">Regular expression patterns matched against image-relative paths, or
    /// <see langword="null"/> for none. <para>匹配镜像内相对路径的正则模式；无则为 <see langword="null"/>。</para></param>
    internal ErofsInclusions(IReadOnlyList<string>? literalPaths, IReadOnlyList<string>? regexes)
    {
        var acceptedPaths = new List<string>();
        var acceptedRegexes = new List<Regex>();
        string? problem = null;
        string? problemParameter = null;
        foreach (var entry in literalPaths ?? [])
        {
            var normalized = ErofsExclusions.Normalize(entry);
            if (normalized.Length == 0 || string.IsNullOrWhiteSpace(entry))
            {
                if (problem is null)
                {
                    problem = $"The EROFS include path entry '{entry}' is empty or names no image path; "
                        + "an entry that matches nothing must be removed instead of shipping an empty rule.";
                    problemParameter = nameof(literalPaths);
                }

                continue;
            }

            acceptedPaths.Add(normalized);
        }

        foreach (var pattern in regexes ?? [])
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                if (problem is null)
                {
                    problem = $"The EROFS include regex entry '{pattern}' is empty or whitespace-only; "
                        + "an empty pattern would match every image path and must be removed.";
                    problemParameter = nameof(regexes);
                }

                continue;
            }

            try
            {
                acceptedRegexes.Add(new Regex(
                    ErofsExclusions.TranslatePosixPattern(pattern), RegexOptions.Compiled | RegexOptions.CultureInvariant));
            }
            catch (ArgumentException error)
            {
                if (problem is null)
                {
                    problem = $"The EROFS include regex '{pattern}' is not a usable regular expression: {error.Message}";
                    problemParameter = nameof(regexes);
                }
            }
        }

        this.literalPaths = [.. acceptedPaths];
        this.regexes = [.. acceptedRegexes];
        this.problem = problem;
        this.problemParameter = problemParameter;
    }

    /// <summary>Whether any usable rule was supplied. <para>是否提供了任何可用规则。</para></summary>
    internal bool HasRules => literalPaths.Length != 0 || regexes.Length != 0;

    /// <summary>Reports whether one image-relative path itself matches an include rule or lies beneath a literal
    /// directory rule. <para>判断某个镜像内相对路径本身是否命中包含规则或位于字面目录规则之下。</para></summary>
    /// <param name="imagePath">Image-relative path; empty names the root, which always matches.
    /// <para>镜像内相对路径；空字符串指名根，根总是命中。</para></param>
    /// <returns><see langword="true"/> when the path matches an include rule.
    /// <para>路径命中包含规则时为 <see langword="true"/>。</para></returns>
    internal bool Matches(string? imagePath)
    {
        if (string.IsNullOrEmpty(imagePath))
        {
            return true;
        }

        var path = ErofsExclusions.Normalize(imagePath);
        if (path.Length == 0)
        {
            return true;
        }

        foreach (var literal in literalPaths)
        {
            if (path.Equals(literal, StringComparison.Ordinal)
                || (path.Length > literal.Length && path[literal.Length] == '/'
                    && path.StartsWith(literal, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        foreach (var regex in regexes)
        {
            if (regex.IsMatch(path))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Fails the build on the first unusable rule. <para>遇到第一条不可用规则时使构建失败。</para></summary>
    /// <exception cref="ArgumentException">A literal entry is empty or a regex entry is blank or unusable.
    /// <para>字面条目为空，或正则条目为空白或不可用。</para></exception>
    internal void Validate()
    {
        if (problem is not null)
        {
            throw new ArgumentException(problem, problemParameter);
        }
    }
}