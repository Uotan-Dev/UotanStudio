using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Mirroring;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HdcConnectionRegressionTests
{
    [Fact]
    public void FrameBodyIdleTimeout_ExceedsHeaderWaitBudget()
    {
        Assert.True(HdcConnection.FrameBodyIdleTimeoutMs > 5000);
    }

    [Fact]
    public void FrameBodyPause_WithinIdleBudget_KeepsSessionConnected()
    {
        using var transport = new ScriptedTransport();
        EnqueueHandshake(transport);
        transport.Enqueue(new HdcMessage(HdcCommand.HeartbeatMsg, 0, 0, HdcDaemonCodec.Heartbeat(1)), bodyPauseMs: 120);
        using var connection = new HdcConnection(transport, HdcAuthentication.CreateNew(), frameBodyIdleTimeoutMs: 400);
        connection.Connect();

        Thread.Sleep(220);
        Assert.True(connection.IsConnected);
        using var channel = connection.OpenChannel(HdcCommand.UnityExecute, "echo ok"u8.ToArray());
        Assert.False(channel.IsClosed);
    }

    [Fact]
    public void FrameBodyTimeout_FaultsSessionAndPreservesOriginalCause()
    {
        using var transport = new ScriptedTransport();
        EnqueueHandshake(transport);
        transport.Enqueue(new HdcMessage(HdcCommand.HeartbeatMsg, 0, 0, HdcDaemonCodec.Heartbeat(1)), bodyPauseMs: 250);
        using var connection = new HdcConnection(transport, HdcAuthentication.CreateNew(), frameBodyIdleTimeoutMs: 80);
        connection.Connect();

        WaitUntil(() => !connection.IsConnected, 2000);
        Assert.False(connection.IsConnected);

        var error = Assert.Throws<InvalidOperationException>(() =>
            connection.OpenChannel(HdcCommand.UnityExecute, "echo ok"u8.ToArray()));
        Assert.Equal("Connection not established. Call Connect() first.", error.Message);
        var bodyFailure = Assert.IsType<IOException>(error.InnerException);
        Assert.Contains("HDC frame body timed out", bodyFailure.Message);
        Assert.IsType<TimeoutException>(bodyFailure.InnerException);
        Assert.True(OhscrcpyFailure.IsHdcSessionLost(error));
        Assert.True(OhscrcpyFailure.IsConnectionFailure(error));
        Assert.Contains("HDC idle read timeout", OhscrcpyFailure.DescribeHdcCause(error));
    }

    private static void EnqueueHandshake(ScriptedTransport transport)
    {
        transport.Enqueue(new HdcMessage(HdcCommand.Handshake, 0, 0,
            HdcDaemonCodec.Handshake(3, 0, "",
                HdcCapabilities.Encode(new Dictionary<string, string> { ["authtype"] = "1" }),
                HdcConnection.ClientVersion)));
        transport.Enqueue(new HdcMessage(HdcCommand.Handshake, 0, 0,
            HdcDaemonCodec.Handshake(4, 0, "",
                HdcCapabilities.Encode(new Dictionary<string, string>
                {
                    ["authtype"] = "1",
                    ["daemonauthstatus"] = "SUCCESS",
                }),
                HdcConnection.ClientVersion)));
        transport.Enqueue(new HdcMessage(HdcCommand.ChannelClose, 0, 0, [1]));
    }

    private static void WaitUntil(Func<bool> predicate, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (predicate())
            {
                return;
            }

            Thread.Sleep(10);
        }

        Assert.Fail("The expected HDC connection state was not reached.");
    }

    private sealed class ScriptedTransport : ICommTransport
    {
        private readonly Queue<Segment> _segments = new();
        private bool _disposed;

        public bool IsConnected { get; private set; } = true;

        public void Enqueue(HdcMessage message, int bodyPauseMs = 0)
        {
            var packet = HdcDaemonCodec.Encode(message);
            _segments.Enqueue(new Segment(packet[..11], 0));
            _segments.Enqueue(new Segment(packet[11..], bodyPauseMs));
        }

        public void Connect() => IsConnected = true;

        public void Disconnect() => IsConnected = false;

        public void Reset()
        {
        }

        public int Read(byte[] buffer, int offset, int length, int timeoutMs)
        {
            if (length == 0)
            {
                return 0;
            }

            if (_segments.Count == 0)
            {
                var started = Environment.TickCount64;
                while (Environment.TickCount64 - started < timeoutMs)
                {
                    if (_disposed)
                    {
                        return 0;
                    }

                    Thread.Sleep(10);
                }

                throw new TimeoutException("HDC idle read timeout.");
            }

            var segment = _segments.Peek();
            if (!segment.Paused && segment.PauseMs > 0)
            {
                if (segment.PauseMs >= timeoutMs)
                {
                    throw new TimeoutException("HDC idle read timeout.");
                }

                Thread.Sleep(segment.PauseMs);
                segment.Paused = true;
            }

            var count = Math.Min(length, segment.Data.Length - segment.Offset);
            segment.Data.AsSpan(segment.Offset, count).CopyTo(buffer.AsSpan(offset));
            segment.Offset += count;
            if (segment.Offset == segment.Data.Length)
            {
                _segments.Dequeue();
            }

            return count;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Read(buffer, offset, length, timeoutMs));

        public long Write(byte[] data, int offset, int length, int timeoutMs) => length;

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => Task.FromResult((long)length);

        public Stream GetStream() => throw new NotSupportedException();

        public void Dispose()
        {
            _disposed = true;
            IsConnected = false;
        }

        private sealed class Segment(byte[] data, int pauseMs)
        {
            public byte[] Data { get; } = data;

            public int PauseMs { get; } = pauseMs;

            public int Offset { get; set; }

            public bool Paused { get; set; }
        }
    }
}