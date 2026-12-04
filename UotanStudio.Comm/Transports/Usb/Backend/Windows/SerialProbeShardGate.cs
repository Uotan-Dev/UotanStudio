using System.Collections.Concurrent;
using UotanStudio.Comm.Transports.Usb.Core;

namespace UotanStudio.Comm.Transports.Usb.Backend.Windows;

/// <summary>
/// Serializes descriptor probes per device interface instead of per process: two probes of the same interface path still
/// queue in arrival order and never open one handle twice at once, while probes of different interfaces run concurrently.
/// A shard nobody uses is retired after a bounded idle lifetime once the table grows, so the mapping cannot grow without
/// limit across a long session; a probe that races with a retirement simply retries on a fresh shard.
/// <para>按设备接口而不是按进程串行化描述符探测：同一条接口路径的两次探测仍按到达顺序排队，绝不会同时打开同一个
/// 句柄；不同接口的探测则可以并行。表增长后，无人使用的分片会在有界空闲生命周期之后被回收，因此该映射不会在长时间
/// 运行中无界增长；与回收竞争的探测会在新分片上重试。</para>
/// </summary>
internal sealed class SerialProbeShardGate
{
    /// <summary>How long a shard that nobody uses stays in the table before a sweep may retire it.
    /// <para>无人使用的分片在被清扫回收之前在表中保留的时长。</para>
    /// </summary>
    internal static readonly TimeSpan DefaultIdleLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Table size at which a due sweep starts retiring idle shards; below it the table is already small.
    /// <para>到期清扫开始回收空闲分片的表规模阈值；低于该值时表本身已经很小。</para>
    /// </summary>
    private const int SweepThreshold = 16;

    private readonly ConcurrentDictionary<string, Shard> _shards = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<long> _clock;
    private readonly TimeSpan _idleLifetime;
    private readonly Lock _sweepGate = new();
    private long _nextSweep;

    /// <summary>Creates a gate that keeps idle shards for <see cref="DefaultIdleLifetime"/> on the system monotonic clock.
    /// <para>创建在系统单调时钟上按 <see cref="DefaultIdleLifetime"/> 保留空闲分片的闸门。</para>
    /// </summary>
    internal SerialProbeShardGate()
        : this(static () => Environment.TickCount64, DefaultIdleLifetime)
    {
    }

    /// <summary>Creates a gate with an explicit clock and idle lifetime, so occupancy and retirement are decidable.
    /// <para>以显式时钟与空闲生命周期创建闸门，使占用与回收都可判定。</para>
    /// </summary>
    /// <param name="clock">Monotonic millisecond source. <para>单调毫秒时间源。</para></param>
    /// <param name="idleLifetime">How long an unused shard stays before a sweep may retire it.
    /// <para>未使用的分片在被清扫回收之前保留的时长。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="clock"/> is <see langword="null"/>.
    /// <para><paramref name="clock"/> 为 <see langword="null"/>。</para></exception>
    internal SerialProbeShardGate(Func<long> clock, TimeSpan idleLifetime)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        _idleLifetime = idleLifetime;
        _nextSweep = clock() + (long)idleLifetime.TotalMilliseconds;
    }

    /// <summary>Number of live shards, for diagnostics and bounded-growth tests.
    /// <para>在线分片数量，用于诊断与有界增长测试。</para>
    /// </summary>
    internal int ShardCount => _shards.Count;

    /// <summary>Entrants currently queued or holding the gate of one interface path.
    /// <para>某接口路径当前排队或持有闸门的进入者数量。</para>
    /// </summary>
    /// <param name="path">Device interface path. <para>设备接口路径。</para></param>
    /// <returns>Zero when no shard exists for the path. <para>该路径没有分片时为零。</para></returns>
    internal int PendingCount(string path) => _shards.TryGetValue(path, out var shard) ? shard.Pending : 0;

    /// <summary>Blocks until every earlier probe of the same interface path has finished and returns the scope that
    /// releases it. Probes of other paths are unaffected and run at the same time.
    /// <para>阻塞到同一条接口路径上更早的探测全部完成后，返回释放它的作用域。其它路径的探测不受影响，可同时运行。</para>
    /// </summary>
    /// <param name="path">Device interface path that identifies the handle being opened.
    /// <para>标识所打开句柄的设备接口路径。</para></param>
    /// <returns>The scope to dispose when the serialized probe is finished.
    /// <para>串行探测完成时要释放的作用域。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/> or blank.
    /// <para><paramref name="path"/> 为 <see langword="null"/> 或空白。</para></exception>
    internal Scope Enter(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Shard shard;
        while (true)
        {
            shard = _shards.GetOrAdd(path, static _ => new Shard());
            if (shard.TryEnter(_clock()))
            {
                break;
            }

            _ = _shards.TryRemove(new KeyValuePair<string, Shard>(path, shard));
        }

        SweepIfDue(_clock());
        var entered = shard.Gate.Enter();
        return new Scope(entered, () => Exit(path, shard));
    }

    private void Exit(string path, Shard shard)
    {
        shard.Exit(_clock());
        if (shard.Retired)
        {
            _ = _shards.TryRemove(new KeyValuePair<string, Shard>(path, shard));
        }
    }

    private void SweepIfDue(long now)
    {
        if (now < Interlocked.Read(ref _nextSweep))
        {
            return;
        }

        lock (_sweepGate)
        {
            now = _clock();
            if (now < _nextSweep)
            {
                return;
            }

            _nextSweep = now + (long)_idleLifetime.TotalMilliseconds;
            if (_shards.Count < SweepThreshold)
            {
                return;
            }

            foreach (var pair in _shards)
            {
                if (pair.Value.TryRetire(now, (long)_idleLifetime.TotalMilliseconds))
                {
                    _ = _shards.TryRemove(pair);
                }
            }
        }
    }

    /// <summary>
    /// One interface's queue: a strict FIFO gate plus the bookkeeping a sweep needs to prove the shard is unused before
    /// it is retired. Retirement only marks the shard, so an entrant that already entered finishes on it; the table drops
    /// the marked shard on its next sweep or when that last entrant leaves.
    /// <para>一条接口的队列：严格 FIFO 闸门，加上清扫在回收分片之前判定其未被使用所需的记账。回收只是给分片打标记，
    /// 已经进入的进入者仍在其上完成；表会在下一次清扫或最后一个进入者离开时丢弃被标记的分片。</para>
    /// </summary>
    private sealed class Shard
    {
        private readonly Lock _gate = new();
        private long _lastUsed;
        private int _inFlight;
        private bool _retired;

        internal FifoGate Gate { get; } = new();

        internal int Pending
        {
            get
            {
                lock (_gate)
                {
                    return _inFlight;
                }
            }
        }

        internal bool Retired
        {
            get
            {
                lock (_gate)
                {
                    return _retired;
                }
            }
        }

        internal bool TryEnter(long now)
        {
            lock (_gate)
            {
                if (_retired)
                {
                    return false;
                }

                _inFlight++;
                _lastUsed = now;
                return true;
            }
        }

        internal bool TryRetire(long now, long idleLifetimeMs)
        {
            lock (_gate)
            {
                if (_retired || _inFlight != 0 || now - _lastUsed < idleLifetimeMs)
                {
                    return false;
                }

                _retired = true;
                return true;
            }
        }

        internal void Exit(long now)
        {
            lock (_gate)
            {
                if (_inFlight > 0)
                {
                    _inFlight--;
                }

                if (!_retired)
                {
                    _lastUsed = now;
                }
            }
        }
    }

    /// <summary>
    /// The shard held by one entrant; disposing it hands that interface's gate to the next queued probe and is safe to
    /// call repeatedly.
    /// <para>由一个进入者持有的分片；释放它即把该接口的闸门交给下一个排队探测，重复释放是安全的。</para>
    /// </summary>
    internal sealed class Scope : IDisposable
    {
        private readonly FifoGate.Scope _lease;
        private readonly Action _release;
        private int _disposed;

        internal Scope(FifoGate.Scope lease, Action release)
        {
            _lease = lease;
            _release = release;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _lease.Dispose();
            _release();
        }
    }
}