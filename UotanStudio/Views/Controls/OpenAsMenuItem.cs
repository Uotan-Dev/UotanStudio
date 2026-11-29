using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.MarkupExtensions;
using CommunityToolkit.Mvvm.Messaging;
using Dock.Model.Core;
using UotanStudio.Firmware.Core;
using UotanStudio.Messages;
using UotanStudio.Services.Ui.Workspace.Documents;
using UotanStudio.Services.Workspace.Documents;
using UotanStudio.UiAbstractions;
using UotanStudio.ViewModels;
using UotanStudio.ViewModels.Workspace;

namespace UotanStudio.Views.Controls;

/// <summary>
/// The "Open As" menu entry: builds every child from the <see cref="DocumentOpenRegistry"/> at construction
/// time (Auto pinned first, the rest in MenuOrder), because programmatic or headless ContextMenu opens do not
/// raise <c>Opening</c>. <see cref="RefreshFor"/> then re-orders those children per node once the explorer
/// reports the right-clicked file, so entries whose format probe matches appear before the rest; nothing is
/// hidden, because this menu exists to override automatic detection.
/// <para>"打开方式"菜单项：构造时即按 <see cref="DocumentOpenRegistry"/> 构建全部子项
/// （Auto 伪项置顶，其余按 MenuOrder 升序），不依赖菜单打开事件——程序化或无头打开
/// ContextMenu 不会触发 <c>Opening</c>。资源管理器汇报被右键的文件后，<see cref="RefreshFor"/>
/// 再按节点重排这些子项：格式探测命中的条目排在前面，其余随后；不隐藏任何条目，
/// 因为该菜单的存在意义就是覆盖自动识别。</para>
/// </summary>
public sealed class OpenAsMenuItem : MenuItem
{
    private ExplorerNode? _node;
    private string? _path;

    /// <summary>
    /// Keeps the entry styled as a plain <see cref="MenuItem"/>. Avalonia looks a control theme up by the
    /// element's style key, which defaults to the concrete type; a derived control therefore inherits no
    /// theme from its base unless it says so. Without this override the entry gets no <c>ControlTheme</c> —
    /// no template, no header presenter and no submenu — so it stays in the menu's item list while rendering
    /// nothing, which is exactly how a right-clicked file lost its "Open As" entry.
    /// <para>让本入口继续按普通 <see cref="MenuItem"/> 取样式。Avalonia 以元素的样式键查找控件主题，该键默认取具体类型，
    /// 派生控件若不声明就继承不到基类主题。没有该重写时入口拿不到 <c>ControlTheme</c>——
    /// 既无模板，也无标题呈现器与子菜单——它仍留在菜单项列表里却不渲染任何内容，
    /// 右键文件看不到「打开方式」正是由此产生。</para>
    /// </summary>
    protected override Type StyleKeyOverride => typeof(MenuItem);

    /// <summary>
    /// Keeps the submenu from being clipped to the theme's fixed <c>MenuFlyoutMaxHeight</c> (Semi caps every
    /// menu flyout at 400px) when the screen has room for the whole list. The registry currently contributes
    /// twenty children, so the cap forces a scrollbar on ordinary desktop resolutions; instead the cap is
    /// recomputed from the screen working area each time the submenu opens, so the list shows in full when it
    /// fits and still scrolls when the window sits near a screen edge. The value is written to the entry's own
    /// resource dictionary because the popup border inside the <see cref="MenuItem"/> template resolves
    /// <c>MenuFlyoutMaxHeight</c> through the templated parent.
    /// <para>屏幕有足够空间时，避免子菜单被主题固定的 <c>MenuFlyoutMaxHeight</c>（Semi 把所有菜单浮层限制在 400px）
    /// 截断。注册表目前提供二十个子项，该上限会在常见桌面分辨率上强制出现滚动条；改为每次打开子菜单时按屏幕工作区
    /// 重新计算上限，使列表在放得下时完整显示、靠近屏幕边缘时仍然滚动。数值写入本入口自身的资源字典，因为
    /// <see cref="MenuItem"/> 模板里弹出层的边框会经模板化父级解析 <c>MenuFlyoutMaxHeight</c>。</para>
    /// </summary>
    /// <param name="change">The property change payload. <para>属性变更信息。</para></param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSubMenuOpenProperty && IsSubMenuOpen)
        {
            ApplySubMenuMaxHeight();
        }
    }

    /// <summary>
    /// Creates the entry and fills its "Open As" children from the registry immediately.
    /// <para>创建并立即按注册表填充"打开方式"子项。</para>
    /// </summary>
    public OpenAsMenuItem()
    {
        Items.Add(BuildItem("Explorer_OpenAsAuto", EditorOpenMode.Auto, AppIconKind.OpenAs));
        foreach (var descriptor in DocumentOpenRegistry.MenuEntries)
        {
            Items.Add(BuildItem(descriptor.LocaleKey, descriptor.Mode, descriptor.IconKind));
        }
    }

    /// <summary>
    /// Gets the node this entry was last prepared for; null after construction and for programmatic opens.
    /// <para>获取本入口最后一次为之准备的节点；构造后与程序化打开时为 null。</para>
    /// </summary>
    internal ExplorerNode? Node => _node;

    /// <summary>
    /// Re-orders the children for the file this entry is about to act on. Already-prepared nodes are skipped,
    /// so repeated right-clicks on the same file neither re-read its header nor rebuild the items. Directories,
    /// placeholders, missing files and unreadable headers keep the plain registry order.
    /// <para>为即将作用于的文件重排子项。已准备的节点直接跳过，因此对同一文件重复右键既不重读文件头也不重建子项。
    /// 目录、占位节点、文件缺失与头部不可读时保持注册表原序。</para>
    /// </summary>
    /// <param name="node">The right-clicked node. <para>被右键的节点。</para></param>
    internal void RefreshFor(ExplorerNode node)
    {
        RefreshForPath(node.Path, node);
    }

    internal void RefreshForPath(string path)
        => RefreshForPath(path, null);

    private void RefreshForPath(string path, ExplorerNode? node)
    {
        if (ReferenceEquals(_node, node) && string.Equals(_path, path, StringComparison.Ordinal))
        {
            return;
        }

        _node = node;
        _path = path;
        var entries = DocumentOpenRegistry.MenuEntries;
        var applicable = 0;
        if ((node is null || !node.IsDirectory && !node.IsPlaceholder) && File.Exists(path))
        {
            (entries, applicable) = DocumentOpenRegistry.OrderByApplicability(
                entries, path, ReadHeader(path));
        }

        Items.Clear();
        Items.Add(BuildItem("Explorer_OpenAsAuto", EditorOpenMode.Auto, AppIconKind.OpenAs));
        for (var index = 0; index < entries.Count; index++)
        {
            if (applicable > 0 && applicable < entries.Count && index == applicable)
            {
                Items.Add(new Separator());
            }

            var descriptor = entries[index];
            Items.Add(BuildItem(descriptor.LocaleKey, descriptor.Mode, descriptor.IconKind));
        }
    }

    /// <summary>The smallest height the submenu may shrink to on very small screens. <para>极小屏幕上子菜单允许收缩到的最小高度。</para></summary>
    private const double MinimumSubMenuHeight = 160;

    /// <summary>Screen margin kept free around the submenu. <para>子菜单四周保留的屏幕边距。</para></summary>
    private const double SubMenuScreenMargin = 16;

    /// <summary>
    /// Recomputes the submenu cap from the working area of the screen under the entry. The popup aligns its
    /// top with the entry and flips upward when the space below is short, so the larger of the two gaps
    /// bounds the height; the entry's own resource dictionary then feeds the popup border's
    /// <c>MenuFlyoutMaxHeight</c> lookup.
    /// <para>按入口所在屏幕的工作区重新计算子菜单上限。弹出层顶部与入口对齐，下方空间不足时向上翻转，
    /// 因此取上下两段间隙中较大的一段作为边界；入口自身的资源字典随后为弹出层边框的
    /// <c>MenuFlyoutMaxHeight</c> 查找提供数值。</para>
    /// </summary>
    private void ApplySubMenuMaxHeight()
    {
        if (TopLevel.GetTopLevel(this)?.Screens is not { } screens
            || screens.ScreenFromVisual(this) is not { } screen
            || screen.Scaling <= 0)
        {
            return;
        }

        var area = screen.WorkingArea;
        var origin = this.PointToScreen(new Point(0, 0));
        var itemTop = (origin.Y - area.Y) / screen.Scaling;
        var itemBottom = itemTop + Bounds.Height;
        var below = area.Height / screen.Scaling - itemTop;
        var height = Math.Max(below, itemBottom) - SubMenuScreenMargin;
        Resources["MenuFlyoutMaxHeight"] = Math.Max(height, MinimumSubMenuHeight);
    }

    /// <summary>
    /// Reads the bounded file header once for the whole probe pass; an unreadable file yields null so the
    /// predicates fall back to extension-only routing.
    /// <para>为整趟探测只读取一次有界文件头；文件不可读时返回 null，使各谓词退回纯扩展名路由。</para>
    /// </summary>
    /// <param name="path">The file to read. <para>待读取的文件。</para></param>
    /// <returns>The header bytes, or null. <para>文件头字节，或为 null。</para></returns>
    private static byte[]? ReadHeader(string path)
    {
        try
        {
            return FormatDetector.ReadHeader(path, DocumentFormatPolicy.ContentProbeLength);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Builds one child: the header binds a DynamicResource for live language switching, the icon
    /// resolves from the descriptor's semantic icon identifier, and the click sends an
    /// <see cref="OpenDocumentRequestMessage"/>.
    /// <para>构建单个子项：标题绑定 DynamicResource 以支持语言热切换，图标按描述符的语义图标标识解析，
    /// 点击发送 <see cref="OpenDocumentRequestMessage"/>。</para>
    /// </summary>
    private static MenuItem BuildItem(string localeKey, EditorOpenMode? mode, AppIconKind? iconKind)
    {
        var item = new MenuItem { Tag = mode };
        item.Bind(HeaderProperty, new DynamicResourceExtension(localeKey));
        if (iconKind is { } kind)
        {
            item.Icon = new AppIcon { Kind = kind, Width = 16, Height = 16 };
        }

        item.Click += OnOpenWith;
        return item;
    }

    private static void OnOpenWith(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: EditorOpenMode mode } item)
        {
            var menuOwner = FindOwner(item);
            var targetPath = menuOwner?._path ?? ResolveExplorerNode(item)?.Path ?? ResolveDocumentPath(item);
            if (targetPath is not null)
            {
                WeakReferenceMessenger.Default.Send(new OpenDocumentRequestMessage(targetPath, mode));
            }

            e.Handled = true;
        }
    }

    /// <summary>
    /// Finds the enclosing open-as entry of a clicked child.
    /// <para>查找被点击子项所属的「打开方式」入口。</para>
    /// </summary>
    /// <param name="item">The clicked child. <para>被点击的子项。</para></param>
    /// <returns>The owning entry, or null. <para>所属入口，或为 null。</para></returns>
    private static OpenAsMenuItem? FindOwner(MenuItem item)
    {
        for (Control? current = item; current is not null; current = current.Parent as Control)
        {
            if (current is OpenAsMenuItem owner)
            {
                return owner;
            }
        }

        return null;
    }

    private static ExplorerNode? ResolveExplorerNode(MenuItem item)
    {
        for (Control? current = item; current is not null; current = current.Parent as Control)
        {
            if (current.DataContext is ExplorerNode node)
            {
                return node;
            }
        }

        return null;
    }

    private static string? ResolveDocumentPath(MenuItem item)
    {
        for (Control? current = item; current is not null; current = current.Parent as Control)
        {
            if (current.DataContext is IDockable dockable
                && DocumentOpenRegistry.ByInstance(dockable)?.GetPath?.Invoke(dockable) is { Length: > 0 } path)
            {
                return path;
            }
        }

        return null;
    }
}