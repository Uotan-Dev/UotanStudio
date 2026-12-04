using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Services.Devices;
using Xunit;
using AdbShellResult = UotanStudio.Comm.Protocols.Adb.ShellResult;

namespace UotanStudio.Tests.Devices;

public sealed class SharedAdbTeardownRaceTests
{
    [Fact(Timeout = 20000)]
    public async Task DisposeSharedAdbSession_SecondCallerWaitsForInProgressTeardown()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new GatedTransport();
        var lease = new DeviceLease(
            new DeviceEndpoint { Source = "test", Transport = "test", Address = "adb-test" },
            transport,
            null,
            static () => { });
        var loan = new GatedLoan(lease);
        var shared = new DeviceMonitorService.SharedAdbSession(null!, lease.Endpoint.Id, loan,
            new StubAdbSession());

        var first = Task.Run(() => DeviceMonitorService.DisposeSharedAdbSession(shared), cancellationToken);
        await loan.DisposeStarted.Task.WaitAsync(cancellationToken);
        Assert.False(shared.Teardown.IsCompleted);

        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Task.Run(() =>
        {
            secondStarted.TrySetResult();
            DeviceMonitorService.DisposeSharedAdbSession(shared);
        }, cancellationToken);
        await secondStarted.Task.WaitAsync(cancellationToken);
        await Task.Delay(50, cancellationToken);
        Assert.False(second.IsCompleted);

        loan.Release();
        await first.WaitAsync(cancellationToken);
        await second.WaitAsync(cancellationToken);

        Assert.True(shared.Teardown.IsCompleted);
        Assert.Equal(1, loan.DisposeCount);
        Assert.Equal(0, transport.DisposeCount);
    }

    private sealed class GatedLoan(DeviceLease lease) : IDeviceLoan
    {
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DeviceLease Lease { get; } = lease;

        public TaskCompletionSource DisposeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int DisposeCount { get; private set; }

        public void Release() => _release.TrySetResult();

        public void Dispose()
        {
            DisposeCount++;
            DisposeStarted.TrySetResult();
            _release.Task.Wait(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class GatedTransport : IAsyncDisposable
    {
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource DisposeStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int DisposeCount { get; private set; }

        public void Release() => _release.TrySetResult();

        public async ValueTask DisposeAsync()
        {
            DisposeCount++;
            DisposeStarted.TrySetResult();
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class StubAdbSession : IAdbDeviceSession
    {
        public bool UsesServer => false;

        public string ProtocolName => "adb";

        public bool IsConnected => true;

        public uint PeerVersion => 0;

        public void Connect()
        {
        }

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IAdbStream OpenStream(string service) => throw new NotSupportedException();

        public Stream OpenServiceStream(string service) => throw new NotSupportedException();

        public IAdbShellClient CreateShellClient(string command, string? term = null, bool pty = false)
            => throw new NotSupportedException();

        public IAdbSyncClient CreateSyncClient(uint maxChunk = 64 * 1024) => throw new NotSupportedException();

        public IAdbDeviceServices CreateDeviceServices() => throw new NotSupportedException();

        public AdbShellResult ExecuteCommand(string command, int timeoutMs = 30000) => new([], [], 0);

        public ValueTask<AdbShellResult> ExecuteCommandAsync(string command,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(new AdbShellResult([], [], 0));

        public void Dispose()
        {
        }
    }
}