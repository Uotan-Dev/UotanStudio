using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using UotanStudio.Services;
using UotanStudio.Services.Keys;
using UotanStudio.Services.VisualPlugins;
using UotanStudio.Workflow.Registry;

namespace UotanStudio.ViewModels.Shell;

/// <summary>Search and selection state for the independent automation-flow manager.<para>独立自动化流管理器的搜索与选择状态。</para></summary>
public partial class VisualPluginManagerViewModel : ViewModelBase, IDisposable
{
    private readonly VisualPluginManager _manager;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(HasPluginSelection))]
    private FlowManagerEntry? _selectedItem;

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private ManagedKey? _selectedPublisherKey;

    /// <summary>Publisher keys available for signing the selected package.<para>可用于签名所选包的发布者密钥。</para></summary>
    /// <value>Keys of <see cref="ManagedKeyKind.Publisher"/> loaded from the key library.<para>从密钥库加载的 <see cref="ManagedKeyKind.Publisher"/> 密钥。</para></value>
    public ObservableCollection<ManagedKey> PublisherKeys { get; } = [];

    /// <summary>Installed flows and built-in nodes visible under the current filter.<para>当前筛选条件下可见的已安装自动化流与内置节点。</para></summary>
    /// <value>The unified entry collection.<para>统一条目集合。</para></value>
    public ObservableCollection<FlowManagerEntry> Items { get; } = [];

    /// <summary>Selected installed flow, when the selection is one.<para>当前选中项为已安装自动化流时返回该条目。</para></summary>
    /// <value>The selected registration or null.<para>所选注册信息，或 null。</para></value>
    public VisualPluginRegistration? SelectedPlugin => SelectedItem?.Plugin;

    /// <summary>Selected built-in node, when the selection is one.<para>当前选中项为内置节点时返回该节点。</para></summary>
    /// <value>The selected node catalog entry or null.<para>所选节点目录条目，或 null。</para></value>
    public FlowNodeCatalogEntry? SelectedNode => SelectedItem?.Node;

    /// <summary>Whether any entry is selected.<para>是否已选中条目。</para></summary>
    public bool HasSelection => SelectedItem is not null;

    /// <summary>Whether an installed flow is selected.<para>是否已选中已安装自动化流。</para></summary>
    public bool HasPluginSelection => SelectedPlugin is not null;

    /// <summary>Whether a built-in node is selected.<para>是否已选中内置节点。</para></summary>
    public bool HasNodeSelection => SelectedNode is not null;

    public VisualPluginManagerViewModel() : this(VisualPluginManager.Instance)
    {
    }

    internal VisualPluginManagerViewModel(VisualPluginManager manager)
    {
        _manager = manager;
        _manager.Changed += OnManagerChanged;
        InitializeFlowManagerOptions();
        RefreshPublisherKeys();
        RebuildItems();
    }

    partial void OnSearchChanged(string value) => RebuildItems();

    /// <summary>Re-scans the managed package directory.<para>重新扫描受管的包目录。</para></summary>
    public void Refresh() => _manager.Refresh();

    private void OnManagerChanged(object? sender, EventArgs e) => RebuildItems();

    private void RefreshPublisherKeys()
    {
        var selectedId = SelectedPublisherKey?.Id;
        PublisherKeys.Clear();
        foreach (var key in new KeyLibraryService().List().Where(key => key.Kind == ManagedKeyKind.Publisher))
        {
            PublisherKeys.Add(key);
        }
        SelectedPublisherKey = PublisherKeys.FirstOrDefault(key =>
            string.Equals(key.Id, selectedId, StringComparison.OrdinalIgnoreCase)) ?? PublisherKeys.FirstOrDefault();
    }

    private void RebuildItems()
    {
        var selectedKey = SelectedItem?.Key;
        var query = Search.Trim();
        Items.Clear();
        foreach (var registration in _manager.Registrations.Where(registration =>
                     query.Length == 0
                     || registration.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                     || registration.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
                     || registration.Author.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
        {
            Items.Add(FlowManagerEntry.FromPlugin(registration));
        }

        NodeFactoryRegistrar.RegisterAll();
        var language = LanguageService.Instance;
        foreach (var descriptor in NodeFactoryRegistrar.Descriptors.Where(descriptor => descriptor.IsToolboxVisible))
        {
            var node = FlowNodeCatalogEntry.Create(descriptor, language);
            if (_manager.GetDisplayName(descriptor.TypeKey) is { Length: > 0 } localName)
            {
                node = node with { Name = localName };
            }
            if (query.Length == 0 || node.Matches(query))
            {
                Items.Add(FlowManagerEntry.FromNode(node, language.GetString("FlowManager_BuiltIn")));
            }
        }

        SelectedItem = Items.FirstOrDefault(item =>
            string.Equals(item.Key, selectedKey, StringComparison.OrdinalIgnoreCase)) ?? Items.FirstOrDefault();
    }

    public void Dispose() => _manager.Changed -= OnManagerChanged;
}

/// <summary>One installed flow or built-in node shown in the manager list.<para>管理器列表中一条已安装自动化流或内置节点。</para></summary>
public sealed record FlowManagerEntry(
    string Key, string Name, string KindText, string Description, string DisplayErrorText,
    string Version, bool IsEnabled, bool IsBuiltIn,
    VisualPluginRegistration? Plugin, FlowNodeCatalogEntry? Node)
{
    /// <summary>Whether a version label is available.<para>是否具有版本标签。</para></summary>
    public bool HasVersion => Version.Length > 0;

    internal static FlowManagerEntry FromPlugin(VisualPluginRegistration registration) => new(
        registration.Id, registration.Name, registration.KindText, registration.Description,
        registration.DisplayErrorText, registration.Version, registration.IsEnabled, false, registration, null);

    internal static FlowManagerEntry FromNode(FlowNodeCatalogEntry node, string builtInLabel) => new(
        node.TypeKey, node.Name, builtInLabel, node.Description, string.Empty, string.Empty, false, true, null, node);
}