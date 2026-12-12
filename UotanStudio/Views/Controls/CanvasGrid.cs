using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace UotanStudio.Views.Controls;

/// <summary>
/// Draws the node canvas background grid in canvas units inside the editor's grid-line slot.
/// <para>在编辑器的网格槽位内，按画布单位绘制节点画布背景网格。</para>
/// </summary>
/// <remarks>
/// <para>
/// NodifyM fills the whole editor template with an opaque canvas background, so a grid placed beside the editor is
/// always hidden; the editor's <c>GridLineTemplate</c> is the only backdrop that paints above that fill and below the
/// nodes and connections. That slot also sits inside the editor's zoom transform, so this control draws in canvas
/// units and lets the editor scale it, which keeps the grid aligned with the nodes at every zoom level. NodifyM's own
/// grid line only repaints when its <c>OffsetX</c>/<c>OffsetY</c> change and never on zoom; every input here is
/// registered with <c>AffectsRender</c>, so pan and zoom both repaint it.
/// </para>
/// <para>
/// NodifyM 用不透明的画布底色铺满整个编辑器模板，因此放在编辑器旁边的网格总会被遮住；编辑器的
/// <c>GridLineTemplate</c> 是唯一既能画在底色之上、又位于节点与连线之下的背景槽位。该槽位同时处在编辑器的缩放变换内，
/// 所以本控件按画布单位绘制、由编辑器负责缩放，使网格在任何缩放级别都与节点对齐。NodifyM 自带的网格线只在
/// OffsetX/OffsetY 变化时刷新、缩放时从不刷新；这里每个输入都登记到 AffectsRender，平移与缩放都会重绘。
/// </para>
/// </remarks>
internal sealed class CanvasGrid : Control
{
    /// <summary>Spacing in canvas units between two grid lines.</summary>
    /// <para>两条网格线之间的画布单位距离。</para>
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(Zoom), 1d);

    /// <summary>Horizontal canvas pan offset in canvas units.</summary>
    /// <para>画布水平平移量（画布单位）。</para>
    public static readonly StyledProperty<double> OffsetXProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(OffsetX));

    /// <summary>Vertical canvas pan offset in canvas units.</summary>
    /// <para>画布垂直平移量（画布单位）。</para>
    public static readonly StyledProperty<double> OffsetYProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(OffsetY));

    /// <summary>Canvas units between two grid lines.</summary>
    /// <para>两条网格线之间的画布单位距离。</para>
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(Spacing), 20d);

    /// <summary>Thickness of a grid line in screen pixels.</summary>
    /// <para>一条网格线的屏幕像素粗细。</para>
    public static readonly StyledProperty<double> LineThicknessProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(LineThickness), 1d);

    /// <summary>Brush of a grid line.</summary>
    /// <para>网格线画刷。</para>
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<CanvasGrid, IBrush?>(nameof(LineBrush));

    static CanvasGrid()
    {
        AffectsRender<CanvasGrid>(
            ZoomProperty,
            OffsetXProperty,
            OffsetYProperty,
            SpacingProperty,
            LineThicknessProperty,
            LineBrushProperty);
    }

    /// <summary>Current canvas zoom, where 1 renders the canvas unscaled.<para>当前画布缩放比例，1 表示未缩放。</para></summary>
    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>Horizontal canvas pan offset in canvas units.<para>画布水平平移量（画布单位）。</para></summary>
    public double OffsetX
    {
        get => GetValue(OffsetXProperty);
        set => SetValue(OffsetXProperty, value);
    }

    /// <summary>Vertical canvas pan offset in canvas units.<para>画布垂直平移量（画布单位）。</para></summary>
    public double OffsetY
    {
        get => GetValue(OffsetYProperty);
        set => SetValue(OffsetYProperty, value);
    }

    /// <summary>Canvas units between two grid lines.<para>两条网格线之间的画布单位距离。</para></summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Thickness of a grid line in screen pixels.<para>一条网格线的屏幕像素粗细。</para></summary>
    public double LineThickness
    {
        get => GetValue(LineThicknessProperty);
        set => SetValue(LineThicknessProperty, value);
    }

    /// <summary>Brush of a grid line.<para>网格线画刷。</para></summary>
    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        base.Render(context);

        if (LineBrush is not { } brush)
        {
            return;
        }

        var zoom = Zoom;
        if (double.IsNaN(zoom) || double.IsInfinity(zoom) || zoom <= 0)
        {
            zoom = 1;
        }

        var spacing = Spacing;
        if (double.IsNaN(spacing) || double.IsInfinity(spacing) || spacing <= 0)
        {
            return;
        }

        // The editor scales this control by the zoom factor, so check the on-screen spacing before drawing.
        // 编辑器会按缩放比例缩放本控件，因此先检查屏幕上的线间距。
        if (spacing * zoom < 2)
        {
            return;
        }

        var bounds = Bounds;
        var width = bounds.Width;
        var height = bounds.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var offsetX = OffsetX;
        var offsetY = OffsetY;
        if (double.IsNaN(offsetX) || double.IsInfinity(offsetX))
        {
            offsetX = 0;
        }

        if (double.IsNaN(offsetY) || double.IsInfinity(offsetY))
        {
            offsetY = 0;
        }

        // Convert the screen-pixel thickness back to canvas units so the editor's zoom keeps lines one pixel wide.
        // 把屏幕像素粗细换算回画布单位，使编辑器缩放后线条仍是 1 像素宽。
        var pen = new Pen(brush, Math.Max(LineThickness, 0.5) / zoom);

        var firstIndexX = (long)Math.Floor(-offsetX / spacing);
        for (var k = firstIndexX; ; k++)
        {
            var x = (k * spacing) + offsetX;
            if (x > width)
            {
                break;
            }

            if (x >= -spacing)
            {
                context.DrawLine(pen, new Point(x, 0), new Point(x, height));
            }
        }

        var firstIndexY = (long)Math.Floor(-offsetY / spacing);
        for (var k = firstIndexY; ; k++)
        {
            var y = (k * spacing) + offsetY;
            if (y > height)
            {
                break;
            }

            if (y >= -spacing)
            {
                context.DrawLine(pen, new Point(0, y), new Point(width, y));
            }
        }
    }
}