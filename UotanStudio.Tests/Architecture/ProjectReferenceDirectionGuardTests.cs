using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

public partial class ProjectReferenceDirectionGuardTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Allowed = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
    {
        ["UotanStudio.Net"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Paths"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Diagnostics"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Hash"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Core"] = Set("UotanStudio.Assets", "UotanStudio.Diagnostics", "UotanStudio.Hash", "UotanStudio.Paths"),
        ["UotanStudio.FileSystem"] = Set("UotanStudio.Core", "UotanStudio.Compress", "UotanStudio.Diagnostics", "UotanStudio.Hash", "UotanStudio.Paths"),
        ["UotanStudio.WindowsImage"] = Set("UotanStudio.Core", "UotanStudio.FileSystem", "UotanStudio.Compress", "UotanStudio.Diagnostics", "UotanStudio.Hash"),
        ["UotanStudio.Compress"] = Set("UotanStudio.Diagnostics", "UotanStudio.Hash", "UotanStudio.Paths"),
        ["UotanStudio.Archive"] = Set("UotanStudio.Compress", "UotanStudio.Core", "UotanStudio.Diagnostics", "UotanStudio.Hash"),
        ["UotanStudio.DD"] = Set("UotanStudio.Archive", "UotanStudio.Compress", "UotanStudio.Hash"),
        ["UotanStudio.Assets"] = Set("UotanStudio.Compress", "UotanStudio.Hash", "UotanStudio.Net", "UotanStudio.Paths"),
        ["UotanStudio.Firmware"] = Set("UotanStudio.Archive", "UotanStudio.Assets", "UotanStudio.Compress", "UotanStudio.Core", "UotanStudio.Diagnostics", "UotanStudio.FileSystem", "UotanStudio.Hash", "UotanStudio.Paths"),
        ["UotanStudio.Comm"] = Set("UotanStudio.Assets", "UotanStudio.Firmware", "UotanStudio.Hash"),
        ["UotanStudio.Mirroring"] = Set("UotanStudio.Assets", "UotanStudio.Comm"),
        ["UotanStudio.Media"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Pipeline"] = Set("UotanStudio.Assets", "UotanStudio.Compress", "UotanStudio.Firmware", "UotanStudio.Hash", "UotanStudio.Net", "UotanStudio.Paths"),
        ["UotanStudio.Mcp"] = Set("UotanStudio.Firmware", "UotanStudio.Comm", "UotanStudio.Pipeline", "UotanStudio.Net"),
        ["UotanStudio"] = Set("UotanStudio.Assets", "UotanStudio.Pipeline", "UotanStudio.Comm", "UotanStudio.Mirroring", "UotanStudio.Firmware", "UotanStudio.FileSystem", "UotanStudio.WindowsImage", "UotanStudio.Mcp", "UotanStudio.Media", "UotanStudio.Hash", "UotanStudio.Net", "UotanStudio.RegexInfer", "UotanStudio.DD", "UotanStudio.Paths", "UotanStudio.Scripting"),
        ["UotanStudio.Desktop"] = Set("UotanStudio", "UotanStudio.Mcp"),
        ["UotanStudio.RegexInfer"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Scripting"] = new HashSet<string>(StringComparer.Ordinal),
        ["UotanStudio.Firmware.MagicGen"] = Set("UotanStudio.Core"),
        ["UotanStudio.Benchmarks"] = Set("UotanStudio.Firmware", "UotanStudio.Hash", "UotanStudio.Compress", "UotanStudio.Comm", "UotanStudio"),
    };

    [Fact]
    public void ProjectReferences_FollowTheDeclaredDirection()
    {
        var offenders = new List<string>();
        foreach (var (projectDirectory, projectFile, content) in RepositoryLayout.ProjectFiles())
        {
            if (string.Equals(projectDirectory, "UotanStudio.Tests", StringComparison.Ordinal))
            {
                continue;
            }

            if (!Allowed.TryGetValue(projectDirectory, out var allowed))
            {
                offenders.Add($"{projectFile}: project is not registered in the dependency guard");
                continue;
            }

            foreach (Match match in ProjectReferencePattern().Matches(content))
            {
                var target = Path.GetFileNameWithoutExtension(match.Groups["path"].Value.Replace('\\', '/'));
                if (!allowed.Contains(target))
                {
                    offenders.Add($"{projectFile}: references {target}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "Project references violate the allowed graph:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void NetProject_IsALeaf()
    {
        var net = RepositoryLayout.ProjectFiles().Single(entry => entry.ProjectDirectory == "UotanStudio.Net");
        Assert.Empty(ProjectReferencePattern().Matches(net.Content));
    }

    [Fact]
    public void ProjectReferencePattern_Synthetic_ReturnsTargets()
    {
        var matches = ProjectReferencePattern().Matches("<ProjectReference Include=\"..\\UotanStudio.Hash\\UotanStudio.Hash.csproj\" />");
        Assert.Single(matches);
    }

    private static IReadOnlySet<string> Set(params string[] values) => new HashSet<string>(values, StringComparer.Ordinal);

    [GeneratedRegex(@"<ProjectReference\s+Include=""(?<path>[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectReferencePattern();
}