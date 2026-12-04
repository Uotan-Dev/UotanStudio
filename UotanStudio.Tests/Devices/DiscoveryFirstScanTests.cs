using UotanStudio.Services.Devices;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Covers the first-scan contract of <see cref="DeviceMonitorService.Scan"/>: concurrent callers wait for the scan in
/// flight and observe its result, instead of answering from nothing while the bus is still being observed.
/// <para>覆盖 <see cref="DeviceMonitorService.Scan"/> 的首扫契约：并发调用方等待在途扫描并观察到它的结果，
/// 而不是在总线仍被观测时凭空作答。</para>
/// </summary>
/// <remarks>
/// The route snapshot is process-global and a scan reads it, so the cases share the serialized debug bridge collection.
/// <para>路由快照是进程级的，而扫描会读取它，因此这些用例共用串行的调试桥集合。</para>
/// </remarks>
[Collection("Debug bridge route")]
public sealed class DiscoveryFirstScanTests
{
    [Fact(Timeout = 60000)]
    public async Task Scan_ConcurrentColdCallers_AllObserveTheCompletedScanInsteadOfAnEmptyList()
    {
        using var monitor = DeviceMonitorService.Create();
        var cancellationToken = TestContext.Current.CancellationToken;

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(monitor.Scan, cancellationToken)));

        var published = monitor.Scan();
        Assert.All(results, devices => Assert.Same(published, devices));
    }

    [Fact(Timeout = 60000)]
    public async Task Scan_CallerThatWaitedForAnInFlightScan_DoesNotReturnTheEmptyPreScanList()
    {
        using var monitor = DeviceMonitorService.Create();
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = Task.Run(monitor.Scan, cancellationToken);

        var second = await Task.Run(monitor.Scan, cancellationToken);
        var completed = await first;

        Assert.Same(completed, second);
    }

    [Fact]
    public void Scan_RepeatedCalls_ReturnTheSameInstanceUntilAChangeInvalidatesIt()
    {
        using var monitor = DeviceMonitorService.Create();

        var first = monitor.Scan();
        var second = monitor.Scan();

        Assert.Same(first, second);
    }
}