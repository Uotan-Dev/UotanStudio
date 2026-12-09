using System.Text.RegularExpressions;

namespace UotanStudio.Tests.Architecture;

internal static partial class RepositoryLayout
{
    internal static string LocateRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "UotanStudio.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("The test host is not running from a UotanStudio.slnx checkout.");
    }

    internal static IReadOnlyList<(string RelativePath, string Content)> SourceFiles(string relativeProjectDirectory)
    {
        var root = LocateRoot();
        var directory = Path.Combine(root, relativeProjectDirectory.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsDerivedPath(path))
            .Select(path => (Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllText(path)))
            .OrderBy(entry => entry.Item1, StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<string> Namespaces(string content) =>
        NamespacePattern().Matches(NormalizeLineBreaks(content)).Select(match => match.Groups["name"].Value).ToArray();

    internal static IReadOnlyList<string> SolutionProjectPaths()
    {
        var root = LocateRoot();
        return File.ReadLines(Path.Combine(root, "UotanStudio.slnx"))
            .Select(line => SolutionProjectPattern().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["path"].Value.Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    internal static IReadOnlyList<(string ProjectDirectory, string ProjectFile, string Content)> ProjectFiles()
    {
        var root = LocateRoot();
        var results = new List<(string, string, string)>();
        foreach (var project in SolutionProjectPaths())
        {
            var fullPath = Path.Combine(root, project.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                continue;
            }

            var directory = Path.GetDirectoryName(project)!.Replace('\\', '/');
            results.Add((directory, project, File.ReadAllText(fullPath)));
        }

        return results;
    }

    private static bool IsDerivedPath(string path) =>
        path.Replace('\\', '/').Split('/').Any(segment => segment is "bin" or "obj" or "artifacts");

    private static string NormalizeLineBreaks(string content) =>
        content.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace('\u0085', '\n')
            .Replace('\u2028', '\n')
            .Replace('\u2029', '\n');

    [GeneratedRegex(@"^\s*namespace\s+(?<name>[A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex NamespacePattern();

    [GeneratedRegex(@"<Project\s+Path=""(?<path>[^""]+\.csproj)""", RegexOptions.CultureInvariant)]
    private static partial Regex SolutionProjectPattern();
}