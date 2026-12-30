using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.VisualTree;
using NodifyM.Avalonia.Controls;
using NodifyM.Avalonia.Events;

namespace UotanStudio.Views.Nodes;

/// <summary>Renders the node canvas overview with cached pens and allocation-free node traversal.
/// <para>使用缓存画笔与无分配节点遍历绘制节点画布概览。</para>
/// </summary>
internal sealed class NodeMinimap : Control
{
    public static readonly StyledProperty<NodifyEditor?> EditorProperty =
        AvaloniaProperty.Register<NodeMinimap, NodifyEditor?>(nameof(Editor));

    public static readonly StyledProperty<IBrush?> MapBackgroundProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(MapBackground),
            new SolidColorBrush(Color.FromArgb(190, 30, 30, 30)));

    public static readonly StyledProperty<IBrush?> MapBorderBrushProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(MapBorderBrush),
            new SolidColorBrush(Color.FromArgb(220, 220, 220, 220)));

    public static readonly StyledProperty<IBrush?> NodeBrushProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(NodeBrush),
            new SolidColorBrush(Color.FromArgb(170, 150, 190, 255)));

    public static readonly StyledProperty<IBrush?> NodeBorderBrushProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(NodeBorderBrush),
            new SolidColorBrush(Color.FromArgb(220, 98, 140, 210)));

    public static readonly StyledProperty<IBrush?> ViewportBrushProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(ViewportBrush),
            new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)));

    public static readonly StyledProperty<IBrush?> ViewportBorderBrushProperty =
        AvaloniaProperty.Register<NodeMinimap, IBrush?>(nameof(ViewportBorderBrush),
            new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)));

    private NodifyEditor? _subscribedEditor;
    private bool _isDragging;
    private bool _pensDirty = true;
    private IPen? _mapBorderPen;
    private IPen? _nodePen;
    private IPen? _viewportPen;

    /// <summary>Gets or sets the editor shown by this minimap. <para>获取或设置小地图显示的编辑器。</para></summary>
    public NodifyEditor? Editor
    {
        get => GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }

    /// <summary>Gets or sets the map background brush. <para>获取或设置地图背景画刷。</para></summary>
    public IBrush? MapBackground
    {
        get => GetValue(MapBackgroundProperty);
        set => SetValue(MapBackgroundProperty, value);
    }

    /// <summary>Gets or sets the map border brush. <para>获取或设置地图边框画刷。</para></summary>
    public IBrush? MapBorderBrush
    {
        get => GetValue(MapBorderBrushProperty);
        set => SetValue(MapBorderBrushProperty, value);
    }

    /// <summary>Gets or sets the node fill brush. <para>获取或设置节点填充画刷。</para></summary>
    public IBrush? NodeBrush
    {
        get => GetValue(NodeBrushProperty);
        set => SetValue(NodeBrushProperty, value);
    }

    /// <summary>Gets or sets the node border brush. <para>获取或设置节点边框画刷。</para></summary>
    public IBrush? NodeBorderBrush
    {
        get => GetValue(NodeBorderBrushProperty);
        set => SetValue(NodeBorderBrushProperty, value);
    }

    /// <summary>Gets or sets the viewport fill brush. <para>获取或设置视口填充画刷。</para></summary>
    public IBrush? ViewportBrush
    {
        get => GetValue(ViewportBrushProperty);
        set => SetValue(ViewportBrushProperty, value);
    }

    /// <summary>Gets or sets the viewport border brush. <para>获取或设置视口边框画刷。</para></summary>
    public IBrush? ViewportBorderBrush
    {
        get => GetValue(ViewportBorderBrushProperty);
        set => SetValue(ViewportBorderBrushProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == EditorProperty)
        {
            AttachEditor(Editor);
            return;
        }

        if (change.Property == MapBackgroundProperty
            || change.Property == MapBorderBrushProperty
            || change.Property == NodeBrushProperty
            || change.Property == NodeBorderBrushProperty
            || change.Property == ViewportBrushProperty
            || change.Property == ViewportBorderBrushProperty)
        {
            _pensDirty = true;
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachEditor(Editor);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        AttachEditor(null);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _isDragging = true;
        e.Pointer.Capture(this);
        PanViewportTo(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDragging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        PanViewportTo(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging)
        {
            return;
        }

        _isDragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!TryGetMapGeometry(out var worldBounds, out var mapBounds, out var scale))
        {
            return;
        }

        UpdatePens();
        var bounds = Bounds;
        var full = new Rect(0, 0, bounds.Width, bounds.Height);
        if (MapBackground is { } background)
        {
            context.FillRectangle(background, full, 0f);
        }

        context.DrawRectangle(null, _mapBorderPen, full.Deflate(0.5));
        var panel = Editor?.ItemsPanelRoot;
        if (panel is not null)
        {
            var children = panel.Children;
            for (var index = 0; index < children.Count; index++)
            {
                if (GetNode(children[index]) is not { } node)
                {
                    continue;
                }

                var rect = MapRect(new Rect(node.Location, GetNodeSize(node)), worldBounds, mapBounds, scale);
                if (rect.Width <= 0 || rect.Height <= 0)
                {
                    continue;
                }

                if (NodeBrush is { } nodeBrush)
                {
                    context.FillRectangle(nodeBrush, rect, 0f);
                }

                context.DrawRectangle(null, _nodePen, rect.Deflate(0.5));
            }
        }

        if (Editor is not { } editor)
        {
            return;
        }

        var viewport = MapRect(GetViewportWorldRect(editor), worldBounds, mapBounds, scale);
        if (ViewportBrush is { } viewportBrush)
        {
            context.FillRectangle(viewportBrush, viewport, 0f);
        }

        context.DrawRectangle(null, _viewportPen, viewport.Deflate(0.6));
    }

    private void UpdatePens()
    {
        if (!_pensDirty)
        {
            return;
        }

        _pensDirty = false;
        _mapBorderPen = CreatePen(MapBorderBrush, 1.0);
        _nodePen = CreatePen(NodeBorderBrush, 1.0);
        _viewportPen = CreatePen(ViewportBorderBrush, 1.2);
    }

    private static IPen? CreatePen(IBrush? brush, double thickness)
    {
        return brush is null
            ? null
            : new ImmutablePen(brush.ToImmutable(), thickness, null, (PenLineCap)0, (PenLineJoin)1, 10.0);
    }

    private void AttachEditor(NodifyEditor? editor)
    {
        if (ReferenceEquals(_subscribedEditor, editor))
        {
            return;
        }

        if (_subscribedEditor is { } old)
        {
            old.PropertyChanged -= OnEditorPropertyChanged;
            old.SizeChanged -= OnEditorSizeChanged;
            old.LayoutUpdated -= OnEditorLayoutUpdated;
            old.RemoveHandler(BaseNode.LocationChangedEvent, new Action<object, NodeLocationEventArgs>(OnEditorNodeLocationChanged));
        }

        _subscribedEditor = editor;
        if (editor is not null)
        {
            editor.PropertyChanged += OnEditorPropertyChanged;
            editor.SizeChanged += OnEditorSizeChanged;
            editor.LayoutUpdated += OnEditorLayoutUpdated;
            editor.AddHandler(BaseNode.LocationChangedEvent, new Action<object, NodeLocationEventArgs>(OnEditorNodeLocationChanged), RoutingStrategies.Bubble, false);
        }

        InvalidateVisual();
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == NodifyEditor.OffsetXProperty
            || e.Property == NodifyEditor.OffsetYProperty
            || e.Property == NodifyEditor.ZoomProperty
            || e.Property == BoundsProperty)
        {
            InvalidateVisual();
        }
    }

    private void OnEditorSizeChanged(object? sender, SizeChangedEventArgs e) => InvalidateVisual();

    private void OnEditorLayoutUpdated(object? sender, EventArgs e) => InvalidateVisual();

    private void OnEditorNodeLocationChanged(object? sender, NodeLocationEventArgs e) => InvalidateVisual();

    private void PanViewportTo(Point mapPoint)
    {
        if (!TryGetMapGeometry(out var worldBounds, out var mapBounds, out var scale) || scale <= 0 || Editor is not { } editor)
        {
            return;
        }

        var x = Math.Clamp(mapPoint.X, mapBounds.Left, mapBounds.Right);
        var y = Math.Clamp(mapPoint.Y, mapBounds.Top, mapBounds.Bottom);
        var worldX = worldBounds.Left + ((x - mapBounds.Left) / scale);
        var worldY = worldBounds.Top + ((y - mapBounds.Top) / scale);
        var bounds = editor.Bounds;
        editor.OffsetX = -worldX + (bounds.Width / 2);
        editor.OffsetY = -worldY + (bounds.Height / 2);
        editor.ViewTranslateTransform.X = editor.OffsetX;
        editor.ViewTranslateTransform.Y = editor.OffsetY;
        InvalidateVisual();
    }

    private bool TryGetMapGeometry(out Rect worldBounds, out Rect mapBounds, out double scale)
    {
        worldBounds = default;
        mapBounds = default;
        scale = 1;
        if (Editor is not { } editor || Bounds.Width <= 1 || Bounds.Height <= 1
            || editor.Bounds.Width <= 1 || editor.Bounds.Height <= 1)
        {
            return false;
        }

        var viewport = GetViewportWorldRect(editor);
        Rect? nodes = null;
        if (editor.ItemsPanelRoot is { } panel)
        {
            var children = panel.Children;
            for (var index = 0; index < children.Count; index++)
            {
                if (GetNode(children[index]) is not { } node)
                {
                    continue;
                }

                var rect = new Rect(node.Location, GetNodeSize(node));
                nodes = nodes is { } previous ? previous.Union(rect) : rect;
            }
        }

        worldBounds = nodes is { } content ? content.Union(viewport) : viewport;
        worldBounds = Inflate(worldBounds, 20);
        worldBounds = EnsureMinSize(worldBounds, 120, 80);
        var mapWidth = Math.Max(1, Bounds.Width - 16);
        var mapHeight = Math.Max(1, Bounds.Height - 16);
        scale = Math.Min(mapWidth / worldBounds.Width, mapHeight / worldBounds.Height);
        if (scale <= 0 || double.IsNaN(scale))
        {
            return false;
        }

        mapBounds = new Rect(
            (Bounds.Width - (worldBounds.Width * scale)) / 2,
            (Bounds.Height - (worldBounds.Height * scale)) / 2,
            worldBounds.Width * scale,
            worldBounds.Height * scale);
        return true;
    }

    private static BaseNode? GetNode(Control control)
    {
        if (control is BaseNode node)
        {
            return node;
        }

        if (control is ContentPresenter { Child: BaseNode presented })
        {
            return presented;
        }

        foreach (var child in control.GetVisualChildren())
        {
            if (child is BaseNode nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static Size GetNodeSize(BaseNode node)
    {
        var bounds = node.Bounds;
        var desired = node.DesiredSize;
        var width = Math.Max(6, bounds.Width > 0 ? bounds.Width : desired.Width);
        var height = Math.Max(4, bounds.Height > 0 ? bounds.Height : desired.Height);
        return new Size(width, height);
    }

    private static Rect GetViewportWorldRect(NodifyEditor editor)
    {
        var bounds = editor.Bounds;
        return new Rect(-editor.OffsetX, -editor.OffsetY, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
    }

    private static Rect MapRect(Rect worldRect, Rect worldBounds, Rect mapBounds, double scale)
    {
        return new Rect(
            mapBounds.X + ((worldRect.X - worldBounds.X) * scale),
            mapBounds.Y + ((worldRect.Y - worldBounds.Y) * scale),
            Math.Max(1, worldRect.Width * scale),
            Math.Max(1, worldRect.Height * scale));
    }

    private static Rect Inflate(Rect rect, double amount)
        => new(rect.Left - amount, rect.Top - amount, rect.Width + (amount * 2), rect.Height + (amount * 2));

    private static Rect EnsureMinSize(Rect rect, double minWidth, double minHeight)
    {
        var width = Math.Max(minWidth, rect.Width);
        var height = Math.Max(minHeight, rect.Height);
        return new Rect(
            (rect.X + (rect.Width / 2)) - (width / 2),
            (rect.Y + (rect.Height / 2)) - (height / 2),
            width,
            height);
    }
}