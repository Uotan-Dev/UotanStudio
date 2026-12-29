using System.Collections.Frozen;
using Avalonia.Controls;
using UotanStudio.ViewModels.Editors;
using UotanStudio.ViewModels.Editors.MultiColumnBrowser;
using UotanStudio.ViewModels.Settings;
using UotanStudio.ViewModels.Shell.ScreenMirror;
using UotanStudio.ViewModels.Workspace;
using UotanStudio.Views.Delivery;
using UotanStudio.Views.Editors;
using UotanStudio.Views.Editors.MultiColumnBrowser;
using UotanStudio.Views.Flash;
using UotanStudio.Views.Nodes;
using UotanStudio.Views.Settings;
using UotanStudio.Views.Shell.ScreenMirror;
using UotanStudio.Views.Workspace;

namespace UotanStudio;

internal static class ViewModelViewRegistry
{
    internal readonly record struct Entry(Func<Control> CreateView, bool IsDocumentStyle = false);

    private static readonly FrozenDictionary<Type, Entry> _registry = new Dictionary<Type, Entry>
    {
        [typeof(MultiColumnBrowserViewModel)] = new(() => new MultiColumnBrowserView()),
        [typeof(FileViewModel)] = new(() => new FileView(), IsDocumentStyle: true),
        [typeof(DtbEditorViewModel)] = new(() => new DtbEditorView(), IsDocumentStyle: true),
        [typeof(DexEditorViewModel)] = new(() => new DexEditorView(), IsDocumentStyle: true),
        [typeof(ElfInfoViewModel)] = new(() => new ElfInfoView(), IsDocumentStyle: true),
        [typeof(RockchipConfigEditorViewModel)] = new(() => new RockchipConfigEditorView(), IsDocumentStyle: true),
        [typeof(QualcommImageViewModel)] = new(() => new QualcommImageView(), IsDocumentStyle: true),
        [typeof(QcnEditorViewModel)] = new(() => new QcnEditorView()),
        [typeof(ManifestEditorViewModel)] = new(() => new ManifestEditorView(), IsDocumentStyle: true),
        [typeof(PartitionEditorViewModel)] = new(() => new PartitionEditorView(), IsDocumentStyle: true),
        [typeof(ArscEditorViewModel)] = new(() => new ArscEditorView(), IsDocumentStyle: true),
        [typeof(HexEditorViewModel)] = new(() => new HexEditorView(), IsDocumentStyle: true),
        [typeof(LogEditorViewModel)] = new(() => new LogEditorView(), IsDocumentStyle: true),
        [typeof(ScreenMirrorViewModel)] = new(() => new ScreenMirrorView()),
        [typeof(APPEditorViewModel)] = new(() => new APPEditorView(), IsDocumentStyle: true),
        [typeof(FirmwareInfoViewModel)] = new(() => new FirmwareInfoView(), IsDocumentStyle: true),
        [typeof(FileManagerEditorViewModel)] = new(() => new FileManagerEditorView(), IsDocumentStyle: true),
        [typeof(ImageViewerViewModel)] = new(() => new ImageViewerView(), IsDocumentStyle: true),
        [typeof(LogoPartitionViewModel)] = new(() => new LogoPartitionView(), IsDocumentStyle: true),
        [typeof(LkImageViewModel)] = new(() => new LkImageView(), IsDocumentStyle: true),
        [typeof(MtkPreloaderViewModel)] = new(() => new MtkPreloaderView(), IsDocumentStyle: true),
        [typeof(ImageViewModel)] = new(() => new ImageView()),
        [typeof(WindowsImageTreeViewModel)] = new(() => new WindowsImageTreeView()),
        [typeof(AiAssistantViewModel)] = new(() => new AiAssistantView()),
        [typeof(AiSettingsViewModel)] = new(() => new AiSettingsView()),
        [typeof(ProjectExplorerViewModel)] = new(() => new ProjectExplorerView()),
        [typeof(ProjectSettingViewModel)] = new(() => new ProjectSettingView()),
        [typeof(PluginToolViewModel)] = new(() => new PatchToolView()),
        [typeof(PropertiesViewModel)] = new(() => new PropertiesView()),
        [typeof(WorkspaceLogViewModel)] = new(() => new WorkspaceLogView()),
        [typeof(AdbLogViewModel)] = new(() => new AdbLogView()),
        [typeof(TerminalViewModel)] = new(() => new TerminalView()),
    }.ToFrozenDictionary();

    internal enum TopLevelPage
    {
        /// <summary>The flash tab.<para>烧录标签页。</para></summary>
        Flash,
        /// <summary>The delivery tab.<para>交付标签页。</para></summary>
        Delivery,
        /// <summary>The node editor tab.<para>节点编辑标签页。</para></summary>
        NodeEditor,
        /// <summary>The settings tab.<para>设置标签页。</para></summary>
        Settings,
    }

    private static readonly FrozenDictionary<TopLevelPage, Func<Control>> _topLevelPages =
        new Dictionary<TopLevelPage, Func<Control>>
        {
            [TopLevelPage.Flash] = () => new FlashView(),
            [TopLevelPage.Delivery] = () => new DeliveryView(),
            [TopLevelPage.NodeEditor] = () => new NodeEditorView(),
            [TopLevelPage.Settings] = () => new SettingsView(),
        }.ToFrozenDictionary();

    /// <summary>
    /// Looks up a registered control factory by data-model type; returns <c>null</c> when unregistered.
    /// <para>按数据模型类型查找已登记的控件工厂；未登记时返回 <c>null</c>。</para>
    /// </summary>
    /// <param name="viewModelType">The data-model type to look up. <para>待查找的数据模型类型。</para></param>
    /// <returns>
    /// The control-factory delegate; <c>null</c> when unregistered.
    /// <para>控件工厂委托；未登记时为 <c>null</c>。</para>
    /// </returns>
    public static Func<Control>? Resolve(Type viewModelType)
    {
        return _registry.TryGetValue(viewModelType, out var entry) ? entry.CreateView : null;
    }

    /// <summary>
    /// Whether the entry for a data-model type uses document-style chrome; false when unregistered.
    /// <para>某数据模型类型的条目是否使用文档型外观；未登记时为 false。</para>
    /// </summary>
    /// <param name="viewModelType">The data-model type to check. <para>待检查的数据模型类型。</para></param>
    /// <returns>
    /// <c>true</c> when a registered entry is flagged <c>IsDocumentStyle</c>.
    /// <para>条目存在且标记为 <c>IsDocumentStyle</c> 时返回 <c>true</c>。</para>
    /// </returns>
    public static bool IsDocumentStyle(Type viewModelType)
    {
        return _registry.TryGetValue(viewModelType, out var entry) && entry.IsDocumentStyle;
    }

    /// <summary>
    /// Creates a control for the given top-level tab.
    /// <para>按顶层页签创建对应控件。</para>
    /// </summary>
    /// <param name="page">The top-level tab identifier. <para>顶层页签标识。</para></param>
    /// <returns>The control for that tab. <para>该页签对应的控件。</para></returns>
    public static Control CreateTopLevelPage(TopLevelPage page)
    {
        return _topLevelPages[page]();
    }

    /// <summary>
    /// Creates every top-level tab page in one pass so the whole shell can be built while the splash is still
    /// visible; callers must run this on the UI framework UI thread and hand the result to <c>MainView</c>.
    /// <para>一次性创建全部顶层页签，使整个外壳可以在启动窗仍可见时构建完成；调用方必须在 UI 框架 UI 线程上执行，
    /// 并把结果交给 <c>MainView</c>。</para>
    /// </summary>
    /// <returns>A snapshot containing one freshly created control per top-level page.
    /// <para>包含每个顶层页签各自新建控件的快照。</para></returns>
    public static IReadOnlyDictionary<TopLevelPage, Control> CreateAllTopLevelPages()
    {
        var pages = new Dictionary<TopLevelPage, Control>(_topLevelPages.Count);
        foreach (var (page, factory) in _topLevelPages)
        {
            pages[page] = factory();
        }
        return pages;
    }
}