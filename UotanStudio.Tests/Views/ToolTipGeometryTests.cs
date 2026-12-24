using Avalonia;
using Avalonia.Controls;
using UotanStudio.Views.ToolTips;
using Xunit;

namespace UotanStudio.Tests.Views;

public class ToolTipGeometryTests
{
    private static readonly Rect WorkArea = new(0, 0, 1000, 800);

    [Fact]
    public void ComputeTargetPlacement_CompactAnchor_PlacesAboveAndCenters()
    {
        var anchor = new Rect(200, 400, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(240, 415), new Size(120, 40), null, 0, 0, WorkArea);

        AssertClose(180, result.VisualTopLeft.X);
        AssertClose(354, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_CompactAnchorNearTop_FlipsBelow()
    {
        var anchor = new Rect(200, 4, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(240, 19), new Size(120, 40), null, 0, 0, WorkArea);

        AssertClose(180, result.VisualTopLeft.X);
        AssertClose(40, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Bottom, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_WideRow_FollowsPointerHorizontally()
    {
        var anchor = new Rect(100, 300, 400, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(320, 315), new Size(150, 50), null, 0, 0, WorkArea);

        AssertClose(245, result.VisualTopLeft.X);
        AssertClose(244, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_LargeAnchor_PlacesNearPointer()
    {
        var anchor = new Rect(100, 500, 400, 200);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(300, 550), new Size(100, 40), null, 0, 0, WorkArea);

        AssertClose(314, result.VisualTopLeft.X);
        AssertClose(498, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_TopWithOffsets_AppliesBothOffsets()
    {
        var anchor = new Rect(200, 400, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(240, 415), new Size(120, 40), PlacementMode.Top, 10, -5, WorkArea);

        AssertClose(190, result.VisualTopLeft.X);
        AssertClose(349, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_BottomNearBottomEdge_FlipsAbove()
    {
        var anchor = new Rect(200, 770, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(240, 785), new Size(120, 40), PlacementMode.Bottom, 0, 0, WorkArea);

        AssertClose(180, result.VisualTopLeft.X);
        AssertClose(724, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_LeftNearLeftEdge_FlipsRight()
    {
        var anchor = new Rect(10, 300, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(50, 315), new Size(120, 40), PlacementMode.Left, 0, 0, WorkArea);

        AssertClose(96, result.VisualTopLeft.X);
        AssertClose(295, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Right, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_CenterCentersCardWithoutEdge()
    {
        var anchor = new Rect(200, 200, 100, 40);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(250, 220), new Size(120, 50), PlacementMode.Center, 0, 0, WorkArea);

        AssertClose(190, result.VisualTopLeft.X);
        AssertClose(195, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.None, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_PointerNearCorner_FlipsInsideWorkArea()
    {
        var anchor = new Rect(900, 750, 60, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(990, 790), new Size(100, 40), PlacementMode.Pointer, 0, 0, WorkArea);

        AssertClose(890, result.VisualTopLeft.X);
        AssertClose(750, result.VisualTopLeft.Y);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ComputeTargetPlacement_CardWiderThanWorkArea_ClampsLeftEdge()
    {
        var anchor = new Rect(950, 300, 80, 30);

        var result = MorphingToolTipGeometry.ComputeTargetPlacement(
            anchor, new Point(990, 315), new Size(300, 40), null, 0, 0, WorkArea);

        AssertClose(694, result.VisualTopLeft.X);
        Assert.Equal(MorphingToolTipEdge.Top, result.Edge);
    }

    [Fact]
    public void ShouldGlide_CenterDistanceAtThreshold_GlidesAndBeyondDoesNot()
    {
        Assert.True(MorphingToolTipGeometry.ShouldGlide(new Point(0, 0), new Point(260, 0)));
        Assert.False(MorphingToolTipGeometry.ShouldGlide(new Point(0, 0), new Point(260.01, 0)));
    }

    [Fact]
    public void ComputeGlideDurationMs_InterpolatesBetweenMinimumAndMaximum()
    {
        AssertClose(135, MorphingToolTipGeometry.ComputeGlideDurationMs(new Point(0, 0), new Point(0, 0)));
        AssertClose(155, MorphingToolTipGeometry.ComputeGlideDurationMs(new Point(0, 0), new Point(130, 0)));
        AssertClose(175, MorphingToolTipGeometry.ComputeGlideDurationMs(new Point(0, 0), new Point(300, 0)));
    }

    [Fact]
    public void EaseOutCubic_InteriorAndOutsideInputs_ClampAndDecelerate()
    {
        AssertClose(0, MorphingToolTipGeometry.EaseOutCubic(-0.5));
        AssertClose(0, MorphingToolTipGeometry.EaseOutCubic(0));
        AssertClose(0.875, MorphingToolTipGeometry.EaseOutCubic(0.5));
        AssertClose(1, MorphingToolTipGeometry.EaseOutCubic(1));
        AssertClose(1, MorphingToolTipGeometry.EaseOutCubic(1.5));
    }

    private static void AssertClose(double expected, double actual) =>
        Assert.True(Math.Abs(expected - actual) < 1e-6, $"Expected {expected}, got {actual}.");
}