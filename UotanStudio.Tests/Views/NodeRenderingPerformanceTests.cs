using Avalonia;
using NodifyM.Avalonia.ViewModelBase;
using UotanStudio.Views.Nodes;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class NodeRenderingPerformanceTests
{
    [Fact]
    public void CoalescedAlignmentLines_AddingGuides_StaysStagedUntilCommit()
    {
        var list = new CoalescedAlignmentLineList();
        var collectionChanges = 0;
        var commits = 0;
        list.CollectionChanged += (_, _) => collectionChanges++;
        list.Changed += (_, _) => commits++;
        var guide = new AlignmentLineViewModel(new Point(0, 10), new Point(100, 10));

        list.Clear();
        list.Add(guide);

        Assert.Single(list.Guides);
        Assert.Same(guide, list.Guides[0]);
        Assert.Empty(list);
        Assert.Equal(0, collectionChanges);
        Assert.Equal(0, commits);

        list.Commit();

        Assert.Equal(1, commits);
        Assert.Equal(0, collectionChanges);
        Assert.Empty(list);

        list.Clear();
        list.Commit();

        Assert.Empty(list.Guides);
        Assert.Equal(2, commits);
    }

    [Fact]
    public void IsConnectionHit_PointOnBezier_ReturnsTrue()
    {
        var source = new Point(100, 100);
        var target = new Point(400, 300);

        Assert.True(NodeEditorView.IsConnectionHit(source, target, new Point(250, 200), 1));
    }

    [Fact]
    public void IsConnectionHit_PointNearStraightEnds_ReturnsTrue()
    {
        var source = new Point(100, 100);
        var target = new Point(400, 300);

        Assert.True(NodeEditorView.IsConnectionHit(source, target, new Point(110, 100), 1));
        Assert.True(NodeEditorView.IsConnectionHit(source, target, new Point(390, 300), 1));
    }

    [Fact]
    public void IsConnectionHit_PointAwayFromWire_ReturnsFalse()
    {
        var source = new Point(100, 100);
        var target = new Point(400, 300);

        Assert.False(NodeEditorView.IsConnectionHit(source, target, new Point(250, 230), 1));
    }

    [Fact]
    public void WireStyle_ThicknessAndArrow_KeepFlowAndSelectionScaling()
    {
        Assert.True(NodeWireStyle.ThicknessFor(flow: true, selected: false) > NodeWireStyle.ThicknessFor(flow: false, selected: false));
        Assert.True(NodeWireStyle.ThicknessFor(flow: false, selected: true) > NodeWireStyle.ThicknessFor(flow: false, selected: false));
        Assert.True(NodeWireStyle.ArrowSizeFor(flow: true).Width > NodeWireStyle.ArrowSizeFor(flow: false).Width);
    }
}