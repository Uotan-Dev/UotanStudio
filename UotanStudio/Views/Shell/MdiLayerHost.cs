using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace UotanStudio.Views.Shell;

/// <summary>
/// Stacks every shell surface inside one visual tree so a single-window host never opens a second top level.
/// <para>把全部 Shell 表面叠加在同一棵视觉树内，使单窗口宿主永不打开第二个顶层。</para>
/// </summary>
/// <remarks>
/// The children are ordered bottom to top: the working area, the child-window canvas, the full-page layer, the
/// dimming veil and the card/sheet layer. A child window therefore floats over a still-rendered and still
/// interactive working area, while a card or sheet raises the veil and stops input from reaching what is behind
/// it. The veil sits above the page layer so a modal raised from a full page still covers the page rather than
/// only the working area.
/// <para>子元素自下而上依次为：工作区、子窗体画布、整页层、变暗遮罩与卡片/面板层。因此子窗体浮动在一个仍在渲染、
/// 仍可交互的工作区之上；而卡片或面板会升起遮罩，阻止输入抵达其后方内容。遮罩位于整页层之上，因此从整页升起的
/// 模态仍然覆盖整页，而不只是覆盖工作区。</para>
/// </remarks>
public sealed class MdiLayerHost : Grid
{
    private readonly ContentControl _workingArea;
    private readonly Canvas _childLayer;
    private readonly ContentControl _pageLayer;
    private readonly Border _veil;
    private readonly Panel _overlayLayer;

    /// <summary>
    /// Initializes the layer host with an empty working area.
    /// <para>以空工作区初始化层宿主。</para>
    /// </summary>
    public MdiLayerHost()
    {
        ClipToBounds = true;

        _workingArea = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };

        _childLayer = new Canvas
        {
            Background = null,
        };

        _pageLayer = new ContentControl
        {
            IsVisible = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };

        _veil = new Border
        {
            IsVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0)),
        };

        _overlayLayer = new Panel
        {
            Background = null,
        };

        Children.Add(_workingArea);
        Children.Add(_childLayer);
        Children.Add(_pageLayer);
        Children.Add(_veil);
        Children.Add(_overlayLayer);
    }

    /// <summary>
    /// Gets the surface that renders the shell's normal working content.
    /// <para>获取渲染 Shell 常规工作内容的表面。</para>
    /// </summary>
    public ContentControl WorkingArea => _workingArea;

    /// <summary>
    /// Gets the canvas that positions child surfaces.
    /// <para>获取用于定位子表面的画布。</para>
    /// </summary>
    public Canvas ChildLayer => _childLayer;

    /// <summary>
    /// Gets the layer that renders a full-page surface.
    /// <para>获取渲染整页表面的层。</para>
    /// </summary>
    public ContentControl PageLayer => _pageLayer;

    /// <summary>
    /// Gets the veil a modal raises over everything behind it.
    /// <para>获取模态在其后方内容之上升起的遮罩。</para>
    /// </summary>
    public Border Veil => _veil;

    /// <summary>
    /// Gets the layer that renders cards and sheets.
    /// <para>获取渲染卡片与面板的层。</para>
    /// </summary>
    public Panel OverlayLayer => _overlayLayer;

    /// <summary>
    /// Shows or hides the veil; while it is visible the layer below it receives no pointer input.
    /// <para>显示或隐藏遮罩；遮罩可见时其下方层不再接收指针输入。</para>
    /// </summary>
    /// <param name="visible">Whether the veil is shown. <para>是否显示遮罩。</para></param>
    public void SetVeil(bool visible) => _veil.IsVisible = visible;

    /// <summary>
    /// Shows a full-page surface, or clears the page layer when <paramref name="content"/> is null.
    /// <para>显示整页表面；<paramref name="content"/> 为 null 时清空整页层。</para>
    /// </summary>
    /// <param name="content">The page content, or null to leave the working area visible.
    /// <para>页面内容；为 null 时保持工作区可见。</para></param>
    public void ShowPage(Control? content)
    {
        _pageLayer.Content = content;
        _pageLayer.IsVisible = content is not null;
    }

    /// <summary>
    /// Shows a transactional card centred over the veil, replacing whatever the overlay layer held.
    /// <para>在遮罩之上居中显示事务型卡片，替换叠加层原有内容。</para>
    /// </summary>
    /// <param name="content">The card content. <para>卡片内容。</para></param>
    /// <param name="maxWidth">The widest the card may grow. <para>卡片可增长到的最大宽度。</para></param>
    public void ShowCard(Control content, double maxWidth = 520)
    {
        ArgumentNullException.ThrowIfNull(content);
        var card = new Border
        {
            Child = content,
            MaxWidth = maxWidth,
            MaxHeight = 640,
            Margin = new Thickness(24),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Background = ThemeBrush("MdiCardBackgroundBrush", Color.FromArgb(0xFF, 0x22, 0x22, 0x22)),
            BorderBrush = ThemeBrush("MdiChildBorderBrush", Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            BoxShadow = new BoxShadows(new BoxShadow
            {
                Blur = 32,
                OffsetX = 0,
                OffsetY = 10,
                Color = Color.FromArgb(0x80, 0, 0, 0),
            }),
        };
        SetOverlayContent(card);
    }

    /// <summary>
    /// Shows a shallow sheet anchored to the bottom edge, replacing whatever the overlay layer held.
    /// <para>在底边显示浅层面板，替换叠加层原有内容。</para>
    /// </summary>
    /// <param name="content">The sheet content. <para>面板内容。</para></param>
    public void ShowSheet(Control content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var sheet = new Border
        {
            Child = content,
            MaxHeight = 480,
            CornerRadius = new CornerRadius(14, 14, 0, 0),
            BorderThickness = new Thickness(1, 1, 1, 0),
            Background = ThemeBrush("MdiCardBackgroundBrush", Color.FromArgb(0xFF, 0x22, 0x22, 0x22)),
            BorderBrush = ThemeBrush("MdiChildBorderBrush", Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        SetOverlayContent(sheet);
    }

    /// <summary>
    /// Removes whatever the overlay layer holds.
    /// <para>移除叠加层持有的内容。</para>
    /// </summary>
    public void ClearOverlay() => _overlayLayer.Children.Clear();

    private void SetOverlayContent(Control content)
    {
        _overlayLayer.Children.Clear();
        _overlayLayer.Children.Add(content);
    }

    private static IBrush ThemeBrush(string key, Color fallback) =>
        Application.Current?.TryGetResource(key, null, out var found) == true && found is IBrush brush
            ? brush
            : new SolidColorBrush(fallback);
}