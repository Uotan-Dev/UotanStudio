using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// Comm's ownership table for devices that finished their handshake. Nothing outside this class may hold the lease
/// of a settled device: a caller borrows it, and the release path waits for the outstanding claims before the
/// transport is torn down.
/// <para>Comm 对已完成握手设备的拥有表。本类之外任何代码都不得持有已稳定设备的租约：调用方只能借用，释放路径在
/// 传输拆除前等待未归还的认领。</para>
/// </summary>
internal sealed class SettledDeviceRegistry : IAsyncDisposable
{
    /// <summary>Default bound on how long an unsettled-but-ready device stays held without a claim.
    /// <para>已就绪但无认领的设备默认可被持有的空闲上限。</para></summary>
    internal static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Period between two idle sweeps. <para>两次空闲清扫之间的间隔。</para></summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(30);

    /// <summary>Bound on how long a release waits for its outstanding claims.
    /// <para>释放等待未归还认领的上限。</para></summary>
    private static readonly TimeSpan ReleaseDrainBudget = TimeSpan.FromSeconds(5);

    private readonly Dictionary<DeviceEndpointId, SettledDeviceEntry> _devices = [];
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly TimeSpan _idleTimeout;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _sweeper;
    private bool _disposed;

    internal SettledDeviceRegistry(TimeProvider? clock = null, TimeSpan? idleTimeout = null)
    {
        _clock = clock ?? TimeProvider.System;
        _idleTimeout = idleTimeout ?? DefaultIdleTimeout;
        _sweeper = Task.Run(() => SweepAsync(_lifetime.Token));
    }

    /// <summary>Current settled devices, newest first. <para>当前已稳定的设备，最新在前。</para></summary>
    internal IReadOnlyList<ISettledDevice> Snapshot
    {
        get
        {
            lock (_gate)
            {
                return [.. _devices.Values.OrderByDescending(entry => entry.SettledAt)];
            }
        }
    }

    /// <summary>Count of settled devices. <para>已稳定设备的数量。</para></summary>
    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _devices.Count;
            }
        }
    }

    /// <summary>Takes ownership of a lease that just finished its handshake.
    /// <para>接管一个刚完成握手的租约。</para>
    /// </summary>
    /// <param name="lease">The handshaken lease. <para>已完成握手的租约。</para></param>
    /// <param name="kind">Session kind Comm keeps alive. <para>Comm 保持存活的会话类型。</para></param>
    /// <returns>The settled device. <para>已稳定的设备。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="lease"/> is <see langword="null"/>.
    /// <para><paramref name="lease"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">The registry was disposed.
    /// <para>注册表已被释放。</para></exception>
    internal ISettledDevice Settle(DeviceLease lease, DeviceSessionKind kind)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var entry = new SettledDeviceEntry(lease, kind, _clock);
        SettledDeviceEntry? previous;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _devices.Remove(lease.Endpoint.Id, out previous);
            _devices.Add(lease.Endpoint.Id, entry);
        }

        if (previous is not null)
        {
            _ = previous.ReleaseAsync(DeviceReleaseReason.ModeChanged);
        }

        return entry;
    }

    /// <summary>Reads one settled device. <para>读取一个已稳定设备。</para></summary>
    /// <param name="id">Endpoint identity to match. <para>要匹配的端点身份。</para></param>
    /// <param name="device">The device when found. <para>找到时的设备。</para></param>
    /// <returns><see langword="true"/> when the device is settled. <para>设备处于稳定状态时为 <see langword="true"/>。</para></returns>
    internal bool TryGet(DeviceEndpointId id, out ISettledDevice? device)
    {
        lock (_gate)
        {
            if (_devices.TryGetValue(id, out var entry) && entry.State is DeviceSettledState.Settled)
            {
                device = entry;
                return true;
            }

            device = null;
            return false;
        }
    }

    /// <summary>Releases one settled device and waits for its claims to drain.
    /// <para>释放一个已稳定设备并等待其认领归还。</para>
    /// </summary>
    /// <param name="id">Endpoint identity to release. <para>要释放的端点身份。</para></param>
    /// <param name="reason">Why the release happens. <para>释放原因。</para></param>
    /// <param name="cancellationToken">Cancels the drain wait. <para>取消排空等待。</para></param>
    /// <returns>A task completing after the lease was disposed. <para>租约释放后完成的任务。</para></returns>
    internal ValueTask ReleaseAsync(DeviceEndpointId id, DeviceReleaseReason reason,
        CancellationToken cancellationToken = default)
    {
        SettledDeviceEntry? entry;
        lock (_gate)
        {
            if (!_devices.Remove(id, out entry))
            {
                return ValueTask.CompletedTask;
            }
        }

        return entry.ReleaseAsync(reason, cancellationToken);
    }

    /// <summary>Drops every settled device whose endpoint no longer exists, without waiting for claims that the
    /// controller's removal path is already tearing down. <para>丢弃端点已不存在的已稳定设备，且不等待控制器移除路径
    /// 正在拆除的认领。</para>
    /// </summary>
    /// <param name="predicate">Matches an endpoint that is gone. <para>匹配已消失端点。</para></param>
    /// <param name="reason">Why the release happens. <para>释放原因。</para></param>
    internal void ReleaseWhere(Func<DeviceEndpoint, bool> predicate, DeviceReleaseReason reason)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        List<SettledDeviceEntry> doomed = [];
        List<DeviceEndpointId> doomedIds = [];
        lock (_gate)
        {
            foreach (var (id, entry) in _devices)
            {
                if (predicate(entry.Endpoint))
                {
                    doomed.Add(entry);
                    doomedIds.Add(id);
                }
            }

            foreach (var id in doomedIds)
            {
                _devices.Remove(id);
            }
        }

        foreach (var entry in doomed)
        {
            _ = entry.ReleaseAsync(reason);
        }
    }

    /// <summary>Releases every settled device synchronously, for the controller's own dispose path.
    /// <para>同步释放全部已稳定设备，供控制器自身的释放路径使用。</para>
    /// </summary>
    internal void DisposeAll()
    {
        List<SettledDeviceEntry> entries;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            entries = [.. _devices.Values];
            _devices.Clear();
        }

        _lifetime.Cancel();
        foreach (var entry in entries)
        {
            _ = entry.ReleaseAsync(DeviceReleaseReason.Disposed);
        }

        _lifetime.Dispose();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        List<SettledDeviceEntry> entries;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            entries = [.. _devices.Values];
            _devices.Clear();
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await _sweeper.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        foreach (var entry in entries)
        {
            await entry.ReleaseAsync(DeviceReleaseReason.Disposed).ConfigureAwait(false);
        }

        _lifetime.Dispose();
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(SweepInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                List<DeviceEndpointId> idle = [];
                lock (_gate)
                {
                    foreach (var (id, entry) in _devices)
                    {
                        if (entry.IsIdle(_idleTimeout))
                        {
                            idle.Add(id);
                        }
                    }
                }

                foreach (var id in idle)
                {
                    await ReleaseAsync(id, DeviceReleaseReason.Idle, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}