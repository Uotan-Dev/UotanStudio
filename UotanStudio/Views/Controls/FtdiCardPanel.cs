using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace UotanStudio.Views.Controls;

/// <summary>
/// Lays out FTDI cards either as a wrapped row, a full-width vertical column, or a width-aware grid
/// that keeps two cards per row and grows to four once the host is wide enough.
/// <para>以换行行、满宽单列或宽度感知网格三种方式排布 FTDI 卡片：网格默认每行两张，宿主足够宽时增至四张。</para>
/// </summary>
public sealed partial class FtdiCardPanel : Panel
{
    private readonly List<Control> _visibleChildren = [];
    private readonly List<Rect> _horizontalRects = [];

    /// <summary>
    /// Defines the <see cref="SpansFullRow"/> attached property. A child marked with it is placed on a row of its own.
    /// <para>定义 <see cref="SpansFullRow"/> 附加属性。被标记的子项独占一整行。</para>
    /// </summary>
    public static readonly AttachedProperty<bool> SpansFullRowProperty =
        AvaloniaProperty.RegisterAttached<FtdiCardPanel, Control, bool>("SpansFullRow", false);

    static FtdiCardPanel()
    {
        AffectsMeasure<FtdiCardPanel>(
            OrientationProperty,
            UseGridColumnsProperty,
            ItemSpacingProperty,
            LineSpacingProperty,
            MinColumnsProperty,
            MaxColumnsProperty,
            PreferredCardWidthProperty,
            SpansFullRowProperty);
        AffectsArrange<FtdiCardPanel>(
            OrientationProperty,
            UseGridColumnsProperty,
            ItemSpacingProperty,
            LineSpacingProperty,
            MinColumnsProperty,
            MaxColumnsProperty,
            PreferredCardWidthProperty,
            SpansFullRowProperty);
    }

    /// <summary>
    /// Gets a value indicating whether a child occupies a full row of its own.
    /// <para>获取子项是否独占一整行。</para>
    /// </summary>
    public static bool GetSpansFullRow(Control element) => element.GetValue(SpansFullRowProperty);

    /// <summary>
    /// Sets whether a child occupies a full row of its own.
    /// <para>设置子项是否独占一整行。</para>
    /// </summary>
    public static void SetSpansFullRow(Control element, bool value) => element.SetValue(SpansFullRowProperty, value);

    /// <summary>
    /// Gets or sets the layout direction. Horizontal wraps cards into rows; vertical stacks them at full width.
    /// <para>获取或设置排布方向。横向把卡片折成多行，纵向以满宽堆叠。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = Orientation.Horizontal)]
    public partial Orientation Orientation { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the horizontal mode uses the width-aware column grid
    /// instead of wrapping by each card's own width.
    /// <para>获取或设置横向模式是否使用宽度感知列网格，而不是按每张卡片自身宽度折行。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = false)]
    public partial bool UseGridColumns { get; set; }

    /// <summary>
    /// Gets or sets the gap between adjacent cards in horizontal mode and between stacked cards in vertical mode.
    /// <para>获取或设置横向相邻卡片之间、纵向堆叠卡片之间的间距。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 10d)]
    public partial double ItemSpacing { get; set; }

    /// <summary>
    /// Gets or sets the gap between wrapped rows in horizontal mode.
    /// <para>获取或设置横向换行后的行间距。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 10d)]
    public partial double LineSpacing { get; set; }

    /// <summary>
    /// Gets or sets the number of columns used when the host is narrow. <para>获取或设置宿主较窄时使用的列数。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 2)]
    public partial int MinColumns { get; set; }

    /// <summary>
    /// Gets or sets the number of columns used once the host is wide enough. <para>获取或设置宿主足够宽时使用的列数。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 4)]
    public partial int MaxColumns { get; set; }

    /// <summary>
    /// Gets or sets the width one card needs before another column is added.
    /// <para>获取或设置再增加一列时单张卡片所需的宽度。</para>
    /// </summary>
    [GeneratedStyledProperty(DefaultValue = 210d)]
    public partial double PreferredCardWidth { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        _visibleChildren.Clear();
        _horizontalRects.Clear();

        foreach (var child in Children)
        {
            if (child.IsVisible)
            {
                _visibleChildren.Add(child);
            }
        }

        if (_visibleChildren.Count == 0)
        {
            return default;
        }

        var spacing = Math.Max(0, ItemSpacing);
        var lineSpacing = Math.Max(0, LineSpacing);

        if (Orientation == Orientation.Vertical)
        {
            foreach (var child in _visibleChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            }

            return MeasureVertical(availableSize, spacing);
        }

        return UseGridColumns
            ? MeasureGridColumns(availableSize, spacing, lineSpacing)
            : MeasureWrapped(availableSize, spacing, lineSpacing);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Orientation == Orientation.Vertical)
        {
            var spacing = Math.Max(0, ItemSpacing);
            var y = 0d;
            for (var index = 0; index < _visibleChildren.Count; index++)
            {
                var child = _visibleChildren[index];
                var height = child.DesiredSize.Height;
                child.Arrange(new Rect(0, y, finalSize.Width, height));
                y += height;
                if (index < _visibleChildren.Count - 1)
                {
                    y += spacing;
                }
            }

            return finalSize;
        }

        for (var index = 0; index < _horizontalRects.Count && index < _visibleChildren.Count; index++)
        {
            _visibleChildren[index].Arrange(_horizontalRects[index]);
        }

        return finalSize;
    }

    private Size MeasureVertical(Size availableSize, double spacing)
    {
        var width = double.IsFinite(availableSize.Width)
            ? Math.Max(0, availableSize.Width)
            : _visibleChildren.Max(child => child.DesiredSize.Width);
        var height = 0d;

        for (var index = 0; index < _visibleChildren.Count; index++)
        {
            height += _visibleChildren[index].DesiredSize.Height;
            if (index < _visibleChildren.Count - 1)
            {
                height += spacing;
            }
        }

        return new Size(width, height);
    }

    private Size MeasureWrapped(Size availableSize, double spacing, double lineSpacing)
    {
        foreach (var child in _visibleChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        if (!double.IsFinite(availableSize.Width))
        {
            var x = 0d;
            var height = 0d;
            foreach (var child in _visibleChildren)
            {
                _horizontalRects.Add(new Rect(x, 0, child.DesiredSize.Width, child.DesiredSize.Height));
                x += child.DesiredSize.Width + spacing;
                height = Math.Max(height, child.DesiredSize.Height);
            }

            return new Size(Math.Max(0, x - spacing), height);
        }

        var availableWidth = Math.Max(0, availableSize.Width);
        var cursorX = 0d;
        var cursorY = 0d;
        var rowHeight = 0d;

        foreach (var child in _visibleChildren)
        {
            var width = child.DesiredSize.Width;
            if (cursorX > 0 && cursorX + spacing + width > availableWidth)
            {
                cursorY += rowHeight + lineSpacing;
                cursorX = 0;
                rowHeight = 0;
            }
            else if (cursorX > 0)
            {
                cursorX += spacing;
            }

            _horizontalRects.Add(new Rect(cursorX, cursorY, width, child.DesiredSize.Height));
            cursorX += width;
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
        }

        return new Size(availableWidth, cursorY + rowHeight);
    }

    private Size MeasureGridColumns(Size availableSize, double spacing, double lineSpacing)
    {
        if (!double.IsFinite(availableSize.Width))
        {
            var x = 0d;
            var height = 0d;
            foreach (var child in _visibleChildren)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                _horizontalRects.Add(new Rect(x, 0, child.DesiredSize.Width, child.DesiredSize.Height));
                x += child.DesiredSize.Width + spacing;
                height = Math.Max(height, child.DesiredSize.Height);
            }

            return new Size(Math.Max(0, x - spacing), height);
        }

        var minColumns = Math.Max(1, MinColumns);
        var maxColumns = Math.Max(minColumns, MaxColumns);
        var preferredWidth = Math.Max(1, PreferredCardWidth);
        var availableWidth = Math.Max(0, availableSize.Width);

        var columns = minColumns;
        if (availableWidth >= maxColumns * preferredWidth + spacing * (maxColumns - 1))
        {
            columns = maxColumns;
        }

        var columnWidth = Math.Max(0, (availableWidth - spacing * (columns - 1)) / columns);

        foreach (var child in _visibleChildren)
        {
            var width = GetSpansFullRow(child) ? availableWidth : columnWidth;
            child.Measure(new Size(width, double.PositiveInfinity));
        }

        var cursorX = 0d;
        var cursorY = 0d;
        var rowHeight = 0d;
        var column = 0;
        var rowStart = 0;

        void FlushRow()
        {
            for (var index = rowStart; index < _horizontalRects.Count; index++)
            {
                var rect = _horizontalRects[index];
                _horizontalRects[index] = new Rect(rect.X, rect.Y, rect.Width, rowHeight);
            }
        }

        foreach (var child in _visibleChildren)
        {
            var height = child.DesiredSize.Height;
            var spansFullRow = GetSpansFullRow(child);

            if (spansFullRow)
            {
                if (column > 0)
                {
                    FlushRow();
                    cursorY += rowHeight + lineSpacing;
                    rowHeight = 0;
                    column = 0;
                }

                _horizontalRects.Add(new Rect(0, cursorY, availableWidth, height));
                rowStart = _horizontalRects.Count;
                cursorY += height + lineSpacing;
                continue;
            }

            if (column >= columns)
            {
                FlushRow();
                cursorY += rowHeight + lineSpacing;
                cursorX = 0;
                rowHeight = 0;
                column = 0;
                rowStart = _horizontalRects.Count;
            }
            else if (column > 0)
            {
                cursorX = column * (columnWidth + spacing);
            }

            _horizontalRects.Add(new Rect(cursorX, cursorY, columnWidth, height));
            cursorX = column * (columnWidth + spacing) + columnWidth;
            rowHeight = Math.Max(rowHeight, height);
            column++;
        }

        FlushRow();
        var totalHeight = column > 0 ? cursorY + rowHeight : Math.Max(0, cursorY - lineSpacing);
        return new Size(availableWidth, totalHeight);
    }
}