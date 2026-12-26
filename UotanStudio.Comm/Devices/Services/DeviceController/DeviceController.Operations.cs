using System.Collections.Concurrent;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Settling;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// The operation port: Comm owns every device it brought up, and a caller receives a scoped loan for the duration of
/// one unit of work instead of a lease it could keep.
/// <para>操作端口：Comm 拥有它拉起的每一台设备，调用方拿到的是某一次工作期间的作用域借用，而不是可以长期持有的租约。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Outstanding loans keyed by the lease they borrow, one entry per loan rather than one per lease: a settled device
    /// hands out the same <see cref="DeviceLease"/> instance to every borrower, so a lease-keyed single value would let a
    /// later borrow overwrite an earlier one and leave that claim unreturned.
    /// <para>按所借租约登记的未归还借用；每条借用各占一条记录，而不是每份租约一条：已稳定设备把同一个
    /// <see cref="DeviceLease"/> 实例交给每个借用方，因此“每租约一个值”会让后一次借用覆盖前一次，留下永不归还的认领。</para>
    /// </summary>
    private readonly ConcurrentDictionary<DeviceLease, LoanLedger> _activeLoans = new();

    private IDeviceOperationPort? _operations;

    /// <summary>Submits multi-step work to Comm under a scoped loan of a Comm-owned device.
    /// <para>在 Comm 持有设备的作用域借用下，把多步工作提交给 Comm。</para></summary>
    /// <value>The controller's operation port. <para>控制器的操作端口。</para></value>
    public IDeviceOperationPort Operations => _operations ??= new DeviceOperationPort(this);

    /// <summary>Settles a device opened by stable key, so the caller no longer owns its lifetime.
    /// <para>稳定持有按稳定键打开的设备，使调用方不再拥有其生命周期。</para>
    /// </summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="kind">Session kind to keep alive. <para>要保持存活的会话类型。</para></param>
    /// <param name="cancellationToken">Cancels the open. <para>取消打开。</para></param>
    /// <returns>The settled device. <para>已稳定的设备。</para></returns>
    /// <exception cref="IOException">The key no longer opens. <para>该键已无法打开。</para></exception>
    public async Task<ISettledDevice> SettleByKeyAsync(string deviceKey, DeviceSessionKind kind,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        var lease = await OpenLeaseByKeyAsync(deviceKey, kind, null, cancellationToken).ConfigureAwait(false)
            ?? throw new IOException("The device '" + deviceKey + "' is no longer present.");
        return Settled.Settle(lease, kind);
    }

    /// <summary>
    /// Settles a device by key unless Comm already holds it, so a caller can ask for custody idempotently before
    /// submitting a command. <para>按稳定键稳定持有设备，除非 Comm 已持有它——使调用方能在提交指令前幂等地请求保管。</para>
    /// </summary>
    /// <param name="deviceKey">Stable device key. <para>稳定设备键。</para></param>
    /// <param name="kind">Session kind to keep alive when the device still has to be opened.
    /// <para>设备仍需打开时要保持存活的会话类型。</para></param>
    /// <param name="cancellationToken">Cancels the open when one is required.
    /// <para>需要打开时取消该打开。</para></param>
    /// <returns>The settled device. <para>已稳定的设备。</para></returns>
    /// <exception cref="IOException">The key does not open and no settled device matches it.
    /// <para>该键无法打开，且没有已稳定设备与之匹配。</para></exception>
    public async Task<ISettledDevice> EnsureSettledAsync(string deviceKey, DeviceSessionKind kind,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        foreach (var candidate in SettledDevices)
        {
            if (string.Equals(candidate.Endpoint.Address, deviceKey, StringComparison.Ordinal) ||
                string.Equals(candidate.Endpoint.UsbInfo?.DeviceKey, deviceKey, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return await SettleByKeyAsync(deviceKey, kind, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Settles a lease the controller already holds, such as an adopted server session.
    /// <para>稳定持有控制器已持有的租约，例如接管的 server 会话。</para>
    /// </summary>
    /// <param name="lease">The handshaken lease. <para>已完成握手的租约。</para></param>
    /// <param name="kind">Session kind to keep alive. <para>要保持存活的会话类型。</para></param>
    /// <returns>The settled device. <para>已稳定的设备。</para></returns>
    public ISettledDevice SettleLease(DeviceLease lease, DeviceSessionKind kind)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Settled.Settle(lease, kind);
    }

    /// <summary>Returns one loan. The host's lease primitives call this instead of disposing the transport, because the
    /// device belongs to Comm. A lease the registry does not own keeps its own disposal semantics.
    /// <para>归还一次借用。宿主的租约原语调用它而不是拆除传输，因为设备属于 Comm。注册表不拥有的租约保持其自身的释放语义。</para>
    /// </summary>
    /// <param name="lease">The lease handed out by an earlier loan. <para>上次借用交出的租约。</para></param>
    public void ReturnLoan(DeviceLease lease)
    {
        if (lease is null)
        {
            return;
        }

        if (!_activeLoans.TryGetValue(lease, out var ledger) || ledger.Take() is not { } loan)
        {
            lease.Dispose();
            return;
        }

        loan.Dispose();
        if (ledger.IsEmpty)
        {
            _activeLoans.TryRemove(new KeyValuePair<DeviceLease, LoanLedger>(lease, ledger));
        }
    }

    /// <summary>Borrows an already settled device for the same endpoint identity.
    /// <para>为同一端点身份借用已稳定的设备。</para>
    /// </summary>
    /// <param name="id">Endpoint identity to borrow. <para>要借用的端点身份。</para></param>
    /// <param name="wait">How long to wait for a draining release. <para>等待排空中释放的时长。</para></param>
    /// <param name="loan">The loan when the device is settled. <para>设备已稳定时的借用句柄。</para></param>
    /// <returns><see langword="true"/> when a settled device answered. <para>已稳定设备应答时为 <see langword="true"/>。</para></returns>
    public bool TryBorrowSettled(DeviceEndpointId id, TimeSpan wait, out IDeviceLoan? loan)
    {
        loan = null;
        if (_settled is null || !_settled.TryGet(id, out var settled) || settled is null)
        {
            return false;
        }

        loan = Track(settled.Borrow(wait));
        return true;
    }

    /// <summary>Takes ownership of a lease the controller just opened and immediately lends it back, so the caller keeps
    /// working with one lease while Comm becomes the owner. <para>接管控制器刚打开的租约并立即借出，使调用方继续用同一个
    /// 租约工作，而 Comm 成为拥有者。</para>
    /// </summary>
    /// <param name="lease">The freshly opened lease. <para>刚打开的租约。</para></param>
    /// <param name="kind">Session kind Comm keeps alive. <para>Comm 保持存活的会话类型。</para></param>
    public void SettleAndBorrow(DeviceLease lease, DeviceSessionKind kind)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (_activeLoans.ContainsKey(lease))
        {
            return;
        }

        var settled = Settled.Settle(lease, kind);
        _ = Track(settled.Borrow(TimeSpan.FromSeconds(30)));
    }

    /// <summary>
    /// Registers one borrow as its own loan and hands the caller a handle that returns exactly that borrow, so N borrows
    /// of one settled device produce N independently releasable loans that each cost one claim.
    /// <para>把一次借用登记为独立的一条记录，并交给调用方一个恰好归还该次借用的句柄，使同一已稳定设备的 N 次借用
    /// 产生 N 条可各自归还的借用，每条各占一次认领。</para>
    /// </summary>
    /// <param name="borrow">The claim the settled device just handed out. <para>已稳定设备刚交出的认领。</para></param>
    /// <returns>The loan wrapping that claim. <para>包裹该认领的借用句柄。</para></returns>
    private IDeviceLoan Track(IDeviceBorrow borrow)
    {
        var loan = new DeviceLoan(borrow);
        var lease = borrow.Lease;
        _activeLoans.AddOrUpdate(
            lease,
            static (_, state) => new LoanLedger(state),
            static (_, ledger, state) => ledger.Add(state),
            loan);
        lease.AttachOwner(() =>
        {
            Untrack(lease, loan);
            loan.Dispose();
            return ValueTask.CompletedTask;
        });
        return loan;
    }

    /// <summary>Drops one settled loan from its ledger without returning it, for the path where the caller disposes the
    /// lease and the attached owner already returned every claim. <para>从台账中摘除一条已稳定的借用而不归还它，供调用方
    /// 直接释放租约、由挂接的拥有者已归还全部认领的路径使用。</para>
    /// </summary>
    /// <param name="lease">The lease the loan borrowed. <para>该借用所借的租约。</para></param>
    /// <param name="loan">The loan to drop. <para>要摘除的借用。</para></param>
    private void Untrack(DeviceLease lease, IDeviceLoan loan)
    {
        if (!_activeLoans.TryGetValue(lease, out var ledger))
        {
            return;
        }

        ledger.Remove(loan);
        if (ledger.IsEmpty)
        {
            _activeLoans.TryRemove(new KeyValuePair<DeviceLease, LoanLedger>(lease, ledger));
        }
    }

    private IDeviceLoan AcquireLoan(DeviceOperationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.DeviceKey);
        var wait = request.Wait ?? TimeSpan.FromSeconds(30);

        ISettledDevice? settled = null;
        if (request.Device is { } id && _settled is not null)
        {
            _settled.TryGet(id, out settled);
        }

        if (settled is null && _settled is not null)
        {
            foreach (var candidate in _settled.Snapshot)
            {
                if (candidate.Kind == request.Kind &&
                    candidate.State == DeviceSettledState.Settled &&
                    (string.Equals(candidate.Endpoint.Address, request.DeviceKey, StringComparison.Ordinal) ||
                     string.Equals(candidate.Endpoint.UsbInfo?.DeviceKey, request.DeviceKey, StringComparison.Ordinal)))
                {
                    settled = candidate;
                    break;
                }
            }
        }

        if (settled is null)
        {
            var lease = OpenLeaseByKeyAsync(request.DeviceKey, request.Kind, null, cancellationToken)
                .ConfigureAwait(false).GetAwaiter().GetResult()
                ?? OpenDiscoveredEndpoint(request.DeviceKey, request.Kind, cancellationToken)
                ?? throw new IOException("The device '" + request.DeviceKey + "' is no longer present.");
            settled = Settled.Settle(lease, request.Kind);
        }

        return Track(settled.Borrow(wait, cancellationToken));
    }

    /// <summary>
    /// Opens the discovered endpoint that carries the key when the native USB open answered nothing. An endpoint
    /// bound to a USB-serial driver, such as a diagnostic port served by the vendor's serial driver, cannot be
    /// opened by key, but the transport opener reaches it through the serial route its own bring-up policy allows,
    /// exactly as the snapshot-based open does for a host that settles the device itself. The open is retried while
    /// a concurrent refresh retires the snapshot it started from.
    /// <para>当原生 USB 打开没有任何结果时，打开携带该键的已发现端点。被 USB 转串口驱动绑定的端点（例如由厂商
    /// 串口驱动承载的诊断端口）无法按键打开，但传输开启器可经其自身拉起策略允许的串口路由到达它，与宿主自行稳定
    /// 设备时使用的基于快照的打开完全一致。并发刷新使起手的快照过期时会重试打开。</para>
    /// </summary>
    /// <param name="deviceKey">The stable device key or address of the requested endpoint.
    /// <para>所请求端点的稳定设备键或地址。</para></param>
    /// <param name="kind">Session kind selecting the protocol factory. <para>用于选择协议工厂的会话类型。</para></param>
    /// <param name="cancellationToken">Cancels the open. <para>取消打开。</para></param>
    /// <returns>The opened lease, or <see langword="null"/> when no discovered endpoint carries the key.
    /// <para>已打开的租约；没有已发现端点携带该键时为 <see langword="null"/>。</para></returns>
    private DeviceLease? OpenDiscoveredEndpoint(string deviceKey, DeviceSessionKind kind,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            DeviceSnapshot snapshot;
            DeviceEndpoint? endpoint;
            lock (_gate)
            {
                snapshot = _snapshot;
                endpoint = snapshot.Endpoints.FirstOrDefault(candidate =>
                    string.Equals(candidate.Address, deviceKey, StringComparison.Ordinal) ||
                    string.Equals(candidate.UsbInfo?.DeviceKey, deviceKey, StringComparison.Ordinal));
            }

            if (endpoint is null)
            {
                return null;
            }

            try
            {
                return OpenAsync(snapshot, endpoint.Id, kind, cancellationToken).ConfigureAwait(false).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException) when (attempt < DiscoveredOpenAttempts && !ReferenceEquals(snapshot, Snapshot))
            {
            }
        }
    }

    /// <summary>
    /// Number of snapshot opens attempted for one loan while a concurrent refresh keeps retiring the snapshot.
    /// <para>并发刷新不断使快照过期时，一次借用最多尝试的快照打开次数。</para>
    /// </summary>
    private const int DiscoveredOpenAttempts = 3;

    /// <summary>
    /// The loans one lease handed out, in the order they were issued. A ledger is only reachable while it holds at least
    /// one loan, and its own lock serializes issue against return so two concurrent borrows of one device each keep a
    /// distinct record.
    /// <para>一份租约发出的全部借用，按发出顺序排列。只有仍持有至少一条借用时台账才可达；它自身的锁把发出与归还串行化，
    /// 因此同一设备的两次并发借用各保留独立记录。</para>
    /// </summary>
    private sealed class LoanLedger
    {
        private readonly Lock _gate = new();
        private readonly LinkedList<IDeviceLoan> _loans = new();

        internal LoanLedger(IDeviceLoan first)
        {
            _loans.AddLast(first);
        }

        internal bool IsEmpty
        {
            get
            {
                lock (_gate)
                {
                    return _loans.Count == 0;
                }
            }
        }

        internal LoanLedger Add(IDeviceLoan loan)
        {
            lock (_gate)
            {
                _loans.AddLast(loan);
            }

            return this;
        }

        internal IDeviceLoan? Take()
        {
            lock (_gate)
            {
                if (_loans.Count == 0)
                {
                    return null;
                }

                var loan = _loans.First!.Value;
                _loans.RemoveFirst();
                return loan;
            }
        }

        internal void Remove(IDeviceLoan loan)
        {
            lock (_gate)
            {
                _ = _loans.Remove(loan);
            }
        }
    }

    private sealed class DeviceLoan(IDeviceBorrow borrow) : IDeviceLoan
    {
        private int _disposed;

        public DeviceLease Lease => borrow.Lease;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                borrow.Dispose();
            }
        }
    }

    private sealed class DeviceOperationPort(DeviceController owner) : IDeviceOperationPort
    {
        public Task<IDeviceLoan> LoanAsync(DeviceOperationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(owner.AcquireLoan(request, cancellationToken));
        }

        public async Task<TResult> RunAsync<TResult>(DeviceOperationRequest request,
            Func<DeviceLease, CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(operation);
            using var loan = await LoanAsync(request, cancellationToken).ConfigureAwait(false);
            return await operation(loan.Lease, cancellationToken).ConfigureAwait(false);
        }
    }
}