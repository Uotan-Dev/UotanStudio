using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// The unified device discovery lifecycle's bring-up stage: one entry point turns an arrival signal into a leased,
/// handshaken session, whatever protocol and transport shape the endpoint answers on.
/// <para>统一设备发现生命周期的拉起阶段：单一入口把到达信号变为已租用、已完成握手的会话，无论端点以何种协议与
/// 传输形态应答。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Brings one discovered endpoint up to a usable session. The registered policy for the signal's protocol owns
    /// the session kind, the legality of a serial transport, the wire preparation that must precede the handshake,
    /// and the handshake completion itself; this method only sequences them.
    /// <para>把单个已发现端点拉起为可用会话。信号协议对应的已注册策略拥有会话类型、串口传输的合法性、握手之前必须
    /// 完成的线路准备，以及握手完成本身；本方法只负责排序。</para>
    /// </summary>
    /// <param name="signal">The arrival signal naming the protocol, the address shape and the intent.
    /// <para>给出协议、地址形态与目标的到达信号。</para></param>
    /// <param name="cancellationToken">Cancels the open, the preparation and the handshake.
    /// <para>取消打开、准备与握手。</para></param>
    /// <returns>The lease holding the handshaken session, or <see langword="null"/> when the endpoint is not
    /// openable on the shape its policy allows. <para>持有已完成握手会话的租约；端点在其策略允许的形态上不可打开时
    /// 为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> is <see langword="null"/>.
    /// <para><paramref name="signal"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="signal"/> carries a blank address, or a descriptor
    /// arrival without descriptors. <para><paramref name="signal"/> 携带空白地址，或描述符到达缺少描述符。</para></exception>
    /// <exception cref="NotSupportedException">No policy is registered for the protocol token.
    /// <para>该协议标记没有已注册的策略。</para></exception>
    /// <exception cref="SerialPortUnavailableException">A serial-bound USB endpoint remained busy.
    /// <para>USB 端点绑定的串口仍不可用。</para></exception>
    /// <exception cref="IOException">The driver binding of a descriptor arrival cannot be determined safely.
    /// <para>描述符到达时无法安全确定驱动绑定。</para></exception>
    /// <exception cref="ObjectDisposedException">The controller has been disposed.
    /// <para>控制器已被释放。</para></exception>
    public async Task<DeviceLease?> BringUpAsync(DeviceBringUpSignal signal,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ArgumentException.ThrowIfNullOrWhiteSpace(signal.Address);
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();

        var policy = DeviceBringUpPolicyRegistry.Default.Find(signal.ProtocolToken)
            ?? throw new NotSupportedException(
                $"No bring-up policy is registered for protocol '{signal.ProtocolToken}'.");

        return signal.Kind switch
        {
            DeviceArrivalKind.SerialPort => await BringUpNamedSerialAsync(policy, signal, cancellationToken)
                .ConfigureAwait(false),
            DeviceArrivalKind.UsbKey => await OpenLeaseByKeyAsync(signal.Address, policy.SessionKind,
                signal.Options, cancellationToken).ConfigureAwait(false),
            DeviceArrivalKind.UsbDescriptors => await BringUpDescriptorsAsync(policy, signal, cancellationToken)
                .ConfigureAwait(false),
            _ => await BringUpUsbPathAsync(policy, signal, cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Resolves the serial port a discovered USB endpoint is bound to, without opening it. The resolution walks the
    /// platform's own topology and never touches the device, so a caller can key a parked connection by the exact
    /// port the endpoint owns before deciding to bring anything up.
    /// <para>解析已发现 USB 端点绑定的串口而不打开它。解析只遍历平台自身拓扑、绝不触碰设备，使调用方在决定拉起
    /// 任何东西之前就能用端点实际拥有的端口作为暂存连接的键。</para>
    /// </summary>
    /// <remarks>
    /// The resolution matches the endpoint's own platform topology and never inspects a vendor or product id, so it
    /// answers for any download endpoint. It yields the port name without opening the device.
    /// <para>该解析匹配端点自身的平台拓扑，从不检查厂商或产品 ID，因此对任意下载端点都成立。它只给出端口名，
    /// 不打开设备。</para>
    /// </remarks>
    /// <param name="info">The USB descriptors of the endpoint. <para>端点的 USB 描述符。</para></param>
    /// <returns>The resolved port name, or <see langword="null"/> when the endpoint publishes no serial port.
    /// <para>解析出的端口名；端点不公布串口时为 <see langword="null"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="info"/> is <see langword="null"/>.
    /// <para><paramref name="info"/> 为 <see langword="null"/>。</para></exception>
    public string? ResolveBoundSerialPort(UsbDeviceInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        return MtkSerialPortFallback.TryResolvePortName(info.DevicePath);
    }

    private async Task<DeviceLease?> BringUpUsbPathAsync(IDeviceBringUpPolicy policy, DeviceBringUpSignal signal,
        CancellationToken cancellationToken)
    {
        var usb = ArrivalUsbDetails(signal.Address);
        var (binding, serial) = await DownloadSerialPortLease.ResolveAsync(DownloadDriverArbiter.Instance,
            policy.ProtocolToken, usb, signal.BaudRate, cancellationToken).ConfigureAwait(false);
        if (serial is not null)
        {
            return await BuildSerialArrivalLeaseAsync(policy, signal, signal.Address, signal.Address, serial,
                usb.VendorId, usb.ProductId, usb, generation: null, cancellationToken).ConfigureAwait(false);
        }

        if (binding.Decision is not DownloadDriverRoute.Usb)
        {
            return null;
        }

        return await OpenLeaseByKeyAsync(BuildArrivalKey(signal.Address), policy.SessionKind, signal.Options,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeviceLease?> BringUpDescriptorsAsync(IDeviceBringUpPolicy policy, DeviceBringUpSignal signal,
        CancellationToken cancellationToken)
    {
        var info = signal.Descriptors
            ?? throw new ArgumentException("A descriptor arrival must carry its descriptors.", nameof(signal));
        var usb = new UsbEndpointDetails(info.SourceApiKind, info.DevicePath, info.VendorId, info.ProductId,
            info.InterfaceClass, info.InterfaceSubClass, info.InterfaceProtocol);
        var (binding, serial) = await DownloadSerialPortLease.ResolveAsync(DownloadDriverArbiter.Instance,
            policy.ProtocolToken, usb, signal.BaudRate, cancellationToken).ConfigureAwait(false);
        if (binding.Decision == DownloadDriverRoute.FailClosed)
        {
            throw new IOException(binding.FailureReason ?? "Cannot safely determine the USB driver binding.");
        }
        if (serial is null)
        {
            return null;
        }

        return await BuildSerialArrivalLeaseAsync(policy, signal, info.DeviceKey, info.DeviceKey, serial,
            info.VendorId, info.ProductId, usb, CurrentGenerationFor(info), cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeviceLease?> BringUpNamedSerialAsync(IDeviceBringUpPolicy policy, DeviceBringUpSignal signal,
        CancellationToken cancellationToken)
    {
        if (!policy.SupportsSerialTransport)
        {
            throw new NotSupportedException($"Protocol '{policy.ProtocolToken}' does not support a serial arrival.");
        }
        var serial = await DownloadSerialPortLease.TryOpenAsync(signal.Address, cancellationToken, signal.BaudRate,
            policy as ISerialLinePolicy).ConfigureAwait(false);
        if (serial is null)
        {
            return null;
        }

        return await BuildSerialArrivalLeaseAsync(policy, signal, signal.Address, signal.Address, serial,
            vid: 0, pid: 0, usb: null, generation: null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeviceLease?> BuildSerialArrivalLeaseAsync(IDeviceBringUpPolicy policy,
        DeviceBringUpSignal signal, string address, string displayName, SerialTransport serial, ushort vid,
        ushort pid, UsbEndpointDetails? usb, TransportGeneration? generation, CancellationToken cancellationToken)
    {
        var options = signal.Options;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (signal.Intent != DeviceBringUpIntent.AttachExistingStage && policy is ISerialArrivalPolicy arrival)
            {
                options = arrival.PrepareSerialArrival(serial, signal.Intent, signal.Options, cancellationToken);
            }

            var endpoint = new DeviceEndpoint
            {
                Source = UsbDiscoverySource.SourceName,
                Transport = usb is null ? "Serial" : usb.Backend.ToString(),
                Address = address,
                DisplayName = displayName,
                Serial = displayName,
                Route = "direct-usb",
                Protocol = policy.ProtocolToken,
                RouteEpoch = DebugBridgeRoute.Current.Epoch,
                Usb = usb ?? new UsbEndpointDetails(UsbApiKind.Native, address, vid, pid, null, null, null)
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
                    serial.Dispose();
                    throw;
                }
            }

            IAsyncDisposable transport = new OwnedDeviceTransport<SerialTransport>(serial);
            object? session = null;
            try
            {
                if (!_factories.TryGetValue(policy.SessionKind, out var factory))
                {
                    throw new NotSupportedException(
                        $"No session factory is registered for {policy.SessionKind} sessions.");
                }

                session = await factory.CreateAsync(endpoint, transport, options, cancellationToken)
                    .ConfigureAwait(false);
                if (signal.Intent != DeviceBringUpIntent.AttachExistingStage &&
                    policy is ISerialArrivalPolicy arrivalPolicy)
                {
                    await arrivalPolicy.CompleteSerialHandshakeAsync(session, cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return RegisterLease(endpoint, transport, session, endpoint.Id, generation);
            }
            catch
            {
                try
                {
                    try
                    {
                        if (session is IAsyncDisposable asyncSession)
                        {
                            await asyncSession.DisposeAsync().ConfigureAwait(false);
                        }
                        else if (session is IDisposable disposable)
                        {
                            disposable.Dispose();
                        }
                    }
                    finally
                    {
                        await transport.DisposeAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    Release(endpoint.Id, null);
                }

                throw;
            }
        }
        catch
        {
            serial.Dispose();
            throw;
        }
    }
}