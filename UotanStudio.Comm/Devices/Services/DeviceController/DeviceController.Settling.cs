using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Commands;
using UotanStudio.Comm.Devices.Settling;
using UotanStudio.Comm.Devices.Streams;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Comm's ownership of settled devices, plus the two surfaces a host may use instead of holding a lease: the command
/// port for discrete work and the stream port for the long-lived channels that cannot be commands.
/// <para>Comm 对已稳定设备的拥有关系，外加宿主可用来替代持有租约的两个面：用于离散工作的指令端口，以及用于无法
/// 作为指令的长期通道的流端口。</para>
/// </summary>
public sealed partial class DeviceController
{
    private static readonly TimeSpan CommandBorrowWait = TimeSpan.FromSeconds(5);

    private readonly Lock _settledGate = new();
    private SettledDeviceRegistry? _settled;
    private IDeviceCommandPort? _commandPort;
    private DeviceStreamPort? _streamPort;

    internal Func<DeviceSessionKind, DeviceStreamCapability>? StreamCapabilityResolver { get; set; }

    /// <summary>Devices Comm currently holds after a successful handshake, newest first.
    /// <para>Comm 在握手成功后当前持有的设备，最新在前。</para>
    /// </summary>
    /// <value>A snapshot of the settled devices; empty when none are held.
    /// <para>已稳定设备的快照；未持有任何设备时为空。</para></value>
    public IReadOnlyList<ISettledDevice> SettledDevices => _settled?.Snapshot ?? [];

    /// <summary>Submits a command to a settled device and returns its result; no lease or session crosses this
    /// boundary. <para>向已稳定设备提交指令并返回结果；没有租约或会话跨过这条边界。</para></summary>
    /// <value>The controller's command port. <para>控制器的指令端口。</para></value>
    public IDeviceCommandPort Commands => _commandPort ??= new DeviceCommandPort(this);

    /// <summary>Opens and tracks the long-lived channels a caller holds; Comm arbitrates them so concurrent streams
    /// never race on one session. <para>开启并跟踪调用方持有的长期通道；Comm 对它们仲裁，使并发的流绝不在同一会话上
    /// 相互竞争。</para></summary>
    /// <value>The controller's stream port. <para>控制器的流端口。</para></value>
    public IDeviceStreamPort Streams => _streamPort ??= new DeviceStreamPort(this);

    /// <summary>Brings a device up and takes ownership of the handshaken session, so later callers submit commands or
    /// borrow it instead of opening it again. <para>拉起设备并接管已完成握手的会话，使后续调用方提交指令或借用它而不是
    /// 重新开启。</para></summary>
    /// <param name="signal">The arrival signal to bring up. <para>要拉起的到达信号。</para></param>
    /// <param name="cancellationToken">Cancels the bring-up. <para>取消拉起。</para></param>
    /// <returns>The settled device, or <see langword="null"/> when the endpoint is not openable.
    /// <para>已稳定的设备；端点不可打开时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> is <see langword="null"/>.
    /// <para><paramref name="signal"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="NotSupportedException">No bring-up policy is registered for the protocol token.
    /// <para>该协议标记没有已注册的拉起策略。</para></exception>
    public async Task<ISettledDevice?> SettleAsync(DeviceBringUpSignal signal,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var lease = await BringUpAsync(signal, cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            return null;
        }

        var policy = DeviceBringUpPolicyRegistry.Default.Find(signal.ProtocolToken)
            ?? throw new NotSupportedException(
                "No bring-up policy is registered for protocol '" + signal.ProtocolToken + "'.");
        return Settled.Settle(lease, policy.SessionKind);
    }

    /// <summary>Releases one settled device, waiting for its outstanding claims before the transport is torn down.
    /// <para>释放一个已稳定设备，在拆除传输之前等待其未归还的认领。</para></summary>
    /// <param name="device">The device to release. <para>要释放的设备。</para></param>
    /// <param name="cancellationToken">Cancels the drain wait. <para>取消排空等待。</para></param>
    /// <returns>A task completing after the lease is gone. <para>租约消失后完成的任务。</para></returns>
    public ValueTask ReleaseSettledDeviceAsync(DeviceEndpointId device,
        CancellationToken cancellationToken = default)
        => _settled?.ReleaseAsync(device, DeviceReleaseReason.Explicit, cancellationToken) ?? ValueTask.CompletedTask;

    /// <summary>Releases one settled device only if the registry still holds that exact settlement, so a late removal of a reused endpoint never tears down a replacement device. <para>仅当注册表仍持有该次稳定条目时释放，使延后的端点移除不会误拆同端点重插后建立的新设备。</para></summary>
    /// <param name="device">The settled device instance observed by the caller. <para>调用方观测到的稳定设备条目。</para></param>
    /// <param name="cancellationToken">Cancels the drain wait. <para>取消排空等待。</para></param>
    /// <returns>A task completing after the lease is gone, or immediately when the settlement was replaced. <para>租约消失后完成的任务；稳定条目已被替换时立即完成。</para></returns>
    public ValueTask ReleaseSettledDeviceAsync(ISettledDevice device,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(device);
        return _settled?.ReleaseAsync(device, DeviceReleaseReason.Explicit, cancellationToken) ?? ValueTask.CompletedTask;
    }

    private SettledDeviceRegistry Settled
    {
        get
        {
            lock (_settledGate)
            {
                return _settled ??= new SettledDeviceRegistry();
            }
        }
    }

    /// <summary>Whether a submitted command must be refused because the device's stream capability forbids commands
    /// while a stream is open. <para>当设备的流能力禁止流开启期间执行指令时，判断已提交指令是否必须被拒绝。</para></summary>
    /// <param name="device">The device the command targets. <para>指令目标设备。</para></param>
    /// <returns><see langword="true"/> when a stream is open and the protocol disallows concurrent commands.
    /// <para>已有流开启且协议不允许并发指令时为 <see langword="true"/>。</para></returns>
    private bool CommandsBlockedByStream(DeviceEndpointId device)
        => _streamPort?.BlocksCommands(device) ?? false;

    /// <summary>Releases settled devices whose endpoint the removal watch just tore down.
    /// <para>释放移除监视刚刚拆除其端点的已稳定设备。</para>
    /// </summary>
    /// <param name="devicePath">The removed device-interface path, or <see langword="null"/> when unknown.
    /// <para>被移除的设备接口路径；未知时为 <see langword="null"/>。</para></param>
    /// <param name="deviceKey">The removed device's stable key, or <see langword="null"/> when unknown.
    /// <para>被移除设备的稳定键；未知时为 <see langword="null"/>。</para></param>
    /// <param name="reason">Why the release happens. <para>释放原因。</para></param>
    internal void ReleaseSettledForRemoval(string? devicePath, string? deviceKey, DeviceReleaseReason reason)
    {
        if (_settled is null || (devicePath is null && deviceKey is null))
        {
            return;
        }

        _settled.ReleaseWhere(
            endpoint => (devicePath is not null &&
                    string.Equals(endpoint.Usb?.Path, devicePath, StringComparison.OrdinalIgnoreCase)) ||
                (deviceKey is not null &&
                    string.Equals(endpoint.UsbInfo?.DeviceKey, deviceKey, StringComparison.Ordinal)),
            reason);
    }

    private sealed class DeviceCommandPort(DeviceController owner) : IDeviceCommandPort
    {
        public async Task<DeviceCommandResult> ExecuteAsync(DeviceCommandRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrWhiteSpace(request.Argument);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.TimeoutMs, 0);
            cancellationToken.ThrowIfCancellationRequested();

            if (owner._settled is null || !owner._settled.TryGet(request.Device, out var settled) ||
                settled is null)
            {
                return DeviceCommandResult.Failed("The device '" + request.Device.Address + "' is not settled.");
            }

            if (owner.CommandsBlockedByStream(request.Device))
            {
                return DeviceCommandResult.Failed("The device '" + request.Device.Address +
                    "' holds a stream that forbids commands.");
            }

            IDeviceBorrow borrow;
            try
            {
                borrow = settled.Borrow(CommandBorrowWait, cancellationToken);
            }
            catch (Exception error) when (error is ObjectDisposedException or TimeoutException)
            {
                return DeviceCommandResult.Failed(error.Message);
            }

            try
            {
                var lease = borrow.Lease;
                Task<DeviceCommandResult> pending;
                try
                {
                    pending = lease.Commands.EnqueueAsync(
                        DescribeCommand(request),
                        token => ExecuteOnLeaseAsync(lease, request, token),
                        cancellationToken);
                }
                catch (ObjectDisposedException error)
                {
                    return DeviceCommandResult.Failed(error.Message);
                }

                try
                {
                    return await pending.ConfigureAwait(false);
                }
                catch (OperationCanceledException error) when (error.CancellationToken != cancellationToken)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw;
                }
            }
            finally
            {
                borrow.Dispose();
            }
        }

        /// <summary>Runs one command body inside the device's FIFO slot, so a command never starts before the one
        /// submitted ahead of it is finished. <para>在设备的 FIFO 槽位内执行一条指令主体，使某条指令绝不早于其前面
        /// 提交的指令结束前开始。</para>
        /// </summary>
        /// <param name="lease">The leased device the command is bound to. <para>指令绑定的已租用设备。</para></param>
        /// <param name="request">The submitted command. <para>已提交的指令。</para></param>
        /// <param name="cancellationToken">Tied to this submission and the queue lifetime.
        /// <para>同时绑定本次提交与队列生命周期。</para></param>
        /// <returns>The captured outcome; a device without a command session yields a failed result.
        /// <para>捕获的结果；没有指令会话的设备返回失败结果。</para></returns>
        private static async Task<DeviceCommandResult> ExecuteOnLeaseAsync(DeviceLease lease,
            DeviceCommandRequest request, CancellationToken cancellationToken)
        {
            if (lease.TryGetSession<IAdbDeviceSession>(out var adb))
            {
                if (!adb.IsConnected)
                {
                    await adb.ConnectAsync(cancellationToken).ConfigureAwait(false);
                }

                var command = request.Kind is DeviceCommandKind.GetProperty
                    ? "getprop " + request.Argument
                    : request.Argument;
                var adbResult = await adb.CreateShellClient(command).ExecuteAsync(request.TimeoutMs,
                    cancellationToken).ConfigureAwait(false);
                return new DeviceCommandResult(true, adbResult.ExitCode,
                    Encoding.UTF8.GetString(adbResult.Stdout), Encoding.UTF8.GetString(adbResult.Stderr));
            }

            if (lease.TryGetSession<IHdcDeviceSession>(out var hdc))
            {
                if (!hdc.IsConnected)
                {
                    await hdc.ConnectAsync(cancellationToken).ConfigureAwait(false);
                }

                var command = request.Kind is DeviceCommandKind.GetProperty
                    ? "param get " + request.Argument
                    : request.Argument;
                cancellationToken.ThrowIfCancellationRequested();
                var hdcResult = await RunUncancellableAsync(
                    () => hdc.ExecuteCommand(command, request.TimeoutMs), cancellationToken).ConfigureAwait(false);
                return new DeviceCommandResult(true, hdcResult.ExitCode,
                    Encoding.UTF8.GetString(hdcResult.Stdout), Encoding.UTF8.GetString(hdcResult.Stderr));
            }

            return DeviceCommandResult.Failed(
                "The settled device '" + request.Device.Address + "' exposes no command session.");
        }

        /// <summary>Runs one synchronous protocol call without holding the queue slot hostage to a cancelled
        /// submitter, while still keeping that slot until the call has really returned.
        /// <para>执行一次同步协议调用：既不因提交方取消而提前释放队列槽位，又让取消立即回传给提交方。</para>
        /// </summary>
        /// <typeparam name="T">The protocol result type. <para>协议结果类型。</para></typeparam>
        /// <param name="call">The synchronous protocol call. <para>同步协议调用。</para></param>
        /// <param name="cancellationToken">Cancels the submitter's wait, not the device exchange.
        /// <para>取消提交方的等待，而不是设备交互。</para></param>
        /// <returns>The call's result. <para>调用的结果。</para></returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signalled.
        /// <para><paramref name="cancellationToken"/> 已触发。</para></exception>
        private static async Task<T> RunUncancellableAsync<T>(Func<T> call, CancellationToken cancellationToken)
        {
            var running = Task.Run(call, CancellationToken.None);
            try
            {
                return await running.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await running.ConfigureAwait(false);
                }
                catch
                {
                }

                throw;
            }
        }

        /// <summary>Renders the queue label for one submission without echoing its argument.
        /// <para>为一次提交渲染队列标签，且不回显其参数。</para>
        /// </summary>
        /// <param name="request">The submitted command. <para>已提交的指令。</para></param>
        /// <returns>A short label naming the kind and the exact endpoint. <para>给出指令类型与精确端点的简短标签。</para></returns>
        private static string DescribeCommand(DeviceCommandRequest request)
            => request.Kind + " '" + request.Device.Address + "'";
    }

    private sealed class DeviceStreamPort(DeviceController owner) : IDeviceStreamPort
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<DeviceEndpointId, List<long>> _open = [];
        private readonly HashSet<DeviceEndpointId> _commandForbidden = [];
        private long _nextStreamId;

        /// <summary>Whether an open stream on <paramref name="device"/> forbids commands. A device is counted only
        /// while its capability denies concurrent commands and at least one such stream is still open.
        /// <para>判断 <paramref name="device"/> 上已开启的流是否禁止指令。仅当设备能力拒绝并发指令且至少一条此类流
        /// 仍然开启时才计入。</para></summary>
        /// <param name="device">The device to inspect. <para>要检查的设备。</para></param>
        /// <returns><see langword="true"/> while commands must be refused. <para>必须拒绝指令时为
        /// <see langword="true"/>。</para></returns>
        internal bool BlocksCommands(DeviceEndpointId device)
        {
            lock (_gate)
            {
                return _commandForbidden.Contains(device);
            }
        }

        public IReadOnlyList<long> ActiveStreams(DeviceEndpointId device)
        {
            lock (_gate)
            {
                return _open.TryGetValue(device, out var list) ? [.. list] : [];
            }
        }

        public async Task<IDeviceStreamSession> OpenStreamAsync(DeviceStreamRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            if (owner._settled is null || !owner._settled.TryGet(request.Device, out var settled) ||
                settled is null)
            {
                throw new DeviceStreamNotSupportedException(
                    "The device '" + request.Device.Address + "' is not settled.");
            }

            var capability = owner.StreamCapabilityResolver?.Invoke(settled.Kind)
                ?? DeviceStreamCapability.For(settled.Kind);
            if (capability.MaxConcurrent == 0 || !capability.Kinds.Contains(request.Kind))
            {
                throw new DeviceStreamNotSupportedException(
                    "The protocol '" + (settled.Endpoint.Protocol ?? settled.Kind.ToString()) +
                    "' offers no " + request.Kind + " stream.");
            }

            long streamId;
            lock (_gate)
            {
                if (!_open.TryGetValue(request.Device, out var list))
                {
                    list = [];
                    _open.Add(request.Device, list);
                }

                if (list.Count >= capability.MaxConcurrent)
                {
                    throw new DeviceStreamCapacityException(
                        "The device '" + request.Device.Address + "' already holds " + list.Count + " streams.");
                }

                streamId = ++_nextStreamId;
                list.Add(streamId);
                if (!capability.AllowsCommandsDuringStream)
                {
                    _commandForbidden.Add(request.Device);
                }
            }

            IDeviceBorrow? borrow = null;
            try
            {
                borrow = settled.Borrow(TimeSpan.FromSeconds(5), cancellationToken);
                var lease = borrow.Lease;
                Stream stream;
                if (lease.TryGetSession<IAdbDeviceSession>(out var adb))
                {
                    if (!adb.IsConnected)
                    {
                        adb.Connect();
                    }

                    stream = adb.OpenServiceStream(AdbServiceFor(request));
                }
                else if (lease.TryGetSession<IHdcDeviceSession>(out var hdc))
                {
                    if (!hdc.IsConnected)
                    {
                        await hdc.ConnectAsync(cancellationToken).ConfigureAwait(false);
                    }

                    if (!lease.TryGetSession<UotanStudio.Comm.Protocols.Hdc.HdcSession>(out var hdcSession))
                    {
                        throw new DeviceStreamNotSupportedException(
                            "The settled device '" + request.Device.Address + "' exposes no HDC channel.");
                    }

                    stream = new HdcChannelStream(hdcSession.OpenChannel(HdcServiceFor(request)));
                }
                else
                {
                    throw new DeviceStreamNotSupportedException(
                        "The settled device '" + request.Device.Address + "' exposes no streamable session.");
                }

                return new OwnedStreamSession(owner, request.Device, streamId, request.Kind, stream, borrow,
                    () => Unregister(request.Device, streamId));
            }
            catch
            {
                borrow?.Dispose();
                Unregister(request.Device, streamId);
                throw;
            }
        }

        private static string AdbServiceFor(DeviceStreamRequest request) => request.Kind switch
        {
            DeviceStreamKind.Logcat => "shell:logcat -v threadtime",
            DeviceStreamKind.FileTransfer => "sync:",
            DeviceStreamKind.ScrcpyHandoff => "localabstract:scrcpy",
            _ => "shell:" + (request.Argument ?? string.Empty),
        };

        private static string HdcServiceFor(DeviceStreamRequest request) => request.Kind switch
        {
            DeviceStreamKind.Logcat => "shell:logcat",
            _ => "shell:" + (request.Argument ?? string.Empty),
        };

        private void Unregister(DeviceEndpointId device, long streamId)
        {
            lock (_gate)
            {
                if (_open.TryGetValue(device, out var list))
                {
                    list.Remove(streamId);
                    if (list.Count == 0)
                    {
                        _open.Remove(device);
                        _commandForbidden.Remove(device);
                    }
                }
            }
        }
    }

    private sealed class OwnedStreamSession(DeviceController owner, DeviceEndpointId device, long streamId,
        DeviceStreamKind kind, Stream stream, IDeviceBorrow borrow, Action onClosed) : IDeviceStreamSession
    {
        private readonly TaskCompletionSource<int> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _disposed;

        public DeviceEndpointId Device => device;

        public long StreamId => streamId;

        public DeviceStreamKind Kind => kind;

        public Stream Input => stream;

        public Stream Output => stream;

        public Task<int> Completion => _completion.Task;

        public void Resize(ushort columns, ushort rows)
            => throw new DeviceStreamNotSupportedException(
                "This channel carries no pseudo-terminal, so it cannot be resized.");

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                onClosed();
                borrow.Dispose();
                _completion.TrySetResult(-1);
                _ = owner;
            }
        }
    }
}