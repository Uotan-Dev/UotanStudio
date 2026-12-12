using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using UotanStudio.Views.Controls;
using Xunit;

namespace UotanStudio.Tests.Services;

public sealed class FtdiCardPanelTests
{
    [Fact]
    public void MeasureAndArrange_NarrowHost_UsesTwoEqualColumns()
    {
        var panel = CreateGridPanel(4, 8, 8);

        panel.Measure(new Size(500, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 500, panel.DesiredSize.Height));

        var rows = Rows(panel);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal(2, row.Count));
        Assert.Equal(0, rows[0][0].Bounds.X, 3);
        Assert.Equal(500, rows[0][1].Bounds.Right, 3);
        Assert.All(rows, row => Assert.Equal(row[0].Bounds.Width, row[1].Bounds.Width, 3));
    }

    [Fact]
    public void MeasureAndArrange_WideHost_UsesFourEqualColumns()
    {
        var panel = CreateGridPanel(4, 8, 8);

        panel.Measure(new Size(900, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 900, panel.DesiredSize.Height));

        var rows = Rows(panel);
        Assert.Single(rows);
        Assert.Equal(4, rows[0].Count);
        Assert.Equal(0, rows[0][0].Bounds.X, 3);
        Assert.Equal(900, rows[0][^1].Bounds.Right, 3);
    }

    [Fact]
    public void MeasureAndArrange_SpansFullRowChild_TakesWholeRowAndStartsNewRow()
    {
        var panel = CreateGridPanel(4, 8, 8);
        FtdiCardPanel.SetSpansFullRow(panel.Children[1], true);

        panel.Measure(new Size(900, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 900, panel.DesiredSize.Height));

        var rows = Rows(panel);
        Assert.Equal(3, rows.Count);
        Assert.Single(rows[1]);
        Assert.Equal(0, rows[1][0].Bounds.X, 3);
        Assert.Equal(900, rows[1][0].Bounds.Width, 3);
        Assert.Equal(2, rows[2].Count);
    }

    [Fact]
    public void MeasureAndArrange_GridRow_StretchesCardsToSameHeight()
    {
        var panel = new FtdiCardPanel
        {
            UseGridColumns = true,
            MinColumns = 2,
            MaxColumns = 2,
            PreferredCardWidth = 210,
            ItemSpacing = 8,
            LineSpacing = 8,
            UseLayoutRounding = false
        };

        panel.Children.Add(CreateChildWithHeight(210, 40));
        panel.Children.Add(CreateChildWithHeight(210, 20));
        panel.Children.Add(CreateChildWithHeight(210, 30));

        panel.Measure(new Size(500, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 500, panel.DesiredSize.Height));

        Assert.Equal(40, panel.Children[0].Bounds.Height, 3);
        Assert.Equal(40, panel.Children[1].Bounds.Height, 3);
        Assert.Equal(30, panel.Children[2].Bounds.Height, 3);
    }

    [Fact]
    public void MeasureAndArrange_WrapMode_IgnoresGridColumns()
    {
        var panel = new FtdiCardPanel
        {
            UseGridColumns = false,
            ItemSpacing = 8,
            LineSpacing = 8,
            UseLayoutRounding = false
        };

        foreach (var _ in Enumerable.Range(0, 4))
        {
            panel.Children.Add(CreateChild(60));
        }

        panel.Measure(new Size(900, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 900, panel.DesiredSize.Height));

        Assert.Equal(60, panel.Children[0].Bounds.Width, 3);
    }

    private static FtdiCardPanel CreateGridPanel(int childCount, double itemSpacing, double lineSpacing)
    {
        var panel = new FtdiCardPanel
        {
            UseGridColumns = true,
            MinColumns = 2,
            MaxColumns = 4,
            PreferredCardWidth = 210,
            ItemSpacing = itemSpacing,
            LineSpacing = lineSpacing,
            UseLayoutRounding = false
        };

        foreach (var _ in Enumerable.Range(0, childCount))
        {
            panel.Children.Add(CreateChild(210));
        }

        return panel;
    }

    private static Border CreateChild(double desiredWidth) => CreateChildWithHeight(desiredWidth, 40);

    private static Border CreateChildWithHeight(double desiredWidth, double desiredHeight) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch,
        VerticalAlignment = VerticalAlignment.Stretch,
        UseLayoutRounding = false,
        Child = new Border
        {
            Width = desiredWidth,
            Height = desiredHeight
        }
    };

    private static List<List<Control>> Rows(FtdiCardPanel panel) => panel.Children
        .Where(c => c.IsVisible)
        .GroupBy(c => Math.Round(c.Bounds.Y, 3))
        .OrderBy(g => g.Key)
        .Select(g => g.OrderBy(c => c.Bounds.X).ToList())
        .ToList();
}