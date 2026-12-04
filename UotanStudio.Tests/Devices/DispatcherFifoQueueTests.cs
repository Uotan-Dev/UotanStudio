using System.Collections.Concurrent;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Commands;
using UotanStudio.Comm.Devices.Services;
using Xunit;
using AdbShellResult = UotanStudio.Comm.Protocols.Adb.ShellResult;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins the command port's per-device FIFO contract: submissions for one settled device run one at a time in
/// submission order, cancelling one submission leaves every other submission alone, and a command that fails does
/// not wedge the queue behind it.
/// <para>钉住指令端口的每设备 FIFO 契约：同一已稳定设备的提交按提交顺序逐个执行，取消某次提交不影响其他提交，
/// 且一条失败指令不会卡住排在它后面的队列。</para>
/// </summary>
public sealed class DispatcherFifoQueueTests
{
    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_TwoConcurrentSubmissionsToOneDevice_RunsThemInSubmissionOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        var holdReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Session.Handler = (command, _) => command == "hold" ? holdReleased.Task : Task.CompletedTask;

        var first = fixture.RunAsync("hold", cancellationToken);
        await fixture.Session.Started("hold").WaitAsync(cancellationToken);
        var second = fixture.RunAsync("fast", cancellationToken);

        await Task.Delay(100, cancellationToken);
        Assert.Equal(["start:hold"], fixture.Session.Events);

        holdReleased.SetResult();
        var results = await Task.WhenAll(first, second).WaitAsync(cancellationToken);

        Assert.All(results, result => Assert.True(result.Succeeded));
        Assert.Equal("hold", results[0].StandardOutput);
        Assert.Equal("fast", results[1].StandardOutput);
        Assert.Equal(["start:hold", "end:hold", "start:fast", "end:fast"], fixture.Session.Events);
    }

    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_CancellingOneQueuedSubmission_LeavesTheRunningAndLaterOnesIntact()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        var holdReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Session.Handler = (command, _) => command == "hold" ? holdReleased.Task : Task.CompletedTask;

        var running = fixture.RunAsync("hold", cancellationToken);
        await fixture.Session.Started("hold").WaitAsync(cancellationToken);

        using var victimToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var victim = fixture.RunAsync("victim", victimToken.Token);
        var later = fixture.RunAsync("after", cancellationToken);
        await victimToken.CancelAsync();

        holdReleased.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => victim).WaitAsync(cancellationToken);

        var runningResult = await running.WaitAsync(cancellationToken);
        var laterResult = await later.WaitAsync(cancellationToken);

        Assert.True(runningResult.Succeeded);
        Assert.Equal("hold", runningResult.StandardOutput);
        Assert.True(laterResult.Succeeded);
        Assert.Equal("after", laterResult.StandardOutput);
        Assert.DoesNotContain("start:victim", fixture.Session.Events);
        Assert.Equal(["start:hold", "end:hold", "start:after", "end:after"], fixture.Session.Events);
    }

    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_CommandThatThrows_DoesNotWedgeTheQueueBehindIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.Session.Handler = (command, _) => command == "boom"
            ? Task.FromException(new InvalidOperationException("the device rejected the command"))
            : Task.CompletedTask;

        var failing = fixture.RunAsync("boom", cancellationToken);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failing)
            .WaitAsync(cancellationToken);
        Assert.Equal("the device rejected the command", error.Message);

        var recovered = await fixture.RunAsync("ok", cancellationToken).WaitAsync(cancellationToken);

        Assert.True(recovered.Succeeded);
        Assert.Equal("ok", recovered.StandardOutput);
        Assert.Equal(0, recovered.ExitCode);
        Assert.Equal(["start:boom", "start:ok", "end:ok"], fixture.Session.Events);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly DeviceLease _lease;

        public Fixture()
        {
            Session = new FakeAdbSession();
            Transport = new FakeTransport();
            var endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "fifo-device",
                Serial = "fifo-device",
                Protocol = "adb",
                Route = "direct-usb"
            };
            _lease = new DeviceLease(endpoint, Transport, Session, static () => { });
            Controller = new DeviceController([], new FakeOpener());
            Controller.SettleLease(_lease, DeviceSessionKind.Adb);
        }

        public DeviceController Controller { get; }

        public FakeAdbSession Session { get; }

        public FakeTransport Transport { get; }

        public Task<DeviceCommandResult> RunAsync(string command, CancellationToken cancellationToken)
            => Controller.Commands.ExecuteAsync(new DeviceCommandRequest
            {
                Device = _lease.Endpoint.Id,
                Kind = DeviceCommandKind.Shell,
                Argument = command,
                TimeoutMs = 30000
            }, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            Controller.Dispose();
            await _lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeAdbSession : IAdbDeviceSession
    {
        private readonly ConcurrentQueue<string> _events = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource> _started =
            new(StringComparer.Ordinal);

        public Func<string, CancellationToken, Task> Handler { get; set; } = static (_, _) => Task.CompletedTask;

        public string[] Events => [.. _events];

        public Task Started(string command)
            => _started.GetOrAdd(command, static _ => new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously)).Task;

        public async Task<AdbShellResult> RunAsync(string command, CancellationToken cancellationToken)
        {
            _events.Enqueue("start:" + command);
            _started.GetOrAdd(command, static _ => new TaskCompletionSource(
                TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            await Handler(command, cancellationToken).ConfigureAwait(false);
            _events.Enqueue("end:" + command);
            return new AdbShellResult(Encoding.UTF8.GetBytes(command), [], 0);
        }

        public string ProtocolName => "adb";

        public bool IsConnected => true;

        public bool UsesServer => false;

        public uint PeerVersion => 0;

        public void Connect()
        {
        }

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IAdbStream OpenStream(string service) => throw new NotSupportedException();

        public Stream OpenServiceStream(string service) => throw new NotSupportedException();

        public IAdbShellClient CreateShellClient(string command, string? term = null, bool pty = false)
            => new FakeShellClient(this, command);

        public IAdbSyncClient CreateSyncClient(uint maxChunk = 64 * 1024) => throw new NotSupportedException();

        public IAdbDeviceServices CreateDeviceServices() => throw new NotSupportedException();

        public AdbShellResult ExecuteCommand(string command, int timeoutMs = 30000)
            => throw new InvalidOperationException(
                "The command port must not run a command through the synchronous session entry point.");

        public ValueTask<AdbShellResult> ExecuteCommandAsync(string command,
            CancellationToken cancellationToken = default)
            => throw new InvalidOperationException(
                "The command port must not bypass the per-device queue through the session entry point.");

        public void Dispose()
        {
        }
    }

    private sealed class FakeShellClient(FakeAdbSession session, string command) : IAdbShellClient
    {
        public async ValueTask<AdbShellResult> ExecuteAsync(int timeoutMs = 30000,
            CancellationToken cancellationToken = default)
            => await session.RunAsync(command, cancellationToken).ConfigureAwait(false);

        public ValueTask<int> ExecuteStreamingAsync(Action<byte[]>? onStdout, Action<byte[]>? onStderr,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class FakeTransport : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeOpener : IDeviceTransportOpener
    {
        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
            => throw new NotSupportedException("The FIFO tests settle a manually created lease.");
    }
}