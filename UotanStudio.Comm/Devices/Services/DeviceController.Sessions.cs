using System.Globalization;
using System.IO.Ports;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Diagnostics;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Services;

public sealed partial class DeviceController
{
    /// <summary>Leases the exact endpoint and builds the requested protocol session on top of the opened transport.
    /// <para>租用精确端点，并在已打开的传输之上构建所请求的协议会话。</para>The kind selects only the session factory; route decisions and identity validation happened in discovery and the transport opener, and a factory failure never falls back to another route.<para>会话类型仅选择会话工厂；路由决策与身份校验已在发现和传输开启阶段完成， 工厂失败绝不会回退到其他路由。</para></summary>
    /// <param name="snapshot">The live snapshot the endpoint was taken from; a stale snapshot is rejected.
    /// <para>端点所来自的当前快照；过期快照会被拒绝。</para></param>
    /// <param name="id">Exact endpoint identity to lease.<para>待租用的精确端点身份。</para></param>
    /// <param name="kind">Session kind selecting the protocol factory.
    /// <para>用于选择协议工厂的会话类型。</para></param>
    /// <param name="cancellationToken">Cancels the open before the transport is acquired; a leased endpoint is released on cancellation.
    /// <para>在传输取得之前取消开启；取消时已租用的端点会被归还。</para></param>
    /// <returns>The lease owning the transport and the built session.
    /// <para>持有传输与已构建会话的租约。</para></returns>
    /// <exception cref="InvalidOperationException">The snapshot is stale, the endpoint is already leased, or the opener returned no transport.
    /// <para>快照过期、端点已被租用，或开启器未返回传输。</para></exception>
    /// <exception cref="KeyNotFoundException">The endpoint is not present in the snapshot.
    /// <para>快照中不存在该端点。</para></exception>
    /// <exception cref="NotSupportedException">No session factory is registered for <paramref name="kind"/>.
    /// <para>未为 <paramref name="kind"/> 注册会话工厂。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed.
    /// <para>控制器已被释放。</para></exception>
    public async Task<DeviceLease> OpenAsync(DeviceSnapshot snapshot, DeviceEndpointId id,
        DeviceSessionKind kind, CancellationToken cancellationToken = default)
    {
        var (endpoint, transport, generation) = await OpenTransportAsync(snapshot, id, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_factories.TryGetValue(kind, out var factory))
            {
                throw new NotSupportedException($"No session factory is registered for {kind} sessions.");
            }

            var session = await factory.CreateAsync(endpoint, transport, cancellationToken).ConfigureAwait(false);
            return RegisterLease(endpoint, transport, session, id, generation);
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

    /// <summary>Opens the USB device by its stable key and leases it with the requested protocol session; returns null when the key cannot be opened. The server-ownership guard fails closed inside the native open, and sessions are built only for the protocol observed on the endpoint.
    /// <para>按稳定键打开 USB 设备并以指定协议会话租用，键无法打开时返回 null。server 所有权守卫在原生打开内部失败即关闭，且仅对端点上观测到的协议构建会话。</para></summary>
    /// <param name="deviceKey">Nonempty stable device key of the physical node to open.
    /// <para>待打开物理节点的非空稳定设备键。</para></param>
    /// <param name="kind">Session kind selecting the protocol factory.
    /// <para>用于选择协议工厂的会话类型。</para></param>
    /// <param name="cancellationToken">Checked before opening and passed to the session factory.
    /// <para>开启前检查，并传递给会话工厂。</para></param>
    /// <returns>The lease, or <see langword="null"/> when no device matches the key.
    /// <para>租约；没有设备匹配该键时返回 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="deviceKey"/> is null, empty, or whitespace.
    /// <para><paramref name="deviceKey"/> 为 null、空白或仅含空白字符。</para></exception>
    /// <exception cref="NotSupportedException">The controller has no communication kit, or no factory is registered for <paramref name="kind"/>.
    /// <para>控制器没有通信套件，或未为 <paramref name="kind"/> 注册工厂。</para></exception>
    /// <exception cref="InvalidOperationException">The synthesized endpoint is already leased.
    /// <para>合成的端点已被租用。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed.
    /// <para>控制器已被释放。</para></exception>
    public Task<DeviceLease?> OpenLeaseByKeyAsync(string deviceKey, DeviceSessionKind kind,
        CancellationToken cancellationToken = default)
        => OpenLeaseByKeyAsync(deviceKey, kind, null, cancellationToken);

    /// <summary>Opens the USB device by its stable key with explicit protocol options; the bring-up entry point uses
    /// this so a policy's arrival profile reaches the factory without a downcast.
    /// <para>按稳定键以显式协议选项打开 USB 设备；拉起入口使用它，使策略的到达参数集无需向下转型即可到达工厂。</para></summary>
    /// <param name="deviceKey">Nonempty stable device key. <para>非空的稳定设备键。</para></param>
    /// <param name="kind">Session kind selecting the protocol factory. <para>用于选择协议工厂的会话类型。</para></param>
    /// <param name="options">Protocol options, or <see langword="null"/> for the factory default.
    /// <para>协议选项；使用工厂默认值时为 <see langword="null"/>。</para></param>
    /// <param name="cancellationToken">Checked before opening and passed to the factory.
    /// <para>开启前检查，并传递给工厂。</para></param>
    /// <returns>The lease, or <see langword="null"/> when no device matches the key.
    /// <para>租约；没有设备匹配该键时为 <see langword="null"/>。</para></returns>
    internal async Task<DeviceLease?> OpenLeaseByKeyAsync(string deviceKey, DeviceSessionKind kind, object? options,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        if (TryTakeStartupLease(deviceKey, out var startupLease) && startupLease is not null)
        {
            return startupLease;
        }

        if (_kit is null)
        {
            throw new NotSupportedException("This controller was composed without a communication kit and cannot open by key.");
        }

        var usb = _kit.OpenUsbDeviceSessionByKey(deviceKey);
        if (usb is null)
        {
            return null;
        }

        var info = usb.DeviceInfo;
        var endpoint = new DeviceEndpoint
        {
            Source = UsbDiscoverySource.SourceName,
            Transport = info.SourceApiKind.ToString(),
            Address = deviceKey,
            DisplayName = info.SerialNumber,
            Serial = info.SerialNumber,
            Route = "direct-usb",
            Protocol = UsbProtocolClassifier.Classify(info),
            RouteEpoch = DebugBridgeRoute.Current.Epoch,
            UsbInfo = info,
            Usb = new(info.SourceApiKind, info.DevicePath, info.VendorId, info.ProductId,
                info.InterfaceClass, info.InterfaceSubClass, info.InterfaceProtocol)
        };
        lock (_gate)
        {
            try
            {
                ValidateRouteForOpen(endpoint);
                ReserveEndpointLockedOrThrow(endpoint);
            }
            catch
            {
                usb.Dispose();
                throw;
            }
        }

        IAsyncDisposable transport = new OwnedDeviceTransport<IUsbDeviceSession>(usb);
        try
        {
            if (!_factories.TryGetValue(kind, out var factory))
            {
                throw new NotSupportedException($"No session factory is registered for {kind} sessions.");
            }

            var session = await factory.CreateAsync(endpoint, transport, options, cancellationToken)
                .ConfigureAwait(false);
            return RegisterLease(endpoint, transport, session, endpoint.Id, CurrentGenerationFor(info));
        }
        catch
        {
            try
            {
                await transport.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                Release(endpoint.Id, null);
            }

            throw;
        }
    }

    /// <summary>
    /// Opens a named MTK VCOM port with the same bounded retries and no flow control as the topology-resolved
    /// fallback, so an already-present port is not lost to a single transient exclusive-handle failure.
    /// <para>以与拓扑解析回退相同的有界重试和无流控设置打开指定的 MTK VCOM 端口，
    /// 使启动前已存在的端口不会因一次独占句柄的瞬时失败而丢失。</para>
    /// </summary>
    private static SerialTransport? OpenNamedSerialPort(string portName, int baudRate)
    {
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var serial = new SerialTransport(portName, baudRate, Parity.None, 8, StopBits.One, Handshake.None);
            try
            {
                serial.Connect();
                return serial;
            }
            catch
            {
                serial.Dispose();
                if (attempt == 4)
                {
                    return null;
                }

                Thread.Sleep(150);
            }
        }

        return null;
    }

    /// <summary>
    /// Resolves the transport an arrival address may use by asking the driver-occupancy arbiter, so an arrival
    /// never blind-tries the serial port before the native endpoint. The verdict is authoritative: a serial-bound
    /// device whose port cannot be opened is reported as unavailable instead of silently becoming a native USB
    /// open, which is exactly what the arrival paths used to do.
    /// <para>经驱动占用仲裁器解析到达地址可用的传输，使到达路径绝不在原生端点之前盲试串口。结论是权威的：串口绑定
    /// 但端口无法打开的端点被上报为不可用，而不是静默变成原生 USB 打开——这正是到达路径过去的行为。</para>
    /// </summary>
    /// <param name="protocolToken">Observed protocol token, or <see langword="null"/> to let the descriptors decide.
    /// <para>已观测的协议标记；为 <see langword="null"/> 时由描述符判定。</para></param>
    /// <param name="usb">The endpoint's exact USB details. <para>端点的精确 USB 详细信息。</para></param>
    /// <param name="baudRate">Line speed used when the verdict is a serial transport.
    /// <para>结论为串口传输时使用的线路速度。</para></param>
    /// <param name="cancellationToken">Cancels the arbitration and the bounded open retries.
    /// <para>取消仲裁与有界打开重试。</para></param>
    /// <returns>The verdict, plus the opened transport when the verdict is serial and the exact port opened.
    /// <para>仲裁结论；结论为串口且精确端口已打开时还给出该传输。</para></returns>
    private (DownloadDriverRoute Route, SerialTransport? Serial) ResolveArrivalTransport(
        string? protocolToken, UsbEndpointDetails usb, int baudRate, CancellationToken cancellationToken)
    {
        var arbitration = DownloadDriverArbiter.Instance.Arbitrate(protocolToken, usb, cancellationToken);
        if (arbitration.Decision != DownloadDriverRoute.Serial)
        {
            return (arbitration.Decision, null);
        }

        var portName = arbitration.PortName;
        return (DownloadDriverRoute.Serial, string.IsNullOrWhiteSpace(portName)
            ? null
            : DownloadSerialPortLease.TryOpen(portName, cancellationToken, baudRate));
    }

    /// <summary>
    /// Builds the exact USB details an arrival path carries from the address alone: the broadcast names a device
    /// interface path, so only the VID/PID embedded in that path are known and no interface triple is claimed.
    /// <para>仅凭到达地址构造到达路径携带的精确 USB 详细信息：广播给出的是设备接口路径，因此只有路径中嵌入的
    /// VID/PID 已知，不声称任何接口三元组。</para>
    /// </summary>
    /// <param name="devicePath">The device-interface path from the arrival broadcast.
    /// <para>到达广播给出的设备接口路径。</para></param>
    /// <returns>Details carrying the parsed vendor and product ids. <para>携带已解析厂商与产品 ID 的详细信息。</para></returns>
    private static UsbEndpointDetails ArrivalUsbDetails(string devicePath)
    {
        var (vid, pid) = TryParsePathVidPid(devicePath);
        return new UsbEndpointDetails(UsbApiKind.Native, devicePath, vid, pid, null, null, null);
    }

    /// <summary>
    /// Builds the stable key shape <see cref="UsbDeviceIdentity.BuildKey"/> produces, from an arrival path alone.
    /// The broadcast carries no VID/PID of its own, so they are parsed out of the path itself.
    /// <para>仅凭到达路径构造 <see cref="UsbDeviceIdentity.BuildKey"/> 产出的稳定键形态。广播本身不携带 VID/PID，
    /// 因此从路径中解析。</para>
    /// </summary>
    /// <param name="devicePath">The device-interface path from the arrival broadcast.
    /// <para>到达广播给出的设备接口路径。</para></param>
    /// <returns>The stable key the by-key open accepts. <para>按键打开所接受的稳定键。</para></returns>
    private static string BuildArrivalKey(string devicePath)
    {
        var (vid, pid) = TryParsePathVidPid(devicePath);
        return string.Join('|', string.Empty, string.Empty,
            vid.ToString("X4"), pid.ToString("X4"), string.Empty, string.Empty, string.Empty, string.Empty, devicePath);
    }

    private static (ushort Vid, ushort Pid) TryParsePathVidPid(string path)
    {
        var vid = ReadHexSegment(path, "vid_");
        var pid = ReadHexSegment(path, "pid_");
        return (vid, pid);
    }

    private static ushort ReadHexSegment(string path, string marker)
    {
        var start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || start + marker.Length + 4 > path.Length)
        {
            return 0;
        }

        return ushort.TryParse(path.AsSpan(start + marker.Length, 4), NumberStyles.HexNumber,
            CultureInfo.InvariantCulture, out var value) ? value : (ushort)0;
    }
}