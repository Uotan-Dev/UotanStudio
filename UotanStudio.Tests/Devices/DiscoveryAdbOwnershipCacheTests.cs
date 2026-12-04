using System.Net;
using System.Net.Sockets;
using System.Text;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Routing;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Covers the shared adb target listing: an ownership answer and the discovery pass it already paid for share one
/// <c>host:devices-l</c> exchange, the holding expires, and a failed listing drops it instead of answering from a stale one.
/// <para>覆盖共享的 adb 目标列表：归属判定与已付过代价的发现遍历共用一次 <c>host:devices-l</c> 往返，条目会过期，
/// 列表读取失败会丢弃条目而不是用旧列表作答。</para>
/// </summary>
[Collection("Debug bridge route")]
public sealed class DiscoveryAdbOwnershipCacheTests : IDisposable
{
    public DiscoveryAdbOwnershipCacheTests()
    {
        DebugBridgeRoute.ResetForTests();
        AdbTargetSnapshotCache.Clear();
    }

    public void Dispose()
    {
        AdbTargetSnapshotCache.Clear();
        DebugBridgeRoute.ResetForTests();
    }

    [Fact]
    public async Task AdbServerOwns_SecondDecisionWithinTheWindow_ReusesTheFirstListing()
    {
        DebugBridgeRoute.ConfigureMode(DebugBridgeRouteMode.Auto);
        DebugBridgeRoute.SetAvailabilityForTests(true, false);
        using var server = new LoopbackAdbServer(
            "SERIAL device product:example model:example device:example transport_id:1");
        AdbTargetSnapshotCache.Clear();

        var first = DebugBridgeSessionOpener.AdbServerOwns("SERIAL", "127.0.0.1", server.Port);
        var second = DebugBridgeSessionOpener.AdbServerOwns("SERIAL", "127.0.0.1", server.Port);

        Assert.True(first);
        Assert.True(second);
        Assert.Equal(1, server.ListingRequests);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AdbServerOwns_UnknownSerial_ReportsNoOwnershipFromTheSharedListing()
    {
        DebugBridgeRoute.ConfigureMode(DebugBridgeRouteMode.Auto);
        DebugBridgeRoute.SetAvailabilityForTests(true, false);
        using var server = new LoopbackAdbServer(
            "SERIAL device product:example model:example device:example transport_id:1");
        AdbTargetSnapshotCache.Clear();

        var owned = DebugBridgeSessionOpener.AdbServerOwns("OTHER", "127.0.0.1", server.Port);
        var anyTarget = DebugBridgeSessionOpener.AdbServerOwns(null, "127.0.0.1", server.Port);

        Assert.False(owned);
        Assert.True(anyTarget);
        Assert.Equal(1, server.ListingRequests);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AdbTargetSnapshotCache_InvalidateDropsTheHolding_SoTheNextDecisionReadsAgain()
    {
        DebugBridgeRoute.ConfigureMode(DebugBridgeRouteMode.Auto);
        DebugBridgeRoute.SetAvailabilityForTests(true, false);
        using var server = new LoopbackAdbServer(
            "SERIAL device product:example model:example device:example transport_id:1");
        AdbTargetSnapshotCache.Clear();
        Assert.True(DebugBridgeSessionOpener.AdbServerOwns("SERIAL", "127.0.0.1", server.Port));

        AdbTargetSnapshotCache.Invalidate("127.0.0.1", server.Port);
        Assert.True(DebugBridgeSessionOpener.AdbServerOwns("SERIAL", "127.0.0.1", server.Port));

        Assert.Equal(2, server.ListingRequests);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task AdbTargetSnapshotCache_ExpiredHolding_IsNotAnsweredFrom()
    {
        AdbTargetSnapshotCache.Publish("127.0.0.1", 5037, [new AdbTargetInfo("SERIAL", "device", "USB")]);
        Assert.True(AdbTargetSnapshotCache.TryGet("127.0.0.1", 5037, out var fresh));
        Assert.True(AdbTargetSnapshotCache.Owns(fresh, "SERIAL"));

        await Task.Delay(AdbTargetSnapshotCache.TtlMilliseconds + 200, TestContext.Current.CancellationToken);

        Assert.False(AdbTargetSnapshotCache.TryGet("127.0.0.1", 5037, out _));
    }

    [Fact]
    public void AdbTargetSnapshotCache_FailedLoad_ForgetsThePreviousHolding()
    {
        const int untouchedPort = 5040;
        AdbTargetSnapshotCache.Publish("127.0.0.1", untouchedPort, [new AdbTargetInfo("SERIAL", "device", "USB")]);
        using var silent = new AcceptAndCloseAdbServer();
        AdbTargetSnapshotCache.Publish("127.0.0.1", silent.Port, [new AdbTargetInfo("OLD", "device", "USB")]);

        Assert.ThrowsAny<Exception>(() => AdbTargetSnapshotCache.Load("127.0.0.1", silent.Port));

        Assert.False(AdbTargetSnapshotCache.TryGet("127.0.0.1", silent.Port, out _));
        Assert.True(AdbTargetSnapshotCache.TryGet("127.0.0.1", untouchedPort, out _));
    }

    [Fact]
    public void AdbTargetSnapshotCache_OwningRule_TreatsBlankSerialAsAnyTarget()
    {
        AdbTargetInfo[] none = [];
        AdbTargetInfo[] one = [new AdbTargetInfo("SERIAL", "device", "USB")];

        Assert.False(AdbTargetSnapshotCache.Owns(none, null));
        Assert.False(AdbTargetSnapshotCache.Owns(none, "SERIAL"));
        Assert.True(AdbTargetSnapshotCache.Owns(one, null));
        Assert.True(AdbTargetSnapshotCache.Owns(one, "SERIAL"));
        Assert.False(AdbTargetSnapshotCache.Owns(one, "OTHER"));
    }

    /// <summary>
    /// A listener that accepts a connection and closes it without answering, so a listing fails immediately instead of
    /// waiting for a connect timeout the ownership window would outlive.
    /// <para>接受连接后不应答即关闭的监听器，使列表读取立刻失败，而不是等待一个比归属窗口更长的连接超时。</para>
    /// </summary>
    private sealed class AcceptAndCloseAdbServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Task _accept;

        internal AcceptAndCloseAdbServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _accept = AcceptAsync();
        }

        internal int Port { get; }

        public void Dispose()
        {
            _lifetime.Cancel();
            _listener.Stop();
            try
            {
                _accept.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }

            _lifetime.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!_lifetime.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener.AcceptTcpClientAsync(_lifetime.Token).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// An adb server that answers <c>host:version</c> and <c>host:devices-l</c> on every connection and counts the
    /// listings it served, so a test can prove a second ownership decision did not exchange a second listing. A bare
    /// liveness probe connects and closes without sending a request; that connection is dropped rather than counted.
    /// <para>对每条连接都应答 <c>host:version</c> 与 <c>host:devices-l</c> 并统计所服务列表次数的 adb server，
    /// 使测试能证明第二次归属判定没有交换第二份列表。纯存活探测只连接并关闭、不发送请求；这类连接被丢弃而不计数。</para>
    /// </summary>
    private sealed class LoopbackAdbServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Task _accept;
        private readonly string _listing;
        private int _listingRequests;

        internal LoopbackAdbServer(string listing)
        {
            _listing = listing;
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _accept = AcceptAsync();
        }

        internal int Port { get; }

        internal int ListingRequests => Volatile.Read(ref _listingRequests);

        public void Dispose()
        {
            _lifetime.Cancel();
            _listener.Stop();
            try
            {
                _accept.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
            }

            _lifetime.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!_lifetime.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_lifetime.Token).ConfigureAwait(false);
                }
                catch (Exception) when (_lifetime.IsCancellationRequested)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                _ = ServeAsync(client);
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var request = await ReadRequestAsync(stream, _lifetime.Token).ConfigureAwait(false);
                    if (request is null)
                    {
                        return;
                    }

                    switch (request)
                    {
                        case "host:version":
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(Okay("0029")), _lifetime.Token)
                                .ConfigureAwait(false);
                            break;
                        case "host:devices-l":
                            Interlocked.Increment(ref _listingRequests);
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(Okay(_listing)), _lifetime.Token)
                                .ConfigureAwait(false);
                            break;
                        default:
                            await stream.WriteAsync(Encoding.ASCII.GetBytes(Fail("unknown host service")),
                                _lifetime.Token).ConfigureAwait(false);
                            break;
                    }
                }
                catch (Exception)
                {
                }
            }
        }

        private static async Task<string?> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
        {
            var header = new byte[4];
            await stream.ReadExactlyAsync(header, cancellationToken).ConfigureAwait(false);
            if (!int.TryParse(Encoding.ASCII.GetString(header), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var length) || length is <= 0 or > 65535)
            {
                return null;
            }

            var body = new byte[length];
            await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
            return Encoding.ASCII.GetString(body);
        }

        private static string Okay(string payload) =>
            "OKAY" + Encoding.UTF8.GetByteCount(payload).ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + payload;

        private static string Fail(string message) =>
            "FAIL" + Encoding.UTF8.GetByteCount(message).ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + message;
    }
}