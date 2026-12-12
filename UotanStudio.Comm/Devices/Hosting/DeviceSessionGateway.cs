using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Commands;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Settling;
using UotanStudio.Comm.Protocols.Adb.Pairing;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Routing;

namespace UotanStudio.Comm.Devices.Hosting;

/// <summary>Owns device access when MCP runs without the desktop host.
/// <para>在 MCP 不依赖桌面宿主运行时持有设备访问权。</para>
/// The gateway is built from the communication layer's default controller, so discovery, leasing and
/// protocol sessions all stay inside <c>UotanStudio.Comm</c> and need no UI state.
/// <para>网关由通信层的默认控制器构建，因此发现、租用与协议会话全部留在 <c>UotanStudio.Comm</c> 内，无需任何界面状态。</para>
/// One-shot shell and property reads never hold a session: Comm owns the device, the gateway submits one
/// <see cref="DeviceCommandRequest"/> and receives the captured result. Only the multi-step transactions the
/// communication layer's operation service has not taken over yet still lease a session for their own duration.
/// <para>一次性 shell 与属性读取绝不持有会话：设备由 Comm 持有，网关只提交一条 <see cref="DeviceCommandRequest"/>
/// 并接收捕获结果。只有通信层操作服务尚未接管的多次事务，才仍在自己执行期间租用会话。</para>
/// </summary>
public sealed class DeviceSessionGateway : IDeviceManagerGateway, IBootProtocolGateway
{
    private readonly DeviceController _controller;
    private readonly Func<bool> _hdcServerAvailable;

    /// <summary>Serializes the one-time handover that makes Comm own a device before a command is submitted.
    /// <para>串行化"让 Comm 拥有设备"的一次性交接，之后才提交指令。</para>
    /// </summary>
    private readonly SemaphoreSlim _settleGate = new(1, 1);

    /// <summary>
    /// Builds the gateway over the communication layer's default controller, so discovery, leasing and
    /// protocol sessions need no host state.
    /// <para>基于通信层的默认控制器构建网关，使发现、租用与协议会话都不依赖宿主状态。</para>
    /// </summary>
    public DeviceSessionGateway()
    {
        _controller = DeviceControllerFactory.CreateDefault();
        _hdcServerAvailable = () => DebugBridgeRoute.UseHdcServer();
    }


    private static T Complete<T>(Task<T> task) => task.ConfigureAwait(false).GetAwaiter().GetResult();
    private static void Close(DeviceLease lease) => lease.DisposeAsync().AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
    private DeviceSnapshot Refresh(CancellationToken cancellationToken = default) =>
        Complete(_controller.RefreshAsync(cancellationToken));

    /// <inheritdoc/>
    public IReadOnlyList<UsbDeviceInfo> ListUsbDevices()
    {
        var snapshot = Refresh();
        return [.. snapshot.Endpoints.Where(endpoint => IsRoutableUsb(snapshot, endpoint))
            .Select(endpoint => endpoint.UsbInfo ??
                throw new InvalidDataException("USB endpoint has no inventory details."))];
    }

    /// <inheritdoc/>
    public IReadOnlyList<(string Serial, string State)> ListAdbTargets()
    {
        var snapshot = Refresh();
        return [.. snapshot.Endpoints.Where(endpoint => endpoint.Protocol == "adb" &&
                (endpoint.Route == "server" || IsRoutableUsb(snapshot, endpoint)))
            .Select(endpoint =>
            {
                var identity = endpoint.Serial ?? endpoint.Address;
                if (endpoint.Route == "server")
                {
                    return (identity, endpoint.State ?? "device");
                }

                try
                {
                    return (identity, IsSettled(endpoint.Id)
                        ? "device"
                        : RunAdb(identity, _ => "device", releaseSettled: false));
                }
                catch (DeviceEndpointBusyException) when (IsSettled(endpoint.Id))
                {
                    return (identity, "device");
                }
                catch (Exception)
                {
                    return (identity, "offline");
                }
            })];
    }

    /// <summary>
    /// Serves one ADB service for the callback. A service that carries exactly one shell command line is submitted as a
    /// discrete command and the callback receives the captured output; every other service borrows a session for the
    /// duration of the callback.
    /// <para>为回调提供一次 ADB 服务。只承载一条 shell 命令行的服务作为离散指令提交，回调接收捕获到的输出；其它服务在
    /// 回调期间借用会话。</para>
    /// </summary>
    public TResult RunAdbService<TResult>(string serial, string service, Func<Stream, TResult> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (TryParseCommandService(service, out var kind, out var argument))
        {
            var result = RunAdbCommand(serial, kind, argument, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            using var captured = Materialize(result);
            return operation(captured);
        }

        return RunAdb(serial, session =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = session.OpenServiceStream(service);
            return operation(stream);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public void PushAdbFile(string serial, string localPath, string remotePath,
        CancellationToken cancellationToken = default)
    {
        Complete(RunAdbAsync(serial, async session =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var sync = session.CreateSyncClient();
            await sync.PushAsync(localPath, remotePath, cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken));
    }

    /// <inheritdoc/>
    public void PullAdbFile(string serial, string remotePath, string localPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        Complete(RunAdbAsync(serial, async session =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var sync = session.CreateSyncClient();
            await sync.PullAsync(remotePath, localPath, cancellationToken).ConfigureAwait(false);
            return true;
        }, cancellationToken));
    }

    private async Task<TResult> RunAdbAsync<TResult>(string serial,
        Func<IAdbDeviceSession, Task<TResult>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentNullException.ThrowIfNull(operation);
        var snapshot = Refresh(cancellationToken);
        var endpoint = SelectAdb(snapshot, serial);
        ReleaseIfSettled(endpoint.Id, cancellationToken);
        await using var lease = await _controller.OpenAsync(snapshot, endpoint.Id, DeviceSessionKind.Adb,
            cancellationToken).ConfigureAwait(false);
        if (!lease.TryGetSession<IAdbDeviceSession>(out var session))
        {
            throw new InvalidOperationException("ADB endpoint has no supported session.");
        }

        await session.ConnectAsync(cancellationToken).ConfigureAwait(false);
        if (!session.IsConnected)
        {
            throw new IOException("ADB authentication did not complete.");
        }

        return await operation(session).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one synchronous ADB transaction on a lease the gateway owns for its duration.
    /// <para>在网关自行持有的租约上执行一次同步 ADB 事务。</para>
    /// </summary>
    /// <param name="serial">Exact target identity. <para>确切目标标识。</para></param>
    /// <param name="operation">Callback using the connected session. <para>使用已连接会话的回调。</para></param>
    /// <param name="cancellationToken">Token checked before the endpoint is leased. <para>在租用端点前检查的令牌。</para></param>
    /// <param name="releaseSettled">Whether a device Comm already holds is released first: an exclusive transaction
    /// needs the endpoint, while a plain reachability probe must leave the settled device with Comm.
    /// <para>是否先释放 Comm 已持有的设备：独占事务需要该端点，而纯连通性探测必须把已稳定设备留给 Comm。</para></param>
    private TResult RunAdb<TResult>(string serial,
        Func<IAdbDeviceSession, TResult> operation,
        CancellationToken cancellationToken = default,
        bool releaseSettled = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var snapshot = Refresh(cancellationToken);
        var endpoint = SelectAdb(snapshot, serial);
        if (releaseSettled)
        {
            ReleaseIfSettled(endpoint.Id, cancellationToken);
        }

        var lease = Complete(_controller.OpenAsync(snapshot, endpoint.Id, DeviceSessionKind.Adb, cancellationToken));
        try
        {
            if (!lease.TryGetSession<IAdbDeviceSession>(out var session))
            {
                throw new InvalidOperationException("ADB endpoint has no supported session.");
            }

            session.Connect();
            if (!session.IsConnected)
            {
                throw new IOException("ADB authentication did not complete.");
            }

            return operation(session);
        }
        finally
        {
            Close(lease);
        }
    }

    /// <summary>
    /// Reports whether Comm already holds the endpoint, so no caller may open it again.
    /// <para>报告 Comm 是否已持有该端点；持有时任何调用方都不得再次打开它。</para>
    /// </summary>
    private bool IsSettled(DeviceEndpointId device) =>
        _controller.SettledDevices.Any(settled => settled.Id == device);

    /// <summary>
    /// Hands the endpoint to Comm when nothing holds it yet and reports the identity commands address. A USB target
    /// settles by its own stable key, so the gateway never opens it; a server-mediated target carries no USB key that
    /// could be settled by, so Comm takes over the lease opened for it before any command runs.
    /// <para>尚无持有者时把端点交给 Comm，并给出指令要寻址的身份。USB 目标按其自身的稳定键稳定，网关因此从不打开它；
    /// 经 server 中转的目标没有可据以稳定的 USB 键，因此由 Comm 接管为它打开的租约，之后才执行任何指令。</para>
    /// </summary>
    private DeviceEndpointId EnsureSettled(DeviceSnapshot snapshot, DeviceEndpoint endpoint,
        CancellationToken cancellationToken)
    {
        if (IsSettled(endpoint.Id))
        {
            return endpoint.Id;
        }

        _settleGate.Wait(cancellationToken);
        try
        {
            if (IsSettled(endpoint.Id))
            {
                return endpoint.Id;
            }

            ISettledDevice settled;
            if (endpoint.Route == "server")
            {
                settled = SettleServerTarget(snapshot, endpoint, cancellationToken);
            }
            else
            {
                settled = Complete(_controller.SettleByKeyAsync(endpoint.Address, DeviceSessionKind.Adb,
                    cancellationToken));
            }

            return settled.Id;
        }
        finally
        {
            _settleGate.Release();
        }
    }

    /// <summary>
    /// Makes Comm own a server-mediated ADB target, which has no USB key to settle by, and returns the settled device.
    /// <para>让 Comm 拥有一个经 server 中转、没有可按以稳定的 USB 键的 ADB 目标，并返回已稳定设备。</para>
    /// </summary>
    private ISettledDevice SettleServerTarget(DeviceSnapshot snapshot, DeviceEndpoint endpoint,
        CancellationToken cancellationToken)
    {
        var lease = Complete(_controller.OpenAsync(snapshot, endpoint.Id, DeviceSessionKind.Adb, cancellationToken));
        try
        {
            return _controller.SettleLease(lease, DeviceSessionKind.Adb);
        }
        catch
        {
            Close(lease);
            throw;
        }
    }

    /// <summary>
    /// Gives up a settled device before a transaction that needs the endpoint exclusively, so a command submitted
    /// earlier never blocks a multi-step path the communication layer's operation service has not taken over yet.
    /// <para>在需要独占端点的多次事务之前放弃已稳定设备，使此前提交的指令绝不阻塞通信层操作服务尚未接管的多次路径。</para>
    /// </summary>
    private void ReleaseIfSettled(DeviceEndpointId device, CancellationToken cancellationToken)
    {
        if (IsSettled(device))
        {
            _controller.ReleaseSettledDeviceAsync(device, cancellationToken)
                .AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
        }
    }

    /// <summary>Per-read wait submitted with every discrete command.
    /// <para>每条离散指令提交时的单次读取等待。</para>
    /// </summary>
    private const int CommandTimeoutMs = 30000;

    /// <summary>
    /// Runs one shell command line or property read against the identified target and returns what the device
    /// printed; the session stays with Comm for the whole call.
    /// <para>对指定目标执行一条 shell 命令行或属性读取，并返回设备打印的内容；整个调用期间会话留在 Comm。</para>
    /// </summary>
    private DeviceCommandResult RunAdbCommand(string serial, DeviceCommandKind kind, string argument,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(argument);
        var snapshot = Refresh(cancellationToken);
        var endpoint = SelectAdb(snapshot, serial);
        var device = EnsureSettled(snapshot, endpoint, cancellationToken);
        var result = Complete(_controller.Commands.ExecuteAsync(
            new DeviceCommandRequest
            {
                Device = device,
                Kind = kind,
                Argument = argument,
                TimeoutMs = CommandTimeoutMs
            },
            cancellationToken));
        if (!result.Succeeded)
        {
            throw new IOException(result.Failure ?? $"The device did not run '{argument}'.");
        }

        return result;
    }

    /// <summary>
    /// Recognizes the ADB services that carry exactly one shell command line, so they are submitted as a discrete
    /// command instead of lending the session; every other service keeps its raw stream.
    /// <para>识别只承载一条 shell 命令行的 ADB 服务，使其作为离散指令提交而不必借用会话；其它服务保留原始流。</para>
    /// </summary>
    private static bool TryParseCommandService(string service, out DeviceCommandKind kind, out string argument)
    {
        const string ShellPrefix = "shell:";
        const string GetPropertyPrefix = "getprop ";
        kind = DeviceCommandKind.Shell;
        argument = string.Empty;
        if (service is null || !service.StartsWith(ShellPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var command = service[ShellPrefix.Length..].Trim();
        if (command.Length == 0)
        {
            return false;
        }

        if (command.StartsWith(GetPropertyPrefix, StringComparison.Ordinal))
        {
            var name = command[GetPropertyPrefix.Length..].Trim();
            if (name.Length > 0)
            {
                kind = DeviceCommandKind.GetProperty;
                argument = name;
                return true;
            }
        }

        argument = command;
        return true;
    }

    /// <summary>
    /// Materializes a captured command result as the byte stream a service callback expects: standard output first,
    /// then whatever the device wrote to standard error, so no diagnostic text is lost.
    /// <para>把捕获的指令结果物化为服务回调期望的字节流：先是标准输出，随后是设备写入标准错误的内容，从而不丢失任何
    /// 诊断文本。</para>
    /// </summary>
    private static MemoryStream Materialize(DeviceCommandResult result)
    {
        var stdout = Encoding.UTF8.GetBytes(result.StandardOutput);
        var stderr = Encoding.UTF8.GetBytes(result.StandardError);
        var captured = new MemoryStream(stdout.Length + stderr.Length);
        captured.Write(stdout, 0, stdout.Length);
        captured.Write(stderr, 0, stderr.Length);
        captured.Position = 0;
        return captured;
    }

    /// <inheritdoc/>
    public TResult RunFastboot<TResult>(string? target, Func<FastbootSession, TResult> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var snapshot = Refresh(cancellationToken);
        var endpoints = snapshot.Endpoints.Where(endpoint => endpoint.Protocol == "fastboot" &&
            IsRoutableUsb(snapshot, endpoint));
        DeviceEndpoint selected;
        if (string.IsNullOrWhiteSpace(target))
        {
            var candidates = endpoints.Take(2).ToArray();
            if (candidates.Length != 1)
            {
                throw new InvalidOperationException("Exactly one Fastboot device must be connected.");
            }

            selected = candidates[0];
        }
        else
        {
            var candidates = endpoints.Where(endpoint => MatchesUsbTarget(endpoint, target)).Take(2).ToArray();
            if (candidates.Length == 0)
            {
                throw new IOException($"No Fastboot endpoint matches target '{target}'.");
            }

            if (candidates.Length > 1)
            {
                throw new IOException($"Fastboot target '{target}' is ambiguous.");
            }

            selected = candidates[0];
        }

        var lease = Complete(_controller.OpenAsync(
            snapshot, selected.Id, DeviceSessionKind.Fastboot, cancellationToken));
        try
        {
            if (!lease.TryGetSession<FastbootSession>(out var session))
            {
                throw new InvalidOperationException("The selected device does not expose Fastboot.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return operation(session);
        }
        finally
        {
            Close(lease);
        }
    }

    /// <summary>
    /// Leases the EDL endpoint the inventory identified, hands one read transaction to the callback, and
    /// releases the lease before returning.
    /// <para>租用清单识别出的 EDL 端点，把单次只读事务交给回调，并在返回前释放租约。</para>
    /// </summary>
    /// <typeparam name="TResult">Value the callback produces. <para>回调产出的值类型。</para></typeparam>
    /// <param name="target">EDL serial or USB device key; a blank value requires exactly one candidate endpoint.
    /// <para>EDL serial 或 USB 设备键；为空时要求恰好存在一个候选端点。</para></param>
    /// <param name="operation">The read callback using the borrowed session.
    /// <para>借用会话执行的读取回调。</para></param>
    /// <param name="cancellationToken">Token threaded through discovery, leasing and the callback.
    /// <para>贯穿发现、租用与回调的令牌。</para></param>
    /// <returns>The value returned by <paramref name="operation"/>.
    /// <para>回调返回的值。</para></returns>
    public Task<TResult> RunEdlAsync<TResult>(string? target,
        Func<EdlSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
        => RunProtocolSessionAsync("edl", DeviceSessionKind.Edl, target, operation, cancellationToken);

    /// <summary>
    /// Leases the MTK endpoint the inventory identified, hands one read transaction to the callback, and
    /// releases the lease before returning; a logging-only endpoint is refused.
    /// <para>租用清单识别出的 MTK 端点，把单次只读事务交给回调，并在返回前释放租约；仅有日志接口的端点会被拒绝。</para>
    /// </summary>
    /// <param name="target">MTK serial or USB device key; a blank value requires exactly one candidate endpoint.
    /// <para>MTK serial 或 USB 设备键；为空时要求恰好存在一个候选端点。</para></param>
    /// <param name="operation"><para>借用会话执行的读取回调。</para>The read callback using the borrowed session.</param>
    /// <param name="cancellationToken"><para>贯穿发现、租用与回调的令牌。</para>Token threaded through discovery,
    /// leasing and the callback.</param>
    /// <returns><para>回调返回的值。</para>The value returned by <paramref name="operation"/>.</returns>
    public Task<TResult> RunMtkAsync<TResult>(string? target,
        Func<MtkSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
        => RunProtocolSessionAsync("mtk", DeviceSessionKind.Mtk, target, operation, cancellationToken);

    /// <summary>
    /// Leases the descriptor-identified EDL or MTK direct endpoint, hands one read transaction to
    /// the callback, and releases the lease before returning; a refused or already leased endpoint is
    /// never reopened, retried, or routed to another transport.
    /// <para>租用按描述符识别出的 EDL 或 MTK 直连端点，把单次读取事务交给回调，并在返回前释放租约；
    /// 被拒绝或已被租用的端点绝不重开、绝不重试、绝不改走其他传输。</para>
    /// </summary>
    private async Task<TResult> RunProtocolSessionAsync<TSession, TResult>(string protocol,
        DeviceSessionKind kind, string? target,
        Func<TSession, CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
        where TSession : class
    {
        ArgumentNullException.ThrowIfNull(operation);
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = Refresh(cancellationToken);
        var endpoint = SelectRoutableEndpoint(snapshot, protocol, target);
        ReleaseIfSettled(endpoint.Id, cancellationToken);
        await using var lease = await _controller.OpenAsync(snapshot, endpoint.Id, kind, cancellationToken)
            .ConfigureAwait(false);
        if (!lease.TryGetSession<TSession>(out var session))
        {
            throw new InvalidOperationException($"The leased endpoint carries no {protocol} session.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await operation(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Locates the single endpoint classified as the requested protocol that this host may drive
    /// directly; without a target it requires exactly one candidate and never guesses by enumeration
    /// order.
    /// <para>在本宿主可直接驱动、且按请求协议分类的端点中定位唯一目标；未给出目标时要求恰好存在一个
    /// 候选端点，绝不按枚举顺序猜测。</para>
    /// </summary>
    private DeviceEndpoint SelectRoutableEndpoint(DeviceSnapshot snapshot, string protocol, string? target)
    {
        var candidates = snapshot.Endpoints.Where(endpoint =>
            string.Equals(endpoint.Protocol, protocol, StringComparison.Ordinal) &&
            IsRoutableUsb(snapshot, endpoint));
        if (string.IsNullOrWhiteSpace(target))
        {
            var only = candidates.Take(2).ToArray();
            if (only.Length != 1)
            {
                throw new InvalidOperationException(
                    $"Exactly one {protocol} device must be connected, or pass its serial or device key.");
            }

            return only[0];
        }

        var matches = candidates.Where(endpoint => MatchesUsbTarget(endpoint, target)).Take(2).ToArray();
        if (matches.Length == 0)
        {
            throw new IOException($"No {protocol} endpoint matches target '{target}'.");
        }

        if (matches.Length > 1)
        {
            throw new IOException($"The {protocol} target '{target}' is ambiguous.");
        }

        return matches[0];
    }

    /// <inheritdoc/>
    public (string ServiceName, string Password, string Payload) CreateQrPairingSession()
    {
        var credentials = AdbQrPairing.GenerateCredentials();
        return (credentials.ServiceName, credentials.Password, AdbQrPairing.BuildPayload(credentials));
    }

    /// <inheritdoc/>
    public async Task<(string Route, string Address)> PairQrWirelessAsync(string serviceName, string password,
        int timeoutSeconds = 180, CancellationToken cancellationToken = default)
    {
        if (timeoutSeconds is < 1 or > MaxPairingWaitSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds),
                $"The QR pairing wait must be between 1 and {MaxPairingWaitSeconds} seconds.");
        }

        var outcome = await AdbQrPairingService.PairAsync(
            new AdbQrPairingCredentials(serviceName, password),
            progress: null,
            discoveryTimeout: TimeSpan.FromSeconds(timeoutSeconds),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        return (outcome.Route.ToString(), outcome.Address);
    }

    private const int MaxPairingWaitSeconds = 1800;

    /// <summary>
    /// Decides whether a directly routable USB endpoint is the target the caller selected, matching
    /// either the reported serial or the stable USB device key, which is also the endpoint address.
    /// <para>按 serial 或稳定 USB 设备键判断某个可直接路由的 USB 端点是否就是调用方选定的目标；
    /// 设备键同时也是端点地址。</para>
    /// </summary>
    /// <param name="endpoint"><para>The endpoint under test.</para>待匹配的端点。</param>
    /// <param name="target"><para>The caller-supplied serial or device key.</para>调用方给出的 serial 或设备键。</param>
    /// <returns><para><see langword="true"/> when this endpoint is the selected target.</para>
    /// 该端点即为所选目标时为 <see langword="true"/>。</returns>
    private static bool MatchesUsbTarget(DeviceEndpoint endpoint, string? target) =>
        !string.IsNullOrWhiteSpace(target) &&
        (string.Equals(endpoint.Serial ?? endpoint.Address, target, StringComparison.Ordinal) ||
            string.Equals(endpoint.Address, target, StringComparison.Ordinal) ||
            string.Equals(endpoint.UsbInfo?.DeviceKey, target, StringComparison.Ordinal));

    internal bool IsRoutableUsb(DeviceSnapshot snapshot, DeviceEndpoint endpoint)
        => endpoint.Source == UsbDiscoverySource.SourceName && endpoint.Route == "direct-usb" &&
            !(endpoint.Protocol == "adb" && ServerOwns(snapshot, endpoint.Serial)) &&
            !(endpoint.Protocol == "hdc" && _hdcServerAvailable());

    private static bool ServerOwns(DeviceSnapshot snapshot, string? serial)
        => snapshot.Endpoints.Any(endpoint => endpoint.Protocol == "adb" && endpoint.Route == "server" &&
            (string.IsNullOrWhiteSpace(serial) ||
                string.Equals(endpoint.Serial ?? endpoint.Address, serial, StringComparison.Ordinal)));

    internal static DeviceEndpoint SelectAdb(DeviceSnapshot snapshot, string serial)
    {
        var serverMatches = snapshot.Endpoints.Where(endpoint => endpoint.Protocol == "adb" &&
            endpoint.Route == "server" &&
            string.Equals(endpoint.Serial ?? endpoint.Address, serial, StringComparison.Ordinal))
            .Take(2).ToArray();
        if (serverMatches.Length > 1)
        {
            throw new IOException("ADB server target is ambiguous.");
        }

        if (serverMatches.Length == 1)
        {
            return serverMatches[0];
        }

        var matches = snapshot.Endpoints.Where(endpoint => endpoint.Protocol == "adb" &&
            endpoint.Source == UsbDiscoverySource.SourceName && endpoint.Route == "direct-usb" &&
            !ServerOwns(snapshot, endpoint.Serial) &&
            (string.Equals(endpoint.Serial ?? endpoint.Address, serial, StringComparison.Ordinal) ||
                string.Equals(endpoint.Address, serial, StringComparison.Ordinal)))
            .Take(2).ToArray();
        if (matches.Length != 1)
        {
            throw new IOException("ADB target is missing or ambiguous.");
        }

        return matches[0];
    }
}