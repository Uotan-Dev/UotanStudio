using Avalonia.Controls.ApplicationLifetimes;
using Dock.Model.Core;
using UotanStudio.Views.Shell;
using Xunit;

namespace UotanStudio.Tests.Shell;

/// <summary>
/// Verifies the decision logic that keeps floating Dock panes absorbed inside the single top level a
/// single-view host can show, while the desktop keeps its native floating windows.
/// <para>验证保持浮动 Dock 面板被吸收进单视图宿主所能显示的唯一顶层的决策逻辑，同时桌面仍保留原生浮动窗口。</para>
/// </summary>
public class DockSingleRootStrategyTests
{
    [Theory]
    [InlineData(DockHostingMode.Desktop, false)]
    [InlineData(DockHostingMode.SingleRoot, true)]
    public void IsSingleRootRequired_EachMode_ReportsItsOwnRule(DockHostingMode mode, bool expected) =>
        Assert.Equal(expected, DockSingleRootStrategy.IsSingleRootRequired(mode));

    [Fact]
    public void Select_DesktopMode_InvokesOnlyDesktopFactory()
    {
        var singleRootRan = false;

        var result = DockSingleRootStrategy.Select(
            DockHostingMode.Desktop,
            () => "desktop",
            () =>
            {
                singleRootRan = true;
                return "single-root";
            });

        Assert.Equal("desktop", result);
        Assert.False(singleRootRan);
    }

    [Fact]
    public void Select_SingleRootMode_InvokesOnlySingleRootFactory()
    {
        var desktopRan = false;

        var result = DockSingleRootStrategy.Select(
            DockHostingMode.SingleRoot,
            () =>
            {
                desktopRan = true;
                return "desktop";
            },
            () => "single-root");

        Assert.Equal("single-root", result);
        Assert.False(desktopRan);
    }

    [Fact]
    public void SelectHostWindowCreator_DesktopMode_ReturnsDesktopCreatorUnchanged()
    {
        Func<IHostWindow?> desktop = static () => null;

        var creator = DockSingleRootStrategy.SelectHostWindowCreator(DockHostingMode.Desktop, desktop);

        Assert.Same(desktop, creator);
    }

    [Fact]
    public void SelectHostWindowCreator_SingleRootMode_ReturnsAbsorbingCreator()
    {
        Func<IHostWindow?> desktop = static () => null;

        var creator = DockSingleRootStrategy.SelectHostWindowCreator(DockHostingMode.SingleRoot, desktop);

        Assert.NotSame(desktop, creator);

        var host = creator();

        Assert.NotNull(host);
        Assert.IsType<SingleRootHostWindow>(host);
    }

    [Fact]
    public void ResolveMode_DesktopLifetime_IsDesktop()
    {
        IApplicationLifetime lifetime = new ClassicDesktopStyleApplicationLifetime();

        Assert.Equal(DockHostingMode.Desktop, DockSingleRootStrategy.ResolveMode(lifetime));
    }

    [Fact]
    public void ResolveMode_NullLifetime_IsDefaultMode()
    {
        Assert.Equal(DockSingleRootStrategy.DefaultMode, DockSingleRootStrategy.ResolveMode(null));
    }

    [Fact]
    public void ResolveMode_DefaultMode_IsDesktop()
    {
        Assert.Equal(DockHostingMode.Desktop, DockSingleRootStrategy.DefaultMode);
    }
}