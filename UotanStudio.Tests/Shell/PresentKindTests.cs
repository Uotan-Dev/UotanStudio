using UotanStudio.UiAbstractions;
using Xunit;

namespace UotanStudio.Tests.Shell;

/// <summary>
/// Verifies the single point that decides a presentation kind's layer, whether it blocks the background and
/// whether it covers the whole host.
/// <para>验证决定呈现类型所在层、是否阻断背景、是否覆盖整个宿主的单一位置。</para>
/// </summary>
public class PresentKindTests
{
    [Theory]
    [InlineData(PresentKind.Sheet, PresentLayer.Sheet)]
    [InlineData(PresentKind.ModalCard, PresentLayer.Card)]
    [InlineData(PresentKind.ChildWindow, PresentLayer.Card)]
    [InlineData(PresentKind.Tool, PresentLayer.Card)]
    [InlineData(PresentKind.Page, PresentLayer.Page)]
    public void ToLayer_EachKind_ReturnsSemanticLayer(PresentKind kind, PresentLayer expected) =>
        Assert.Equal(expected, kind.ToLayer());

    [Theory]
    [InlineData(PresentKind.Sheet, true)]
    [InlineData(PresentKind.ModalCard, true)]
    [InlineData(PresentKind.Page, true)]
    [InlineData(PresentKind.ChildWindow, false)]
    [InlineData(PresentKind.Tool, false)]
    public void BlocksBackground_EachKind_ReturnsSemanticValue(PresentKind kind, bool expected) =>
        Assert.Equal(expected, kind.BlocksBackground());

    [Theory]
    [InlineData(PresentKind.Page, true)]
    [InlineData(PresentKind.Sheet, false)]
    [InlineData(PresentKind.ModalCard, false)]
    [InlineData(PresentKind.ChildWindow, false)]
    [InlineData(PresentKind.Tool, false)]
    public void IsFullScreen_EachKind_OnlyPageIsTrue(PresentKind kind, bool expected) =>
        Assert.Equal(expected, kind.IsFullScreen());

    [Fact]
    public void ToLayer_UndefinedKind_FallsBackToCard()
    {
        var undefined = (PresentKind)99;

        Assert.Equal(PresentLayer.Card, undefined.ToLayer());
    }

    [Fact]
    public void BlocksBackground_UndefinedKind_DoesNotBlock()
    {
        var undefined = (PresentKind)99;

        Assert.False(undefined.BlocksBackground());
    }

    [Fact]
    public void IsFullScreen_UndefinedKind_IsFalse()
    {
        var undefined = (PresentKind)99;

        Assert.False(undefined.IsFullScreen());
    }
}