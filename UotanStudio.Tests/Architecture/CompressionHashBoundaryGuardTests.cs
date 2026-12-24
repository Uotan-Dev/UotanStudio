using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes the repository-wide rule that production code reaches compression only through <c>UotanStudio.Compress</c>,
/// except the ZIP container owned by <c>UotanStudio.Archive.Zip</c>, and reaches checksums and digests only through
/// <c>UotanStudio.Hash</c>, with no direct BCL or third-party calls.
/// <para>冻结全仓规则：除 <c>UotanStudio.Archive.Zip</c> 拥有的 ZIP 容器外，生产代码的压缩只经 <c>UotanStudio.Compress</c>，
/// 校验和与摘要只经 <c>UotanStudio.Hash</c>，不得直接调用 BCL 或第三方压缩、哈希 API。</para>
/// </summary>
public partial class CompressionHashBoundaryGuardTests
{
    private static readonly string[] ExcludedProjects = ["UotanStudio.Tests", "UotanStudio.Benchmarks"];

    [Fact]
    public void ProductionCode_DoesNotCallCompressionApisOutsideCompress()
    {
        var offenders = new List<string>();
        foreach (var (projectDirectory, _, _) in RepositoryLayout.ProjectFiles())
        {
            if (Array.IndexOf(ExcludedProjects, projectDirectory) >= 0
                || string.Equals(projectDirectory, "UotanStudio.Compress", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var (relativePath, content) in RepositoryLayout.SourceFiles(projectDirectory))
            {
                if (relativePath.StartsWith("UotanStudio.Archive/Zip/", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (Match match in DirectCompressionPattern().Matches(StripComments(content)))
                {
                    offenders.Add($"{relativePath}: {match.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Production code outside UotanStudio.Compress must route compression through UotanStudio.Compress:/n"
            + string.Join("\n", offenders));
    }

    [Fact]
    public void ProductionCode_DoesNotCallHashApisOutsideHash()
    {
        var offenders = new List<string>();
        foreach (var (projectDirectory, _, _) in RepositoryLayout.ProjectFiles())
        {
            if (Array.IndexOf(ExcludedProjects, projectDirectory) >= 0
                || string.Equals(projectDirectory, "UotanStudio.Hash", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var (relativePath, content) in RepositoryLayout.SourceFiles(projectDirectory))
            {
                foreach (Match match in DirectHashPattern().Matches(StripComments(content)))
                {
                    offenders.Add($"{relativePath}: {match.Value}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Production code outside UotanStudio.Hash must route checksums and digests through UotanStudio.Hash:/n"
            + string.Join("\n", offenders));
    }

    private static string StripComments(string content)
    {
        var lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var kept = new List<string>(lines.Length);
        var inBlockComment = false;
        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (inBlockComment)
            {
                var end = line.IndexOf("*/", StringComparison.Ordinal);
                if (end >= 0)
                {
                    inBlockComment = false;
                    kept.Add(line[(end + 2)..]);
                }

                continue;
            }

            if (trimmed.StartsWith("/*", StringComparison.Ordinal))
            {
                inBlockComment = true;
                continue;
            }

            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            var inline = line.IndexOf("//", StringComparison.Ordinal);
            kept.Add(inline >= 0 ? line[..inline] : line);
        }

        return string.Join('\n', kept);
    }

    [GeneratedRegex(
        @"\bnew\s+(?:[A-Za-z_][A-Za-z0-9_]*\.)*(?:ZipArchive|GZipStream|DeflateStream|ZLibStream|BrotliStream|BrotliEncoder|BrotliDecoder)\b"
        + @"|\bZipFile\.(?:Open|OpenRead|OpenUpdate|Create|CreateFromDirectory|ExtractToDirectory)\b"
        + @"|\busing\s+(?:SharpCompress|K4os|DiscUtils\.Compression|Lzma|ZopfliSharp)\b"
        + @"|\bSharpCompress\s*\.",
        RegexOptions.CultureInvariant)]
    private static partial Regex DirectCompressionPattern();

    [GeneratedRegex(
        @"\busing\s+System\.IO\.Hashing\b"
        + @"|\bSystem\.IO\.Hashing\."
        + @"|\b(?:MD5|SHA1|SHA256|SHA384|SHA512)\.(?:HashData|HashDataAsync|TryHashData|Create)\b"
        + @"|\bIncrementalHash\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex DirectHashPattern();
}