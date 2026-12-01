using UotanStudio.ViewModels.Shell.ScreenMirror;
using UotanStudio.Views.Shell.ScreenMirror;
using Xunit;

namespace UotanStudio.Tests.Shell;

public class ScreenMirrorCompositionPolicyTests
{
    [Fact]
    public void CoversVideo_HostOnLiveVisualTree_RequiresOnlyHealthySurfaceAndFrame()
    {
        var coverage = new ScreenMirrorGpuPresenter.CompositionCoverage(
            SurfaceInstalled: true,
            FramePresented: true,
            HostAttached: true,
            Closed: false,
            Failed: false);

        Assert.True(ScreenMirrorGpuPresenter.CoversVideo(in coverage));
    }

    [Theory]
    [InlineData(false, true, true, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, true, false, true)]
    public void CoversVideo_RejectsBrokenOrClosedPresenter(
        bool surfaceInstalled,
        bool framePresented,
        bool hostAttached,
        bool closed,
        bool failed)
    {
        var coverage = new ScreenMirrorGpuPresenter.CompositionCoverage(
            surfaceInstalled, framePresented, hostAttached, closed, failed);

        Assert.False(ScreenMirrorGpuPresenter.CoversVideo(in coverage));
    }

    [Fact]
    public void StallWatcher_CompositionCounterAdvances_DoesNotTrigger()
    {
        var watcher = new MirrorExportStallWatcher();
        var start = Environment.TickCount64;

        Assert.False(watcher.OnPacketArrived(start, 10, compositionCovering: true));
        Assert.False(watcher.OnPacketArrived(
            start + MirrorExportStallWatcher.StallMilliseconds + 1000,
            11,
            compositionCovering: true));
    }

    [Fact]
    public void StallWatcher_CoverageDropped_DoesNotTriggerWhileHostIsInvisible()
    {
        var watcher = new MirrorExportStallWatcher();
        var start = Environment.TickCount64;

        Assert.False(watcher.OnPacketArrived(start, 10, compositionCovering: true));
        Assert.False(watcher.OnPacketArrived(
            start + MirrorExportStallWatcher.StallMilliseconds + 1000,
            10,
            compositionCovering: false));
    }
}