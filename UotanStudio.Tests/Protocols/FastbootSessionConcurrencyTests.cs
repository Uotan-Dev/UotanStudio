using System.Collections.Concurrent;
using System.Text;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Transports.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Fastboot session serialization checks: one request in flight per session even when two callers share
/// the same leased device, and a multi-step download keeps its command, payload and terminal response atomic.
/// <para>Fastboot 会话串行化校验：即使两个调用方共享同一已租用设备，同一会话也同时只有一条请求在途，
/// 多步下载的命令、负载与终止响应保持原子。</para>
/// </summary>
public sealed class FastbootSessionConcurrencyTests
{
    [Fact]
    public async Task ExecuteCommand_TwoConcurrentCallers_KeepExchangesSerialized()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new SerializationProbeTransport();
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var first = Task.Run(() => session.ExecuteCommand("getvar:first"), ct);
        await transport.FirstReadStarted.WaitAsync(TimeSpan.FromSeconds(5), ct);
        var second = Task.Run(() => session.ExecuteCommand("getvar:second"), ct);
        await Task.Delay(200, ct);
        var overlappedWhileSecondWaited = transport.Overlapped;
        var activeWhileSecondWaited = transport.ActiveExchanges;
        transport.ReleaseFirst();

        var firstReply = await first;
        var secondReply = await second;

        Assert.False(overlappedWhileSecondWaited);
        Assert.Equal(1, activeWhileSecondWaited);
        Assert.Equal("first", firstReply.Info);
        Assert.Equal("second", secondReply.Info);
        Assert.False(transport.Overlapped);
        Assert.Equal(2, transport.CompletedExchanges);
    }

    [Fact]
    public async Task DownloadData_ConcurrentCommand_DoesNotInterleaveDownloadSequence()
    {
        var ct = TestContext.Current.CancellationToken;
        var transport = new DownloadProbeTransport();
        using var session = new FastbootSession(transport, timeoutMs: 2000);

        var download = Task.Run(() => session.DownloadData(new byte[4], cancellationToken: ct), ct);
        await transport.TerminalReadStarted.WaitAsync(TimeSpan.FromSeconds(5), ct);
        var other = Task.Run(() => session.ExecuteCommand("getvar:other"), ct);
        await Task.Delay(200, ct);
        var duringDownload = transport.CommandsSnapshot();
        transport.ReleaseTerminal();

        var downloadReply = await download;
        var otherReply = await other;

        string[] expectedDuring = ["getvar:max-download-size", "download:00000004", "payload:4"];
        string[] expectedFinal = ["getvar:max-download-size", "download:00000004", "payload:4", "getvar:other"];
        Assert.Equal(expectedDuring, duringDownload);
        Assert.True(downloadReply.IsSuccess);
        Assert.Equal("other", otherReply.Info);
        Assert.Equal(expectedFinal, transport.CommandsSnapshot());
    }

    private sealed class SerializationProbeTransport : ICommTransport
    {
        private readonly ConcurrentQueue<byte[]> _replies = new();
        private readonly TaskCompletionSource _firstReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _releaseFirst = new(false);
        private int _active;
        private int _completed;
        private int _overlapped;

        public Task FirstReadStarted => _firstReadStarted.Task;

        public bool Overlapped => Volatile.Read(ref _overlapped) != 0;

        public int ActiveExchanges => Volatile.Read(ref _active);

        public int CompletedExchanges => Volatile.Read(ref _completed);

        public bool IsConnected => true;

        public void ReleaseFirst() => _releaseFirst.Set();

        public void Dispose()
        {
        }

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public long Write(byte[] data, int offset, int count, int timeoutMs)
        {
            if (Interlocked.Increment(ref _active) > 1)
            {
                Interlocked.Exchange(ref _overlapped, 1);
            }

            var command = Encoding.UTF8.GetString(data, offset, count);
            var value = command switch
            {
                "getvar:first" => "first",
                "getvar:second" => "second",
                _ => "unexpected",
            };
            _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY" + value));
            return count;
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            if (!_replies.TryDequeue(out var reply))
            {
                return 0;
            }

            var copied = Math.Min(count, reply.Length);
            reply.AsSpan(0, copied).CopyTo(buffer.AsSpan(offset));
            if (Encoding.ASCII.GetString(reply) == "OKAYfirst")
            {
                _firstReadStarted.TrySetResult();
                _releaseFirst.Wait(TimeSpan.FromSeconds(5));
            }

            if (_replies.IsEmpty)
            {
                Interlocked.Exchange(ref _active, 0);
                Interlocked.Increment(ref _completed);
            }

            return copied;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Read(buffer, offset, count, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Write(data, offset, count, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }

    private sealed class DownloadProbeTransport : ICommTransport
    {
        private readonly Lock _gate = new();
        private readonly ConcurrentQueue<string> _commands = new();
        private readonly ConcurrentQueue<byte[]> _replies = new();
        private readonly TaskCompletionSource _terminalReadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim _releaseTerminal = new(false);
        private bool _expectPayload;

        public Task TerminalReadStarted => _terminalReadStarted.Task;

        public bool IsConnected => true;

        public void ReleaseTerminal() => _releaseTerminal.Set();

        public string[] CommandsSnapshot()
        {
            lock (_gate)
            {
                return [.. _commands];
            }
        }

        public void Dispose()
        {
        }

        public void Connect()
        {
        }

        public void Disconnect()
        {
        }

        public void Reset()
        {
        }

        public long Write(byte[] data, int offset, int count, int timeoutMs)
        {
            lock (_gate)
            {
                if (_expectPayload)
                {
                    _expectPayload = false;
                    _commands.Enqueue($"payload:{count}");
                    _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY"));
                    return count;
                }

                var command = Encoding.UTF8.GetString(data, offset, count);
                _commands.Enqueue(command);
                switch (command)
                {
                    case "getvar:max-download-size":
                        _replies.Enqueue(Encoding.ASCII.GetBytes("OKAY0x1000"));
                        break;
                    case "download:00000004":
                        _replies.Enqueue(Encoding.ASCII.GetBytes("DATA00000004"));
                        _expectPayload = true;
                        break;
                    case "getvar:other":
                        _replies.Enqueue(Encoding.ASCII.GetBytes("OKAYother"));
                        break;
                    default:
                        _replies.Enqueue(Encoding.ASCII.GetBytes("FAILunexpected"));
                        break;
                }
            }

            return count;
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            byte[] reply;
            lock (_gate)
            {
                if (!_replies.TryDequeue(out reply!))
                {
                    return 0;
                }
            }

            var copied = Math.Min(count, reply.Length);
            reply.AsSpan(0, copied).CopyTo(buffer.AsSpan(offset));
            if (reply.AsSpan().SequenceEqual("OKAY"u8))
            {
                _terminalReadStarted.TrySetResult();
                _releaseTerminal.Wait(TimeSpan.FromSeconds(5));
            }

            return copied;
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Read(buffer, offset, count, timeoutMs));

        public Task<long> WriteAsync(byte[] data, int offset, int count, int timeoutMs, CancellationToken cancellationToken = default) =>
            Task.FromResult(Write(data, offset, count, timeoutMs));

        public Stream GetStream() => throw new NotSupportedException();
    }
}