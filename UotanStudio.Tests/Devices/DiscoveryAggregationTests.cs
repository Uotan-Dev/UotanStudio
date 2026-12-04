using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Devices;

[CollectionDefinition("Discovery aggregation", DisableParallelization = true)]
public sealed class DiscoveryAggregationCollection;

/// <summary>
/// Covers how <see cref="DeviceController.RefreshAsync"/> aggregates its discovery sources: they run concurrently, the
/// merged inventory keeps the registration order, and one failing source neither stalls nor empties the others.
/// <para>覆盖 <see cref="DeviceController.RefreshAsync"/> 的发现源聚合：各源并发执行，合并后的清单沿用注册顺序，
/// 一个源失败既不会拖住也不会清空其它源。</para>
/// </summary>
/// <remarks>
/// Several cases are timing based, so the collection is serialized: a parallel suite would move the wall clock the
/// concurrency assertions compare against, not the production behaviour they describe.
/// <para>若干用例基于计时，因此该集合串行执行：并行测试会挪动并发断言所比较的实际耗时，而不会改变其所描述的行为。</para>
/// </remarks>
[Collection("Discovery aggregation")]
public sealed class DiscoveryAggregationTests
{
    private const string AdbSource = "adb-server@127.0.0.1:5037";
    private const string HdcSource = "hdc-server@127.0.0.1:8710";

    [Fact(Timeout = 20000)]
    public async Task RefreshAsync_EightSlowSources_FinishInAboutOneDelayInsteadOfEight()
    {
        var sources = Enumerable.Range(0, 8)
            .Select(index => new GatedDiscoverySource($"source-{index}", 200))
            .ToArray();
        await using var controller = new DeviceController(sources, new NoopOpener());

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var snapshot = await controller.RefreshAsync(TestContext.Current.CancellationToken);
        watch.Stop();

        Assert.Equal(8, snapshot.Endpoints.Length);
        Assert.True(watch.Elapsed < TimeSpan.FromMilliseconds(900),
            $"Eight 200 ms sources should finish in roughly one delay, but the pass took {watch.ElapsedMilliseconds} ms, " +
            "which is what a serial pass over them costs.");
    }

    [Fact]
    public async Task RefreshAsync_SourcesCompleteOutOfOrder_KeepsTheRegistrationOrder()
    {
        var first = new GatedDiscoverySource("usb", 300);
        var second = new GatedDiscoverySource(AdbSource, 10);
        var third = new GatedDiscoverySource(HdcSource, 150);
        await using var controller = new DeviceController([first, second, third], new NoopOpener());

        var snapshot = await controller.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["usb", AdbSource, HdcSource], snapshot.Endpoints.Select(endpoint => endpoint.Source).ToArray());
    }

    [Fact]
    public async Task RefreshAsync_OneSourceFailsWhileOwningEndpoints_KeepsServingTheOtherSources()
    {
        var flaky = new ToggleDiscoverySource(AdbSource);
        var healthy = new StaticDiscoverySource("usb", [Endpoint("usb", "USB-KEY", "direct-usb")]);
        await using var controller = new DeviceController([flaky, healthy], new NoopOpener());
        await controller.RefreshAsync(TestContext.Current.CancellationToken);

        flaky.Fail = true;
        var snapshot = await controller.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, snapshot.Endpoints.Length);
        Assert.Contains(snapshot.Endpoints, endpoint => endpoint.Source == "usb");
    }

    [Fact]
    public async Task RefreshAsync_SourceFailsAfterOwningEndpoints_RetainsThoseEndpoints()
    {
        var flaky = new ToggleDiscoverySource(AdbSource);
        var healthy = new StaticDiscoverySource("usb", [Endpoint("usb", "USB-KEY", "direct-usb")]);
        await using var controller = new DeviceController([flaky, healthy], new NoopOpener());
        var first = await controller.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, first.Endpoints.Length);

        flaky.Fail = true;
        var second = await controller.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, second.Endpoints.Length);
        var retained = Assert.Single(second.Endpoints.Where(endpoint => endpoint.Source == AdbSource));
        Assert.Equal("SERIAL-1", retained.Serial);
    }

    [Fact]
    public async Task RefreshAsync_SourceWithNoRetainedEndpointFails_ReportsTheRefreshAsFailed()
    {
        var healthy = new StaticDiscoverySource("usb", [Endpoint("usb", "USB-KEY", "direct-usb")]);
        var broken = new ThrowingDiscoverySource(AdbSource);
        await using var controller = new DeviceController([broken, healthy], new NoopOpener());

        var error = await Assert.ThrowsAsync<IOException>(
            () => controller.RefreshAsync(TestContext.Current.CancellationToken));

        Assert.Contains(AdbSource, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RefreshAsync_CallerCancels_UnwindsEverySourceInsteadOfWaitingForThem()
    {
        var slow = new GatedDiscoverySource("usb", 5000);
        var other = new GatedDiscoverySource(AdbSource, 5000);
        await using var controller = new DeviceController([slow, other], new NoopOpener());
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));

        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => controller.RefreshAsync(cancellation.Token));
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2),
            $"A cancelled refresh must unwind every source, but it took {watch.ElapsedMilliseconds} ms.");
        Assert.True(slow.ObservedCancellations + other.ObservedCancellations >= 1,
            "At least one source must observe the cancellation instead of finishing its own delay.");
    }

    private static DeviceEndpoint Endpoint(string source, string address, string route) => new()
    {
        Source = source,
        Transport = "Native",
        Address = address,
        Serial = "SERIAL-1",
        Protocol = "adb",
        Route = route,
        UsbInfo = new UsbDeviceInfo { SourceApiKind = UsbApiKind.Native, DeviceKey = address, SerialNumber = "SERIAL-1" }
    };

    private sealed class StaticDiscoverySource(string name, DeviceEndpoint[] endpoints) : IDeviceDiscoverySource
    {
        public string Name => name;

        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<DeviceEndpoint>>(endpoints);
    }

    private sealed class ThrowingDiscoverySource(string name) : IDeviceDiscoverySource
    {
        public string Name => name;

        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
            => throw new IOException($"The discovery source '{name}' is unavailable.");
    }

    private sealed class ToggleDiscoverySource(string name) : IDeviceDiscoverySource
    {
        public string Name => name;

        public bool Fail { get; set; }

        public Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
            => Fail
                ? throw new IOException($"The discovery source '{name}' is unavailable.")
                : Task.FromResult<IReadOnlyList<DeviceEndpoint>>([Endpoint(name, "SERVER-1", "server")]);
    }

    /// <summary>
    /// A source whose answer arrives after a fixed delay, so the order the sources complete in is decided by the test
    /// rather than by how fast the machine happens to be.
    /// <para>应答在固定延迟之后到达的源，使各源完成的先后由测试决定，而不是由机器的快慢决定。</para>
    /// </summary>
    private sealed class GatedDiscoverySource(string name, int delayMilliseconds) : IDeviceDiscoverySource
    {
        private int _observedCancellations;

        public string Name => name;

        public int ObservedCancellations => Volatile.Read(ref _observedCancellations);

        public async Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(delayMilliseconds, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _observedCancellations);
                throw;
            }

            return [Endpoint(name, name + "-ADDRESS", name == "usb" ? "direct-usb" : "server")];
        }
    }

    private sealed class NoopOpener : IDeviceTransportOpener
    {
        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
            => Task.FromResult<IAsyncDisposable>(new DisposableTransport());
    }

    private sealed class DisposableTransport : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}