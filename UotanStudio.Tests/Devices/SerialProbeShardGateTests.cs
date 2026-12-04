using System.Collections.Concurrent;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using Xunit;

namespace UotanStudio.Tests.Devices;

/// <summary>
/// Pins the descriptor-probe gate: one interface path stays strictly serialized, while probes of different interfaces
/// overlap instead of queueing behind each other, and idle shards are retired so the table never grows without limit.
/// <para>钉住描述符探测闸门：同一条接口路径保持严格串行，而不同接口的探测互相重叠而不是相互排队，空闲分片会被回收，
/// 因此表不会无界增长。</para>
/// </summary>
public sealed class SerialProbeShardGateTests
{
    [Fact(Timeout = 20000)]
    public void Enter_DifferentInterfacePaths_RunConcurrently()
    {
        _ = TestContext.Current.CancellationToken;
        var gate = new SerialProbeShardGate();
        using var barrier = new Barrier(2);
        var overlapped = 0;
        var threads = new List<Thread>();

        for (var index = 0; index < 2; index++)
        {
            var path = "backoff:" + index;
            var thread = new Thread(() =>
            {
                using (gate.Enter(path))
                {
                    if (barrier.SignalAndWait(TimeSpan.FromSeconds(5)))
                    {
                        Interlocked.Increment(ref overlapped);
                    }
                }
            });
            thread.Start();
            threads.Add(thread);
        }

        Assert.All(threads, thread => Assert.True(thread.Join(TimeSpan.FromSeconds(5))));
        Assert.Equal(2, Volatile.Read(ref overlapped));
    }

    [Fact(Timeout = 20000)]
    public void Enter_SameInterfacePath_SecondEntrantStaysQueuedUntilRelease()
    {
        _ = TestContext.Current.CancellationToken;
        var gate = new SerialProbeShardGate();
        const string path = "usb#vid_2207&pid_350a#6&1a2b&0&2#{guid}";
        var completed = false;
        using var held = gate.Enter(path);
        var second = new Thread(() =>
        {
            using (gate.Enter(path))
            {
                completed = true;
            }
        });

        second.Start();
        Assert.True(SpinWait.SpinUntil(() => gate.PendingCount(path) >= 2, TimeSpan.FromSeconds(5)));
        Assert.False(completed);

        held.Dispose();
        Assert.True(second.Join(TimeSpan.FromSeconds(5)));
        Assert.True(completed);
    }

    [Fact(Timeout = 20000)]
    public void Enter_SamePathWhileAnotherPathIsHeld_DoesNotQueueBehindIt()
    {
        _ = TestContext.Current.CancellationToken;
        var gate = new SerialProbeShardGate();
        using var held = gate.Enter("held-interface");
        var entered = false;
        var other = new Thread(() =>
        {
            using (gate.Enter("free-interface"))
            {
                entered = true;
            }
        });

        other.Start();

        Assert.True(other.Join(TimeSpan.FromSeconds(5)));
        Assert.True(entered);
        Assert.Equal(1, gate.PendingCount("held-interface"));
    }

    [Fact]
    public void Enter_BlankPath_Throws()
    {
        var gate = new SerialProbeShardGate();

        Assert.Throws<ArgumentException>(() => gate.Enter(" "));
    }

    [Fact]
    public void Enter_ScopeDisposedTwice_ReleasesOnlyOnce()
    {
        var gate = new SerialProbeShardGate();
        var scope = gate.Enter("twice-interface");

        scope.Dispose();
        scope.Dispose();

        Assert.Equal(0, gate.PendingCount("twice-interface"));
    }

    [Fact(Timeout = 20000)]
    public async Task Enter_IdleShardsBeyondThreshold_AreRetiredAndStayBounded()
    {
        _ = TestContext.Current.CancellationToken;
        var now = 1_000L;
        var gate = new SerialProbeShardGate(() => Volatile.Read(ref now), TimeSpan.FromMinutes(1));
        for (var index = 0; index < 40; index++)
        {
            using (gate.Enter("shard-" + index))
            {
            }
        }

        Assert.Equal(40, gate.ShardCount);

        Interlocked.Add(ref now, (long)TimeSpan.FromMinutes(2).TotalMilliseconds);
        using (gate.Enter("fresh-shard"))
        {
        }

        await Task.Yield();
        Assert.True(
            SpinWait.SpinUntil(() => gate.ShardCount <= 2, TimeSpan.FromSeconds(5)),
            "Idle shards must be retired once their lifetime expires; live shards were " + gate.ShardCount + ".");
    }

    [Fact]
    public void Enter_InterleavedPaths_KeepOneShardPerPath()
    {
        var gate = new SerialProbeShardGate();
        var paths = new ConcurrentBag<string>();

        Parallel.For(0, 32, index =>
        {
            var path = "path-" + (index % 4);
            paths.Add(path);
            using (gate.Enter(path))
            {
            }
        });

        Assert.Equal(4, gate.ShardCount);
        Assert.Equal(4, paths.Distinct(StringComparer.Ordinal).Count());
    }
}