using Dock.Model.Core;
using Dock.Model.Mvvm;
using Dock.Model.Mvvm.Controls;
using UotanStudio.Services;
using UotanStudio.Services.Ui.Workspace;
using Xunit;

namespace UotanStudio.Tests.Services;

/// <summary>
/// Terminal dock numbering tests: closing a terminal frees its number for the next created terminal.
/// <para>终端停靠编号测试：关闭终端释放其编号，供下一个新建终端复用。</para>
/// </summary>
public sealed class TerminalDockNamingTests
{
    [Fact]
    public void CreateTerminal_AfterClosingSecondTerminal_ReusesNumberTwo()
    {
        var factory = new Factory();
        var host = new ToolDock { Id = "BottomTools", VisibleDockables = factory.CreateList<IDockable>() };
        var dockables = host.VisibleDockables!;
        using var service = new TerminalDockService(factory, host);
        var first = service.CreateTerminal();
        var second = service.CreateTerminal();

        dockables.Remove(second);
        service.Remove(second);

        var replacement = service.CreateTerminal();

        var title = LanguageService.Instance.GetString("Dock_Terminal");
        Assert.Equal(2, replacement.Number);
        Assert.Equal("Terminal.2", replacement.Id);
        Assert.Equal($"{title} 2", replacement.Title);
        Assert.Equal("Terminal.1", first.Id);
        Assert.Equal(2, dockables.Count);
        Assert.Same(first, dockables[0]);
        Assert.Same(replacement, dockables[1]);
    }

    [Fact]
    public void CreateTerminal_AfterClosingFirstTerminal_ReusesNumberOneAndKeepsOtherNames()
    {
        var factory = new Factory();
        var host = new ToolDock { Id = "BottomTools", VisibleDockables = factory.CreateList<IDockable>() };
        var dockables = host.VisibleDockables!;
        using var service = new TerminalDockService(factory, host);
        var first = service.CreateTerminal();
        var second = service.CreateTerminal();
        var third = service.CreateTerminal();

        dockables.Remove(first);
        service.Remove(first);

        var replacement = service.CreateTerminal();

        var title = LanguageService.Instance.GetString("Dock_Terminal");
        Assert.Equal(1, replacement.Number);
        Assert.Equal("Terminal.1", replacement.Id);
        Assert.Equal(title, replacement.Title);
        Assert.Equal("Terminal.2", second.Id);
        Assert.Equal($"{title} 2", second.Title);
        Assert.Equal("Terminal.3", third.Id);
        Assert.Equal(3, dockables.Count);
        Assert.Same(second, dockables[0]);
        Assert.Same(third, dockables[1]);
        Assert.Same(replacement, dockables[2]);
    }
}