using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    private readonly LinkedList<string> _favoriteNodeTypes = new();
    private readonly Dictionary<string, NodeToolboxGroupViewModel> _toolboxCategories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _expandedBeforeSearch = new(StringComparer.Ordinal);

    private void InitializeToolbox()
    {
        var settings = SettingsPersistenceService.Instance.LoadSettings();
        LoadFavorites(settings);
        ToolboxItems.Clear();
        ToolboxGroups.Clear();
        _toolboxCategories.Clear();
        _expandedBeforeSearch.Clear();
        NodeFactoryRegistrar.RegisterAll();
        var language = LanguageService.Instance;
        ToolboxGroups.Add(new NodeToolboxGroupViewModel("Favorites", language.GetString("Node_Group_Favorites")));

        foreach (var descriptor in NodeFactoryRegistrar.Descriptors)
        {
            if (!descriptor.IsToolboxVisible)
            {
                continue;
            }

            var category = descriptor.CategoryPath;
            if (!_toolboxCategories.ContainsKey(category))
            {
                var key = "Node_Category_" + category;
                var title = language.GetString(key);
                var group = new NodeToolboxGroupViewModel(category, title == key ? category : title)
                {
                    IsExpanded = _toolboxCategories.Count == 0
                };
                _toolboxCategories.Add(category, group);
                ToolboxGroups.Add(group);
            }
            ToolboxItems.Add(new NodeToolboxItem(descriptor, language, _favoriteNodeTypes.Contains(descriptor.TypeKey),
                ToggleToolboxFavorite));
        }
    }

    private void LoadFavorites(AppSettings settings)
    {
        _favoriteNodeTypes.Clear();
        foreach (var key in settings.FavoriteNodeTypes.Distinct(StringComparer.Ordinal).Take(256))
        {
            _favoriteNodeTypes.AddLast(key);
        }
    }

    internal void RefreshVisibleToolbox()
    {
        if (ToolboxGroups.Count == 0)
        {
            return;
        }

        var terms = NodeSearchIndex.SplitTerms(SearchText);
        var favorites = ToolboxGroups[0];
        foreach (var group in ToolboxGroups)
        {
            group.Items.Clear();
        }

        var matches = new Dictionary<string, NodeToolboxItem>(StringComparer.Ordinal);
        foreach (var item in ToolboxItems)
        {
            if (!item.MatchesAll(terms))
            {
                continue;
            }
            _toolboxCategories[item.CategoryPath].Items.Add(item);
            matches.Add(item.TypeKey, item);
        }

        VisibleToolboxItems.Clear();
        foreach (var key in _favoriteNodeTypes)
        {
            if (matches.Remove(key, out var item))
            {
                favorites.Items.Add(item);
                VisibleToolboxItems.Add(item);
            }
        }
        foreach (var item in ToolboxItems)
        {
            if (matches.ContainsKey(item.TypeKey))
            {
                VisibleToolboxItems.Add(item);
            }
        }

        foreach (var group in ToolboxGroups)
        {
            group.IsVisible = group.Items.Count > 0;
            if (terms.Length > 0)
            {
                _expandedBeforeSearch.TryAdd(group.Key, group.IsExpanded);
                group.IsExpanded = group.IsVisible;
            }
            else if (_expandedBeforeSearch.Remove(group.Key, out var expanded))
            {
                group.IsExpanded = expanded;
            }
        }
    }

    private void ToggleToolboxFavorite(NodeToolboxItem item)
    {
        var settings = SettingsPersistenceService.Instance.LoadSettings();
        LoadFavorites(settings);
        if (!_favoriteNodeTypes.Remove(item.TypeKey))
        {
            if (_favoriteNodeTypes.Count >= 256)
            {
                _favoriteNodeTypes.RemoveFirst();
            }
            _favoriteNodeTypes.AddLast(item.TypeKey);
        }
        item.IsFavorite = _favoriteNodeTypes.Contains(item.TypeKey);
        settings.FavoriteNodeTypes = [.. _favoriteNodeTypes];
        SettingsPersistenceService.Instance.SaveSettings(settings);
        RefreshVisibleToolbox();
    }
}

/// <summary>One concrete operation in the flat toolbox list, with searchable contract identity and a persistent favorite action.<para>平铺工具箱列表中的一个具体操作，带有可搜索的契约标识与可持久化的收藏动作。</para></summary>
public sealed class NodeToolboxItem : ViewModelBase
{
    private readonly NodeSearchIndex _search;

    public string Name { get; }
    public Func<FlowNodeViewModel> CreateNode { get; }
    public string TypeKey { get; }
    public string CategoryPath { get; }
    public string FamilyId { get; } = string.Empty;
    public string FamilyName { get; } = string.Empty;
    public NodeCapability Capabilities { get; }
    public string Description { get; } = string.Empty;
    public string RiskLabel { get; } = string.Empty;
    public NodeRiskLevel RiskLevel { get; }
    public bool HasDescription => !string.IsNullOrEmpty(Description);
    public bool HasRisk => RiskLevel != NodeRiskLevel.None;

    /// <summary>Tooltip combining the stable type key and short description.<para>结合稳定类型键与简短说明的提示文本。</para></summary>
    public string ToolboxTooltip => string.Join(Environment.NewLine,
        new[] { TypeKey, Description }.Where(part => !string.IsNullOrWhiteSpace(part)));
    public IRelayCommand ToggleFavoriteCommand { get; }
    public string FavoriteGlyph => IsFavorite ? "★" : "☆";
    public string FavoriteHint => LanguageService.Instance.GetString(IsFavorite ? "Node_Toolbox_Unfavorite" : "Node_Toolbox_Favorite");

    public bool IsFavorite
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(FavoriteGlyph));
                OnPropertyChanged(nameof(FavoriteHint));
            }
        }
    }

    public NodeToolboxItem(NodeDescriptor descriptor, LanguageService language, bool isFavorite = false,
        Action<NodeToolboxItem>? toggleFavorite = null)
    {
        Name = descriptor.DisplayName ?? language.GetString(descriptor.NameResourceKey);
        CreateNode = descriptor.Factory;
        TypeKey = descriptor.TypeKey;
        CategoryPath = descriptor.CategoryPath;
        FamilyId = descriptor.Family;
        var familyKey = "Node_Family_" + FamilyId;
        var family = language.GetString(familyKey);
        FamilyName = family == familyKey ? FamilyId : family;
        Capabilities = descriptor.Capabilities;
        RiskLevel = descriptor.RiskLevel;
        var descriptionKey = string.IsNullOrWhiteSpace(descriptor.DescriptionResourceKey)
            ? "Node_Desc_" + TypeKey.Replace('.', '_')
            : descriptor.DescriptionResourceKey!;
        var description = language.GetString(descriptionKey);
        Description = description == descriptionKey ? string.Empty : description;
        var risk = RiskLevel switch
        {
            NodeRiskLevel.Caution => "Caution",
            _ => "None"
        };
        var riskKey = "Node_Risk_" + risk;
        var riskLabel = language.GetString(riskKey);
        RiskLabel = riskLabel == riskKey ? risk : riskLabel;
        IsFavorite = isFavorite;
        _search = new NodeSearchIndex(descriptor, language, Name, familyKey, descriptionKey, riskKey);
        ToggleFavoriteCommand = new RelayCommand(() => toggleFavorite?.Invoke(this));
    }

    /// <summary>Matches all search terms across localized labels and technical identifiers.<para>在本地化标签和技术标识中匹配全部检索词。</para></summary>
    /// <param name="keyword">Whitespace-separated terms.<para>以空白分隔的检索词。</para></param>
    /// <returns>True if every term matches.<para>全部检索词命中时为真。</para></returns>
    public bool Matches(string keyword) => MatchesAll(NodeSearchIndex.SplitTerms(keyword));

    internal bool MatchesAll(string[] terms) => _search.MatchesAll(terms);
}