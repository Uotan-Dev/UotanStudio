using UotanStudio.Services;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Nodes;

/// <summary>Searchable metadata for one toolbox item, independent of the current locale.<para>单个工具箱条目的可检索元数据，不依赖当前语言。</para></summary>
internal sealed class NodeSearchIndex
{
    private readonly string _text;

    internal NodeSearchIndex(NodeDescriptor descriptor, LanguageService language, string name, string familyKey,
        string descriptionKey, string riskKey)
    {
        var labels = new HashSet<string>(descriptor.SearchKeywords, StringComparer.OrdinalIgnoreCase) { name };
        foreach (var key in new[] { descriptor.NameResourceKey, "Node_Category_" + descriptor.CategoryPath, familyKey, descriptionKey, riskKey })
        {
            labels.UnionWith(language.GetAllTranslations(key));
        }
        _text = string.Join('\n', labels);
    }

    internal static string[] SplitTerms(string? query) =>
        query?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) ?? [];

    internal bool MatchesAll(string[] terms)
    {
        foreach (var term in terms)
        {
            if (!_text.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        return true;
    }
}