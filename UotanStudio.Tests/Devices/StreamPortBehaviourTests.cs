using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Commands;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Streams;
using Xunit;
using AdbShellResult = UotanStudio.Comm.Protocols.Adb.ShellResult;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins the stream port's arbitration contract: the protocol's max-concurrent bound is enforced, a stream capability
/// that forbids concurrent commands makes the command port refuse submissions until the stream closes, and disposing a
/// stream handle more than once is harmless.
/// <para>钉住流端口的仲裁契约：执行协议的最大并发上限；当流能力禁止并发指令时，指令端口在流关闭前拒绝提交；
/// 多次释放同一个流句柄不会产生副作用。</para>
/// </summary>
public sealed class StreamPortBehaviourTests
{
    [Fact(Timeout = 20000)]
    public async Task OpenStreamAsync_AtMaxConcurrentCapacity_RejectsTheNextStream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 1, allowsCommandsDuringStream: true);

        await using var first = await fixture.OpenAsync(cancellationToken);
        Assert.Single(fixture.Controller.Streams.ActiveStreams(fixture.Id));

        await Assert.ThrowsAsync<DeviceStreamCapacityException>(
            () => fixture.OpenAsync(cancellationToken)).WaitAsync(cancellationToken);

        Assert.Single(fixture.Controller.Streams.ActiveStreams(fixture.Id));
    }

    [Fact(Timeout = 20000)]
    public async Task OpenStreamAsync_AfterCapacityIsReleased_AcceptsANewStream()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 1, allowsCommandsDuringStream: true);

        var first = await fixture.OpenAsync(cancellationToken);
        await first.DisposeAsync();
        Assert.Empty(fixture.Controller.Streams.ActiveStreams(fixture.Id));

        await using var second = await fixture.OpenAsync(cancellationToken);
        Assert.Single(fixture.Controller.Streams.ActiveStreams(fixture.Id));
        Assert.NotEqual(first.StreamId, second.StreamId);
    }

    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_CapabilityForbidsCommandsDuringStream_ReturnsFailedWithoutRunning()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 2, allowsCommandsDuringStream: false);

        await using var stream = await fixture.OpenAsync(cancellationToken);
        var result = await fixture.RunCommandAsync(cancellationToken).WaitAsync(cancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains("forbids commands", result.Failure, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Session.CommandCount);
    }

    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_CapabilityAllowsCommandsDuringStream_RunsTheCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 2, allowsCommandsDuringStream: true);

        await using var stream = await fixture.OpenAsync(cancellationToken);
        var result = await fixture.RunCommandAsync(cancellationToken).WaitAsync(cancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal("echo-ok", result.StandardOutput);
        Assert.Equal(1, fixture.Session.CommandCount);
    }

    [Fact(Timeout = 20000)]
    public async Task ExecuteAsync_AfterForbiddingStreamIsReleased_RunsTheCommandAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 2, allowsCommandsDuringStream: false);

        var stream = await fixture.OpenAsync(cancellationToken);
        var blocked = await fixture.RunCommandAsync(cancellationToken).WaitAsync(cancellationToken);
        Assert.False(blocked.Succeeded);

        await stream.DisposeAsync();
        Assert.Empty(fixture.Controller.Streams.ActiveStreams(fixture.Id));

        var recovered = await fixture.RunCommandAsync(cancellationToken).WaitAsync(cancellationToken);
        Assert.True(recovered.Succeeded);
        Assert.Equal("echo-ok", recovered.StandardOutput);
        Assert.Equal(1, fixture.Session.CommandCount);
    }

    [Fact(Timeout = 20000)]
    public async Task DisposeAsync_ForbiddingStreamReleasedTwice_KeepsCommandsUnblocked()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var fixture = new Fixture();
        fixture.UseCapability(maxConcurrent: 2, allowsCommandsDuringStream: false);

        var stream = await fixture.OpenAsync(cancellationToken);
        await stream.DisposeAsync();
        await stream.DisposeAsync();

        Assert.Empty(fixture.Controller.Streams.ActiveStreams(fixture.Id));
        var result = await fixture.RunCommandAsync(cancellationToken).WaitAsync(cancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(1, fixture.Session.CommandCount);
        Assert.Equal(-1, await stream.Completion.WaitAsync(cancellationToken));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly DeviceLease _lease;

        public Fixture()
        {
            Session = new FakeAdbSession();
            var endpoint = new DeviceEndpoint
            {
                Source = "usb",
                Transport = "Native",
                Address = "stream-behaviour-device",
                Serial = "stream-behaviour-device",
                Protocol = "adb",
                Route = "direct-usb"
            };
            Id = endpoint.Id;
            _lease = new DeviceLease(endpoint, new FakeTransport(), Session, static () => { });
            Controller = new DeviceController([], new FakeOpener());
            Controller.SettleLease(_lease, DeviceSessionKind.Adb);
        }

        public DeviceController Controller { get; }

        public DeviceEndpointId Id { get; }

        public FakeAdbSession Session { get; }

        public void UseCapability(int maxConcurrent, bool allowsCommandsDuringStream)
        {
            var kinds = new HashSet<DeviceStreamKind> { DeviceStreamKind.Shell };
            Controller.StreamCapabilityResolver = _ => new DeviceStreamCapability(
                kinds, maxConcurrent, false, allowsCommandsDuringStream);
        }

        public Task<IDeviceStreamSession> OpenAsync(CancellationToken cancellationToken)
            => Controller.Streams.OpenStreamAsync(new DeviceStreamRequest
            {
                Device = Id,
                Kind = DeviceStreamKind.Shell,
                Argument = "echo-ok"
            }, cancellationToken);

        public Task<DeviceCommandResult> RunCommandAsync(CancellationToken cancellationToken)
            => Controller.Commands.ExecuteAsync(new DeviceCommandRequest
            {
                Device = Id,
                Kind = DeviceCommandKind.Shell,
                Argument = "echo-ok"
            }, cancellationToken);

        public async ValueTask DisposeAsync()
        {
            Controller.Dispose();
            await _lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeAdbSession : IAdbDeviceSession
    {
        private int _commandCount;

        public int CommandCount => Volatile.Read(ref _commandCount);

        public string ProtocolName => "adb";

        public bool IsConnected => true;

        public bool UsesServer => false;

        public uint PeerVersion => 0;

        public void Connect()
        {
        }

        public Task ConnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public IAdbStream OpenStream(string service) => throw new NotSupportedException();

        public Stream OpenServiceStream(string service) => new MemoryStream();

        public IAdbShellClient CreateShellClient(string command, string? term = null, bool pty = false)
            => new FakeShellClient(this);

        public IAdbSyncClient CreateSyncClient(uint maxChunk = 64 * 1024) => throw new NotSupportedException();

        public IAdbDeviceServices CreateDeviceServices() => throw new NotSupportedException();

        public AdbShellResult ExecuteCommand(string command, int timeoutMs = 30000)
            => throw new NotSupportedException();

        public ValueTask<AdbShellResult> ExecuteCommandAsync(string command,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public void Dispose()
        {
        }

        public AdbShellResult RunCommand()
        {
            Interlocked.Increment(ref _commandCount);
            return new AdbShellResult(Encoding.UTF8.GetBytes("echo-ok"), [], 0);
        }
    }

    private sealed class FakeShellClient(FakeAdbSession session) : IAdbShellClient
    {
        public ValueTask<AdbShellResult> ExecuteAsync(int timeoutMs = 30000,
            CancellationToken cancellationToken = default)
            => new(session.RunCommand());

        public ValueTask<int> ExecuteStreamingAsync(Action<byte[]>? onStdout, Action<byte[]>? onStderr,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private sealed class FakeTransport : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeOpener : IDeviceTransportOpener
    {
        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
            => throw new NotSupportedException("The stream tests settle a manually created lease.");
    }
}