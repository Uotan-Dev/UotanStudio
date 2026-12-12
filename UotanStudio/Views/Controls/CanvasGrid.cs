using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace UotanStudio.Views.Controls;

/// <summary>
/// Draws the node canvas background grid in screen space from the canvas pan offset and zoom.
/// <para>按画布平移与缩放，在屏幕坐标中绘制节点画布背景网格。</para>
/// </summary>
/// <remarks>
/// <para>
/// NodifyM's own grid line only repaints when <c>OffsetX</c>/<c>OffsetY</c> change: the class handlers that
/// invalidate it are attached in <c>OnInitialized</c> and disposed in <c>OnUnloaded</c>, so after the page is
/// detached and re-attached by the dock the grid keeps its last rendering, and a pure zoom change never
/// invalidates it because <c>Zoom</c> has no handler at all. This control owns both inputs and repaints on either.
/// </para>
/// <para>
/// NodifyM 自带的网格线只在 OffsetX/OffsetY 变化时刷新：失效回调在 OnInitialized 挂接、在 OnUnloaded 释放，
/// 页面被停靠容器摘下再挂回后网格就停在上一次的画面，而纯缩放因 Zoom 没有回调从不触发刷新。本控件自行持有这两个输入并在任一变化时重绘。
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

        var step = spacing * zoom;
        if (step < 2)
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

        var pen = new Pen(brush, Math.Max(LineThickness, 0.5));

        var panX = offsetX * zoom;
        var firstIndexX = (long)Math.Floor(-panX / step);
        for (var k = firstIndexX; ; k++)
        {
            var x = (k * step) + panX;
            if (x > width)
            {
                break;
            }

            if (x >= -step)
            {
                context.DrawLine(pen, new Point(x, 0), new Point(x, height));
            }
        }

        var panY = offsetY * zoom;
        var firstIndexY = (long)Math.Floor(-panY / step);
        for (var k = firstIndexY; ; k++)
        {
            var y = (k * step) + panY;
            if (y > height)
            {
                break;
            }

            if (y >= -step)
            {
                context.DrawLine(pen, new Point(0, y), new Point(width, y));
            }
        }
    }
}
