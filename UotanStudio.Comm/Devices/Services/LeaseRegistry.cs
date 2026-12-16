using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Owns the controller's endpoint reservation table, active lease table and placeholder-teardown table.
/// Every member expects the caller to hold the controller gate; the registry itself takes no lock so the
/// reservation, registration and release steps stay atomic with controller state.
/// <para>持有控制器的端点占用表、活动租约表与“释放中”占位清理表。所有成员都要求调用方持有控制器锁；
/// 注册表自身不加锁，使占用、登记与释放步骤与控制器状态保持原子一致。</para>
/// </summary>
internal sealed class LeaseRegistry
{
    private readonly HashSet<DeviceEndpointId> _leased = [];
    private readonly Dictionary<DeviceEndpointId, Task> _placeholderTeardowns = [];
    private readonly Dictionary<DeviceEndpointId, DeviceLease> _openLeases = [];

    /// <summary>Outcome of trying to reserve an endpoint for a new open.
    /// <para>为新的开启操作占用端点的结果。</para></summary>
    internal enum ReservationOutcome
    {
        /// <summary>The reservation was acquired. <para>占用已取得。</para></summary>
        Acquired,

        /// <summary>A detached lease is still tearing down; the caller may wait for it.
        /// <para>已摘除的租约仍在清理；调用方可等待它完成。</para></summary>
        PendingTeardown,

        /// <summary>The endpoint is held by a live lease. <para>端点仍被活动租约持有。</para></summary>
        Busy
    }

    /// <summary>The raw reservation set, for controller parts that reserve directly under the gate.
    /// <para>原始占用集合，供控制器各分部在持有锁时直接占用。</para></summary>
    internal HashSet<DeviceEndpointId> Leased => _leased;

    /// <summary>The raw active-lease table, for controller parts that inspect or detach leases.
    /// <para>原始活动租约表，供控制器各分部检查或摘除租约。</para></summary>
    internal Dictionary<DeviceEndpointId, DeviceLease> OpenLeases => _openLeases;

    /// <summary>
    /// Creates a lease and registers it as the active holder of <paramref name="id"/>. The caller must have
    /// reserved the endpoint first; shared by every open path so the release handshake stays identical.
    /// <para>创建租约并把它登记为 <paramref name="id"/> 的当前持有者。调用方必须先占用端点；
    /// 所有打开路径共用本方法，使释放握手完全一致。</para>
    /// </summary>
    /// <param name="endpoint">The leased endpoint. <para>被租用的端点。</para></param>
    /// <param name="transport">The transport owned by the lease. <para>由租约持有的传输。</para></param>
    /// <param name="session">The optional boxed protocol session. <para>可选的装箱协议会话。</para></param>
    /// <param name="id">The identity the reservation is registered under. <para>占用所登记的端点身份。</para></param>
    /// <param name="generation">The generation stamped on this open, when identity evidence existed.
    /// <para>本次开启盖印的代际；缺乏身份证据时为 <see langword="null"/>。</para></param>
    /// <param name="release">Callback invoked by the lease once, returning the reservation to the controller.
    /// <para>租约仅调用一次的回调，用于把占用归还给控制器。</para></param>
    /// <returns>The registered lease. <para>已登记的租约。</para></returns>
    internal DeviceLease Register(DeviceEndpoint endpoint, IAsyncDisposable transport, object? session,
        DeviceEndpointId id, TransportGeneration? generation, Action<DeviceLease?> release)
    {
        DeviceLease? lease = null;
        lease = new DeviceLease(endpoint, transport, session, () => release(lease), generation);
        _openLeases[id] = lease;
        return lease;
    }

    /// <summary>
    /// Tries to reserve <paramref name="id"/>; a completed but unclaimed placeholder teardown is reclaimed
    /// before the reservation is retried. The caller holds the controller gate.
    /// <para>尝试占用 <paramref name="id"/>；已完成但未被回收的占位清理会先被回收，再重试占用。
    /// 调用方持有控制器锁。</para>
    /// </summary>
    /// <param name="id">Endpoint identity to reserve. <para>待占用的端点身份。</para></param>
    /// <param name="teardown">The pending teardown when the result is
    /// <see cref="ReservationOutcome.PendingTeardown"/>. <para>结果为
    /// <see cref="ReservationOutcome.PendingTeardown"/> 时给出正在进行的清理。</para></param>
    /// <returns>The reservation outcome. <para>占用结果。</para></returns>
    internal ReservationOutcome TryReserve(DeviceEndpointId id, out Task? teardown)
    {
        if (_leased.Add(id))
        {
            teardown = null;
            return ReservationOutcome.Acquired;
        }

        if (_placeholderTeardowns.TryGetValue(id, out var pending))
        {
            if (!pending.IsCompleted)
            {
                teardown = pending;
                return ReservationOutcome.PendingTeardown;
            }

            _placeholderTeardowns.Remove(id);
            _leased.Remove(id);
            if (_leased.Add(id))
            {
                teardown = null;
                return ReservationOutcome.Acquired;
            }
        }

        teardown = null;
        return ReservationOutcome.Busy;
    }

    /// <summary>
    /// Returns one reservation. The occupied entry is cleared only when no newer lease took over the
    /// endpoint: a forced detach removes the active lease first and leaves the reservation as a placeholder
    /// until that lease's release callback comes back here. Repeated calls are no-ops.
    /// <para>归还一次占用。只有当没有更新租约接管该端点时才清除占用条目：强制摘除会先移除活动租约，
    /// 并把占用保留为占位，直到该租约的释放回调回到这里。重复调用为空操作。</para>
    /// </summary>
    /// <param name="id">Endpoint identity being returned. <para>待归还的端点身份。</para></param>
    /// <param name="lease">The returning lease, or <see langword="null"/> for a pre-registration failure.
    /// <para>归还中的租约；登记前的失败路径为 <see langword="null"/>。</para></param>
    /// <returns><c>Returned</c> when the reservation was actually cleared, and <c>Detached</c> when an
    /// active lease was removed while its placeholder waits for teardown.
    /// <para><c>Returned</c> 表示占用确实被清除；<c>Detached</c> 表示活动租约已被移除、
    /// 其占位仍在等待清理。</para></returns>
    internal (bool Returned, bool Detached) Release(DeviceEndpointId id, DeviceLease? lease)
    {
        var returned = false;
        var detached = false;
        var current = _openLeases.GetValueOrDefault(id);
        if (current is null || ReferenceEquals(current, lease))
        {
            returned = _leased.Remove(id);
            _placeholderTeardowns.Remove(id);
        }

        if (lease is null || ReferenceEquals(current, lease))
        {
            detached = _openLeases.Remove(id);
        }

        return (returned, detached);
    }

    /// <summary>
    /// Detaches an active lease and records a background teardown as the endpoint's releasing placeholder,
    /// so a concurrent open cannot preempt the endpoint while the old transport is still held.
    /// <para>摘除活动租约，并把后台清理登记为该端点的“释放中”占位，使并发开启无法在旧传输仍被持有时
    /// 抢占该端点。</para>
    /// </summary>
    /// <param name="id">Endpoint identity whose lease is detached. <para>被摘除租约的端点身份。</para></param>
    /// <param name="lease">The detached lease. <para>被摘除的租约。</para></param>
    internal void Detach(DeviceEndpointId id, DeviceLease lease)
    {
        _openLeases.Remove(id);
        _placeholderTeardowns[id] = Task.Run(async () =>
        {
            try
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UsbTrace.Log($"Detached lease teardown failed: {ex.GetType().Name}: {ex.Message}");
            }
        });
    }

    /// <summary>
    /// Takes every active lease and clears the table, used when the controller itself is disposed.
    /// <para>取走全部活动租约并清空表，供控制器自身释放时使用。</para>
    /// </summary>
    /// <returns>The leases that were active. <para>调用时处于活动状态的租约。</para></returns>
    internal List<DeviceLease> TakeAllOpenLeases()
    {
        var leases = new List<DeviceLease>(_openLeases.Values);
        _openLeases.Clear();
        return leases;
    }
}