using Avalonia;
using UotanStudio.Views.Behaviors;
using Xunit;

namespace UotanStudio.Tests.Views;

public class EditorSmoothScrollStateTests
{
    private static readonly double TimeConstant = 0.08 / Math.Log(2.0);

    [Fact]
    public void AddWheelDelta_SingleNotch_MovesTargetByWheelStep()
    {
        var state = new EditorSmoothScrollBehavior.SmoothScrollState();
        state.Reset(new Vector(0, 100));

        state.AddWheelDelta(new Vector(0, 1), new Vector(0, 1000));

        var expected = 100 - 128.0 / 0.25 * TimeConstant;
        Assert.Equal(100, state.Offset.Y);
        Assert.True(Math.Abs(state.Target.Y - expected) < 1e-6);
    }

    [Fact]
    public void AddWheelDelta_BeyondBounds_ClampsTargetToScrollableRange()
    {
        var state = new EditorSmoothScrollBehavior.SmoothScrollState();
        state.Reset(new Vector(0, 0));
        var maximum = new Vector(0, 200);

        state.AddWheelDelta(new Vector(0, -100), maximum);
        Assert.Equal(maximum, state.Target);

        state.AddWheelDelta(new Vector(0, 100), maximum);
        Assert.Equal(new Vector(0, 0), state.Target);
    }

    [Fact]
    public void Advance_TowardTarget_ConvergesWithoutOvershoot()
    {
        var state = new EditorSmoothScrollBehavior.SmoothScrollState();
        state.Reset(new Vector(0, 0));
        state.AddWheelDelta(new Vector(0, -1), new Vector(0, 1000));
        var target = state.Target;
        var previous = state.Offset;
        var active = true;

        for (var i = 0; i < 300 && active; i++)
        {
            var next = state.Advance(0.016, out active);
            Assert.True(next.Y >= previous.Y);
            Assert.True(next.Y <= target.Y + 1e-9);
            previous = next;
        }

        Assert.False(active);
        Assert.Equal(target, state.Offset);
    }

    [Fact]
    public void ClampTarget_AfterExtentShrinks_StaysWithinNewMaximum()
    {
        var state = new EditorSmoothScrollBehavior.SmoothScrollState();
        state.Reset(new Vector(0, 0));
        state.AddWheelDelta(new Vector(0, -100), new Vector(0, 1000));

        state.ClampTarget(new Vector(0, 120));

        Assert.Equal(new Vector(0, 120), state.Target);
    }

    [Fact]
    public void Advance_FrameGapBeyondStepCap_StaysActiveWithoutOvershoot()
    {
        var state = new EditorSmoothScrollBehavior.SmoothScrollState();
        state.Reset(new Vector(0, 0));
        state.AddWheelDelta(new Vector(0, -1), new Vector(0, 1000));
        var target = state.Target;

        var next = state.Advance(2.0, out var active);

        Assert.True(active);
        Assert.True(next.Y > 0.0);
        Assert.True(next.Y < target.Y);
    }
}