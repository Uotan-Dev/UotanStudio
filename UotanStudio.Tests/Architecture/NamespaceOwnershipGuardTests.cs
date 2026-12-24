using Xunit;

namespace UotanStudio.Tests.Architecture;

public class NamespaceOwnershipGuardTests
{
    private static readonly IReadOnlyDictionary<string, string> AssemblyRoots = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["UotanStudio.Diagnostics"] = "UotanStudio.Diagnostics",
        ["UotanStudio.Paths"] = "UotanStudio.Paths",
        ["UotanStudio.Core"] = "UotanStudio.Core",
        ["UotanStudio.FileSystem"] = "UotanStudio.FileSystem",
        ["UotanStudio.WindowsImage"] = "UotanStudio.WindowsImage",
        ["UotanStudio.Hash"] = "UotanStudio.Hash",
        ["UotanStudio.Net"] = "UotanStudio.Net",
        ["UotanStudio.Compress"] = "UotanStudio.Compress",
        ["UotanStudio.Archive"] = "UotanStudio.Archive",
        ["UotanStudio.DD"] = "UotanStudio.DD",
        ["UotanStudio.Firmware"] = "UotanStudio.Firmware",
        ["UotanStudio.Firmware.MagicGen"] = "UotanStudio.Firmware.MagicGen",
        ["UotanStudio.Comm"] = "UotanStudio.Comm",
        ["UotanStudio.Mirroring"] = "UotanStudio.Mirroring",
        ["UotanStudio.Media"] = "UotanStudio.Media",
        ["UotanStudio.Pipeline"] = "UotanStudio.Pipeline",
        ["UotanStudio.Mcp"] = "UotanStudio.Mcp",
        ["UotanStudio"] = "UotanStudio",
        ["UotanStudio.Desktop"] = "UotanStudio.Desktop",
        ["UotanStudio.Benchmarks"] = "UotanStudio.Benchmarks",
        ["UotanStudio.RegexInfer"] = "UotanStudio.RegexInfer",
    };

    private static readonly string[] HostForbiddenRoots =
    [
        "UotanStudio.Diagnostics",
        "UotanStudio.Paths",
        "UotanStudio.Hash",
        "UotanStudio.Net",
        "UotanStudio.Compress",
        "UotanStudio.Archive",
        "UotanStudio.DD",
        "UotanStudio.Firmware",
        "UotanStudio.Comm",
        "UotanStudio.Mirroring",
        "UotanStudio.Media",
        "UotanStudio.Pipeline",
        "UotanStudio.Mcp",
        "UotanStudio.Desktop",
        "UotanStudio.Benchmarks",
        "UotanStudio.RegexInfer",
    ];

    [Fact]
    public void ProductionSources_DeclareTheirAssemblyRoot()
    {
        var offenders = new List<string>();
        foreach (var (projectDirectory, root) in AssemblyRoots)
        {
            foreach (var (path, content) in RepositoryLayout.SourceFiles(projectDirectory))
            {
                foreach (var name in RepositoryLayout.Namespaces(content))
                {
                    if (string.Equals(projectDirectory, "UotanStudio", StringComparison.Ordinal))
                    {
                        if (!name.StartsWith("UotanStudio", StringComparison.Ordinal)
                            || HostForbiddenRoots.Any(forbidden => name.Equals(forbidden, StringComparison.Ordinal)
                                || name.StartsWith(forbidden + ".", StringComparison.Ordinal)))
                        {
                            offenders.Add($"{path}: declares {name}");
                        }

                        continue;
                    }

                    if (!name.Equals(root, StringComparison.Ordinal) && !name.StartsWith(root + ".", StringComparison.Ordinal))
                    {
                        offenders.Add($"{path}: declares {name}, assembly root is {root}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0, "Source namespaces must live under their assembly root:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void Namespaces_SyntheticSource_ReturnsEveryDeclaredNamespace()
    {
        Assert.Equal(
            ["UotanStudio.Pipeline.Projects.Schemes", "UotanStudio.Pipeline.Projects.Legacy"],
            RepositoryLayout.Namespaces("using X;\nnamespace UotanStudio.Pipeline.Projects.Schemes;\r\nnamespace UotanStudio.Pipeline.Projects.Legacy\n{\n}\n"));
        Assert.Empty(RepositoryLayout.Namespaces("using X;\n"));
    }
}