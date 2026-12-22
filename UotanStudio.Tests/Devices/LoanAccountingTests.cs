using System.Diagnostics;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Settling;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins Comm's loan accounting: every borrow of a settled device is registered on its own and returned on its own, even
/// though all borrows of one device share the same lease instance. Each borrow therefore holds its own claim, and a
/// release drains only claims that are still outstanding.
/// <para>钉住 Comm 的借书记账：已稳定设备的每次借用各自登记、各自归还，即使同一设备的所有借用共享同一个租约实例。
/// 每次借用因此各自持有认领，释放只排空仍未归还的认领。</para>
/// </summary>
public sealed class LoanAccountingTests
{
    /// <summary>The drain budget a release spends when a claim is never returned.
    /// <para>认领永不归还时释放所需的排空预算。</para>
    /// </summary>
    private static readonly TimeSpan ReleaseDrainBudget = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan BorrowWait = TimeSpan.FromSeconds(1);

    [Fact(Timeout = 20000)]
    public void TryBorrowSettled_SameLeaseBorrowedRepeatedly_EachLoanHoldsOneClaim()
    {
        _ = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);

        var loans = Borrow(fixture, 3);

        Assert.Equal(3, fixture.Settled.ActiveBorrows);
        Assert.All(loans, loan => Assert.Same(fixture.Lease, loan.Lease));
        Assert.Equal(3, loans.Select(loan => loan.GetHashCode()).Distinct().Count());
    }

    [Fact(Timeout = 20000)]
    public void ReturnLoan_SameLeaseBorrowedRepeatedly_EveryClaimIsReturned()
    {
        _ = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);
        var loans = Borrow(fixture, 3);

        foreach (var _ in loans)
        {
            fixture.Controller.ReturnLoan(fixture.Lease);
        }

        Assert.Equal(0, fixture.Settled.ActiveBorrows);
    }

    [Fact(Timeout = 20000)]
    public async Task ReleaseSettledDevice_SameLeaseFullyReturned_DoesNotWaitOutTheDrainBudget()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        var settled = fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);
        var loans = Borrow(fixture, 3);
        foreach (var _ in loans)
        {
            fixture.Controller.ReturnLoan(fixture.Lease);
        }

        var started = Stopwatch.GetTimestamp();
        await fixture.Controller.ReleaseSettledDeviceAsync(fixture.Lease.Endpoint.Id, cancellationToken);
        var elapsed = Stopwatch.GetElapsedTime(started);

        Assert.Equal(0, settled.ActiveBorrows);
        Assert.True(
            elapsed < ReleaseDrainBudget,
            $"A release with no outstanding claim must not wait out the {ReleaseDrainBudget.TotalSeconds}s drain " +
            $"budget; it took {elapsed.TotalMilliseconds:0} ms.");
        Assert.True(fixture.Transport.Disposed);
    }

    [Fact(Timeout = 20000)]
    public async Task LeaseDispose_SameLeaseBorrowedRepeatedly_ReturnsEveryClaimAndKeepsCustody()
    {
        _ = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);
        _ = Borrow(fixture, 3);

        await fixture.Lease.DisposeAsync();

        Assert.Equal(0, fixture.Settled.ActiveBorrows);
        Assert.False(fixture.Transport.Disposed);
        Assert.Equal(DeviceSettledState.Settled, fixture.Settled.State);
    }

    [Fact(Timeout = 20000)]
    public void TryBorrowSettled_ConcurrentBorrows_AllClaimsAreReturnedOnDispose()
    {
        _ = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);
        var loans = new IDeviceLoan[2];

        Parallel.For(0, 2, index =>
        {
            Assert.True(fixture.Controller.TryBorrowSettled(fixture.Lease.Endpoint.Id, BorrowWait, out var loan));
            loans[index] = loan!;
        });

        Assert.Equal(2, fixture.Settled.ActiveBorrows);
        Assert.NotSame(loans[0], loans[1]);

        foreach (var loan in loans)
        {
            loan.Dispose();
        }

        Assert.Equal(0, fixture.Settled.ActiveBorrows);
    }

    [Fact(Timeout = 20000)]
    public async Task OperationsRunAsync_RepeatedByDeviceKey_ReusesSettledLease()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var fixture = new Fixture();
        fixture.Controller.SettleLease(fixture.Lease, DeviceSessionKind.Adb);
        var observed = new List<DeviceLease>();

        for (var index = 0; index < 2; index++)
        {
            var completed = await fixture.Controller.Operations.RunAsync(
                new DeviceOperationRequest { DeviceKey = "test-key", Kind = DeviceSessionKind.Adb },
                (lease, _) =>
                {
                    observed.Add(lease);
                    return Task.FromResult(true);
                },
                cancellationToken);
            Assert.True(completed);
        }

        Assert.Equal(2, observed.Count);
        Assert.All(observed, lease => Assert.Same(fixture.Lease, lease));
        Assert.Equal(0, fixture.Settled.ActiveBorrows);
    }

    [Fact]
    public async Task Lease_AttachOwnerCalledTwice_RunsEveryOwnerExactlyOnce()
    {
        var owners = new int[2];
        await using var lease = new DeviceLease(
            new DeviceEndpoint { Source = "usb", Transport = "Native", Address = "owner-key" },
            new FakeTransport(),
            session: null,
            release: () => { });
        lease.AttachOwner(() =>
        {
            owners[0]++;
            return ValueTask.CompletedTask;
        });
        lease.AttachOwner(() =>
        {
            owners[1]++;
            return ValueTask.CompletedTask;
        });

        await lease.DisposeAsync();
        await lease.DisposeAsync();

        Assert.Equal([1, 1], owners);
    }

    private static List<IDeviceLoan> Borrow(Fixture fixture, int count)
    {
        List<IDeviceLoan> loans = [];
        for (var index = 0; index < count; index++)
        {
            Assert.True(fixture.Controller.TryBorrowSettled(fixture.Lease.Endpoint.Id, BorrowWait, out var loan));
            loans.Add(loan!);
        }

        return loans;
    }

    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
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
            Controller = new DeviceController([], new FakeOpener());
        }

        public DeviceController Controller { get; }

        public DeviceLease Lease { get; }

        public FakeTransport Transport { get; }

        public ISettledDevice Settled => Controller.SettledDevices.Single();

        public bool Released { get; private set; }

        public void Dispose()
        {
            Controller.Dispose();
            Lease.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private sealed class FakeOpener : IDeviceTransportOpener
    {
        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
            => Task.FromResult<IAsyncDisposable>(new FakeTransport());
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