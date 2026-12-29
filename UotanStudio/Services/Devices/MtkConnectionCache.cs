using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Transports.Serial;

namespace UotanStudio.Services.Devices;

internal sealed class MtkConnectionCache(
    Func<DetectedDevice, CancellationToken, Task<DeviceLease>> open,
    Action changed,
    Func<UsbDeviceInfo, int, CancellationToken, Task<DeviceLease?>>? vcomOpen = null,
    Func<DeviceLease, bool>? leaseIsCurrent = null,
    Func<UsbDeviceInfo, string?>? portResolver = null) : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private bool _disposed;

    internal Func<DeviceLease, Task>? ReleaseDevice { get; set; }

    private Task ReleaseAsync(DeviceLease lease)
        => ReleaseDevice is { } releaseDevice ? releaseDevice(lease) : lease.DisposeAsync().AsTask();

    private void ReleaseLease(DeviceLease? lease)
    {
        if (lease is null)
        {
            return;
        }

        if (ReleaseDevice is { } releaseDevice)
        {
            releaseDevice(lease).GetAwaiter().GetResult();
            return;
        }

        lease.Dispose();
    }

    private const string PortKeyPrefix = "port:";

    private const string ArrivalKeyPrefix = "arrival:";

    private const int HandshakeJoinBudgetMs = 8_000;

    internal Func<DeviceLease, bool>? LeaseCurrentProbe { get; set; }

    private sealed class Entry
    {
        internal readonly SemaphoreSlim Operation = new(1, 1);
        internal DeviceLease? Parked;
        internal long ParkedAtMilliseconds;
        internal volatile bool Removed;
    }

    private const long ParkedLeaseIdleLimitMilliseconds = 60_000;

    private static void Park(Entry entry, DeviceLease lease)
    {
        entry.Parked = lease;
        Volatile.Write(ref entry.ParkedAtMilliseconds, Environment.TickCount64);
    }

    private static DeviceLease? TakeParked(Entry entry)
    {
        var lease = entry.Parked;
        if (lease is null)
        {
            return null;
        }

        entry.Parked = null;
        Volatile.Write(ref entry.ParkedAtMilliseconds, 0);
        return lease;
    }

    private static void ClearParked(Entry entry)
    {
        entry.Parked = null;
        Volatile.Write(ref entry.ParkedAtMilliseconds, 0);
    }

    /// <summary>Extracts the serial port name a lease's MTK session runs on, or null for non-serial transports.
    /// <para>提取租约 MTK 会话所在的串口名；非串口传输时为 null。</para></summary>
    private static string? LeasePortName(DeviceLease lease) =>
        lease.TryGetSession<MtkSession>(out var session) && session.Transport is SerialTransport serial
            ? serial.PortName
            : null;

    private static string PortKey(string portName) => string.Concat(PortKeyPrefix, portName);

    private bool LeaseIsLive(DeviceLease lease)
    {
        if (!lease.TryGetSession<MtkSession>(out var session) || !session.IsConnected)
        {
            return false;
        }

        var probe = leaseIsCurrent ?? LeaseCurrentProbe;
        return probe is null || probe(lease);
    }

    internal async Task<DeviceLease> HandshakeAsync(DetectedDevice device, CancellationToken cancellationToken,
        UsbDeviceInfo? usbInfo = null)
    {
        var entry = GetEntry(device);
        if (!await entry.Operation.WaitAsync(HandshakeJoinBudgetMs, cancellationToken).ConfigureAwait(false))
        {
            return await open(device, cancellationToken).ConfigureAwait(false);
        }
        try
        {
            ObjectDisposedException.ThrowIf(_disposed || entry.Removed, this);
            if (entry.Parked is { } parked && !LeaseIsLive(parked))
            {
                await ReleaseAsync(entry.Parked).ConfigureAwait(false);
                ClearParked(entry);
            }
            if (entry.Parked is null
                && await TryAdoptCoveringLeaseAsync(entry, usbInfo ?? device.Endpoint?.UsbInfo)
                    .ConfigureAwait(false) is not null)
            {
                Publish();
            }
            if (entry.Parked is null)
            {
                var initialized = await OpenInitializedAsync(device, usbInfo ?? device.Endpoint?.UsbInfo, null,
                    cancellationToken).ConfigureAwait(false);
                Park(entry, initialized);
                Publish();
            }

            if (entry.Parked is { } parkedLease && RequireSession(parkedLease).State == MtkSessionState.Created)
            {
                var session = RequireSession(parkedLease);
                try
                {
                    await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (MtkProtocolException error)
                    when (IsBootHandshakeNotSynchronized(error)
                        && IsBootRom(parkedLease, usbInfo ?? device.Endpoint?.UsbInfo))
                {
                    ClearParked(entry);
                    await ReleaseAsync(parkedLease).ConfigureAwait(false);
                    var recovered = await OpenRelaxedOrAdoptCommandModeAsync(device,
                        () => ObjectDisposedException.ThrowIf(entry.Removed, this),
                        cancellationToken).ConfigureAwait(false);
                    Park(entry, recovered);
                    Publish();
                }
            }

            return entry.Parked
                ?? throw new InvalidOperationException("MTK handshake did not obtain a lease.");
        }
        catch
        {
            await DisposeParkedAsync(entry).ConfigureAwait(false);
            Publish();
            throw;
        }
        finally
        {
            Release(entry);
        }
    }

    private static bool IsBootRomEndpoint(UsbDeviceInfo? usbInfo) =>
        usbInfo is not null && MtkModeClassifier.Classify(usbInfo).Mode == MtkUsbMode.BootRom;

    private static bool IsBootRom(DeviceLease lease, UsbDeviceInfo? usbInfo)
    {
        if (lease.TryGetSession<MtkSession>(out var session) && session.DiscoveredUsbMode is { } classification)
        {
            return classification.Mode == MtkUsbMode.BootRom;
        }

        return IsBootRomEndpoint(usbInfo);
    }

    private static bool IsBootHandshakeNotSynchronized(Exception error) =>
        error is MtkProtocolException { FailureKind: MtkProtocolFailureKind.BootHandshakeNotSynchronized };

    /// <summary>
    /// Opens a fresh lease and runs its standard boot handshake. Only a Boot ROM endpoint whose handshake did not
    /// synchronize retries with the relaxed handshake and then command-mode adoption; every failed attempt releases
    /// its own lease before the next attempt starts, and only a successfully initialized lease is returned.
    /// <para>打开新租约并运行标准 boot 握手。仅对握手未同步的 Boot ROM 端点先以宽松握手重试，再以命令模式接管重试；
    /// 每次失败都在下一次尝试开始前释放自身租约，只返回成功初始化的租约。</para>
    /// </summary>
    private async Task<DeviceLease> OpenInitializedAsync(DetectedDevice device, UsbDeviceInfo? usbInfo,
        Action? validateOpened, CancellationToken cancellationToken)
    {
        var lease = await open(device, cancellationToken).ConfigureAwait(false);
        try
        {
            validateOpened?.Invoke();
            await RequireSession(lease).InitializeAsync(cancellationToken).ConfigureAwait(false);
            return lease;
        }
        catch (MtkProtocolException error)
            when (IsBootHandshakeNotSynchronized(error) && IsBootRom(lease, usbInfo))
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
            throw;
        }

        return await OpenRelaxedOrAdoptCommandModeAsync(device, validateOpened, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reopens a fresh lease for the relaxed boot handshake and, if that also fails to synchronize, releases it and
    /// reopens once more to adopt an already-running command-mode session.
    /// <para>为新租约重新打开设备以运行宽松 boot 握手；若仍未能同步，则释放它并再次重开，以接管已处于命令模式的会话。</para>
    /// </summary>
    private async Task<DeviceLease> OpenRelaxedOrAdoptCommandModeAsync(DetectedDevice device,
        Action? validateOpened, CancellationToken cancellationToken)
    {
        var lease = await open(device, cancellationToken).ConfigureAwait(false);
        try
        {
            validateOpened?.Invoke();
            var session = RequireSession(lease);
            if (session.State == MtkSessionState.Created)
            {
                session.RequestRelaxedBootHandshake();
            }

            await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
            return lease;
        }
        catch (MtkProtocolException error) when (IsBootHandshakeNotSynchronized(error))
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
            throw;
        }

        var adopted = await open(device, cancellationToken).ConfigureAwait(false);
        try
        {
            validateOpened?.Invoke();
            await RequireSession(adopted).AdoptCommandModeAsync(cancellationToken).ConfigureAwait(false);
            return adopted;
        }
        catch
        {
            await ReleaseAsync(adopted).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Handshakes a VCOM-bound preloader directly from its USB descriptors, parking the resulting lease for the
    /// next operation. This bypasses the USB inventory walk that a short-lived preloader cannot survive.
    /// <para>直接从 USB 描述符在 VCOM 绑定的 preloader 上握手，并把结果租约暂存给下一次操作。
    /// 这绕过了短暂 preloader 无法承受的 USB 清单遍历。</para>
    /// </summary>
    internal async Task<DeviceLease?> HandshakeVcomAsync(UsbDeviceInfo info, DetectedDevice device,
        int baudRate, CancellationToken cancellationToken)
    {
        if (vcomOpen is null)
        {
            return null;
        }

        if (portResolver?.Invoke(info) is { } port)
        {
            return await HandshakePortAsync(port, ct => vcomOpen(info, baudRate, ct), cancellationToken)
                .ConfigureAwait(false);
        }

        var entry = GetEntry(device);
        if (!await entry.Operation.WaitAsync(HandshakeJoinBudgetMs, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }
        try
        {
            ObjectDisposedException.ThrowIf(_disposed || entry.Removed, this);
            if (entry.Parked is null)
            {
                var opened = await vcomOpen(info, baudRate, cancellationToken).ConfigureAwait(false);
                if (opened is null)
                {
                    return null;
                }

                Park(entry, opened);
                Publish();
            }
            return entry.Parked;
        }
        catch
        {
            await DisposeParkedAsync(entry).ConfigureAwait(false);
            Publish();
            throw;
        }
        finally
        {
            Release(entry);
        }
    }
    /// <summary>
    /// Handshakes a bare serial port the moment a watcher reports it and parks the resulting lease under the
    /// port key. The open delegate owns the whole open-and-handshake exchange; the cache only serializes the
    /// port and preserves the result, so a preloader whose port appears for a few seconds keeps its completed
    /// handshake for every later device-keyed consumer.
    /// <para>在监视器上报裸串口名的瞬间握手该端口，并把结果租约以端口键暂存。打开委托负责完整的打开与握手
    /// 交换；缓存只负责串口的串行化并保留结果，使端口只出现数秒的 preloader 为后续所有按设备键消费的调用方
    /// 保留已完成的握手。</para>
    /// </summary>
    /// <param name="portName">The exact port the watcher observed. <para>监视器观测到的确切端口名。</para></param>
    /// <param name="openPort">Opens and handshakes the port, returning the live lease or
    /// <see langword="null"/> when the open could not take the port.
    /// <para>打开并握手该端口，返回在线租约；无法取得端口时返回 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Cancellation for the open and handshake.
    /// <para>取消打开与握手。</para></param>
    /// <returns>The parked lease, or <see langword="null"/> when another handshake already owns the port or the
    /// open delegate yielded nothing. <para>已暂存的租约；另一个握手已占用该端口或打开委托未返回租约时为
    /// <see langword="null"/>。</para></returns>
    internal async Task<DeviceLease?> HandshakePortAsync(string portName,
        Func<CancellationToken, Task<DeviceLease?>> openPort, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portName);
        ArgumentNullException.ThrowIfNull(openPort);
        var entry = GetEntryByKey(PortKey(portName));
        if (!await entry.Operation.WaitAsync(HandshakeJoinBudgetMs, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            ObjectDisposedException.ThrowIf(_disposed || entry.Removed, this);
            if (entry.Parked is { } parked && !LeaseIsLive(parked))
            {
                await ReleaseAsync(parked).ConfigureAwait(false);
                ClearParked(entry);
            }
            if (entry.Parked is null)
            {
                var opened = await openPort(cancellationToken).ConfigureAwait(false);
                if (opened is null)
                {
                    return null;
                }

                Park(entry, opened);
                Publish();
            }

            return entry.Parked;
        }
        catch
        {
            await DisposeParkedAsync(entry).ConfigureAwait(false);
            Publish();
            throw;
        }
        finally
        {
            Release(entry);
        }
    }

    /// <summary>
    /// Parks a lease an arrival path handshook outside the cache, keyed by the lease's own serial port when it
    /// is a serial session so device-keyed consumers can adopt it, or by the caller's fallback key otherwise.
    /// <para>暂存某条到达路径在缓存之外握手的租约：串口会话按其自身串口名作键，使按设备键消费的调用方可以
    /// 接管；其余按调用方给定的回退键暂存。</para>
    /// </summary>
    /// <param name="lease">The handshaken lease to preserve. <para>要保留的已完成握手的租约。</para></param>
    /// <param name="fallbackKey">The key used when the lease carries no serial port.
    /// <para>租约不带串口时使用的键。</para></param>
    /// <param name="cancellationToken">Cancels the wait for a running handshake on the same key.
    /// <para>取消对同键上正在运行的握手的等待。</para></param>
    internal async Task ParkArrivalLeaseAsync(DeviceLease lease, string fallbackKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackKey);
        var key = LeasePortName(lease) is { } portName ? PortKey(portName) : string.Concat(ArrivalKeyPrefix, fallbackKey);
        var entry = GetEntryByKey(key);
        if (!await entry.Operation.WaitAsync(HandshakeJoinBudgetMs, cancellationToken).ConfigureAwait(false))
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
            return;
        }

        try
        {
            ObjectDisposedException.ThrowIf(_disposed || entry.Removed, this);
            if (entry.Parked is { } parked)
            {
                ClearParked(entry);
                await ReleaseAsync(parked).ConfigureAwait(false);
            }
            Park(entry, lease);
            Publish();
        }
        catch
        {
            await ReleaseAsync(lease).ConfigureAwait(false);
            throw;
        }
        finally
        {
            Release(entry);
        }
    }

    /// <summary>
    /// Moves a live parked lease that covers the USB endpoint into the caller's entry. The automatic arrival paths
    /// park under port or arrival keys this cache cannot derive from a <see cref="DetectedDevice"/> key alone;
    /// adoption is what makes a completed handshake consumable without opening a second lease that the operating
    /// system then reports busy.
    /// <para>把覆盖该 USB 端点的在线暂存租约移入调用方条目。自动到达路径以端口键或到达键暂存，仅凭
    /// <see cref="DetectedDevice"/> 键无法找到它们；正是接管让已完成的握手可被消费，而不是再打开一个
    /// 会被操作系统报忙的租约。</para>
    /// </summary>
    /// <param name="entry">The entry to adopt into. <para>要接收到其中的条目。</para></param>
    /// <param name="info">The USB descriptors of the endpoint a lease is wanted for, or null when unknown.
    /// <para>需要租约的端点的 USB 描述符；未知时为 null。</para></param>
    /// <returns>The adopted live lease, or <see langword="null"/> when no parked lease covers the endpoint.
    /// <para>被接管的在线租约；没有暂存租约覆盖该端点时为 <see langword="null"/>。</para></returns>
    private async Task<DeviceLease?> TryAdoptCoveringLeaseAsync(Entry entry, UsbDeviceInfo? info)
    {
        if (entry.Parked is not null || info is null)
        {
            return null;
        }

        string? portName = null;
        try
        {
            portName = portResolver?.Invoke(info);
        }
        catch (Exception)
        {
            portName = null;
        }

        List<(Entry Source, DeviceLease Lease)> matches = [];
        lock (_gate)
        {
            foreach (var (key, candidate) in _entries)
            {
                if (ReferenceEquals(candidate, entry) || candidate.Parked is not { } parked)
                {
                    continue;
                }

                if (Covers(parked, key, info, portName))
                {
                    matches.Add((candidate, parked));
                }
            }
        }

        foreach (var (source, _) in matches)
        {
            if (!source.Operation.Wait(0))
            {
                continue;
            }

            try
            {
                if (source.Parked is not { } lease)
                {
                    continue;
                }

                TakeParked(source);
                if (LeaseIsLive(lease))
                {
                    Park(entry, lease);
                    return lease;
                }

                await ReleaseAsync(lease).ConfigureAwait(false);
            }
            finally
            {
                Release(source);
            }
        }

        return null;
    }

    /// <summary>Reports whether a parked lease belongs to the same physical endpoint the caller is about to open.
    /// <para>报告暂存租约是否属于调用方即将打开的同一物理端点。</para></summary>
    /// <remarks>Matching runs from the strongest evidence down: the exact serial port, the exact USB device path,
    /// and vid/pid together with an equal serial. A vid/pid pair alone is never enough to adopt a lease.
    /// <para>按证据强度递减匹配：精确串口、精确 USB 设备路径，以及 VID/PID 加相同序列号。仅凭 VID/PID 一对值
    /// 绝不足以接管租约。</para></remarks>
    private bool Covers(DeviceLease lease, string leaseKey, UsbDeviceInfo? info, string? portName)
    {
        if (portName is not null && leaseKey.StartsWith(PortKeyPrefix, StringComparison.Ordinal)
            && string.Equals(leaseKey[PortKeyPrefix.Length..], portName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (info is null)
        {
            return false;
        }

        var leaseInfo = lease.Endpoint.UsbInfo;
        if (leaseInfo is not null)
        {
            if (!string.IsNullOrEmpty(info.DevicePath) && !string.IsNullOrEmpty(leaseInfo.DevicePath)
                && string.Equals(leaseInfo.DevicePath, info.DevicePath, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !string.IsNullOrEmpty(info.SerialNumber)
                && string.Equals(leaseInfo.SerialNumber, info.SerialNumber, StringComparison.Ordinal)
                && leaseInfo.VendorId == info.VendorId
                && leaseInfo.ProductId == info.ProductId;
        }

        return false;
    }

    internal async Task<TResult> RunAsync<TResult>(DetectedDevice device,
        Func<MtkSession, Task<TResult>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var entry = GetEntry(device);
        await entry.Operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        DeviceLease? lease = null;
        var succeeded = false;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed || entry.Removed, this);
            lease = TakeParked(entry);
            if (lease is not null && !LeaseIsLive(lease))
            {
                await ReleaseAsync(lease).ConfigureAwait(false);
                lease = null;
            }
            lease ??= await TryAdoptCoveringLeaseAsync(entry, device.Endpoint?.UsbInfo).ConfigureAwait(false);
            if (lease is not null)
            {
                _ = TakeParked(entry);
            }

            MtkSession session;
            if (lease is not null)
            {
                ObjectDisposedException.ThrowIf(entry.Removed, this);
                session = RequireSession(lease);
                if (session.State == MtkSessionState.Created)
                {
                    try
                    {
                        await session.InitializeAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (MtkProtocolException error)
                        when (IsBootHandshakeNotSynchronized(error)
                            && IsBootRom(lease, device.Endpoint?.UsbInfo))
                    {
                        await ReleaseAsync(lease).ConfigureAwait(false);
                        lease = null;
                        lease = await OpenRelaxedOrAdoptCommandModeAsync(device,
                            () => ObjectDisposedException.ThrowIf(entry.Removed, this),
                            cancellationToken).ConfigureAwait(false);
                        session = RequireSession(lease);
                    }
                }
            }
            else
            {
                lease = await OpenInitializedAsync(device, device.Endpoint?.UsbInfo,
                    () => ObjectDisposedException.ThrowIf(entry.Removed, this), cancellationToken).ConfigureAwait(false);
                session = RequireSession(lease);
            }

            var result = await operation(session).ConfigureAwait(false);
            succeeded = true;
            return result;
        }
        finally
        {
            try
            {
                if (lease is not null)
                {
                    if (succeeded && !entry.Removed
                        && RequireSession(lease).State is MtkSessionState.Bootloader or MtkSessionState.LegacyIoTStorageReady
                        && LeaseIsLive(lease))
                    {
                        Park(entry, lease);
                    }
                    else
                    {
                        await ReleaseAsync(lease).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                Release(entry);
            }
        }
    }

    private Entry GetEntry(DetectedDevice device)
    {
        if (device.Protocol != DeviceProtocolKind.Mtk)
        {
            throw new ArgumentException("An MTK endpoint is required.", nameof(device));
        }

        return GetEntryByKey(device.Key);
    }

    private Entry GetEntryByKey(string key)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_entries.TryGetValue(key, out var entry))
            {
                entry = new Entry();
                _entries.Add(key, entry);
            }

            return entry;
        }
    }

    /// <summary>Notifies subscribers that a parked handshake state changed. <para>暂存握手状态变化时通知订阅方。</para></summary>
    private void Publish()
    {
        if (!_disposed)
        {
            changed();
        }
    }

    /// <summary>
    /// Returns the identity a parked handshake already captured, without opening a session or exchanging bytes.
    /// <para>返回已暂存握手捕获的身份，不打开会话、不交换任何字节。</para>
    /// </summary>
    internal MtkDeviceInfo? GetParkedDeviceInfo(DetectedDevice device)
    {
        var info = device.Endpoint?.UsbInfo;
        var portName = device.BoundSerialPort;
        if (portName is null && info is not null)
        {
            try { portName = portResolver?.Invoke(info); }
            catch (Exception) { portName = null; }
        }

        List<DeviceLease> candidates = [];
        lock (_gate)
        {
            if (_entries.TryGetValue(device.Key, out var direct) && direct.Parked is { } directLease)
            {
                candidates.Add(directLease);
            }

            foreach (var (key, entry) in _entries)
            {
                if (entry.Parked is not { } parked || candidates.Contains(parked))
                {
                    continue;
                }

                if (Covers(parked, key, info, portName))
                {
                    candidates.Add(parked);
                }
            }
        }

        foreach (var lease in candidates)
        {
            if (LeaseIsLive(lease) && lease.TryGetSession<MtkSession>(out var session) &&
                session.DeviceInfo is { } identity)
            {
                return identity;
            }
        }

        return null;
    }

    private MtkSession RequireSession(DeviceLease lease)
        => lease.TryGetSession<MtkSession>(out var session)
            ? session : throw new IOException("The endpoint has no MTK session.");

    private async Task DisposeParkedAsync(Entry entry)
    {
        var parked = entry.Parked;
        ClearParked(entry);
        if (parked is not null)
        {
            await ReleaseAsync(parked).ConfigureAwait(false);
        }
    }

    private void Release(Entry entry)
    {
        try
        {
            if (entry.Removed)
            {
                var parked = entry.Parked;
                ClearParked(entry);
                ReleaseLease(parked);
            }
        }
        finally
        {
            entry.Operation.Release();
        }
    }

    internal void RemovePort(string port)
    {
        Entry? entry;
        lock (_gate)
        {
            if (!_entries.Remove(PortKey(port), out entry))
            {
                return;
            }
            entry.Removed = true;
        }
        if (entry.Operation.Wait(0))
        {
            Release(entry);
        }
    }

    /// <summary>Forgets every device that is not in <paramref name="keys"/>, disposing the leases they still
    /// hold, and reclaims parked leases that have gone idle.
    /// <para>忘记不在 <paramref name="keys"/> 中的所有设备并释放其仍持有的租约，同时回收已空闲的暂存租约。</para>
    /// </summary>
    /// <param name="keys">The device keys observed by the latest scan. <para>最新扫描观测到的设备键。</para></param>
    /// <param name="removePortEntries">Also removes the port-keyed entries; only a full teardown passes true,
    /// because a live port lease may still hold a handshake window its device has not appeared in a scan for yet.
    /// <para>是否同时移除端口键条目；只有整体拆除才传 true，因为在线的端口租约可能仍持有握手窗口，
    /// 而其设备尚未出现在任何扫描中。</para></param>
    internal void RetainDevices(IReadOnlySet<string> keys, bool removePortEntries = false)
    {
        List<Entry> removed = [];
        List<Entry> idle = [];
        var now = Environment.TickCount64;
        lock (_gate)
        {
            foreach (var (key, entry) in _entries.ToArray())
            {
                if (key.StartsWith(PortKeyPrefix, StringComparison.Ordinal)
                    || key.StartsWith(ArrivalKeyPrefix, StringComparison.Ordinal))
                {
                    if (removePortEntries)
                    {
                        entry.Removed = true;
                        _entries.Remove(key);
                        removed.Add(entry);
                        continue;
                    }

                    if (entry.Parked is not null
                        && now - Volatile.Read(ref entry.ParkedAtMilliseconds) >= ParkedLeaseIdleLimitMilliseconds)
                    {
                        idle.Add(entry);
                    }
                    continue;
                }

                if (!keys.Contains(key))
                {
                    entry.Removed = true;
                    _entries.Remove(key);
                    removed.Add(entry);
                }
                else if (entry.Parked is not null
                    && now - Volatile.Read(ref entry.ParkedAtMilliseconds) >= ParkedLeaseIdleLimitMilliseconds)
                {
                    idle.Add(entry);
                }
            }
        }
        foreach (var entry in removed)
        {
            if (entry.Operation.Wait(0))
            {
                Release(entry);
            }
        }
        foreach (var entry in idle)
        {
            ReclaimIdleParkedLease(entry);
        }
    }

    private void ReclaimIdleParkedLease(Entry entry)
    {
        if (!entry.Operation.Wait(0))
        {
            return;
        }

        try
        {
            if (entry.Removed)
            {
                var abandoned = entry.Parked;
                ClearParked(entry);
                ReleaseLease(abandoned);
                return;
            }

            var parked = entry.Parked;
            if (parked is null
                || Environment.TickCount64 - Volatile.Read(ref entry.ParkedAtMilliseconds) < ParkedLeaseIdleLimitMilliseconds)
            {
                return;
            }

            ClearParked(entry);
            ReleaseLease(parked);
        }
        finally
        {
            entry.Operation.Release();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
        RetainDevices(new HashSet<string>(StringComparer.Ordinal), removePortEntries: true);
    }
}