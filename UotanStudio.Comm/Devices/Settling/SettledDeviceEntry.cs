using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// One Comm-owned device: the lease plus the bookkeeping that lets callers borrow it without ever owning it.
/// <para>单个 Comm 持有的设备：租约，加上使调用方能够借用而绝不拥有的记账状态。</para>
/// </summary>
internal sealed class SettledDeviceEntry : ISettledDevice
{
    private static readonly TimeSpan ReleaseDrainBudget = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private readonly DeviceLease _lease;
    private readonly TimeProvider _clock;
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _lastUsedTimestamp;
    private DeviceSettledState _state;
    private int _borrows;

    internal SettledDeviceEntry(DeviceLease lease, DeviceSessionKind kind, TimeProvider clock)
    {
        _lease = lease;
        _clock = clock;
        Kind = kind;
        _state = DeviceSettledState.Settled;
        SettledAt = clock.GetUtcNow();
        _lastUsedTimestamp = clock.GetTimestamp();
    }

    /// <inheritdoc/>
    public DeviceEndpointId Id => _lease.Endpoint.Id;

    /// <inheritdoc/>
    public DeviceEndpoint Endpoint => _lease.Endpoint;

    /// <inheritdoc/>
    public DeviceSessionKind Kind { get; }

    /// <inheritdoc/>
    public DeviceSettledState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <inheritdoc/>
    public DateTimeOffset SettledAt { get; }

    /// <inheritdoc/>
    public int ActiveBorrows
    {
        get
        {
            lock (_gate)
            {
                return _borrows;
            }
        }
    }

    /// <inheritdoc/>
    public IDeviceBorrow Borrow(TimeSpan? wait = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var draining = false;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state is DeviceSettledState.Released, this);
            draining = _state is DeviceSettledState.Releasing;
        }

        if (draining)
        {
            var finished = wait is { } bound
                ? _released.Task.Wait(bound)
                : _released.Task.Wait(Timeout.InfiniteTimeSpan);
            if (!finished)
            {
                throw new TimeoutException(
                    $"The settled device '{Id.Address}' did not finish releasing inside {wait}.");
            }

            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_state is DeviceSettledState.Released, this);
            }
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state is DeviceSettledState.Released, this);
            if (_state is DeviceSettledState.Releasing)
            {
                throw new ObjectDisposedException(nameof(ISettledDevice),
                    $"The settled device '{Id.Address}' is releasing.");
            }

            _borrows++;
            _lastUsedTimestamp = _clock.GetTimestamp();
        }

        return new DeviceBorrow(this, _lease);
    }

    /// <summary>Returns one claim; called exactly once by the borrow handle.
    /// <para>归还一次认领；由借用句柄恰好调用一次。</para>
    /// </summary>
    internal void Return()
    {
        lock (_gate)
        {
            if (_borrows > 0)
            {
                _borrows--;
            }

            _lastUsedTimestamp = _clock.GetTimestamp();
        }
    }

    /// <summary>Reports whether the device has sat without a claim past the idle bound.
    /// <para>报告设备是否已超过空闲上限而无人认领。</para>
    /// </summary>
    /// <param name="idleTimeout">The bound to compare against. <para>用于比较的上限。</para></param>
    /// <returns><see langword="true"/> when the device may be released as idle.
    /// <para>设备可作为空闲释放时为 <see langword="true"/>。</para></returns>
    internal bool IsIdle(TimeSpan idleTimeout)
    {
        lock (_gate)
        {
            if (_state is not DeviceSettledState.Settled || _borrows > 0)
            {
                return false;
            }

            return _clock.GetElapsedTime(_lastUsedTimestamp) >= idleTimeout;
        }
    }

    /// <summary>Stops accepting claims, waits for the outstanding ones, then disposes the lease once.
    /// <para>停止接受认领，等待未归还的认领，然后恰好释放租约一次。</para>
    /// </summary>
    /// <param name="reason">Why the release happens. <para>释放原因。</para></param>
    /// <param name="cancellationToken">Cancels the drain wait. <para>取消排空等待。</para></param>
    /// <returns>A task completing after the lease was disposed. <para>租约释放后完成的任务。</para></returns>
    internal async ValueTask ReleaseAsync(DeviceReleaseReason reason, CancellationToken cancellationToken = default)
    {
        _ = reason;
        lock (_gate)
        {
            if (_state is not DeviceSettledState.Settled)
            {
                return;
            }

            _state = DeviceSettledState.Releasing;
        }

        using var budget = new CancellationTokenSource(ReleaseDrainBudget, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(budget.Token, cancellationToken);
        try
        {
            while (true)
            {
                lock (_gate)
                {
                    if (_borrows == 0)
                    {
                        break;
                    }
                }

                await Task.Delay(20, linked.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            await _lease.DisposeOwnedAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _state = DeviceSettledState.Released;
            }

            _released.TrySetResult();
        }
    }

    private sealed class DeviceBorrow(SettledDeviceEntry owner, DeviceLease lease) : IDeviceBorrow
    {
        private int _disposed;

        public DeviceLease Lease => lease;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                owner.Return();
            }
        }
    }
}