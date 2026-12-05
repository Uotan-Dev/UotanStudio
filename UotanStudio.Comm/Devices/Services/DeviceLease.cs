using System.Diagnostics.CodeAnalysis;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Diagnostics;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Owns the opened transport and its protocol session until disposed, closing registered streams
/// first and releasing the endpoint reservation exactly once after every owned resource.
/// <para>持有已打开的传输及其协议会话直到释放：先关闭登记的流，并在全部所持有资源归还后
/// 恰好释放一次端点占用。</para>
/// </summary>
public sealed class DeviceLease : IAsyncDisposable, IDisposable
{
    private readonly Action _release;
    private readonly Lock _lifecycleGate = new();
    private readonly List<IAsyncDisposable> _streams = [];
    private Task? _teardown;
    private List<Func<ValueTask>>? _returnToOwner;
    private int _returnedToOwner;

    internal DeviceLease(DeviceEndpoint endpoint, IAsyncDisposable transport, object? session, Action release,
        TransportGeneration? generation = null, DeviceSessionKind? sessionKind = null)
    {
        Endpoint = endpoint;
        Transport = transport;
        Session = session;
        SessionView = session switch
        {
            null => null,
            IDeviceSession typed => typed,
            _ => new DeviceSessionLifecycleAdapter(session, endpoint, sessionKind)
        };
        Commands = new DeviceCommandDispatcher();
        Generation = generation;
        _release = release;
    }

    /// <summary>
    /// The endpoint this lease reserves; its identity is returned to the controller on release.
    /// <para>本租约所占用的端点；释放时其身份归还给控制器。</para>
    /// </summary>
    /// <value>The exact leased endpoint. <para>被租用的精确端点。</para></value>
    public DeviceEndpoint Endpoint { get; }

    /// <summary>
    /// The transport instantiation this lease was opened on, when the controller could derive a
    /// stable physical identity; a lease without one never claims generation equivalence.
    /// <para>本租约打开时所处的传输实例化代际（控制器可推导稳定物理身份时提供）；
    /// 缺少代际的租约绝不声称代际等价。</para>
    /// </summary>
    /// <value>The stamped generation, or <see langword="null"/> when identity evidence was absent.
    /// <para>盖印的代际；身份证据缺失时为 <see langword="null"/>。</para></value>
    public TransportGeneration? Generation { get; }

    /// <summary>
    /// The opened transport owned by this lease and disposed with it.
    /// <para>由本租约持有、随租约一同释放的已打开传输。</para>
    /// </summary>
    /// <value>The async-disposable transport handle. <para>可异步释放的传输句柄。</para></value>
    public IAsyncDisposable Transport { get; }

    /// <summary>
    /// Per-device command pool for this lease; discrete commands submitted here run one at a
    /// time and their results are returned to the submitter.
    /// <para>该租约的每设备指令池；入队的离散指令逐个执行，结果回传给提交方。</para>
    /// </summary>
    /// <value>A live dispatcher cancelled and drained when the lease is disposed.
    /// <para>租约释放时被取消并清空的活动调度器。</para></value>
    public DeviceCommandDispatcher Commands { get; }

    /// <summary>
    /// Protocol session built by a session-kind open; <c>null</c> for plain transport leases.
    /// <para>按会话类型租用时的协议会话；纯传输租约为 <c>null</c>。</para>
    /// </summary>
    /// <value>The boxed session instance, or <see langword="null"/>. <para>装箱后的会话实例，或 <see langword="null"/>。</para></value>
    public object? Session { get; }

    /// <summary>
    /// Gets the typed protocol session when the lease carries one.
    /// <para>租约携带协议会话时按其类型取出。</para>
    /// </summary>
    /// <typeparam name="T">
    /// The session contract to match. <para>待匹配的会话契约。</para>
    /// </typeparam>
    /// <param name="session">
    /// The session when this method returns <see langword="true"/>; otherwise <see langword="null"/>.
    /// <para>方法返回 <see langword="true"/> 时为会话实例；否则为 <see langword="null"/>。</para>
    /// </param>
    /// <returns><see langword="true"/> when the lease carries a session assignable to <typeparamref name="T"/>.
    /// <para>租约携带可赋给 <typeparamref name="T"/> 的会话时为 <see langword="true"/>。</para></returns>
    public bool TryGetSession<T>([NotNullWhen(true)] out T? session) where T : class
    {
        session = Session as T;
        return session is not null;
    }

    /// <summary>
    /// Gets the read-only lifecycle view of the boxed session. The view never replaces the boxed instance and
    /// is never disposed by the lease's teardown order; it exists solely for typed state/capability reads.
    /// <para>获取装箱会话的只读生命周期视图。该视图绝不替换装箱实例，也不参与租约的清理顺序；
    /// 它只用于强类型地读取状态与能力。</para>
    /// </summary>
    /// <value>The session view, or <see langword="null"/> for a transport-only lease.
    /// <para>会话视图；纯传输租约为 <see langword="null"/>。</para></value>
    public IDeviceSession? SessionView { get; }

    /// <summary>
    /// Gets the typed protocol session view when the lease carries one. The boxed session stays available through
    /// <see cref="Session"/>, so object-based consumers keep working.
    /// <para>租约携带协议会话时给出其强类型视图。装箱会话仍可通过 <see cref="Session"/> 取得，
    /// 基于 object 的消费方继续可用。</para>
    /// </summary>
    /// <value>The same view as <see cref="SessionView"/>.
    /// <para>与 <see cref="SessionView"/> 相同的视图。</para></value>
    public IDeviceSession? TypedSession => SessionView;

    /// <summary>
    /// Tries to read the typed session view without boxing it into a protocol-specific type.
    /// <para>尝试取出强类型会话视图，无需把它装箱为协议专属类型。</para>
    /// </summary>
    /// <param name="session">The typed session when this method returns <see langword="true"/>; otherwise
    /// <see langword="null"/>. <para>方法返回 <see langword="true"/> 时为强类型会话；否则为
    /// <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when the lease carries an <see cref="IDeviceSession"/>.
    /// <para>租约携带 <see cref="IDeviceSession"/> 时为 <see langword="true"/>。</para></returns>
    public bool TryGetSession([NotNullWhen(true)] out IDeviceSession? session)
    {
        session = TypedSession;
        return session is not null;
    }

    /// <summary>Whether teardown has started; a speculative lease in this state must never be handed to a caller.
    /// <para>清理是否已开始；处于该状态的投机租约绝不能交给调用方。</para></summary>
    internal bool IsTornDown
    {
        get { lock (_lifecycleGate) { return _teardown is not null; } }
    }

    /// <summary>Registers a directly opened streaming resource with this lease. Registered streams close before the session and transport, and registration after teardown has started fails.
    /// <para>把直开的流式资源登记到本租约。登记的流先于会话与传输关闭，清理开始后的登记会失败。</para></summary>
    /// <param name="stream">The stream to close together with the lease.<para>随租约一同关闭的流。</para></param>
    /// <returns>A handle that removes the stream from the registry when it is disposed; disposing it does not close the stream.
    /// <para>释放时把该流从登记表移除的句柄；释放该句柄不会关闭流本身。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is <see langword="null"/>.
    /// <para><paramref name="stream"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ObjectDisposedException">Teardown of this lease has already started.
    /// <para>本租约的清理已经开始。</para></exception>
    public IDisposable RegisterStream(IAsyncDisposable stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        lock (_lifecycleGate)
        {
            if (_teardown is not null)
            {
                throw new ObjectDisposedException(nameof(DeviceLease), "The lease is already being torn down.");
            }

            _streams.Add(stream);
        }

        return new StreamRegistration(this, stream);
    }

    /// <summary>
    /// Tears the lease down once: closes streams, drains the command pool, disposes the session
    /// and transport, then returns the endpoint reservation; concurrent and later calls await the
    /// same teardown.
    /// <para>仅执行一次清理：关闭流、排空指令池、释放会话与传输，再归还端点占用；并发与后续
    /// 调用等待同一次清理。</para>
    /// </summary>
    /// <summary>Budget for the protocol farewell that precedes session disposal.
    /// <para>会话释放之前那段协议告别所用的预算。</para></summary>
    private static readonly TimeSpan GracefulShutdownBudget = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Tears the lease down once: closes streams, drains the command pool, sends the protocol's own farewell, disposes the session
    /// and transport, then returns the endpoint reservation; concurrent and later calls await the
    /// same teardown.
    /// <para>仅执行一次清理：关闭流、排空指令池、发送协议自身的告别、释放会话与传输，再归还端点占用；并发与后续
    /// 调用等待同一次清理。</para>
    /// </summary>
    public ValueTask DisposeAsync() => ReturnToOwnerOrTearDown();

    /// <summary>Tears the lease down regardless of any owner, for Comm's own release path.
    /// <para>无视任何拥有者地拆除本租约，供 Comm 自身的释放路径使用。</para>
    /// </summary>
    /// <returns>The shared teardown task. <para>共享的清理任务。</para></returns>
    internal ValueTask DisposeOwnedAsync() => new(GetOrStartTeardown());

    /// <summary>
    /// Makes disposal mean "return to the owner" instead of "tear down". A settled device belongs to Comm, so the
    /// code that used to dispose a lease keeps working unchanged while ownership stays in Comm. Every attached owner is
    /// kept and run exactly once, in the order it was attached: a settled device hands the same lease to every borrower,
    /// so keeping only the first owner would silently drop the claims of every later borrow.
    /// <para>使"释放"表示归还给拥有者而不是拆除。已稳定设备属于 Comm，因此此前直接释放租约的代码无需改动即可继续工作，
    /// 而所有权仍留在 Comm。每个挂接的拥有者都会被保留并按挂接顺序恰好执行一次：已稳定设备把同一份租约交给每个借用方，
    /// 只保留第一个拥有者会静默丢弃之后每次借用的认领。</para>
    /// </summary>
    /// <param name="returnToOwner">Returns the claim to whoever handed it out. <para>把认领归还给发放方。</para></param>
    internal void AttachOwner(Func<ValueTask> returnToOwner)
    {
        ArgumentNullException.ThrowIfNull(returnToOwner);
        lock (_lifecycleGate)
        {
            (_returnToOwner ??= []).Add(returnToOwner);
        }
    }

    private ValueTask ReturnToOwnerOrTearDown()
    {
        Func<ValueTask>[] owners;
        lock (_lifecycleGate)
        {
            if (_returnToOwner is not { Count: > 0 } attached)
            {
                return new ValueTask(GetOrStartTeardown());
            }

            owners = [.. attached];
        }

        return Interlocked.Exchange(ref _returnedToOwner, 1) == 0
            ? ReturnToOwnersAsync(owners)
            : ValueTask.CompletedTask;
    }

    private static async ValueTask ReturnToOwnersAsync(Func<ValueTask>[] owners)
    {
        foreach (var owner in owners)
        {
            await owner().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The single teardown task shared by every disposer. The controller registers it as the evidence
    /// that a detached lease has finished releasing its endpoint, so a reservation can never be handed
    /// to a new open before this task completes.
    /// <para>所有释放方共享的唯一清理任务。控制器把它登记为已摘除租约完成端点归还的证据，
    /// 因此在该任务完成之前占用绝不会交给新的开启操作。</para>
    /// </summary>
    /// <value>The shared teardown task; reading it starts teardown when it has not started.
    /// <para>共享的清理任务；读取时若尚未开始则启动清理。</para></value>
    internal Task Teardown => GetOrStartTeardown();

    private Task GetOrStartTeardown()
    {
        lock (_lifecycleGate)
        {
            return _teardown ??= DisposeCoreAsync();
        }
    }

    private async Task DisposeCoreAsync()
    {
        List<IAsyncDisposable> streams;
        lock (_lifecycleGate)
        {
            streams = [.. _streams];
            _streams.Clear();
        }

        try
        {
            try
            {
                foreach (var stream in streams)
                {
                    try
                    {
                        await stream.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        UsbTrace.LogError($"Lease stream disposal failed: {ex.GetType().Name}: {ex.Message}");
                    }
                }

                await Commands.DisposeAsync().ConfigureAwait(false);
                if (Session is IGracefulProtocolShutdown graceful)
                {
                    try
                    {
                        await graceful.SendShutdownAsync(GracefulShutdownBudget, CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        UsbTrace.LogError(
                            $"Protocol farewell before lease teardown failed: {ex.GetType().Name}: {ex.Message}");
                    }
                }

                switch (Session)
                {
                    case IAsyncDisposable asyncSession:
                        await asyncSession.DisposeAsync().ConfigureAwait(false);
                        break;
                    case IDisposable syncSession:
                        syncSession.Dispose();
                        break;
                }
            }
            finally
            {
                await Transport.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _release();
        }
    }

    /// <summary>
    /// Synchronous disposal for sync scopes; the lease teardown itself is async.
    /// <para>同步作用域的同步释放；租约清理本身是异步的。</para>
    /// </summary>
    public void Dispose()
        => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private sealed class StreamRegistration(DeviceLease lease, IAsyncDisposable stream) : IDisposable
    {
        public void Dispose() => lease.UnregisterStream(stream);
    }

    private void UnregisterStream(IAsyncDisposable stream)
    {
        lock (_lifecycleGate)
        {
            var index = _streams.FindIndex(candidate => ReferenceEquals(candidate, stream));
            if (index >= 0)
            {
                _streams.RemoveAt(index);
            }
        }
    }
}