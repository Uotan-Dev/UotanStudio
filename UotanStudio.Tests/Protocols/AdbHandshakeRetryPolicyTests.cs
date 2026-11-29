using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Transports.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class AdbHandshakeRetryPolicyTests
{
    [Fact(Timeout = 20000)]
    public void Connect_FirstCnxnWriteIsShort_DoesNotResetOrReplayOnTheReleasedTransport()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.False(cancellationToken.IsCancellationRequested);
        var transport = new ShortWriteTransport();
        using var authentication = AdbAuthentication.CreateNew();
        using var session = new AdbSession(transport, authentication);

        var failure = Record.Exception(() => session.Connect());

        Assert.IsType<IOException>(failure);
        Assert.False(session.IsConnected);
        Assert.Equal(0, transport.ResetCount);
        Assert.Equal(1, transport.WriteCount);
    }

    [Fact(Timeout = 20000)]
    public async Task ConnectAsync_FirstCnxnWriteIsShort_DoesNotResetOrReplayOnTheReleasedTransport()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var transport = new ShortWriteTransport();
        using var authentication = AdbAuthentication.CreateNew();
        using var session = new AdbSession(transport, authentication);

        var failure = await Record.ExceptionAsync(() => session.ConnectAsync(cancellationToken));

        Assert.IsType<IOException>(failure);
        Assert.False(session.IsConnected);
        Assert.Equal(0, transport.ResetCount);
        Assert.Equal(1, transport.WriteCount);
    }

    private sealed class ShortWriteTransport : ICommTransport
    {
        public bool IsConnected => true;

        public int ResetCount { get; private set; }

        public int WriteCount { get; private set; }

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset() => ResetCount++;

        public long Write(byte[] data, int offset, int length, int timeoutMs)
        {
            WriteCount++;
            return 0;
        }

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(Write(data, offset, length, timeoutMs));

        public int Read(byte[] buffer, int offset, int length, int timeoutMs) => 0;

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Stream GetStream() => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}