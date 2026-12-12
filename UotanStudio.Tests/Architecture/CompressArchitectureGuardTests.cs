using System.Text.RegularExpressions;
using Xunit;

namespace UotanStudio.Tests.Architecture;

/// <summary>
/// Freezes the layered shape of <c>UotanStudio.Compress</c>: the root holds only the factory facade, every source file
/// declares the namespace its folder implies, and no layer reaches upward.
/// <para>冻结 <c>UotanStudio.Compress</c> 的分层形态：根目录只放工厂门面，每个源文件的命名空间由其目录推导，
/// 且没有任何一层向上反向依赖。</para>
/// </summary>
public partial class CompressArchitectureGuardTests
{
    private const string ProjectDirectory = "UotanStudio.Compress";
    private const string Root = "UotanStudio.Compress";

    /// <summary>
    /// Layer names in dependency order, most dependent first. A layer may reference the layers after it and never one before it.
    /// <para>按依赖顺序排列的层名，依赖方在前。某一层可以引用它之后的层，绝不能引用它之前的层。</para>
    /// </summary>
    private static readonly string[] Layers = ["Application", "Formats", "Processor", "Shared", "Models"];

    /// <summary>
    /// The only files allowed directly under the project root, all of them facade entry points.
    /// <para>允许直接位于项目根目录的唯一文件集合，全部是门面入口。</para>
    /// </summary>
    private static readonly IReadOnlySet<string> RootFacadeFiles = new HashSet<string>(StringComparer.Ordinal)
    {
        "UotanStudio.Compress/CompressionMethods.cs",
        "UotanStudio.Compress/CompressionService.cs",
    };

    /// <summary>
    /// Namespaces rejected in this layer. The explicit list makes a stale folder fail the architecture check.
    /// <para>本层不允许出现的命名空间。显式清单使残留目录无法通过架构检查。</para>
    /// </summary>
    private static readonly string[] RetiredNamespaces =
    [
        "UotanStudio.Compress.Methods",
        "UotanStudio.Compress.Internal",
        "UotanStudio.Compress.Contracts",
        "UotanStudio.Compress.Files",
        "UotanStudio.Compress.Zip",
        "UotanStudio.Compress.Packs",
        "UotanStudio.Compress.Detection",
    ];

    [Fact]
    public void ProjectRoot_ContainsOnlyTheFactoryFacade()
    {
        var offenders = RepositoryLayout.SourceFiles(ProjectDirectory)
            .Select(entry => entry.RelativePath)
            .Where(path => path.Split('/').Length == 2)
            .Where(path => !string.Equals(path, "UotanStudio.Compress/Properties/AssemblyInfo.cs", StringComparison.Ordinal))
            .Where(path => !RootFacadeFiles.Contains(path))
            .ToArray();

        Assert.True(offenders.Length == 0,
            "The project root may hold only the factory facade; move these into a layer folder:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void EverySourceFile_DeclaresTheNamespaceItsFolderImplies()
    {
        var offenders = new List<string>();
        foreach (var (path, content) in RepositoryLayout.SourceFiles(ProjectDirectory))
        {
            var expected = ExpectedNamespace(path);
            if (expected is null)
            {
                continue;
            }

            foreach (var name in RepositoryLayout.Namespaces(content))
            {
                if (!string.Equals(name, expected, StringComparison.Ordinal))
                {
                    offenders.Add($"{path}: declares {name}, folder implies {expected}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "Compress namespaces must be derived from their folder:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void NoSourceFile_DeclaresARetiredNamespace()
    {
        var offenders = RepositoryLayout.SourceFiles(ProjectDirectory)
            .SelectMany(entry => RepositoryLayout.Namespaces(entry.Content)
                .Where(name => RetiredNamespaces.Any(retired =>
                    string.Equals(name, retired, StringComparison.Ordinal)
                    || name.StartsWith(retired + ".", StringComparison.Ordinal)))
                .Select(name => entry.RelativePath + ": declares " + name))
            .ToArray();

        Assert.True(offenders.Length == 0,
            "These namespaces were retired by the layering move:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void LayerReferences_PointDownwardOnly()
    {
        var offenders = new List<string>();
        foreach (var (path, content) in RepositoryLayout.SourceFiles(ProjectDirectory))
        {
            var sourceLayer = LayerOf(path);
            if (sourceLayer is null)
            {
                continue;
            }

            foreach (var referenced in CompressNamespaceAttribute().Matches(content).Select(match => match.Groups["name"].Value))
            {
                var targetLayer = LayerOfNamespace(referenced);
                if (targetLayer is null || string.Equals(sourceLayer, targetLayer, StringComparison.Ordinal))
                {
                    continue;
                }

                if (Array.IndexOf(Layers, targetLayer) < Array.IndexOf(Layers, sourceLayer))
                {
                    offenders.Add($"{path}: {sourceLayer} references {referenced} ({targetLayer})");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "A Compress layer may only reference the layers below it:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void RootFacade_IsTheOnlyPlaceThatReachesEveryProcessor()
    {
        var offenders = RepositoryLayout.SourceFiles(ProjectDirectory)
            .Where(entry => !RootFacadeFiles.Contains(entry.RelativePath))
            .Where(entry => entry.RelativePath.StartsWith("UotanStudio.Compress/Application/", StringComparison.Ordinal)
                || entry.RelativePath.StartsWith("UotanStudio.Compress/Formats/", StringComparison.Ordinal)
                || entry.RelativePath.StartsWith("UotanStudio.Compress/Shared/", StringComparison.Ordinal)
                || entry.RelativePath.StartsWith("UotanStudio.Compress/Models/", StringComparison.Ordinal))
            .Where(entry => CompressNamespaceAttribute().Matches(entry.Content)
                .Any(match => match.Groups["name"].Value.StartsWith("UotanStudio.Compress.Processor.", StringComparison.Ordinal)))
            .Select(entry => entry.RelativePath)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "Only the root facade and the Application layer may reach a specific processor:\n" + string.Join("\n", offenders));
    }

    private static string? ExpectedNamespace(string relativePath)
    {
        var segments = relativePath.Split('/');
        if (segments.Length < 2)
        {
            return null;
        }

        if (string.Equals(segments[1], "Properties", StringComparison.Ordinal))
        {
            return null;
        }

        if (segments.Length == 2)
        {
            return Root;
        }

        var area = string.Join('.', segments.Skip(1).Take(segments.Length - 2));
        return area.Length == 0 ? Root : $"{Root}.{area}";
    }

    private static string? LayerOf(string relativePath)
    {
        var segments = relativePath.Split('/');
        if (segments.Length < 3)
        {
            return null;
        }

        return Array.Find(Layers, layer => string.Equals(layer, segments[1], StringComparison.Ordinal));
    }

    private static string? LayerOfNamespace(string name) =>
        Array.Find(Layers, layer =>
            string.Equals(name, $"{Root}.{layer}", StringComparison.Ordinal)
            || name.StartsWith($"{Root}.{layer}.", StringComparison.Ordinal));

    [GeneratedRegex(@"""(?:cref|seealso)=""(?<name>UotanStudio\.Compress(?:\.[A-Za-z0-9_]+)*)""", RegexOptions.CultureInvariant)]
    private static partial Regex CompressNamespaceAttribute();
}