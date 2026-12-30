using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Discovery;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Routing;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Core;

namespace UotanStudio.Comm.Devices.Services;

internal sealed class CommDeviceTransportOpener(
    ICommKit kit, string adbHost = "127.0.0.1", int? adbPort = null,
    string hdcHost = "127.0.0.1", int? hdcPort = null, IDownloadDriverArbiter? arbiter = null) : IDeviceTransportOpener
{
    private readonly IDownloadDriverArbiter _arbiter = arbiter ?? DownloadDriverArbiter.Instance;
    private readonly int _adbPort = adbPort ?? DebugBridgeEndpoints.AdbServerPort;
    private readonly int _hdcPort = hdcPort ?? HdcServerClient.DefaultServerPort;

    private const int NativeOpenAttempts = 4;

    private const int NativeOpenRetryDelayMs = 250;

    /// <summary>Opens exactly the endpoint's own transport without changing routes; when the native open fails, the endpoint's bring-up policy decides whether a serial fallback transport is available.
    /// <para>只打开端点自身的传输且不改变路由；原生打开失败时，由端点的拉起策略决定是否提供串口回退传输。</para></summary>
    /// <param name="endpoint">The endpoint produced by discovery; anything unrecognized is rejected.
    /// <para>发现层产出的端点；任何无法识别的输入都会被拒绝。</para></param>
    /// <param name="cancellationToken">Cancels the open; a validation already in flight keeps its own bounded socket timeouts.
    /// <para>取消打开过程；已在执行的校验保留其自身有界的套接字超时。</para></param>
    /// <returns>An owned transport bound to the exact endpoint.<para>绑定到该精确端点的受管传输。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is <see langword="null"/>.
    /// <para><paramref name="endpoint"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="IOException">The route precondition, the server probe, or the target validation failed.
    /// <para>路由前置条件、server 探测或目标校验失败。</para></exception>
    /// <exception cref="NotSupportedException">The endpoint matches none of the configured opener routes.
    /// <para>端点不匹配任何已配置的开启器路由。</para></exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was signaled.
    /// <para><paramref name="cancellationToken"/> 被触发。</para></exception>
    public async Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        cancellationToken.ThrowIfCancellationRequested();
        if (endpoint.Source == UsbDiscoverySource.SourceName && endpoint.Route == "direct-usb" &&
            endpoint.Usb is { } usb && usb.Backend != UsbApiKind.Auto &&
            endpoint.Transport == usb.Backend.ToString() &&
            UsbDeviceIdentity.TryParseKeyFilter(endpoint.Address) is { } filter &&
            !string.IsNullOrWhiteSpace(filter.DevicePathEquals) &&
            string.Equals(filter.DevicePathEquals, usb.Path, StringComparison.OrdinalIgnoreCase) &&
            filter.VendorId == usb.VendorId && filter.ProductId == usb.ProductId &&
            filter.InterfaceClass == usb.InterfaceClass &&
            filter.InterfaceSubClass == usb.InterfaceSubClass &&
            filter.InterfaceProtocol == usb.InterfaceProtocol)
        {
            DebugBridgeSessionOpener.RequireDirectUsb(usb.InterfaceClass, usb.InterfaceSubClass, usb.InterfaceProtocol, endpoint.Serial);

            return await OpenDirectAsync(endpoint, usb, cancellationToken).ConfigureAwait(false);
        }

        if (endpoint.Source == $"adb-server@{adbHost}:{_adbPort}" &&
            endpoint.Transport == "adb-server" && endpoint.Route == "server" &&
            !string.IsNullOrWhiteSpace(endpoint.Address) && endpoint.Serial == endpoint.Address)
        {
            if (!DebugBridgeRoute.UseAdbServer(adbHost, _adbPort))
                throw new IOException("ADB server is unavailable.");
            var validation = Task.Run(() =>
                new AdbServerServices(endpoint.Address, adbHost, _adbPort).ValidateTarget());
            try
            {
                await validation.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _ = validation.ContinueWith(static task =>
                {
                    _ = task.Exception;
                }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                throw;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new OwnedDeviceTransport<AdbSession>(
                AdbSession.ForServer(endpoint.Address, adbHost, _adbPort));
        }

        if (endpoint.Source == $"hdc-server@{hdcHost}:{_hdcPort}" &&
            endpoint.Transport == "hdc-server" && endpoint.Route == "server" &&
            !string.IsNullOrWhiteSpace(endpoint.Address) && endpoint.Serial == endpoint.Address)
        {
            if (!DebugBridgeRoute.UseHdcServer(hdcHost, _hdcPort))
                throw new IOException("HDC server is unavailable.");
            using var client = new HdcServerClient(hdcHost, _hdcPort);
            var output = await client.ExecuteAsync(string.Empty, "list targets -v",
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!HdcTargetInfo.Parse(Encoding.UTF8.GetString(output))
                .Any(target => string.Equals(target.ConnectKey, endpoint.Address, StringComparison.Ordinal)))
                throw new IOException("Exact HDC server target is unavailable.");
            cancellationToken.ThrowIfCancellationRequested();
            return new OwnedDeviceTransport<HdcSession>(client.CreateSession(endpoint.Address));
        }

        throw new NotSupportedException("Endpoint route is not configured for this opener.");
    }

    private async Task<IAsyncDisposable> OpenDirectAsync(DeviceEndpoint endpoint, UsbEndpointDetails usb,
        CancellationToken token)
    {
        string? instance = null;
        for (var attempt = 1; attempt <= NativeOpenAttempts; attempt++)
        {
            var declaredBaudRate = (DeviceBringUpPolicyRegistry.Default.Find(endpoint.Protocol) as ISerialLinePolicy)
                ?.BaudRate ?? DownloadSerialPortLease.DefaultBaudRate;
            var (binding, serial) = await DownloadSerialPortLease.ResolveAsync(_arbiter, endpoint.Protocol, usb,
                declaredBaudRate, token, expectedInstance: instance).ConfigureAwait(false);
            if (serial is not null)
            {
                return new OwnedDeviceTransport<SerialTransport>(serial);
            }
            if (binding.Decision != DownloadDriverRoute.Usb)
            {
                throw new IOException(binding.FailureReason ??
                    $"Driver '{binding.BindingService}' owns '{usb.Path}'; cannot lease '{binding.PortName}' exclusively. Native USB refused.");
            }

            instance ??= binding.InstanceIdentity;
            token.ThrowIfCancellationRequested();
            var session = kit.OpenUsbDeviceSessionByKey(endpoint.Address, usb.Backend);
            if (session is not null)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (session.DeviceInfo.SourceApiKind != usb.Backend ||
                        !UsbDeviceIdentity.MatchesOpenedKey(endpoint.Address, session.DeviceInfo.DeviceKey))
                    {
                        throw new IOException("USB opener returned a different endpoint.");
                    }
                    return new OwnedDeviceTransport<IUsbDeviceSession>(session);
                }
                catch
                {
                    session.Dispose();
                    throw;
                }
            }
            if (attempt < NativeOpenAttempts)
            {
                await Task.Delay(NativeOpenRetryDelayMs, token).ConfigureAwait(false);
            }
        }
        token.ThrowIfCancellationRequested();
        return OpenFallbackTransport(endpoint, usb, token)
            ?? throw new IOException(DescribeUnopenableEndpoint(endpoint, usb));
    }

    /// <summary>
    /// Asks the endpoint's own bring-up policy whether it can serve a transport the shared native open could not,
    /// so this opener never names a vendor or a driver dialect itself.
    /// <para>询问端点自身的拉起策略能否提供共享原生打开无法提供的传输；本开启器自身不涉及任何厂商或驱动方言。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint whose native open failed. <para>原生打开失败的端点。</para></param>
    /// <param name="usb">The USB details recorded at discovery. <para>发现阶段记录的 USB 详细信息。</para></param>
    /// <param name="cancellationToken">Cancels the fallback open. <para>取消回退打开。</para></param>
    /// <returns>The owned fallback transport, or <see langword="null"/> when the protocol has none.
    /// <para>受管的回退传输；该协议没有回退时为 <see langword="null"/>。</para></returns>
    private IAsyncDisposable? OpenFallbackTransport(DeviceEndpoint endpoint, UsbEndpointDetails usb,
        CancellationToken cancellationToken)
    {
        var policy = DeviceBringUpPolicyRegistry.Default.Find(endpoint.Protocol);
        return policy?.TryOpenFallbackTransport(new BootPortFallbackRequest(endpoint, usb), cancellationToken);
    }

    /// <summary>
    /// Explains why an enumerated USB endpoint could not be opened: the device disappeared between discovery and the
    /// open, it is still present while another process holds an exclusive handle to the port, or the enumerated path
    /// names a USB-device/COM-port interface instead of a WinUSB interface that any native backend could open.
    /// <para>说明一个已枚举 USB 端点为何无法打开：设备在发现与打开之间消失；设备仍在位但另一个进程以独占方式
    /// 持有该端口的句柄；或枚举出的路径是 USB 设备/COM 口接口，而不是任何原生后端能打开的 WinUSB 接口。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint that failed to open. <para>打开失败的端点。</para></param>
    /// <param name="usb">The USB details recorded at discovery. <para>发现时记录的 USB 详细信息。</para></param>
    /// <returns>The message carried by the thrown <see cref="IOException"/>. <para>抛出的 <see cref="IOException"/> 携带的消息。</para></returns>
    private string DescribeUnopenableEndpoint(DeviceEndpoint endpoint, UsbEndpointDetails usb)
    {
        var identity = $"USB device {usb.VendorId:X4}:{usb.ProductId:X4} at '{usb.Path}'";
        IReadOnlyList<UsbDeviceInfo> present;
        try
        {
            present = kit.EnumerateUsbDevices(usb.Backend);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException)
        {
            return $"{identity} could not be opened through the {usb.Backend} backend and the device list could not be " +
                $"re-read to tell whether it is still connected ({ex.Message}).";
        }

        var stillPresent = present.Any(candidate =>
            string.Equals(candidate.DevicePath, usb.Path, StringComparison.OrdinalIgnoreCase));
        if (!stillPresent)
        {
            return $"{identity} is no longer connected; reconnect it and retry " +
                $"({endpoint.Protocol} endpoint).";
        }

        var instanceId = present
            .First(candidate => string.Equals(candidate.DevicePath, usb.Path, StringComparison.OrdinalIgnoreCase))
            .DeviceInstanceId;
        var instance = string.IsNullOrWhiteSpace(instanceId) ? string.Empty : $" (instance '{instanceId}')";
        var nativeFailure = UsbOpenFailures.TryGet(usb.Path);
        var detail = string.IsNullOrWhiteSpace(nativeFailure) ? string.Empty : $" The backend reported: {nativeFailure.TrimEnd('.')}.";
        if (IsNonWinUsbInterfacePath(usb.Path))
        {
            return $"{identity}{instance} is still connected, but the enumerated path is a USB-device or COM-port " +
                $"interface rather than a WinUSB interface: the WinUSB takeover driver is not serving the running " +
                $"device stack. Replug the device or let the driver restart finish, then retry ({endpoint.Protocol} endpoint)." +
                detail;
        }

        return $"{identity}{instance} is still connected but no {usb.Backend} backend could open it: " +
            $"{DescribeExclusiveOpenCause()}. Close the other flasher or debug tool and retry " +
            $"({endpoint.Protocol} endpoint).{detail}";
    }

    /// <summary>
    /// Describes why an enumerated port refuses a fresh open on the running platform.
    /// <para>说明当前平台上已枚举端口拒绝新打开的原因。</para>
    /// </summary>
    /// <returns>Platform-specific cause text. <para>按平台给出的原因文本。</para></returns>
    private static string DescribeExclusiveOpenCause()
        => RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? "IOKit grants each USB device user client to a single owner, so a flasher, VM host or debugger that " +
                "already opened this port blocks the open, and a device that re-enumerated after a mode switch is a " +
                "different registry node"
            : "another process most likely holds an exclusive handle to this port, or the device withdrew its " +
                "interface after a mode switch";

    /// <summary>
    /// Reports whether a Windows device-interface path names the USB-device or COM-port class instead of a
    /// WinUSB interface; a native backend cannot open such a path as a WinUSB session.
    /// <para>判断 Windows 设备接口路径是否属于 USB 设备类或 COM 口类而非 WinUSB 接口；原生后端无法把这类
    /// 路径作为 WinUSB 会话打开。</para>
    /// </summary>
    /// <param name="path">The enumerated device-interface path. <para>已枚举的设备接口路径。</para></param>
    /// <returns><see langword="true"/> for a USB-device or COM-port interface path.
    /// <para>路径为 USB 设备接口或 COM 口接口时为 <see langword="true"/>。</para></returns>
    internal static bool IsNonWinUsbInterfacePath(string path)
        => !string.IsNullOrWhiteSpace(path) && NonWinUsbInterfaceGuids.Any(guid =>
            path.EndsWith("#" + guid, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] NonWinUsbInterfaceGuids =
    [
        "{a5dcbf10-6530-11d2-901f-00c04fb951ed}",
        "{86e0d1e0-8089-11d0-9ce4-08003e301f73}"
    ];
}