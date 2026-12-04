using System.Collections.Immutable;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Devices.Settling;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Hash.Fnv1a;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Coordinates discovery and exclusive, generation-checked endpoint leases.
/// <para>协调设备发现与按代数校验的独占端点租约。</para>
/// Owning an endpoint reservation means the endpoint cannot be opened again until the lease that holds
/// it has finished tearing its resources down; disposal of the controller releases every outstanding
/// reservation, watch and lease.
/// <para>持有端点占用意味着在该租约完成资源清理之前该端点无法再次被打开；
/// 释放控制器会归还所有未完成的占用、监视与租约。</para>
/// </summary>
public sealed partial class DeviceController : IDisposable, IAsyncDisposable
{
    private readonly ICommKit? _kit;
    private readonly ImmutableArray<IDeviceDiscoverySource> _sources;
    private readonly IDeviceTransportOpener _opener;
    private readonly ImmutableDictionary<DeviceSessionKind, IDeviceSessionFactory> _factories;
    private readonly IRoutePolicy? _injectedRoutePolicy;
    private readonly Lock _gate = new();
    private DeviceSnapshot _snapshot = new(0, []);
    private long _requestedGeneration;
    private int _lifecycle;
    private readonly LeaseRegistry _leases = new();
    private HashSet<DeviceEndpointId> _leased => _leases.Leased;
    private Dictionary<DeviceEndpointId, DeviceLease> _openLeases => _leases.OpenLeases;
    private readonly Dictionary<string, ulong> _transportGenerations = [];
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DeviceLease> _startupLeases =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How long an unclaimed speculative lease may hold a USB interface before it is released.
    /// <para>未被领取的投机租约持有 USB 接口的最长时间，超时后自动释放。</para></summary>
    private static readonly TimeSpan StartupLeaseTtl = TimeSpan.FromSeconds(15);
    private readonly Dictionary<string, DateTimeOffset> _startupLeaseDeadlines = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _startupLeaseCollector;
    private readonly Dictionary<DeviceEndpointId, EndpointAvailability> _availability = [];
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>Adopts a speculative startup lease so the first regular open can reuse it.
    /// <para>登记投机预打开的租约，使第一次常规打开可以直接复用。</para></summary>
    internal void AdoptStartupLease(string deviceKey, DeviceLease lease)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        ArgumentNullException.ThrowIfNull(lease);
        _startupLeases[deviceKey] = lease;
        lock (_gate)
        {
            _startupLeaseDeadlines[deviceKey] = TimeProvider.System.GetUtcNow() + StartupLeaseTtl;
            if (_startupLeaseCollector is null)
            {
                _startupLeaseCollector = new CancellationTokenSource();
                _ = CollectExpiredStartupLeasesAsync(_startupLeaseCollector.Token);
            }
        }
    }

    private async Task CollectExpiredStartupLeasesAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                List<string>? expired = null;
                lock (_gate)
                {
                    var now = TimeProvider.System.GetUtcNow();
                    foreach (var pair in _startupLeaseDeadlines)
                    {
                        if (pair.Value <= now)
                        {
                            (expired ??= []).Add(pair.Key);
                        }
                    }
                }

                if (expired is null)
                {
                    if (_startupLeases.IsEmpty)
                    {
                        break;
                    }

                    continue;
                }

                foreach (var key in expired)
                {
                    DisposeStartupLease(key);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            UsbTrace.Log($"Startup lease collector failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Takes a speculative startup lease for a regular open. <para>为常规打开取出投机预打开租约。</para></summary>
    internal bool TryTakeStartupLease(string deviceKey, out DeviceLease? lease)
    {
        lease = null;
        while (_startupLeases.TryRemove(deviceKey, out var candidate))
        {
            DateTimeOffset deadline;
            lock (_gate)
            {
                deadline = _startupLeaseDeadlines.GetValueOrDefault(deviceKey);
                _startupLeaseDeadlines.Remove(deviceKey);
            }

            if (candidate is null || candidate.IsTornDown || deadline <= TimeProvider.System.GetUtcNow())
            {
                continue;
            }

            lease = candidate;
            return true;
        }

        return false;
    }

    /// <summary>Releases a speculative lease when the server route wins the startup race.
    /// <para>当 server 路由赢得启动竞态时释放投机租约。</para></summary>
    internal void DisposeStartupLease(string deviceKey)
    {
        lock (_gate)
        {
            _startupLeaseDeadlines.Remove(deviceKey);
        }

        if (!_startupLeases.TryRemove(deviceKey, out var lease))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try { await lease.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { UsbTrace.Log($"Startup lease release failed: {ex.GetType().Name}: {ex.Message}"); }
        });
    }
    private Dictionary<string, (PhysicalDeviceIdentity Identity, string Protocols)>? _modeProjection;
    private (ulong Sum, ulong Xor, int Count) _modeProjectionDigest;
    private long _modeProjectionGeneration = -1;

    /// <summary>
    /// Raised after a physical USB device disappeared and its leases were released.
    /// <para>物理 USB 设备消失且其租约被释放后触发。</para>
    /// </summary>
    public event Action<DeviceEndpoint>? DeviceRemoved;

    /// <summary>
    /// Raised when a physical USB device changed its metadata (e.g. a mode switch).
    /// <para>物理 USB 设备元数据变化（如模式切换）时触发。</para>
    /// </summary>
    public event Action<DeviceEndpoint>? DeviceChanged;

    /// <summary>
    /// Raised once per batch of OS USB topology changes observed by the removal watch, after leases tied to
    /// removed or changed devices were released. Subscribers observe the change set; exceptions are isolated.
    /// <para>移除监视每观察到一批 USB 拓扑变化、且已释放被移除或变更设备的租约后触发。
    /// 订阅方只观察变化集；其异常会被隔离。</para>
    /// </summary>
    public event Action<IReadOnlyList<UsbDeviceChange>>? UsbTopologyChanged;

    /// <summary>
    /// Raised the moment the OS names an arriving USB device-interface path, before any inventory pass runs.
    /// A MediaTek preloader accepts the boot handshake for only a few seconds, and the inventory walk that
    /// <see cref="UsbTopologyChanged"/> waits for costs more than that, so this is the only signal early enough to
    /// handshake one. Subscribers run on the OS message thread and must return immediately, queueing real work.
    /// <para>操作系统给出到达 USB 设备接口路径的瞬间触发，早于任何清单遍历。联发科 preloader 只在数秒内接受
    /// boot 握手，而 <see cref="UsbTopologyChanged"/> 所等待的清单遍历比这更慢；因此这是唯一足够早、可用于握手的
    /// 信号。订阅方运行在操作系统消息线程上，必须立即返回并把实际工作排队。</para>
    /// </summary>
    public event Action<string>? UsbArrivalPathObserved;

    /// <summary>
    /// Raised after each committed inventory: one transition per physical identity whose observed
    /// protocol set changed between the previous and the new snapshot, correlated by container id
    /// first and usable physical port path second; never by VID/PID, enumeration order, or position.
    /// <para>每次清单提交后触发：当同一物理身份（容器 ID 优先，其次可用物理端口路径）在新旧快照
    /// 中观测到不同的协议集合时发布一条模式迁移。关联绝不使用 VID/PID、枚举顺序或列表位置。</para>
    /// </summary>
    /// <remarks>
    /// Transitions are observational evidence for cross-protocol flows such as Sahara to Firehose
    /// relink or MTK BROM to DA migration; a consumer must still verify identity on the opened
    /// handle before binding a new session.
    /// <para>迁移只是观测证据，供 Sahara→Firehose 重链或 MTK BROM→DA 迁移等跨协议流程消费；
    /// 绑定新会话前仍须在已打开句柄上复核身份。</para>
    /// </remarks>
    public event Action<ModeTransition>? ModeTransitionsObserved;

    /// <summary>
    /// Per-device static property cache shared by all controller consumers.
    /// <para>所有消费方共享的每设备静态参数缓存。</para>
    /// </summary>
    /// <value>The cache; entries are keyed by <see cref="PropertyCacheKey(DeviceEndpoint)"/> and are
    /// dropped for an endpoint when its device is removed.
    /// <para>缓存；条目按 <see cref="PropertyCacheKey(DeviceEndpoint)"/> 键控，设备移除时丢弃对应端点的条目。</para></value>
    public DevicePropertyCache Properties { get; } = new();

    /// <summary>
    /// Reads the stable properties cached for an endpoint, or <see langword="null"/> when nothing is cached
    /// for it yet.
    /// <para>读取某端点缓存的稳定属性；该端点尚无缓存时返回 <see langword="null"/>。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint whose properties are read; its key is
    /// <see cref="PropertyCacheKey(DeviceEndpoint)"/>.
    /// <para>要读取属性的端点；其键由 <see cref="PropertyCacheKey(DeviceEndpoint)"/> 推导。</para></param>
    /// <returns>The cached property map, or <see langword="null"/> when the endpoint has no entry.
    /// <para>缓存的属性映射；端点没有条目时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.
    /// <para><paramref name="endpoint"/> 为 <see langword="null"/>。</para></exception>
    public IReadOnlyDictionary<string, string>? GetCachedProperties(DeviceEndpoint endpoint)
        => Properties.Get(PropertyCacheKey(endpoint));

    /// <summary>
    /// Merges stable properties into the cache entry for an endpoint; a key already cached keeps its value.
    /// <para>把稳定属性合并进某端点的缓存条目；已缓存的键保留原值。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint whose properties are written.<para>要写入属性的端点。</para></param>
    /// <param name="properties">Properties added only for keys not cached yet; may be enumerated more than once.
    /// <para>仅为尚未缓存的键新增的属性；可能被枚举多次。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> or <paramref name="properties"/> is <see langword="null"/>.
    /// <para><paramref name="endpoint"/> 或 <paramref name="properties"/> 为 <see langword="null"/>。</para></exception>
    public void CacheProperties(DeviceEndpoint endpoint, IEnumerable<KeyValuePair<string, string>> properties)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(properties);
        Properties.Store(PropertyCacheKey(endpoint), properties);
    }

    /// <summary>
    /// Drops every cached device property so a subsequent detail pass re-reads the endpoint.
    /// <para>丢弃全部已缓存的设备属性，使下一次详情拉取重新读取端点。</para>
    /// </summary>
    public void ClearCachedProperties() => Properties.Clear();

    /// <summary>
    /// Captures the release-generation counter for <paramref name="id"/>. A caller rejected with
    /// <see cref="DeviceEndpointBusyException"/> captures this value and waits with
    /// <see cref="WaitForRelease(DeviceEndpointId, long, TimeSpan)"/>; a release between the rejection and the wait
    /// advances the counter, so the wait completes immediately instead of missing the wake-up.
    /// <para>取得 <paramref name="id"/> 的释放代数值。被 <see cref="DeviceEndpointBusyException"/> 拒绝的调用方
    /// 记录此值并经 <see cref="WaitForRelease(DeviceEndpointId, long, TimeSpan)"/> 等待；拒绝与等待之间的释放
    /// 会推进代数，使等待立即完成而不丢失唤醒。</para>
    /// </summary>
    public long ReleaseGeneration(DeviceEndpointId id)
    {
        lock (_gate)
        {
            return new ReleaseGeneration(AvailabilityForLocked(id).CurrentGeneration).Value;
        }
    }

    /// <summary>
    /// Blocks until the endpoint's release generation differs from <paramref name="observedGeneration"/> or
    /// <paramref name="timeout"/> expires. No controller state is held while blocked. The generation check and
    /// wait registration are atomic with respect to <see cref="Release"/>.
    /// <para>阻塞直到端点释放代数与 <paramref name="observedGeneration"/> 不同或 <paramref name="timeout"/>
    /// 到期。阻塞期间不持有控制器状态；代数检查与等待注册对 <see cref="Release"/> 是原子的。</para>
    /// </summary>
    /// <param name="id">Endpoint whose release is awaited.
    /// <para>等待其释放的端点。</para></param>
    /// <param name="observedGeneration">Generation captured at rejection.
    /// <para>拒绝时记录的代数。</para></param>
    /// <param name="timeout">Maximum wait.<para>最长等待时间。</para></param>
    /// <returns><see langword="true"/> when a release was observed.
    /// <para>观察到释放时为 <see langword="true"/>。</para></returns>
    public bool WaitForRelease(DeviceEndpointId id, long observedGeneration, TimeSpan timeout)
    {
        EndpointAvailability availability;
        lock (_gate)
        {
            availability = AvailabilityForLocked(id);
        }

        return availability.WaitForChange(new ReleaseGeneration(observedGeneration).Value, timeout);
    }

    private EndpointAvailability AvailabilityForLocked(DeviceEndpointId id)
    {
        if (!_availability.TryGetValue(id, out var availability))
        {
            availability = new EndpointAvailability();
            _availability[id] = availability;
        }

        return availability;
    }

    private IRoutePolicy RoutePolicy => _injectedRoutePolicy ?? DebugBridgeRoute.Policy;

    internal DeviceController(IEnumerable<IDeviceDiscoverySource> sources, IDeviceTransportOpener opener)
        : this(sources, opener, DefaultDeviceSessionFactories.All)
    {
    }

    internal DeviceController(IEnumerable<IDeviceDiscoverySource> sources, IDeviceTransportOpener opener,
        IEnumerable<IDeviceSessionFactory> factories, ICommKit? kit = null, IRoutePolicy? routePolicy = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(factories);
        _opener = opener ?? throw new ArgumentNullException(nameof(opener));
        _kit = kit;
        _injectedRoutePolicy = routePolicy;
        _sources = [.. sources];
        if (_sources.Any(source => source is null) ||
            _sources.Select(source => source.Name).Distinct(StringComparer.Ordinal).Count() != _sources.Length ||
            _sources.Any(source => string.IsNullOrWhiteSpace(source.Name)))
        {
            throw new ArgumentException("Discovery source names must be nonempty and unique.", nameof(sources));
        }

        var builder = ImmutableDictionary.CreateBuilder<DeviceSessionKind, IDeviceSessionFactory>();
        foreach (var factory in factories)
        {
            if (factory is null || builder.ContainsKey(factory.Kind))
            {
                throw new ArgumentException("Session factories must be nonnull with unique kinds.", nameof(factories));
            }

            builder[factory.Kind] = factory;
        }

        _factories = builder.ToImmutable();
    }

    /// <summary>
    /// The latest committed inventory: a generation number plus the endpoints from the most recent
    /// successful refresh.
    /// <para>最近一次提交的清单：代数编号加最近一次成功刷新得到的端点集合。</para>
    /// </summary>
    /// <value>A consistent snapshot safe to read without locking; stale snapshots are rejected when opening.
    /// <para>无需加锁即可读取的一致性快照；过期快照在开启时会被拒绝。</para></value>
    public DeviceSnapshot Snapshot
    {
        get { lock (_gate) { return _snapshot; } }
    }

    /// <summary>Runs every discovery source in registration order and commits the combined inventory as a new generation. Refreshes are single-flight, so a caller queued behind an in-flight refresh returns the snapshot committed while it waited.
    /// <para>按注册顺序执行所有发现源，并把合并后的设备清单提交为新的一代。刷新是单飞式的：排在在途刷新之后的调用方，返回其等待期间已提交的那份快照。</para></summary>
    /// <param name="cancellationToken">Passed to each source and re-checked after every source.
    /// <para>传递给每个发现源，并在每个源结束后再次检查。</para></param>
    /// <returns>The currently committed snapshot.<para>当前已提交的快照。</para></returns>
    /// <exception cref="InvalidOperationException">A source returned a null, foreign-sourced, malformed or duplicate endpoint.
    /// <para>某发现源返回了 null、来源不符、格式非法或重复的端点。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed, including while the call queued behind an in-flight refresh.
    /// <para>控制器已被释放，包括在已启动刷新之后排队期间被释放。</para></exception>
    public async Task<DeviceSnapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        var observedGeneration = DeviceGenerations.Snapshot(Snapshot.Generation);
        await _refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        DeviceSnapshot result;
        ModeTransition[] transitions = [];
        try
        {
            ThrowIfDisposed();
            lock (_gate)
            {
                result = _snapshot;
            }

            if (DeviceGenerations.Snapshot(result.Generation).IsAfter(observedGeneration))
            {
                return result;
            }

            var generation = Interlocked.Increment(ref _requestedGeneration);
            var endpoints = ImmutableArray.CreateBuilder<DeviceEndpoint>();
            var seen = new HashSet<DeviceEndpointId>();
            foreach (var source in _sources)
            {
                IReadOnlyList<DeviceEndpoint> discovered;
                try
                {
                    discovered = await source.DiscoverAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    var previous = result.Endpoints
                        .Where(endpoint => endpoint.Source == source.Name)
                        .ToArray();
                    if (previous.Length == 0)
                    {
                        throw;
                    }

                    CommTrace.Error("discovery",
                        $"Discovery source {source.Name} failed; keeping the {previous.Length} endpoint(s) from " +
                        $"the previous snapshot: {ExceptionSummary.Describe(ex)}");
                    discovered = previous;
                }

                cancellationToken.ThrowIfCancellationRequested();
                foreach (var endpoint in discovered)
                {
                    if (endpoint is null || endpoint.Source != source.Name ||
                        string.IsNullOrWhiteSpace(endpoint.Transport) || string.IsNullOrWhiteSpace(endpoint.Address) ||
                        !seen.Add(endpoint.Id))
                    {
                        throw new InvalidOperationException("Discovery returned an invalid or duplicate endpoint.");
                    }

                    endpoints.Add(endpoint);
                }
            }

            lock (_gate)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (generation == _requestedGeneration)
                {
                    var committed = new DeviceSnapshot(generation, endpoints.ToImmutable());
                    transitions = ObserveModeTransitionsLocked(_snapshot, committed);
                    _snapshot = committed;
                }

                result = _snapshot;
            }
        }
        finally
        {
            _refreshGate.Release();
        }

        foreach (var transition in transitions)
        {
            ModeTransitionsObserved?.Invoke(transition);
        }

        return result;
    }

    /// <summary>Leases the exact endpoint and opens only its transport, without building a protocol session.
    /// <para>租用精确端点并仅打开其传输，不构建协议会话。</para></summary>
    /// <param name="snapshot">The live snapshot the endpoint was taken from; a stale snapshot is rejected.
    /// <para>端点所来自的当前快照；过期快照会被拒绝。</para></param>
    /// <param name="id">Exact endpoint identity to lease.<para>待租用的精确端点身份。</para></param>
    /// <param name="cancellationToken">Cancels the open before the transport is acquired; a leased endpoint is released on cancellation.
    /// <para>在传输取得之前取消开启；取消时已租用的端点会被归还。</para></param>
    /// <returns>A transport-only lease whose <see cref="DeviceLease.Session"/> is null.
    /// <para>纯传输租约，其 <see cref="DeviceLease.Session"/> 为 null。</para></returns>
    /// <exception cref="InvalidOperationException">The snapshot is stale, the endpoint is already leased, or the opener returned no transport.
    /// <para>快照过期、端点已被租用，或开启器未返回传输。</para></exception>
    /// <exception cref="KeyNotFoundException">The endpoint is not present in the snapshot.
    /// <para>快照中不存在该端点。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed.
    /// <para>控制器已被释放。</para></exception>
    public async Task<DeviceLease> OpenAsync(DeviceSnapshot snapshot, DeviceEndpointId id,
        CancellationToken cancellationToken = default)
    {
        (DeviceEndpoint Endpoint, IAsyncDisposable Transport, TransportGeneration? Generation) opened;
        try
        {
            opened = await OpenTransportAsync(snapshot, id, cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceEndpointBusyException busy)
        {
            CommTrace.State("lease",
                $"busy: {id.Source}/{id.Transport} {id.Address} is held by another lease (snapshot generation {DeviceGenerations.Snapshot(snapshot.Generation)}); {busy.Message} Reservations: {string.Join(", ", DescribeReservations(id.Address))}.");
            throw;
        }

        var (endpoint, transport, generation) = opened;
        try
        {
            ThrowIfDisposed();
            var lease = RegisterLease(endpoint, transport, session: null, id, generation);

            CommTrace.Debug("lease",
                $"leased {endpoint.Protocol}/{endpoint.Route} {endpoint.Address} (generation {(generation.HasValue ? generation.Value.ToString() : "none")}).");
            return lease;
        }
        catch
        {
            try
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                Release(id, null);
            }

            throw;
        }
    }

    /// <summary>Adopts an already-built protocol session into a controller lease: the reservation is registered under the endpoint identity and returned on release, while the transport slot is a no-op placeholder (the session owns its transport). Intended for server routes that have no exclusively ownable USB endpoint.
    /// <para>把一条已构建的协议会话纳入控制器租约管理：占用按端点身份登记，释放时归还， 传输槽为无操作占位（会话自身持有其传输）。用于 server 会话等没有可独占 USB 端点的路由。</para></summary>
    /// <param name="endpoint">The endpoint whose identity carries the reservation.
    /// <para>承载占用登记、提供身份的端点。</para></param>
    /// <param name="session">The already-built protocol session to expose through the lease.
    /// <para>已经构建好、经租约对外暴露的协议会话。</para></param>
    /// <returns>A lease whose transport slot is inert and whose release returns the reservation.
    /// <para>传输槽为无操作占位、释放时归还占用登记的租约。</para></returns>
    /// <exception cref="InvalidOperationException">The endpoint is already leased.
    /// <para>该端点已被租用。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed.
    /// <para>控制器已被释放。</para></exception>
    public DeviceLease AdoptSession(DeviceEndpoint endpoint, object session)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(session);
        lock (_gate)
        {
            ThrowIfDisposed();
            ValidateRouteForOpen(endpoint);
            if (TryReserveForOpenLocked(endpoint.Id, out _) != LeaseRegistry.ReservationOutcome.Acquired)
            {
                throw new DeviceEndpointBusyException(endpoint, new ReleaseGeneration(AvailabilityForLocked(endpoint.Id).CurrentGeneration));
            }
        }

        try
        {
            return RegisterLease(endpoint, NoopTransport.Instance, session, endpoint.Id, generation: null);
        }
        catch
        {
            Release(endpoint.Id, null);
            throw;
        }
    }

    private sealed class NoopTransport : IAsyncDisposable
    {
        public static readonly NoopTransport Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>
    /// Creates a lease and registers it in the open-lease table. The caller must have reserved the endpoint
    /// before calling. Shared by every open/reconnect path to keep the release handshake identical for direct
    /// USB, serial and adopted server sessions. Waiters use the release generation captured at rejection, so a
    /// new reservation does not need to mutate any waiter state here.
    /// <para>创建租约并登记到活动租约表。调用方调用前必须已占用端点。所有打开/重连路径共用本方法，使直连 USB、
    /// 串口和纳入管理的 server 会话使用完全相同的释放握手。等待方使用拒绝时捕获的释放代数，因此新占用无需在此
    /// 改动任何等待方状态。</para>
    /// </summary>
    private DeviceLease RegisterLease(DeviceEndpoint endpoint, IAsyncDisposable transport, object? session,
        DeviceEndpointId id, TransportGeneration? generation)
    {
        return _leases.Register(endpoint, transport, session, id, generation, lease => Release(id, lease));
    }

    private async Task<(DeviceEndpoint Endpoint, IAsyncDisposable Transport, TransportGeneration? Generation)> OpenTransportAsync(
        DeviceSnapshot snapshot, DeviceEndpointId id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();
        DeviceEndpoint endpoint;
        Task? pendingTeardown;
        var reserved = false;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (snapshot.Generation != _snapshot.Generation || !ReferenceEquals(snapshot, _snapshot))
            {
                throw new InvalidOperationException("Device snapshot is stale.");
            }

            endpoint = snapshot.Endpoints.FirstOrDefault(candidate => candidate.Id == id)
                ?? throw new KeyNotFoundException("Endpoint is not present in the snapshot.");
            ValidateRouteForOpen(endpoint);
            var outcome = TryReserveForOpenLocked(id, out pendingTeardown);
            reserved = outcome == LeaseRegistry.ReservationOutcome.Acquired;
            if (outcome == LeaseRegistry.ReservationOutcome.Busy)
            {
                throw new DeviceEndpointBusyException(endpoint, new ReleaseGeneration(AvailabilityForLocked(endpoint.Id).CurrentGeneration));
            }
        }

        try
        {
            if (pendingTeardown is not null)
            {
                var finished = await WaitForPlaceholderTeardownAsync(pendingTeardown).ConfigureAwait(false);
                if (!finished)
                {
                    throw new DeviceEndpointBusyException(endpoint, new ReleaseGeneration(AvailabilityForLocked(endpoint.Id).CurrentGeneration));
                }

                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (!ReferenceEquals(snapshot, _snapshot))
                    {
                        throw new InvalidOperationException("Device snapshot is stale.");
                    }

                    ValidateRouteForOpen(endpoint);
                    if (TryReserveForOpenLocked(id, out _) != LeaseRegistry.ReservationOutcome.Acquired)
                    {
                        throw new DeviceEndpointBusyException(endpoint, new ReleaseGeneration(AvailabilityForLocked(endpoint.Id).CurrentGeneration));
                    }

                    reserved = true;
                }
            }

            var transport = await _opener.OpenAsync(endpoint, cancellationToken).ConfigureAwait(false);
            if (transport is null)
            {
                throw new InvalidOperationException("Transport opener returned no transport.");
            }

            lock (_gate)
            {
                if (!cancellationToken.IsCancellationRequested && ReferenceEquals(snapshot, _snapshot))
                {
                    return (endpoint, transport, NextTransportGenerationLocked(endpoint.UsbInfo));
                }
            }

            await transport.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Device snapshot became stale while opening.");
        }
        catch
        {
            if (reserved)
            {
                Release(id, null);
            }

            throw;
        }
    }

    /// <summary>Reads the current transport generation observed for a physical identity without opening anything or advancing it. A consumer holding an older generation must treat its cached observations and leases as retired; entries are pruned when the OS reports the device removed.
    /// <para>读取某物理身份当前观测到的传输代次，不打开设备也不推进代次。持有较旧代次的消费方须把其缓存观测与租约视为已退役；当操作系统报告设备移除时，相应条目会被清除。</para></summary>
    /// <param name="identity">The physical identity to look up.<para>待查询的物理身份。</para></param>
    /// <param name="generation">The latest generation stamped by an open or an observed mode transition.
    /// <para>由打开或已观测模式迁移盖印的最近代际。</para></param>
    /// <returns><see langword="false"/> when no transport instantiation was ever observed for the identity.
    /// <para>从未观测到该身份的任何传输实例化时返回 <see langword="false"/>。</para></returns>
    public bool TryPeekTransportGeneration(PhysicalDeviceIdentity identity, out TransportGeneration generation)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ulong value;
        lock (_gate)
        {
            if (!_transportGenerations.TryGetValue(identity.Key, out value))
            {
                generation = default;
                return false;
            }
        }

        generation = new TransportGeneration(value);
        return true;
    }

    private TransportGeneration? NextTransportGenerationLocked(UsbDeviceInfo? info)
    {
        var identity = info is null ? null : PhysicalDeviceIdentity.From(info);
        if (identity is null)
        {
            return null;
        }

        return new TransportGeneration(
            _transportGenerations[identity.Key] = _transportGenerations.GetValueOrDefault(identity.Key) + 1);
    }

    /// <summary>
    /// Reads the last advanced transport generation observed for a physical identity (stamped by a
    /// transport open or a mode transition) without advancing it; a by-key lease therefore carries the
    /// generation as of before its own open, and a consumer holding an older generation only treats
    /// its cached observations and leases as retired sooner, never later. Returns
    /// <see langword="null"/> when identity evidence is absent or the generation was pruned with the
    /// device's removal.
    /// <para>读取某物理身份最近一次被推进的传输代际（由传输打开或模式迁移盖印），本身绝不推进代数；
    /// 按钥匙开启的租约因此盖的是“打开前已观测”的代际，持有更旧代际的消费方只会更早把自己的
    /// 缓存观测与租约判为过期，判定方向不变。身份缺失或该身份的代际已随设备移除被清除时
    /// 返回 <see langword="null"/>。</para>
    /// </summary>
    private TransportGeneration? CurrentGenerationFor(UsbDeviceInfo? info)
    {
        var identity = info is null ? null : PhysicalDeviceIdentity.From(info);
        if (identity is null)
        {
            return null;
        }

        lock (_gate)
        {
            return _transportGenerations.TryGetValue(identity.Key, out var value)
                ? new TransportGeneration(value)
                : null;
        }
    }

    /// <summary>
    /// Drops cached transport generations by physical identity when a device is removed: the single
    /// reclamation point against unbounded growth of the generation map with USB topology churn.
    /// After pruning, <see cref="TryPeekTransportGeneration(PhysicalDeviceIdentity, out TransportGeneration)"/>
    /// reports the identity as never observed, so parked leases holding an older generation expire
    /// earlier; if the OS later reuses the same container identity for fresh hardware the generation
    /// restarts at 1, which is the intended semantics for a device that disappeared and returned.
    /// <para>设备移除时按物理身份键清除已缓存的传输代际：代际字典随 USB 拓扑无界增长的唯一
    /// 回收点。移除后 <see cref="TryPeekTransportGeneration(PhysicalDeviceIdentity, out TransportGeneration)"/>
    /// 对该身份报告“从未观测”，持有旧代际的 parked 租约据此更早过期；操作系统日后把同一容器
    /// 身份分配给新硬件时代际从 1 重新起算，这是设备消失又重现时的既定语义。</para>
    /// </summary>
    private void PruneTransportGenerationsLocked(UsbDeviceInfo removedDevice, DeviceEndpoint[] matchedEndpoints)
    {
        if (PhysicalDeviceIdentity.From(removedDevice) is { } removedIdentity)
        {
            _transportGenerations.Remove(removedIdentity.Key);
        }

        foreach (var endpoint in matchedEndpoints)
        {
            if (endpoint.UsbInfo is { } info && PhysicalDeviceIdentity.From(info) is { } identity)
            {
                _transportGenerations.Remove(identity.Key);
            }
        }
    }

    /// <summary>
    /// Emits one transition per physical identity whose observed protocol set changed. The previous
    /// projection is reused while it was produced for the same committed generation, and both
    /// projections are skipped when the current projection inputs hash to the previous digest.
    /// Callers hold <c>_gate</c>, so the cached generation, digest and projection move together.
    /// <para>为每个观测协议集合发生变化的物理身份发布一条迁移。上一次投影若对应同一个已提交代际
    /// 则直接复用；新旧投影输入摘要相同时连投影本身也跳过。调用方持有 <c>_gate</c>，
    /// 因此缓存的代际、摘要与投影总是一致更新。</para>
    /// </summary>
    private ModeTransition[] ObserveModeTransitionsLocked(DeviceSnapshot previous, DeviceSnapshot current)
    {
        var before = ResolveModeProjectionLocked(previous, out var beforeDigest);
        if (before.Count == 0)
        {
            _modeProjection = null;
            _modeProjectionGeneration = -1;
            return [];
        }

        var currentDigest = ComputeModeDigest(current.Endpoints);
        if (currentDigest == beforeDigest)
        {
            StoreModeProjectionLocked(current.Generation, currentDigest, before);
            return [];
        }

        var after = BuildModeProjection(current.Endpoints, out _);
        List<ModeTransition> transitions = [];
        foreach (var (key, (identity, protocols)) in after)
        {
            if (!before.TryGetValue(key, out var old) || string.Equals(old.Protocols, protocols, StringComparison.Ordinal))
            {
                continue;
            }

            var evidence = identity.ContainerId is not null
                ? ModeTransitionEvidence.Container
                : ModeTransitionEvidence.PhysicalPort;
            var generation = new TransportGeneration(
                _transportGenerations[key] = _transportGenerations.GetValueOrDefault(key) + 1);
            transitions.Add(new ModeTransition(identity, old.Protocols, protocols, generation, evidence, DateTimeOffset.UtcNow));
        }

        StoreModeProjectionLocked(current.Generation, currentDigest, after);
        return [.. transitions];
    }

    /// <summary>
    /// Returns the previous snapshot's projection, reusing the cached instance when it was built for
    /// that same generation, and reports the digest of the inputs it was built from.
    /// <para>返回上一份快照的投影：缓存由同一代际建立时直接复用，并给出其所依据输入的摘要。</para>
    /// </summary>
    private Dictionary<string, (PhysicalDeviceIdentity Identity, string Protocols)> ResolveModeProjectionLocked(
        DeviceSnapshot previous,
        out (ulong Sum, ulong Xor, int Count) digest)
    {
        if (_modeProjection is { } cached && _modeProjectionGeneration == previous.Generation)
        {
            digest = _modeProjectionDigest;
            return cached;
        }

        return BuildModeProjection(previous.Endpoints, out digest);
    }

    /// <summary>
    /// Records the projection of one committed generation together with the digest of its inputs.
    /// <para>记录某个已提交代际的投影及其输入摘要。</para>
    /// </summary>
    private void StoreModeProjectionLocked(
        long generation,
        (ulong Sum, ulong Xor, int Count) digest,
        Dictionary<string, (PhysicalDeviceIdentity Identity, string Protocols)> projection)
    {
        _modeProjection = projection;
        _modeProjectionDigest = digest;
        _modeProjectionGeneration = generation;
    }

    /// <summary>
    /// Hashes only the projection inputs (physical identity key plus protocol) into an
    /// order-independent digest, so a refresh that leaves them untouched skips projection work.
    /// Two accumulators plus the entry count make an accidental match effectively impossible.
    /// <para>只对投影输入（物理身份键与协议）计算与顺序无关的摘要，使未改动它们的刷新跳过投影
    /// 计算。双累加器加条目计数使偶然相同实际上不可能发生。</para>
    /// </summary>
    private static (ulong Sum, ulong Xor, int Count) ComputeModeDigest(ImmutableArray<DeviceEndpoint> endpoints)
    {
        ulong sum = 0;
        ulong xor = 0;
        var count = 0;
        foreach (var endpoint in endpoints)
        {
            if (ModeIdentityOf(endpoint) is not { } identity || string.IsNullOrEmpty(endpoint.Protocol))
            {
                continue;
            }

            var item = MixModeItem(identity.Key, endpoint.Protocol);
            unchecked
            {
                sum += item;
                xor ^= item;
            }

            count++;
        }

        return (sum, xor, count);
    }

    /// <summary>
    /// FNV-1a mixing of one identity key and protocol pair, used only for digest comparison.
    /// <para>对单个身份键与协议对做 FNV-1a 混合，仅用于摘要比较。</para>
    /// </summary>
    private static ulong MixModeItem(string key, string protocol)
    {
        var hash = Fnv1a64.Compute(key.AsSpan());
        hash = Fnv1a64.Mix(hash, 0x1F);
        return Fnv1a64.Compute(protocol.AsSpan(), hash);
    }

    /// <summary>
    /// Returns the physical identity the mode projection uses for one endpoint, or <c>null</c> when the
    /// endpoint carries no usable identity evidence. Shared by the digest and the projection so both
    /// consume exactly the same inputs; callers still reject endpoints without a protocol.
    /// <para>返回模式投影为某端点使用的物理身份；端点没有可用身份证据时返回 <c>null</c>。
    /// 摘要与投影共用它，从而消费完全相同的输入；协议为空仍由调用方剔除。</para>
    /// </summary>
    private static PhysicalDeviceIdentity? ModeIdentityOf(DeviceEndpoint endpoint)
    {
        if (endpoint.UsbInfo is not { } info ||
            PhysicalDeviceIdentity.From(info) is not { } identity ||
            identity.ContainerId is null && identity.PhysicalPortPath is null)
        {
            return null;
        }

        return identity;
    }

    /// <summary>
    /// Builds the per-identity protocol projection and, in the same pass, the digest of the inputs it
    /// was built from, so a cached predecessor never needs a second derivation pass.
    /// <para>在同一次遍历中构建按物理身份分组的协议投影及其输入摘要，使缓存的前一份投影不需要
    /// 第二次推导遍历。</para>
    /// </summary>
    /// <param name="endpoints">The endpoints to project. <para>待投影的端点集合。</para></param>
    /// <param name="digest">Receives the digest of the projection inputs. <para>接收投影输入摘要。</para></param>
    /// <returns>The identity-keyed protocol projection. <para>按身份键分组的协议投影。</para></returns>
    private static Dictionary<string, (PhysicalDeviceIdentity Identity, string Protocols)> BuildModeProjection(
        ImmutableArray<DeviceEndpoint> endpoints,
        out (ulong Sum, ulong Xor, int Count) digest)
    {
        var raw = new Dictionary<string, (PhysicalDeviceIdentity Identity, SortedSet<string> Protocols)>(
            StringComparer.Ordinal);
        ulong sum = 0;
        ulong xor = 0;
        var count = 0;
        foreach (var endpoint in endpoints)
        {
            if (ModeIdentityOf(endpoint) is not { } identity || string.IsNullOrEmpty(endpoint.Protocol))
            {
                continue;
            }

            var item = MixModeItem(identity.Key, endpoint.Protocol);
            unchecked
            {
                sum += item;
                xor ^= item;
            }

            count++;
            if (!raw.TryGetValue(identity.Key, out var entry))
            {
                raw[identity.Key] = entry = (identity, new SortedSet<string>(StringComparer.Ordinal));
            }

            entry.Protocols.Add(endpoint.Protocol);
        }

        var joined = new Dictionary<string, (PhysicalDeviceIdentity, string)>(StringComparer.Ordinal);
        foreach (var pair in raw)
        {
            joined[pair.Key] = (pair.Value.Identity, string.Join('+', pair.Value.Protocols));
        }

        digest = (sum, xor, count);
        return joined;
    }

    /// <summary>
    /// Validates that an endpoint may still be opened under the fixed route. The single injected
    /// <see cref="IRoutePolicy"/> performs every check, so opens and adopted sessions share one verdict.
    /// <para>校验端点仍可在固定路由下打开。唯一注入的 <see cref="IRoutePolicy"/> 完成全部检查，
    /// 因此打开与纳入管理的会话共用同一判定。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint about to be leased. <para>即将被租用的端点。</para></param>
    /// <exception cref="IOException">The route snapshot changed after discovery.
    /// <para>发现之后路由快照已改变。</para></exception>
    /// <exception cref="InvalidOperationException">The route mode forbids the endpoint's route, or the device is held by the other route.
    /// <para>路由模式禁止该端点的路由，或设备已被另一条路由持有。</para></exception>
    private void ValidateRouteForOpen(DeviceEndpoint endpoint)
    {
        var holds = new RouteHold[_openLeases.Count];
        var index = 0;
        foreach (var lease in _openLeases.Values)
        {
            holds[index++] = new RouteHold(lease.Endpoint);
        }

        RoutePolicy.ValidateForOpen(new RouteOpenRequest(endpoint, holds));
    }

    /// <summary>
    /// Notifies waiters that an endpoint reservation was returned. Called outside <c>_gate</c> so no waiter is
    /// completed while controller state is locked.
    /// <para>通知等待方端点占用已归还。在 <c>_gate</c> 外调用，避免在持有控制器锁时完成等待方。</para>
    /// </summary>
    internal void SignalEndpointRelease(DeviceEndpointId id)
    {
        EndpointAvailability? availability;
        lock (_gate)
        {
            availability = _availability.GetValueOrDefault(id);
        }

        availability?.SignalRelease();
    }

    /// <summary>
    /// Returns one endpoint reservation. The reservation is cleared only when no newer lease has taken
    /// over the endpoint: forced detach (device removal, vanished server) removes the lease from the
    /// open-lease table first while the <c>_leased</c> entry stays as a releasing placeholder until that
    /// lease has finished tearing down its resources and calls back here, so a concurrent open never
    /// preempts an endpoint whose previous transport is still held. Repeated calls for the same
    /// reservation are no-ops.
    /// <para>归还一次端点占用。占用登记只在没有更新租约接管该端点时被清除：强制分离
    /// （设备移除、server 消失）会先把租约从 <c>_openLeases</c> 摘除，但把 <c>_leased</c>
    /// 条目保留为“释放中”占位，直到该租约完成其全部异步资源清理并由本方法归还占用；
    /// 因此并发的 <c>OpenAsync</c> 在旧租约仍持有传输期间绝不会抢占同一端点。
    /// 对同一占用可重复调用（幂等）。</para>
    /// </summary>
    private void Release(DeviceEndpointId id, DeviceLease? lease)
    {
        var (returned, detached) = _leases.Release(id, lease);
        if (returned)
        {
            CommTrace.Debug("lease", $"released reservation for {id.Source}/{id.Transport} {id.Address}.");
            SignalEndpointRelease(id);
        }
        else if (detached)
        {
            CommTrace.Debug("lease",
                $"reservation for {id.Source}/{id.Transport} {id.Address} stays as a releasing placeholder until its teardown finishes.");
        }
    }

    /// <summary>
    /// Derives the <see cref="DevicePropertyCache"/> key for one endpoint: the physical identity key
    /// when available (container id first, serial-derived identity second) so one physical device
    /// keeps a single cache entry across mode switches and interface renumbering; falls back to the
    /// full endpoint identity composed of source, transport and address when identity evidence is
    /// absent, never to the bare address or an OS device path that gets recycled.
    /// <para>推导 <see cref="DevicePropertyCache"/> 使用的端点键：优先为物理身份键（容器 ID 优先，
    /// 其次序列号推导的身份键），使同一物理设备跨模式切换与接口重编号共享一份缓存；
    /// 身份证据缺失时退回由源、传输与地址组成的完整端点身份字符串，绝不退回裸地址或
    /// 会被操作系统回收复用的设备路径。</para>
    /// </summary>
    /// <param name="endpoint">
    /// The endpoint whose cache key is derived. <para>待推导缓存键的端点。</para>
    /// </param>
    /// <returns>The cache key accepted by <see cref="DevicePropertyCache"/>.
    /// <para><see cref="DevicePropertyCache"/> 可接受的缓存键。</para></returns>
    internal static string PropertyCacheKey(DeviceEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.UsbInfo is { } info && PhysicalDeviceIdentity.From(info) is { } identity
            ? identity.Key
            : $"{endpoint.Id.Source}|{endpoint.Id.Transport}|{endpoint.Id.Address}";
    }

    /// <summary>
    /// Bounded upper limit for an open that is waiting on a detached lease's teardown. A timeout fails
    /// closed: the reservation is never handed to a new open before that teardown has completed.
    /// <para>开启等待已摘除租约清理时的有界上限。超时一律 fail-closed：清理完成之前占用绝不会
    /// 交给新的开启操作。</para>
    /// </summary>
    private static readonly TimeSpan PlaceholderTeardownBudget = TimeSpan.FromMilliseconds(1000);

    private LeaseRegistry.ReservationOutcome TryReserveForOpenLocked(DeviceEndpointId id, out Task? teardown)
        => _leases.TryReserve(id, out teardown);

    /// <summary>
    /// Reserves an endpoint for a direct open through the lease registry, so a completed placeholder teardown is
    /// reclaimed instead of being reported as busy. The caller holds the controller gate and must release its
    /// transport when this throws.
    /// <para>为直连开启经租约注册表占用端点，使已完成的占位清理被回收而不是被报成占用中。调用方持有控制器锁，
    /// 并在本方法抛出时释放自己的传输。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint to reserve. <para>要占用的端点。</para></param>
    /// <exception cref="DeviceEndpointBusyException">A live lease holds the endpoint, or its placeholder teardown
    /// has not completed. <para>活动租约持有该端点，或其占位清理尚未完成。</para></exception>
    private void ReserveEndpointLockedOrThrow(DeviceEndpoint endpoint)
    {
        if (TryReserveForOpenLocked(endpoint.Id, out _) != LeaseRegistry.ReservationOutcome.Acquired)
        {
            throw new DeviceEndpointBusyException(endpoint,
                new ReleaseGeneration(AvailabilityForLocked(endpoint.Id).CurrentGeneration));
        }
    }

    private static async Task<bool> WaitForPlaceholderTeardownAsync(Task teardown)
    {
        if (teardown.IsCompleted)
        {
            return true;
        }

        try
        {
            await teardown.WaitAsync(PlaceholderTeardownBudget).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void DetachLeaseLocked(DeviceEndpointId id, DeviceLease lease) => _leases.Detach(id, lease);

    /// <summary>Describes the leases currently bound to one endpoint address, so a caller that cannot acquire the
    /// endpoint can name what still holds it.
    /// <para>列出当前绑定到某个端点地址的租约，使无法取得端点的调用方能说出占用者是谁。</para>
    /// </summary>
    /// <param name="address">Endpoint address to inspect. <para>要检查的端点地址。</para></param>
    /// <returns>One <c>protocol/route</c> label per matching lease, in endpoint order; empty when nothing holds it.
    /// <para>每个匹配租约一个 <c>protocol/route</c> 标签，按端点顺序排列；没有占用时为空。</para></returns>
    public IReadOnlyList<string> DescribeReservations(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        lock (_gate)
        {
            var live = _openLeases.Values
                .Where(lease => string.Equals(lease.Endpoint.Address, address, StringComparison.OrdinalIgnoreCase))
                .Select(lease => $"{lease.Endpoint.Protocol}/{lease.Endpoint.Route}")
                .ToList();
            foreach (var id in _leased)
            {
                if (string.Equals(id.Address, address, StringComparison.OrdinalIgnoreCase) && !_openLeases.ContainsKey(id))
                {
                    live.Add($"{id.Source}/{id.Transport} releasing placeholder");
                }
            }

            return [.. live];
        }
    }

    /// <summary>Force-detaches every lease still bound to one endpoint address, so a stuck host operation cannot
    /// block a user action forever. Detached leases keep their reservation as a releasing placeholder until their
    /// teardown finishes, exactly like a device removal.
    /// <para>强制摘除仍绑定到某个端点地址的全部租约，使卡住的宿主操作无法永久阻塞用户操作。被摘除的租约与其他
    /// 设备移除路径一样，在清理完成前保留"释放中"占位。</para>
    /// </summary>
    /// <param name="address">Endpoint address whose leases are detached. <para>要摘除租约的端点地址。</para></param>
    /// <returns>The number of detached leases. <para>被摘除的租约数量。</para></returns>
    public int ForceDetachReservations(string address)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        DeviceLease[] leases;
        lock (_gate)
        {
            var matches = _openLeases
                .Where(pair => string.Equals(pair.Value.Endpoint.Address, address, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var (id, lease) in matches)
            {
                DetachLeaseLocked(id, lease);
            }

            leases = [.. matches.Select(pair => pair.Value)];
        }

        if (leases.Length > 0)
        {
            CommTrace.State("lease",
                $"force-detached {leases.Length} reservation(s) for {address}: {string.Join(", ", leases.Select(lease => $"{lease.Endpoint.Protocol}/{lease.Endpoint.Route}"))}.");
        }

        return leases.Length;
    }

    /// <summary>
    /// Forces disposal of every open lease bound to a removed physical USB device and drops
    /// its cached properties. Called by the removal watch when the OS reports the device gone.
    /// <para>强制释放绑定到已消失物理 USB 设备的所有租约，并丢弃其缓存参数。由移除监视在
    /// 操作系统报告设备消失时调用。</para>
    /// </summary>
    /// <remarks>
    /// Detaching a lease keeps its endpoint reservation as a releasing placeholder; the reservation is
    /// returned by the lease's own release callback once streams, session and transport have been torn
    /// down. The <see cref="DeviceLease.DisposeAsync"/> teardown is a single shared operation, so the
    /// background release raced here against a concurrent user disposal completes exactly once.
    /// <para>摘除租约时其端点占用保留为“释放中”占位；占用在流、会话与传输完成清理后由租约
    /// 自身的释放回调归还。<see cref="DeviceLease.DisposeAsync"/> 的清理是一次性共享操作，
    /// 因此此处派生的后台释放与并发的用户释放只会真正执行一次。</para>
    /// </remarks>
    internal void HandleDeviceRemoved(UsbDeviceInfo removedDevice, bool metadataChanged)
    {
        DeviceEndpoint[] endpoints;
        lock (_gate)
        {
            var matches = _openLeases.Where(pair => MatchesRemovedDevice(pair.Value.Endpoint, removedDevice)).ToList();
            foreach (var (id, lease) in matches)
            {
                DetachLeaseLocked(id, lease);
            }

            endpoints = [.. matches.Select(pair => pair.Value.Endpoint)];
            if (!metadataChanged)
            {
                PruneTransportGenerationsLocked(removedDevice, endpoints);
            }
        }

        ReleaseSettledForRemoval(removedDevice.DevicePath, removedDevice.DeviceKey,
            metadataChanged ? DeviceReleaseReason.ModeChanged : DeviceReleaseReason.Removed);
        foreach (var endpoint in endpoints)
        {
            if (metadataChanged)
            {
                DeviceChanged?.Invoke(endpoint);
            }
            else
            {
                Properties.Invalidate(PropertyCacheKey(endpoint));
                DeviceRemoved?.Invoke(endpoint);
            }
        }
    }

    private void ThrowIfDisposed()
    {
        if (DeviceGenerations.Lifecycle(Volatile.Read(ref _lifecycle)).IsDisposed)
        {
            throw new ObjectDisposedException(nameof(DeviceController), "The device controller has been disposed.");
        }
    }

    /// <summary>
    /// Releases every resource the controller owns: stops the server-lifecycle watch and the USB
    /// removal watch, then awaits the teardown of all open leases (registered streams, command pools,
    /// sessions and transports) and returns their reservations. Repeated calls are no-ops.
    /// <para>释放控制器持有的全部资源：停止 server 监视与 USB 移除监视，等待所有活动租约
    /// 完成清理（登记的流、指令池、会话、传输）并归还占用。重复调用无操作。</para>
    /// </summary>
    /// <returns>A task that completes after every outstanding lease has been torn down.
    /// <para>所有未完成的租约完成清理后返回的任务。</para></returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _lifecycle, ControllerLifecycle.Disposed.Value) != ControllerLifecycle.Active.Value)
        {
            return;
        }

        var (leases, serverWatch, removalWatch) = DetachOwnedResourcesLocked();
        StopWatches(serverWatch, removalWatch);
        await DisposeLeasesAsync(leases).ConfigureAwait(false);
    }

    /// <summary>
    /// Synchronous teardown: stops the server-lifecycle watch and the USB removal watch inline and hands
    /// lease teardown to the thread pool without ever waiting on asynchronous release. Callers that
    /// must observe completed teardown use <see cref="DisposeAsync"/> instead.
    /// <para>同步释放：就地停止 server 监视与 USB 移除监视，并把租约清理移交后台线程池，
    /// 绝不等待异步释放（不做 sync-over-async）。需要观察清理完成的调用方应使用
    /// <see cref="DisposeAsync"/>。</para>
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _lifecycle, ControllerLifecycle.Disposed.Value) != ControllerLifecycle.Active.Value)
        {
            return;
        }

        var (leases, serverWatch, removalWatch) = DetachOwnedResourcesLocked();
        StopWatches(serverWatch, removalWatch);
        _ = Task.Run(() => DisposeLeasesAsync(leases));
    }

    /// <summary>Budget the host uses when it releases USB occupancy during application shutdown.
    /// <para>宿主在应用关闭期间解除 USB 占用时使用的预算。</para></summary>
    public static readonly TimeSpan ShutdownReleaseBudget = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Detaches and disposes every open lease — the direct USB interfaces included — and waits up to
    /// <paramref name="timeout"/> for that teardown to finish, so a closing application returns the device to the
    /// operating system instead of leaving it claimed until the process dies. Repeating the call is a no-op.
    /// <para>摘除并释放全部未完成租约（含直连 USB 接口），最多等待 <paramref name="timeout"/> 让清理完成，
    /// 使正在关闭的应用把设备交还给操作系统，而不是一直占用到进程结束。重复调用为空操作。</para>
    /// </summary>
    /// <param name="timeout">Upper bound on the wait; zero or negative is clamped to one second.
    /// <para>等待上限；零或负值按一秒处理。</para></param>
    /// <returns><see langword="true"/> when every lease was disposed within the budget, <see langword="false"/> when
    /// the wait expired and the remainder finishes in the background.
    /// <para>全部租约在预算内释放完成时为 <see langword="true"/>；等待超时、剩余部分转后台完成时为 <see langword="false"/>。</para></returns>
    public bool ReleaseAllLeases(TimeSpan timeout)
    {
        if (Interlocked.Exchange(ref _lifecycle, ControllerLifecycle.Disposed.Value) != ControllerLifecycle.Active.Value)
        {
            return true;
        }

        var (leases, serverWatch, removalWatch) = DetachOwnedResourcesLocked();
        StopWatches(serverWatch, removalWatch);
        if (leases.Count == 0)
        {
            return true;
        }

        var budget = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromSeconds(1);
        var teardown = DisposeLeasesAsync(leases);
        try
        {
            teardown.WaitAsync(budget).GetAwaiter().GetResult();
            return true;
        }
        catch (TimeoutException)
        {
            UsbTrace.LogError(
                $"Releasing {leases.Count} device lease(s) did not finish within {budget.TotalMilliseconds:0} ms; the remainder continues in the background.");
            return false;
        }
    }

    private (List<DeviceLease> Leases, CancellationTokenSource? ServerWatch, IDisposable? RemovalWatch) DetachOwnedResourcesLocked()
    {
        lock (_gate)
        {
            _startupLeaseDeadlines.Clear();
            _startupLeaseCollector?.Cancel();
            _startupLeaseCollector?.Dispose();
            _startupLeaseCollector = null;
            var leases = _leases.TakeAllOpenLeases();
            foreach (var pair in _startupLeases)
            {
                if (!leases.Any(existing => ReferenceEquals(existing, pair.Value)))
                {
                    leases.Add(pair.Value);
                }
            }

            _startupLeases.Clear();
            _settled?.DisposeAll();
            return (leases, _serverWatch, _removalWatch);
        }
    }

    private static void StopWatches(CancellationTokenSource? serverWatch, IDisposable? removalWatch)
    {
        removalWatch?.Dispose();
        serverWatch?.Cancel();
        serverWatch?.Dispose();
    }

    private static async Task DisposeLeasesAsync(List<DeviceLease> leases)
    {
        foreach (var lease in leases)
        {
            try
            {
                await lease.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                UsbTrace.LogError($"Lease disposal failed during controller teardown: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }
}