using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace UotanStudio.Views.Controls;

internal sealed class CanvasGrid : Control
{
    /// <summary>Spacing in canvas units between two grid lines. <para>相邻网格线的间距，以画布单位计。</para></summary>
    /// <para>两条网格线之间的画布单位距离。</para>
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(Zoom), 1d);

    /// <summary>Horizontal canvas pan offset in canvas units. <para>水平平移量，以画布单位计。</para></summary>
    /// <para>画布水平平移量（画布单位）。</para>
    public static readonly StyledProperty<double> OffsetXProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(OffsetX));

    /// <summary>Vertical canvas pan offset in canvas units. <para>垂直平移量，以画布单位计。</para></summary>
    /// <para>画布垂直平移量（画布单位）。</para>
    public static readonly StyledProperty<double> OffsetYProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(OffsetY));

    /// <summary>Canvas units between two grid lines. <para>相邻网格线的画布单位数。</para></summary>
    /// <para>两条网格线之间的画布单位距离。</para>
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(Spacing), 20d);

    /// <summary>Thickness of a grid line in screen pixels. <para>网格线的屏幕像素宽度。</para></summary>
    /// <para>一条网格线的屏幕像素粗细。</para>
    public static readonly StyledProperty<double> LineThicknessProperty =
        AvaloniaProperty.Register<CanvasGrid, double>(nameof(LineThickness), 1d);

    /// <summary>Brush of a grid line. <para>绘制网格线的画刷。</para></summary>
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