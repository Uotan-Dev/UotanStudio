using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services.Relink;

namespace UotanStudio.Comm.Devices.Services;

internal sealed class DeviceSessionLifecycleAdapter : IDeviceSession
{
    private readonly object _session;
    private readonly DeviceSessionCapability _capabilities;
    private int _disposed;

    /// <summary>
    /// Creates a lifecycle view over a boxed protocol session.
    /// <para>为一个装箱的协议会话创建生命周期视图。</para>
    /// </summary>
    /// <param name="session">The boxed instance; it is never replaced or modified.
    /// <para>装箱实例；本适配器不会替换或修改它。</para></param>
    /// <param name="endpoint">Endpoint whose protocol identity is the fallback for the session kind.
    /// <para>其协议身份作为会话类型后备依据的端点。</para></param>
    /// <param name="kind">The known session kind, or <see langword="null"/> to infer it from
    /// <paramref name="endpoint"/>. <para>已知的会话类型；为 <see langword="null"/> 时从
    /// <paramref name="endpoint"/> 推断。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="endpoint"/>
    /// is <see langword="null"/>. <para><paramref name="session"/> 或 <paramref name="endpoint"/>
    /// 为 <see langword="null"/>。</para></exception>
    internal DeviceSessionLifecycleAdapter(object session, DeviceEndpoint endpoint, DeviceSessionKind? kind)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(endpoint);

        _session = session;
        Kind = kind ?? KindFromEndpoint(endpoint);
        _capabilities = BuildCapabilities(session, endpoint);
    }

    /// <inheritdoc/>
    public DeviceSessionKind Kind { get; }

    /// <inheritdoc/>
    public DeviceSessionState State
        => Volatile.Read(ref _disposed) == 0 ? DeviceSessionState.Active : DeviceSessionState.Closed;

    /// <inheritdoc/>
    public DeviceSessionCapability Capabilities => _capabilities;

    /// <inheritdoc/>
    public IRelinkOffer? TryTakeRelinkOffer() => null;

    /// <summary>
    /// Delegates disposal to the underlying session, at most once. The lease never calls this method:
    /// it keeps its own teardown order and disposes the boxed session directly.
    /// <para>至多一次地把释放委托给底层会话。租约不会调用本方法：它保持自身的清理顺序，
    /// 直接释放装箱会话。</para>
    /// </summary>
    /// <returns>A task completing when the underlying session is disposed.
    /// <para>底层会话释放完成时完成的任务。</para></returns>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }

        return _session switch
        {
            IAsyncDisposable asyncSession => asyncSession.DisposeAsync(),
            IDisposable syncSession => DisposeSync(syncSession),
            _ => ValueTask.CompletedTask
        };
    }

    private static ValueTask DisposeSync(IDisposable session)
    {
        session.Dispose();
        return ValueTask.CompletedTask;
    }

    private static DeviceSessionKind KindFromEndpoint(DeviceEndpoint endpoint)
    {
        var token = endpoint.ProtocolIdentity?.Value ?? endpoint.Transport;
        return token switch
        {
            "adb" => DeviceSessionKind.Adb,
            "hdc" => DeviceSessionKind.Hdc,
            "fastboot" => DeviceSessionKind.Fastboot,
            "edl" => DeviceSessionKind.Edl,
            "mtk" => DeviceSessionKind.Mtk,
            "rkdl" => DeviceSessionKind.Bootrom,
            "diag" => DeviceSessionKind.Diagnostic,
            "sunxi" => DeviceSessionKind.Sunxi,
            "unisoc" => DeviceSessionKind.Unisoc,
            "tegra" => DeviceSessionKind.Tegra,
            "amlogic" => DeviceSessionKind.Amlogic,
            "hisi" => DeviceSessionKind.Hisi,
            "hisi-seboot" => DeviceSessionKind.HisiSeboot,
            "hisi-update" => DeviceSessionKind.HisiUpdate,
            "dfu" => DeviceSessionKind.Dfu,
            "windowsphone" => DeviceSessionKind.WindowsPhone,
            "ipoverusb" => DeviceSessionKind.IpOverUsb,
            _ => DeviceSessionKind.Adb
        };
    }

    private static DeviceSessionCapability BuildCapabilities(object session, DeviceEndpoint endpoint)
    {
        var capabilities = DeviceSessionCapability.None;
        if (session is IGracefulProtocolShutdown)
        {
            capabilities |= DeviceSessionCapability.GracefulShutdown;
        }

        var token = endpoint.ProtocolIdentity?.Value ?? endpoint.Transport;
        if (token is "adb" or "hdc")
        {
            capabilities |= DeviceSessionCapability.Streaming;
        }

        return capabilities;
    }
}