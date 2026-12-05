using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class DeviceSessionLifecycleAdapterTests
{
    private static readonly DeviceEndpoint AdbEndpoint = new()
    {
        Source = "adb-server",
        Transport = "adb-server",
        Address = "serial-1",
        Protocol = "adb"
    };

    private static readonly DeviceEndpoint FastbootEndpoint = new()
    {
        Source = "usb",
        Transport = "Native",
        Address = "exact-key",
        Protocol = "fastboot"
    };

    [Fact]
    public void SessionView_WithBoxedSession_IsNotNullAndWrapsOriginalObject()
    {
        var session = new FakeSession();
        var transport = new FakeTransport();
        var lease = new DeviceLease(AdbEndpoint, transport, session, () => { });

        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Same(session, lease.Session);
        Assert.Same(view, lease.TypedSession);
    }

    [Fact]
    public void SessionView_TransportOnlyLease_IsNull()
    {
        var lease = new DeviceLease(FastbootEndpoint, new FakeTransport(), null, () => { });

        Assert.Null(lease.SessionView);
        Assert.False(lease.TryGetSession(out _));
    }

    [Fact]
    public void SessionView_TryGetSessionOfConcreteType_StillReturnsOriginalObject()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(AdbEndpoint, new FakeTransport(), session, () => { });

        var found = lease.TryGetSession<FakeSession>(out var typed);

        Assert.True(found);
        Assert.Same(session, typed);
    }

    [Fact]
    public void SessionView_Kind_ExplicitParameterOverridesEndpointInference()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(
            AdbEndpoint, new FakeTransport(), session, () => { }, sessionKind: DeviceSessionKind.Fastboot);
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Equal(DeviceSessionKind.Fastboot, view!.Kind);
    }

    [Fact]
    public void SessionView_Kind_FromEndpointProtocolIdentity()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(FastbootEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Equal(DeviceSessionKind.Fastboot, view!.Kind);
    }

    [Fact]
    public void SessionView_State_ActiveBeforeDispose()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(AdbEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Equal(DeviceSessionState.Active, view!.State);
    }

    [Fact]
    public async Task SessionView_DisposeView_DelegatesToUnderlyingSessionExactlyOnce()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(AdbEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        await view!.DisposeAsync();
        await view.DisposeAsync();

        Assert.Equal(1, session.AsyncDisposeCount);
        Assert.Equal(DeviceSessionState.Closed, view.State);
    }

    [Fact]
    public async Task SessionView_DisposeView_DoesNotTearDownLease()
    {
        var transportDisposed = 0;
        var releaseCount = 0;
        var session = new FakeSession();
        var lease = new DeviceLease(
            AdbEndpoint,
            new FakeTransport(() => transportDisposed++),
            session,
            () => releaseCount++);
        var view = lease.SessionView;

        Assert.NotNull(view);
        await view!.DisposeAsync();

        Assert.Equal(0, transportDisposed);
        Assert.Equal(0, releaseCount);
        Assert.False(lease.IsTornDown);
        await lease.DisposeAsync();
        Assert.Equal(1, transportDisposed);
        Assert.Equal(1, releaseCount);
    }

    [Fact]
    public void SessionView_GracefulAdbSession_AdvertisesGracefulShutdownAndStreaming()
    {
        var session = new GracefulFakeSession();
        var lease = new DeviceLease(AdbEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Equal(
            DeviceSessionCapability.GracefulShutdown | DeviceSessionCapability.Streaming,
            view!.Capabilities);
    }

    [Fact]
    public void SessionView_PlainFastbootSession_AdvertisesNoCapabilities()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(FastbootEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Equal(DeviceSessionCapability.None, view!.Capabilities);
    }

    [Fact]
    public void SessionView_TryTakeRelinkOffer_ReturnsNull()
    {
        var session = new FakeSession();
        var lease = new DeviceLease(AdbEndpoint, new FakeTransport(), session, () => { });
        var view = lease.SessionView;

        Assert.NotNull(view);
        Assert.Null(view!.TryTakeRelinkOffer());
    }

    private class FakeSession : IAsyncDisposable
    {
        public int AsyncDisposeCount { get; private set; }

        public ValueTask DisposeAsync()
        {
            AsyncDisposeCount++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class GracefulFakeSession : FakeSession, IGracefulProtocolShutdown
    {
        public ValueTask SendShutdownAsync(TimeSpan timeout, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }

    private sealed class FakeTransport(Action? onDispose = null) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            onDispose?.Invoke();
            return ValueTask.CompletedTask;
        }
    }
}