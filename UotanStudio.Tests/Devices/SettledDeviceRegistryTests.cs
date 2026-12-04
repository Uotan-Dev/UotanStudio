using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Settling;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins Comm's custody rules: a settled device is owned by Comm, callers only borrow it, and disposing a borrowed
/// lease returns custody instead of tearing the device down.
/// <para>钉住 Comm 的保管规则：已稳定设备由 Comm 拥有，调用方只能借用，且释放借用租约归还保管权而不是拆除设备。</para>
/// </summary>
public sealed class SettledDeviceRegistryTests
{
    [Fact]
    public void Settle_ThenBorrow_TracksActiveBorrows()
    {
        using var fixture = new Fixture();
        var settled = fixture.Registry.Settle(fixture.Lease, DeviceSessionKind.Adb);

        Assert.Equal(DeviceSettledState.Settled, settled.State);
        Assert.Equal(0, settled.ActiveBorrows);

        using (var borrow = settled.Borrow(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken))
        {
            Assert.Same(fixture.Lease, borrow.Lease);
            Assert.Equal(1, settled.ActiveBorrows);
        }

        Assert.Equal(0, settled.ActiveBorrows);
        Assert.True(fixture.Registry.TryGet(fixture.Lease.Endpoint.Id, out _));
    }

    [Fact]
    public async Task ReleaseAsync_WhileBorrowed_WaitsForTheBorrowThenTearsDown()
    {
        using var fixture = new Fixture();
        var settled = fixture.Registry.Settle(fixture.Lease, DeviceSessionKind.Adb);
        var borrow = settled.Borrow(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);

        var release = fixture.Registry.ReleaseAsync(fixture.Lease.Endpoint.Id, DeviceReleaseReason.Explicit,
            TestContext.Current.CancellationToken).AsTask();

        await Task.Delay(60, TestContext.Current.CancellationToken);
        Assert.False(release.IsCompleted);
        Assert.False(fixture.Transport.Disposed);

        borrow.Dispose();
        await release;

        Assert.True(fixture.Transport.Disposed);
        Assert.Equal(DeviceSettledState.Released, settled.State);
        Assert.False(fixture.Registry.TryGet(fixture.Lease.Endpoint.Id, out _));
    }

    [Fact]
    public async Task SettledLease_DisposeWithOwner_ReturnsCustodyInsteadOfTearingDown()
    {
        using var fixture = new Fixture();
        var settled = fixture.Registry.Settle(fixture.Lease, DeviceSessionKind.Adb);
        var borrow = settled.Borrow(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        fixture.Lease.AttachOwner(() =>
        {
            borrow.Dispose();
            return ValueTask.CompletedTask;
        });

        await fixture.Lease.DisposeAsync();

        Assert.False(fixture.Transport.Disposed);
        Assert.Equal(0, settled.ActiveBorrows);
        Assert.True(fixture.Registry.TryGet(fixture.Lease.Endpoint.Id, out _));
    }

    [Fact]
    public async Task DisposeAll_ReleasesEverySettledDevice()
    {
        using var fixture = new Fixture();
        fixture.Registry.Settle(fixture.Lease, DeviceSessionKind.Adb);

        fixture.Registry.DisposeAll();

        Assert.Equal(0, fixture.Registry.Count);
        for (var attempt = 0; attempt < 100 && !fixture.Transport.Disposed; attempt++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.True(fixture.Transport.Disposed);
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Registry = new SettledDeviceRegistry(TimeProvider.System, TimeSpan.FromMinutes(10));
            Transport = new FakeTransport();
            Lease = new DeviceLease(
                new DeviceEndpoint
                {
                    Source = "usb",
                    Transport = "Native",
                    Address = "test-key",
                    Protocol = "adb",
                    Route = "direct-usb"
                },
                Transport,
                session: null,
                release: () => Released = true);
        }

        public SettledDeviceRegistry Registry { get; }

        public FakeTransport Transport { get; }

        public DeviceLease Lease { get; }

        public bool Released { get; private set; }

        public void Dispose()
        {
            Registry.DisposeAll();
            Lease.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private sealed class FakeTransport : IAsyncDisposable
    {
        public bool Disposed { get; private set; }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}