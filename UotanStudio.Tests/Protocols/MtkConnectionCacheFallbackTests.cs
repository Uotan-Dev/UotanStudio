using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Services.Devices;
using UotanStudio.Tests.TestInfrastructure;
using UotanStudio.ViewModels.Shell.Devices;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkConnectionCacheFallbackTests
{
    [Fact]
    public async Task HandshakeAsync_BootRomHandshakeNotSynchronized_ReopensWithRelaxedHandshake()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var failed = harness.Enqueue(endpoint, static _ => []);
        var relaxed = harness.Enqueue(endpoint, RelaxedSuccessResponses());
        var device = Device("brom", endpoint: null);

        var lease = await harness.Cache.HandshakeAsync(device, token, info);

        Assert.Same(relaxed.Lease, lease);
        Assert.Equal(2, harness.OpenCount);
        Assert.Same(failed.Lease, Assert.Single(harness.Released));
        Assert.Equal(MtkSessionState.Bootloader, SessionOf(lease).State);
        Assert.Equal(0x1234, SessionOf(lease).DeviceInfo!.HardwareCode);
        Assert.Equal(5, failed.Transport.Writes.Count);
        Assert.Equal(2, relaxed.Transport.Writes.Count(bytes => bytes is [0xA0]));
    }

    [Fact]
    public async Task HandshakeAsync_BootRomRelaxedAlsoUnsynchronized_AdoptsCommandMode()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var strictFailure = harness.Enqueue(endpoint, static _ => []);
        var relaxedFailure = harness.Enqueue(endpoint, static _ => []);
        var adopted = harness.Enqueue(endpoint, CommandModeResponses);
        var device = Device("brom", endpoint: null);

        var lease = await harness.Cache.HandshakeAsync(device, token, info);

        Assert.Same(adopted.Lease, lease);
        Assert.Equal(3, harness.OpenCount);
        Assert.Equal(2, harness.Released.Count);
        Assert.Contains(strictFailure.Lease, harness.Released);
        Assert.Contains(relaxedFailure.Lease, harness.Released);
        var session = SessionOf(lease);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
        Assert.Equal((ushort)0x1234, session.DeviceInfo!.HardwareCode);
        byte[] expected = [0xFD, 0xFC, 0xD8, 0xFE, 0xFF];
        Assert.Equal(expected, adopted.Transport.Writes.Select(bytes => Assert.Single(bytes)).ToArray());
    }

    [Fact]
    public async Task HandshakeAsync_PreloaderHandshakeNotSynchronized_DoesNotFallBack()
    {
        var token = TestContext.Current.CancellationToken;
        var endpoint = Endpoint("preloader", PreloaderInfo());
        using var harness = new Harness();
        var failed = harness.Enqueue(endpoint, static _ => []);
        var device = Device("preloader", endpoint);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() => harness.Cache.HandshakeAsync(device, token));

        Assert.Equal(MtkProtocolFailureKind.BootHandshakeNotSynchronized, error.FailureKind);
        Assert.Equal(1, harness.OpenCount);
        Assert.Same(failed.Lease, Assert.Single(harness.Released));
        Assert.Equal(5, failed.Transport.Writes.Count);
    }

    [Fact]
    public async Task HandshakeAsync_BootRomOtherProtocolFailure_ReleasesLeaseWithoutFallback()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var failed = harness.Enqueue(endpoint, HandshakeSuccessThenBadEcho);
        var device = Device("brom", endpoint: null);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() => harness.Cache.HandshakeAsync(device, token, info));

        Assert.Equal(MtkProtocolFailureKind.Unspecified, error.FailureKind);
        Assert.Null(error.Status);
        Assert.Equal(1, harness.OpenCount);
        Assert.Same(failed.Lease, Assert.Single(harness.Released));
        Assert.Equal(1, failed.Transport.DisposeCount);
    }

    [Fact]
    public async Task RunAsync_BootRomHandshakeNotSynchronized_AdoptsCommandModeAndReusesParkedLease()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var strictFailure = harness.Enqueue(endpoint, static _ => []);
        var relaxedFailure = harness.Enqueue(endpoint, static _ => []);
        var adopted = harness.Enqueue(endpoint, CommandModeResponses);
        var device = Device("brom", endpoint);

        var first = await harness.Cache.RunAsync(device, session => Task.FromResult(
            (session.State, session.DeviceInfo?.HardwareCode)), token);
        var second = await harness.Cache.RunAsync(device, session => Task.FromResult(
            (session.State, session.DeviceInfo?.HardwareCode)), token);

        Assert.Equal((MtkSessionState.Bootloader, (ushort?)0x1234), first);
        Assert.Equal(first, second);
        Assert.Equal(3, harness.OpenCount);
        Assert.Equal(2, harness.Released.Count);
        Assert.Contains(strictFailure.Lease, harness.Released);
        Assert.Contains(relaxedFailure.Lease, harness.Released);
        Assert.DoesNotContain(adopted.Lease, harness.Released);
    }

    [Fact]
    public async Task RunAsync_PreloaderHandshakeNotSynchronized_ReleasesLeaseWithoutFallback()
    {
        var token = TestContext.Current.CancellationToken;
        var endpoint = Endpoint("preloader", PreloaderInfo());
        using var harness = new Harness();
        var failed = harness.Enqueue(endpoint, static _ => []);
        var device = Device("preloader", endpoint);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() =>
            harness.Cache.RunAsync(device, _ => Task.FromResult(true), token));

        Assert.Equal(MtkProtocolFailureKind.BootHandshakeNotSynchronized, error.FailureKind);
        Assert.Equal(1, harness.OpenCount);
        Assert.Same(failed.Lease, Assert.Single(harness.Released));
    }

    [Fact]
    public async Task RunAsync_ParkedCreatedBootRomLease_HandshakeNotSynchronized_ReopensRelaxed()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var parked = harness.Enqueue(endpoint, static _ => [], info, enqueue: false);
        var relaxed = harness.Enqueue(endpoint, RelaxedSuccessResponses(), info);
        var device = Device("brom", endpoint);
        await harness.Cache.ParkArrivalLeaseAsync(parked.Lease, "brom", token);

        var result = await harness.Cache.RunAsync(device, session => Task.FromResult(
            (session.State, session.DeviceInfo?.HardwareCode)), token);

        Assert.Equal((MtkSessionState.Bootloader, (ushort?)0x1234), result);
        Assert.Equal(1, harness.OpenCount);
        Assert.Same(parked.Lease, Assert.Single(harness.Released));
        Assert.Equal(5, parked.Transport.Writes.Count);
        Assert.Equal(MtkSessionState.Bootloader, SessionOf(relaxed.Lease).State);
    }

    [Fact]
    public async Task RunAsync_BootRomRecordedOnSessionWithoutEndpointInfo_ReopensRelaxed()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var strictFailure = harness.Enqueue(endpoint, static _ => [], info);
        var relaxed = harness.Enqueue(endpoint, RelaxedSuccessResponses(), info);
        var device = Device("brom", endpoint: null);

        var result = await harness.Cache.RunAsync(device, session => Task.FromResult(
            (session.State, session.DeviceInfo?.HardwareCode, session.DiscoveredUsbMode?.Mode)), token);

        Assert.Equal((MtkSessionState.Bootloader, (ushort?)0x1234, (MtkUsbMode?)MtkUsbMode.BootRom), result);
        Assert.Equal(2, harness.OpenCount);
        Assert.Same(strictFailure.Lease, Assert.Single(harness.Released));
        Assert.Equal(MtkSessionState.Bootloader, SessionOf(relaxed.Lease).State);
    }

    [Fact]
    public async Task RunAsync_ParkedCreatedBootRomLease_RelaxedAlsoUnsynchronized_AdoptsCommandMode()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var parked = harness.Enqueue(endpoint, static _ => [], info, enqueue: false);
        var relaxedFailure = harness.Enqueue(endpoint, static _ => [], info);
        var adopted = harness.Enqueue(endpoint, CommandModeResponses);
        var device = Device("brom", endpoint);
        await harness.Cache.ParkArrivalLeaseAsync(parked.Lease, "brom", token);

        var result = await harness.Cache.RunAsync(device, session => Task.FromResult(
            (session.State, session.DeviceInfo?.HardwareCode)), token);

        Assert.Equal((MtkSessionState.Bootloader, (ushort?)0x1234), result);
        Assert.Equal(2, harness.OpenCount);
        Assert.Equal(2, harness.Released.Count);
        Assert.Contains(parked.Lease, harness.Released);
        Assert.Contains(relaxedFailure.Lease, harness.Released);
        Assert.DoesNotContain(adopted.Lease, harness.Released);
        Assert.Equal(MtkSessionState.Bootloader, SessionOf(adopted.Lease).State);
    }

    [Fact]
    public async Task HandshakeAsync_ParkedCreatedBootRomLease_HandshakeNotSynchronized_ReopensRelaxed()
    {
        var token = TestContext.Current.CancellationToken;
        var info = BootRomInfo();
        var endpoint = Endpoint("brom", info);
        using var harness = new Harness();
        var parked = harness.Enqueue(endpoint, static _ => [], info, enqueue: false);
        var relaxed = harness.Enqueue(endpoint, RelaxedSuccessResponses(), info);
        var device = Device("brom", endpoint: null);
        await harness.Cache.ParkArrivalLeaseAsync(parked.Lease, "brom", token);

        var lease = await harness.Cache.HandshakeAsync(device, token, info);

        Assert.Same(relaxed.Lease, lease);
        Assert.Equal(1, harness.OpenCount);
        Assert.Same(parked.Lease, Assert.Single(harness.Released));
        Assert.Equal(MtkSessionState.Bootloader, SessionOf(lease).State);
    }

    [Fact]
    public async Task HandshakePortAsync_LateVcomIdentity_UpdatesOnlyMatchingCardWithoutReopening()
    {
        var token = TestContext.Current.CancellationToken;
        using var harness = new Harness();
        using var cache = new MtkConnectionCache((_, _) => throw new InvalidOperationException(), () => { },
            (_, _, _) => throw new InvalidOperationException(), portResolver: info => info.DeviceKey == "first" ? "COM7" : "COM8");
        var info = new UsbDeviceInfo { DeviceKey = "first", VendorId = 0x0E8D, ProductId = 0x2000 };
        var endpoint = Endpoint("first", info);
        var first = Device("first", endpoint);
        using var vm = new DeviceViewModel(monitorDevices: false);
        vm.ReconcileDevices([[first]]);
        Assert.False(Assert.Single(vm.Devices).HasMtkInfo);
        var opened = harness.Enqueue(new DeviceEndpoint { Source = "test", Transport = "Serial", Address = "COM7", Protocol = "mtk" },
            CommandModeResponses, enqueue: false);
        var attempts = new List<DeviceBringUpIntent>();
        await cache.HandshakePortAsync("COM7", ct => DeviceMonitorService.OpenMtkPortAsync((intent, _) =>
        {
            attempts.Add(intent);
            return intent == DeviceBringUpIntent.Automatic
                ? throw new MtkProtocolException("No sync", failureKind: MtkProtocolFailureKind.BootHandshakeNotSynchronized)
                : Task.FromResult<DeviceLease?>(opened.Lease);
        }, ct), token);
        Assert.Equal([DeviceBringUpIntent.Automatic, DeviceBringUpIntent.AttachExistingStage], attempts);
        var writes = opened.Transport.Writes.Count;
        var next = Device("first", endpoint);
        Assert.Same(opened.Lease, await cache.HandshakeVcomAsync(info, next, 115200, token));
        Assert.Null(cache.GetParkedDeviceInfo(Device("other", Endpoint("other", PreloaderInfo()))));
        DeviceMonitorService.ApplyMtkHandshake(next, cache.GetParkedDeviceInfo(next));
        vm.ReconcileDevices([[next]]);

        var card = Assert.Single(vm.Devices);
        Assert.Equal("MediaTek · Preloader", card.ListMtkBadge);
        Assert.Equal("0x1234 / 0x0001", card.MtkHardware);
        Assert.Equal("0x01", card.MtkBootLoaderVersion);
        Assert.Equal(writes, opened.Transport.Writes.Count);
        cache.RemovePort("COM7");
        Assert.Null(cache.GetParkedDeviceInfo(next));
    }

    [Fact]
    public async Task OpenMtkPortAsync_ProtocolRejection_DoesNotRetryAsCommandMode()
    {
        var error = new MtkProtocolException("Configuration rejected", 1);
        var caught = await Assert.ThrowsAsync<MtkProtocolException>(() => DeviceMonitorService.OpenMtkPortAsync(
            (intent, _) =>
            {
                Assert.Equal(DeviceBringUpIntent.Automatic, intent);
                throw error;
            }, TestContext.Current.CancellationToken));
        Assert.Same(error, caught);
    }

    [Theory]
    [InlineData("brom", "MediaTek · BootROM", true)]
    [InlineData("preloader", "MediaTek · BootROM", true)]
    [InlineData("da", "MediaTek · DA", false)]
    [InlineData("logging", "MediaTek", false)]
    [InlineData("adb", "MediaTek", false)]
    public void ReconcileDevices_BootRomReply_OnlyUpdatesBootEndpoints(string state, string badge, bool expectedInfo)
    {
        using var vm = new DeviceViewModel(monitorDevices: false);
        var initial = Device("brom", null);
        initial.State = state;
        vm.ReconcileDevices([[initial]]);
        var next = Device("brom", null);
        next.State = state;
        DeviceMonitorService.ApplyMtkHandshake(next, new MtkDeviceInfo(0x1234, 0, 1, 2, 0, 0xFE));
        vm.ReconcileDevices([[next]]);

        var card = Assert.Single(vm.Devices);
        Assert.Equal(badge, card.MtkBadge);
        Assert.Equal(expectedInfo, card.HasMtkInfo);
    }

    [Fact]
    public async Task DescriptorArrival_SerialAppearsAfterNotification_RoutesByOriginalPathWithoutUsbOpen()
    {
        var token = TestContext.Current.CancellationToken;
        const string path = @"\\?\USB#VID_0E8D&PID_2000#10000030#{a5dcbf10-6530-11d2-901f-00c04fb951ed}";
        var early = new UsbDeviceInfo
        {
            DeviceKey = "native|Native|0E8D|2000|0A|00|00||" + path,
            DevicePath = path,
            VendorId = 0x0E8D,
            ProductId = 0x2000,
            InterfaceClass = 0x0A
        };
        var late = new UsbDeviceInfo
        {
            DeviceKey = "native|Native|0E8D|2000|0A|00|00|10000030|" + path.ToLowerInvariant(),
            DevicePath = path.ToLowerInvariant(),
            VendorId = 0x0E8D,
            ProductId = 0x2000,
            SerialNumber = "10000030"
        };
        using var harness = new Harness();
        var opened = harness.Enqueue(new DeviceEndpoint { Source = "test", Transport = "Serial", Address = "COM7", Protocol = "mtk" },
            CommandModeResponses, enqueue: false);
        await SessionOf(opened.Lease).AdoptCommandModeAsync(token);
        using var cache = new MtkConnectionCache((_, _) => throw new InvalidOperationException("Unexpected native open"),
            () => { }, (_, _, _) => Task.FromResult<DeviceLease?>(opened.Lease),
            portResolver: info => string.Equals(info.DevicePath, path, StringComparison.OrdinalIgnoreCase) ? "COM7" : null);
        using var pipeline = new DeviceArrivalPipeline(arrival => new DeviceArrivalWork(async ct =>
        {
            var descriptor = Assert.IsType<UsbDeviceInfo>(arrival.UsbDescriptor);
            Assert.True(DeviceMonitorService.ShouldHandshakeArrival(descriptor));
            Assert.Equal(path, descriptor.DevicePath);
            await cache.HandshakeVcomAsync(descriptor, Device(arrival.StableKey, null), 115200, ct);
        }));
        var result = await pipeline.Submit(DeviceMonitorService.DescriptorArrival(early, DeviceProtocolKind.Mtk, 3));
        Assert.True(result.HandshakeCompleted, result.Reason);
        var current = Device(late.DeviceKey, Endpoint(late.DeviceKey, late));
        Assert.Equal(0x1234, cache.GetParkedDeviceInfo(current)!.HardwareCode);
        late.DevicePath = path.Replace("10000030", "10000031", StringComparison.Ordinal);
        Assert.Null(cache.GetParkedDeviceInfo(Device("other", Endpoint("other", late))));
    }

    [Fact]
    public async Task BeginMtkProbe_LatePortReassignmentAndManualRefresh_OnlyRestartsWhenNeeded()
    {
        using var monitor = new DeviceMonitorService(new DeviceController([], new NoTransport(), []));
        var first = Assert.IsType<DeviceMonitorService.MtkProbe>(monitor.BeginMtkProbe("device", null));
        using var firstLifetime = first.Lifetime;
        Assert.Null(monitor.BeginMtkProbe("device", null));
        var bound = Assert.IsType<DeviceMonitorService.MtkProbe>(monitor.BeginMtkProbe("device", "COM7"));
        using var boundLifetime = bound.Lifetime;
        Assert.True(firstLifetime.IsCancellationRequested);
        Assert.Null(monitor.BeginMtkProbe("device", "com7"));
        await monitor.ForceRefreshAsync();
        Assert.Null(monitor.BeginMtkProbe("device", "COM7"));
        var moved = Assert.IsType<DeviceMonitorService.MtkProbe>(monitor.BeginMtkProbe("device", "COM8"));
        using var movedLifetime = moved.Lifetime;
        Assert.True(boundLifetime.IsCancellationRequested);
        moved.Completed = true;
        await monitor.ForceRefreshAsync();
        var retried = Assert.IsType<DeviceMonitorService.MtkProbe>(monitor.BeginMtkProbe("device", "COM8"));
        using var retriedLifetime = retried.Lifetime;
        Assert.True(movedLifetime.IsCancellationRequested);
        retried.Completed = true;
        monitor.InvalidateDeviceInformationCaches();
        Assert.True(retriedLifetime.IsCancellationRequested);
        var fullRefresh = Assert.IsType<DeviceMonitorService.MtkProbe>(monitor.BeginMtkProbe("device", "COM8"));
        using var fullLifetime = fullRefresh.Lifetime;
        monitor.Dispose();
        Assert.True(fullLifetime.IsCancellationRequested);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseOwnedPort_UnpluggedPortCannotCloseStream_ReleasesUnderlyingStream(bool flushFails)
    {
        using var stream = new MemoryStream();
        var port = new DisconnectedPort(flushFails);

        SerialTransport.CloseOwnedPort(port, stream);

        Assert.True(port.Disposed);
        Assert.False(stream.CanRead);
        Assert.Throws<ObjectDisposedException>(() => stream.ReadByte());
    }

    private sealed class DisconnectedPort(bool flushFails) : IDisposable
    {
        internal bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            if (flushFails)
            {
                throw new IOException("The unplugged serial driver rejected the flush.");
            }
        }
    }

    private sealed class NoTransport : IDeviceTransportOpener
    {
        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No transport should be opened.");
    }

    private static MtkSession SessionOf(DeviceLease lease)
    {
        Assert.True(lease.TryGetSession<MtkSession>(out var session));
        return session;
    }

    private static DetectedDevice Device(string key, DeviceEndpoint? endpoint) => new()
    {
        Key = key,
        Serial = key,
        Protocol = DeviceProtocolKind.Mtk,
        Transport = DeviceTransportKind.Usb,
        Endpoint = endpoint,
        VendorId = 0x0E8D,
        ProductId = endpoint?.UsbInfo?.ProductId ?? 0x0003
    };

    private static DeviceEndpoint Endpoint(string key, UsbDeviceInfo info) => new()
    {
        Source = "test",
        Transport = "Native",
        Address = key,
        Protocol = "mtk",
        UsbInfo = info
    };

    private static UsbDeviceInfo BootRomInfo() => new()
    {
        DeviceKey = "brom",
        DevicePath = @"\\?\usb#brom",
        VendorId = 0x0E8D,
        ProductId = 0x0003,
        SerialNumber = "brom",
        InterfaceMetadataObserved = true,
        Interfaces = [CommandInterface()]
    };

    private static UsbDeviceInfo PreloaderInfo() => new()
    {
        DeviceKey = "preloader",
        DevicePath = @"\\?\usb#preloader",
        VendorId = 0x0E8D,
        ProductId = 0x2000,
        SerialNumber = "preloader",
        InterfaceMetadataObserved = true,
        Interfaces = [CommandInterface()]
    };

    private static UsbInterfaceInfo CommandInterface() => new()
    {
        InterfaceNumber = 0,
        Class = 0xFF,
        Endpoints =
        [
            new UsbEndpointInfo { EndpointAddress = 0x81, Attributes = 0x02, MaxPacketSize = 512 },
            new UsbEndpointInfo { EndpointAddress = 0x01, Attributes = 0x02, MaxPacketSize = 512 }
        ]
    };

    private static Func<byte[], IEnumerable<byte[]>> RelaxedSuccessResponses()
    {
        var wakeUps = 1;
        return bytes => bytes[0] switch
        {
            0xA0 when wakeUps-- > 0 => [[0xA0]],
            0xA0 => [[0x5F]],
            0x0A => [[0xF5]],
            0x50 => [[0xAF]],
            0x05 => [[0xFA]],
            0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
            0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
            0xD8 => [[0xD8, 0, 0, 0, 0x10, 0, 0]],
            0xFE => [[1]],
            0xFF => [[2]],
            _ => throw new InvalidOperationException("Unexpected boot command.")
        };
    }

    private static IEnumerable<byte[]> CommandModeResponses(byte[] bytes) => bytes[0] switch
    {
        0xFD => [[0xFD, 0x12, 0x34, 0, 0]],
        0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
        0xD8 => [[0xD8, 0, 0, 0, 0x10, 0, 0]],
        0xFE => [[1]],
        0xFF => [[2]],
        _ => throw new InvalidOperationException("Unexpected boot command.")
    };

    private static IEnumerable<byte[]> HandshakeSuccessThenBadEcho(byte[] bytes) => bytes[0] switch
    {
        0xA0 => [[0x5F]],
        0x0A => [[0xF5]],
        0x50 => [[0xAF]],
        0x05 => [[0xFA]],
        0xFD => [[0x00]],
        _ => throw new InvalidOperationException("Unexpected boot command.")
    };

    private sealed class Harness : IDisposable
    {
        private readonly Queue<DeviceLease> _leases = new();

        public Harness()
        {
            Cache = new MtkConnectionCache(OpenAsync, () => { });
            Cache.ReleaseDevice = lease =>
            {
                Released.Add(lease);
                return lease.DisposeAsync().AsTask();
            };
        }

        public MtkConnectionCache Cache { get; }
        public List<DeviceLease> Released { get; } = [];
        public int OpenCount { get; private set; }

        public (DeviceLease Lease, ScriptedCommTransport Transport) Enqueue(DeviceEndpoint endpoint,
            Func<byte[], IEnumerable<byte[]>> onWrite, UsbDeviceInfo? modeInfo = null, bool enqueue = true)
        {
            var transport = new ScriptedCommTransport { OnWrite = onWrite };
            var session = new MtkSession(transport);
            if (modeInfo is not null)
            {
                session.NoteModeDiscovery(MtkModeClassifier.Classify(modeInfo));
            }
            var lease = new DeviceLease(endpoint, new NoopAsyncDisposable(), session, () => { });
            if (enqueue)
            {
                _leases.Enqueue(lease);
            }
            return (lease, transport);
        }

        public void Dispose() => Cache.Dispose();

        private Task<DeviceLease> OpenAsync(DetectedDevice device, CancellationToken cancellationToken)
        {
            OpenCount++;
            return Task.FromResult(_leases.Dequeue());
        }
    }

    private sealed class NoopAsyncDisposable : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}