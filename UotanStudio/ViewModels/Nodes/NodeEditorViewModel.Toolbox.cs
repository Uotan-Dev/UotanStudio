using CommunityToolkit.Mvvm.Input;
using UotanStudio.Services;
using UotanStudio.Workflow.Nodes;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Nodes;

public partial class NodeEditorViewModel
{
    private readonly LinkedList<string> _favoriteNodeTypes = new();
    private bool _toolboxPreferencesLoaded;

    /// <summary>Order in which the flat toolbox lists operations; it keeps related operations next to each other without grouping them.<para>平铺工具箱中操作的排列顺序，让同类操作相邻但不分组。</para></summary>
    private static readonly string[] ToolboxCategoryOrder =
        ["Inputs", "Workspace", "Data", "Validation", "Configuration", "Firmware", "Device", "Flow", "Interaction", "Composite", "Script"];

    /// <summary>Coarse-grained toolbox group definitions combining fine-grained categories into a few concise expander categories.<para>粗粒度工具箱分组定义，将细分分类归并为少量精炼的折叠大类。</para></summary>
    private static readonly (string GroupKey, string ResourceKey, string[] Categories)[] ToolboxGroupDefinitions =
    [
        ("FirmwareConfig", "Node_Group_FirmwareConfig", ["Firmware", "Workspace", "Configuration"]),
        ("Device", "Node_Group_Device", ["Device"]),
        ("DataFiles", "Node_Group_DataFiles", ["Data", "Inputs", "Validation"]),
        ("FlowInteraction", "Node_Group_FlowInteraction", ["Flow", "Interaction"]),
        ("Extensions", "Node_Group_Extensions", ["Composite", "Script"])
    ];

    private void InitializeToolbox()
    {
        if (!_toolboxPreferencesLoaded)
        {
            var settings = SettingsPersistenceService.Instance.LoadSettings();
            foreach (var typeKey in settings.FavoriteNodeTypes.Take(256))
            {
                _favoriteNodeTypes.AddLast(typeKey);
            }
            _toolboxPreferencesLoaded = true;
        }
        ToolboxItems.Clear();
        ToolboxGroups.Clear();
        NodeFactoryRegistrar.RegisterAll();
        var language = LanguageService.Instance;

        ToolboxGroups.Add(new NodeToolboxGroupViewModel("Favorites", language.GetString("Node_Group_Favorites")) { IsExpanded = false });

        foreach (var (groupKey, resourceKey, _) in ToolboxGroupDefinitions)
        {
            ToolboxGroups.Add(new NodeToolboxGroupViewModel(groupKey, language.GetString(resourceKey))
            {
                IsExpanded = groupKey == "FirmwareConfig"
            });
        }

        var items = NodeFactoryRegistrar.Descriptors
            .Where(descriptor => descriptor.IsToolboxVisible && ToolboxCategoryOrder.Contains(descriptor.CategoryPath))
            .OrderBy(descriptor => Array.IndexOf(ToolboxCategoryOrder, descriptor.CategoryPath))
            .ThenBy(descriptor => FamilyName(descriptor.Family, language), StringComparer.OrdinalIgnoreCase)
            .ThenBy(descriptor => descriptor.DisplayName ?? language.GetString(descriptor.NameResourceKey), StringComparer.OrdinalIgnoreCase)
            .Select(descriptor => new NodeToolboxItem(descriptor, language, _favoriteNodeTypes.Contains(descriptor.TypeKey),
                ToggleToolboxFavorite, AddToolboxPreset));
        foreach (var item in items)
        {
            ToolboxItems.Add(item);
        }
        RefreshVisibleToolbox();
    }

    /// <summary>Resolves the localized family name, falling back to the raw family identifier.<para>解析族名的本地化文本，缺少资源时回退到族标识。</para></summary>
    private static string FamilyName(string family, LanguageService language)
    {
        var key = "Node_Family_" + family;
        var name = language.GetString(key);
        return name == key ? family : name;
    }

    internal void RefreshVisibleToolbox()
    {
        var keyword = (SearchText ?? string.Empty).Trim();
        var allowDeviceModification = SettingsPersistenceService.Instance.LoadSettings().AllowDeviceModification;
        static bool IsAllowed(NodeToolboxItem item, bool allow)
            => allow || !item.Capabilities.HasFlag(NodeCapability.MutatesDevice);
        VisibleToolboxItems.Clear();
        var byKey = ToolboxItems.ToDictionary(item => item.TypeKey, StringComparer.Ordinal);
        var favorites = _favoriteNodeTypes.ToHashSet(StringComparer.Ordinal);

        foreach (var key in _favoriteNodeTypes.Distinct(StringComparer.Ordinal))
        {
            if (byKey.TryGetValue(key, out var item) && IsAllowed(item, allowDeviceModification)
                && (keyword.Length == 0 || item.Matches(keyword)))
            {
                VisibleToolboxItems.Add(item);
            }
        }
        foreach (var item in ToolboxItems)
        {
            if (!IsAllowed(item, allowDeviceModification) || favorites.Contains(item.TypeKey)
                || (keyword.Length != 0 && !item.Matches(keyword)))
            {
                continue;
            }
            VisibleToolboxItems.Add(item);
        }

        if (ToolboxGroups.Count == 0)
        {
            return;
        }

        var favoritesGroup = ToolboxGroups[0];
        favoritesGroup.Items.Clear();
        foreach (var key in _favoriteNodeTypes.Distinct(StringComparer.Ordinal))
        {
            if (byKey.TryGetValue(key, out var item) && IsAllowed(item, allowDeviceModification)
                && (keyword.Length == 0 || item.Matches(keyword)))
            {
                favoritesGroup.Items.Add(item);
            }
        }
        favoritesGroup.IsVisible = favoritesGroup.Items.Count > 0;
        if (keyword.Length > 0)
        {
            favoritesGroup.IsExpanded = favoritesGroup.Items.Count > 0;
        }
        else
        {
            favoritesGroup.IsExpanded = false;
        }

        for (var i = 0; i < ToolboxGroupDefinitions.Length; i++)
        {
            var (_, _, categories) = ToolboxGroupDefinitions[i];
            var group = ToolboxGroups[i + 1];
            group.Items.Clear();

            var matchingItems = ToolboxItems
                .Where(item => IsAllowed(item, allowDeviceModification))
                .Where(item => categories.Contains(item.CategoryPath, StringComparer.OrdinalIgnoreCase))
                .Where(item => keyword.Length == 0 || item.Matches(keyword));

            foreach (var item in matchingItems)
            {
                group.Items.Add(item);
            }

            group.IsVisible = group.Items.Count > 0;
            if (keyword.Length > 0)
            {
                group.IsExpanded = group.Items.Count > 0;
            }
            else
            {
                group.IsExpanded = group.Key == "FirmwareConfig";
            }
        }
    }

    private void ToggleToolboxFavorite(NodeToolboxItem item)
    {
        _favoriteNodeTypes.Clear();
        foreach (var typeKey in SettingsPersistenceService.Instance.LoadSettings().FavoriteNodeTypes.Take(256))
        {
            _favoriteNodeTypes.AddLast(typeKey);
        }
        if (!_favoriteNodeTypes.Remove(item.TypeKey))
        {
            if (_favoriteNodeTypes.Count >= 256)
            {
                _favoriteNodeTypes.RemoveFirst();
            }
            _favoriteNodeTypes.AddLast(item.TypeKey);
        }
        item.IsFavorite = _favoriteNodeTypes.Contains(item.TypeKey);
        SaveToolboxPreferences(settings => settings.FavoriteNodeTypes = [.. _favoriteNodeTypes]);
        RefreshVisibleToolbox();
    }

    private void AddToolboxPreset(FlowNodeViewModel node)
    {
        AddNode(node);
    }

    private static void SaveToolboxPreferences(Action<AppSettings> update)
    {
        var settings = SettingsPersistenceService.Instance.LoadSettings();
        update(settings);
        SettingsPersistenceService.Instance.SaveSettings(settings);
    }
}

/// <summary>One concrete operation in the flat toolbox list, with searchable contract identity and a persistent favorite action.<para>平铺工具箱列表中的一个具体操作，带有可搜索的契约标识与可持久化的收藏动作。</para></summary>
public sealed class NodeToolboxItem : ViewModelBase
{
    private readonly IReadOnlyList<string> _keywords = [];

    public string Name { get; }
    public Func<FlowNodeViewModel> CreateNode { get; }
    public string TypeKey { get; }
    public string CategoryPath { get; }
    public string FamilyId { get; } = string.Empty;
    public string FamilyName { get; } = string.Empty;
    public bool RequiresConfirmation { get; }
    public NodeCapability Capabilities { get; }
    public string Description { get; } = string.Empty;
    public string RiskLabel { get; } = string.Empty;
    public NodeRiskLevel RiskLevel { get; }
    public bool IsDestructive { get; }
    public string DeviceHint { get; } = string.Empty;
    public bool HasDescription => !string.IsNullOrEmpty(Description);
    public bool HasRisk => RiskLevel != NodeRiskLevel.None;

    /// <summary>Tooltip combining the stable type key, device requirement and short description.<para>结合稳定类型键、设备要求与简短说明的提示文本。</para></summary>
    public string ToolboxTooltip => string.Join(Environment.NewLine,
        new[] { TypeKey, DeviceHint, Description }.Where(part => !string.IsNullOrWhiteSpace(part)));
    public IRelayCommand ToggleFavoriteCommand { get; }
    public IReadOnlyList<NodeToolboxPreset> Presets { get; } = [];
    public bool HasPresets => Presets.Count > 0;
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
        Action<NodeToolboxItem>? toggleFavorite = null, Action<FlowNodeViewModel>? addPreset = null)
    {
        Name = descriptor.DisplayName ?? language.GetString(descriptor.NameResourceKey);
        CreateNode = descriptor.Factory;
        TypeKey = descriptor.TypeKey;
        CategoryPath = descriptor.CategoryPath;
        FamilyId = descriptor.Family;
        var familyKey = "Node_Family_" + FamilyId;
        var family = language.GetString(familyKey);
        FamilyName = family == familyKey ? FamilyId : family;
        RequiresConfirmation = descriptor.RequiresConfirmation;
        Capabilities = descriptor.Capabilities;
        RiskLevel = descriptor.RiskLevel;
        IsDestructive = descriptor.RiskLevel == NodeRiskLevel.Destructive;
        var descriptionKey = string.IsNullOrWhiteSpace(descriptor.DescriptionResourceKey)
            ? "Node_Desc_" + TypeKey.Replace('.', '_')
            : descriptor.DescriptionResourceKey!;
        var description = language.GetString(descriptionKey);
        Description = description == descriptionKey ? string.Empty : description;
        var risk = RiskLevel switch
        {
            NodeRiskLevel.Destructive => "Destructive",
            NodeRiskLevel.Caution => "Caution",
            _ => "None"
        };
        var riskKey = "Node_Risk_" + risk;
        var riskLabel = language.GetString(riskKey);
        RiskLabel = riskLabel == riskKey ? risk : riskLabel;
        DeviceHint = BuildDeviceHint(descriptor.RequiredDeviceState);
        IsFavorite = isFavorite;
        _keywords = [.. descriptor.SearchKeywords, .. NodeSearchIndex.GetLabels(descriptor.NameResourceKey)];
        ToggleFavoriteCommand = new RelayCommand(() => toggleFavorite?.Invoke(this));
        if (descriptor.TypeKey == "Device.Partition.Flash")
        {
            Presets = [.. new[] { "boot", "bootloader", "super" }.Select(partition => new NodeToolboxPreset(
                language.GetString("Node_Preset_Flash_" + partition), new RelayCommand(() =>
                {
                    var node = descriptor.Factory();
                    node.Input.Single(input => input.PortId == "partition").InitialValue = partition;
                    addPreset?.Invoke(node);
                })))];
        }
    }

    private static string BuildDeviceHint(DeviceRequiredState state)
    {
        if (state == DeviceRequiredState.None)
        {
            return string.Empty;
        }

        if (state == DeviceRequiredState.AnyDevice)
        {
            return "Any supported device";
        }

        var transports = new List<string>(6);
        if (state.HasFlag(DeviceRequiredState.Adb))
        {
            transports.Add("ADB");
        }
        if (state.HasFlag(DeviceRequiredState.Fastboot))
        {
            transports.Add("Fastboot");
        }
        if (state.HasFlag(DeviceRequiredState.Edl))
        {
            transports.Add("EDL");
        }
        if (state.HasFlag(DeviceRequiredState.Rkdl))
        {
            transports.Add("RKDL");
        }
        if (state.HasFlag(DeviceRequiredState.Mtk))
        {
            transports.Add("MTK");
        }
        if (state.HasFlag(DeviceRequiredState.Hdc))
        {
            transports.Add("HDC");
        }
        return transports.Count == 0 ? string.Empty : "Requires " + string.Join(" / ", transports);
    }

    /// <summary>Finds localized names, descriptions, risk labels, technical identities and aliases without depending on the active category.<para>在不依赖当前分类的情况下匹配本地化名称、说明、风险标签、技术标识与别名。</para></summary>
    /// <param name="keyword">Search text compared case-insensitively.<para>按不区分大小写方式比较的搜索文本。</para></param>
    /// <returns>True when a name, description, risk label, family or alias contains the keyword.<para>名称、说明、风险标签、族名或别名包含该关键字时为 True。</para></returns>
    public bool Matches(string keyword) => Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || FamilyName.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || RiskLabel.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || _keywords.Any(value => value.Contains(keyword, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A named creation preset that changes data defaults without introducing another operation identity.<para>命名创建预设，只改变数据默认值，不引入新的操作标识。</para></summary>
/// <param name="Name">Display name of the preset.<para>预设的显示名称。</para></param>
/// <param name="CreateCommand">Command that creates the preset node.<para>创建预设节点的命令。</para></param>
public sealed record NodeToolboxPreset(string Name, IRelayCommand CreateCommand);