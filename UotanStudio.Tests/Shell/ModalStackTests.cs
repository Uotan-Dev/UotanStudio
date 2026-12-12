using UotanStudio.UiAbstractions;
using Xunit;

namespace UotanStudio.Tests.Shell;

/// <summary>
/// Verifies the layered modal bookkeeping that decides which surface is on top and whether the work behind it
/// still receives pointer input.
/// <para>验证分层模态记账：谁在最上层，以及其后方工作内容是否仍接收指针输入。</para>
/// </summary>
public class ModalStackTests
{
    [Fact]
    public void IsEmpty_EmptyStack_IsTrue()
    {
        var stack = new ModalStack<Token>();

        Assert.True(stack.IsEmpty);
        Assert.Equal(0, stack.Count);
        Assert.Null(stack.CurrentTop);
        Assert.True(stack.IsBackgroundInteractive);
    }

    [Fact]
    public void Push_EachKind_ResolvesSemanticLayer()
    {
        var stack = new ModalStack<Token>();

        Assert.Equal(PresentLayer.Sheet, stack.Push(new Token("sheet"), PresentKind.Sheet).Layer);
        Assert.Equal(PresentLayer.Card, stack.Push(new Token("card"), PresentKind.ModalCard).Layer);
        Assert.Equal(PresentLayer.Card, stack.Push(new Token("child"), PresentKind.ChildWindow).Layer);
        Assert.Equal(PresentLayer.Card, stack.Push(new Token("tool"), PresentKind.Tool).Layer);
        Assert.Equal(PresentLayer.Page, stack.Push(new Token("page"), PresentKind.Page).Layer);
    }

    [Fact]
    public void CurrentTop_OutermostLayerOccupied_ReturnsThatEntry()
    {
        var stack = new ModalStack<Token>();
        var sheet = new Token("sheet");
        var card = new Token("card");
        var page = new Token("page");

        stack.Push(sheet, PresentKind.Sheet);
        stack.Push(card, PresentKind.ModalCard);
        stack.Push(page, PresentKind.Page);

        Assert.Same(page, stack.CurrentTop!.Value.Item);

        stack.Remove(page, out _);
        Assert.Same(card, stack.CurrentTop!.Value.Item);

        stack.Remove(card, out _);
        Assert.Same(sheet, stack.CurrentTop!.Value.Item);
    }

    [Fact]
    public void IsBackgroundInteractive_ToolAndChildOnly_IsTrue()
    {
        var stack = new ModalStack<Token>();
        var sheet = new Token("sheet");

        stack.Push(new Token("tool"), PresentKind.Tool);
        stack.Push(new Token("child"), PresentKind.ChildWindow);
        Assert.True(stack.IsBackgroundInteractive);

        stack.Push(sheet, PresentKind.Sheet);
        Assert.False(stack.IsBackgroundInteractive);

        stack.Remove(sheet, out _);
        Assert.True(stack.IsBackgroundInteractive);
    }

    [Fact]
    public void IsBackgroundInteractive_PageOpen_IsFalse()
    {
        var stack = new ModalStack<Token>();
        stack.Push(new Token("page"), PresentKind.Page);

        Assert.False(stack.IsBackgroundInteractive);
    }

    [Fact]
    public void Pop_StackWithEntries_RemovesOutermostAndReportsIt()
    {
        var stack = new ModalStack<Token>();
        var card = new Token("card");
        stack.Push(new Token("sheet"), PresentKind.Sheet);
        stack.Push(card, PresentKind.ModalCard);

        Assert.True(stack.Pop(out var removed));
        Assert.Same(card, removed.Item);
        Assert.Equal(1, stack.Count);

        Assert.True(stack.Pop(out _));
        Assert.False(stack.Pop(out _));
        Assert.True(stack.IsEmpty);
    }

    [Fact]
    public void Remove_EntryBelowTop_RemovesWithoutDisturbingTop()
    {
        var stack = new ModalStack<Token>();
        var first = new Token("first");
        var second = new Token("second");
        stack.Push(first, PresentKind.ModalCard);
        stack.Push(second, PresentKind.ModalCard);

        Assert.True(stack.Remove(first, out var removed));
        Assert.Same(first, removed.Item);
        Assert.False(stack.Contains(first));
        Assert.Same(second, stack.CurrentTop!.Value.Item);

        Assert.False(stack.Remove(first, out _));
    }

    [Fact]
    public void Activate_EntryInSameLayer_PromotesToTop()
    {
        var stack = new ModalStack<Token>();
        var first = new Token("first");
        var second = new Token("second");
        stack.Push(first, PresentKind.ChildWindow);
        stack.Push(second, PresentKind.ChildWindow);

        Assert.Same(second, stack.CurrentTop!.Value.Item);
        Assert.True(stack.Activate(first));
        Assert.Same(first, stack.CurrentTop!.Value.Item);
        Assert.Equal(2, stack.Count);
    }

    [Fact]
    public void Activate_UnknownToken_ReturnsFalse()
    {
        var stack = new ModalStack<Token>();

        Assert.False(stack.Activate(new Token("absent")));
        Assert.True(stack.IsEmpty);
    }

    [Fact]
    public void Snapshot_RequestedLayer_ReturnsOnlyThatLayer()
    {
        var stack = new ModalStack<Token>();
        stack.Push(new Token("sheet"), PresentKind.Sheet);
        stack.Push(new Token("card"), PresentKind.ModalCard);

        Assert.Single(stack.Snapshot(PresentLayer.Sheet));
        Assert.Single(stack.Snapshot(PresentLayer.Card));
        Assert.Empty(stack.Snapshot(PresentLayer.Page));
    }

    [Fact]
    public void Clear_StackWithEntries_ReturnsTopFirstAndEmpties()
    {
        var stack = new ModalStack<Token>();
        var sheet = new Token("sheet");
        var card = new Token("card");
        stack.Push(sheet, PresentKind.Sheet);
        stack.Push(card, PresentKind.ModalCard);

        var removed = stack.Clear();

        Assert.Equal(2, removed.Count);
        Assert.Same(card, removed[0].Item);
        Assert.Same(sheet, removed[1].Item);
        Assert.True(stack.IsEmpty);
    }

    [Fact]
    public void Push_NullToken_Throws()
    {
        var stack = new ModalStack<Token>();

        Assert.Throws<ArgumentNullException>(() => stack.Push(null!, PresentKind.ModalCard));
    }

    private sealed class Token(string name)
    {
        public string Name { get; } = name;

        public override string ToString() => Name;
    }
}