using System.Diagnostics.CodeAnalysis;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Amlogic;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Protocols.Diag;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;



namespace UotanStudio.Comm.Devices.Services.Sessions;

internal static class DefaultDeviceSessionFactories
{
    public static readonly IDeviceSessionFactory[] All =
    [
        new AdbDeviceSessionFactory(),
        new HdcDeviceSessionFactory(),
        new HisiDeviceSessionFactory(),
        new HisiSebootDeviceSessionFactory(),
        new HisiUpdateDeviceSessionFactory(),
        new DfuDeviceSessionFactory(new DfuBringUpPolicy()),
        new FastbootDeviceSessionFactory(),
        new EdlDeviceSessionFactory(new EdlBringUpPolicy()),
        new BootromDeviceSessionFactory(),
        new MtkDeviceSessionFactory(new MtkBringUpPolicy()),
        new DiagnosticDeviceSessionFactory(),
        new SunxiDeviceSessionFactory(new SunxiBringUpPolicy()),
        new UnisocDeviceSessionFactory(new UnisocBringUpPolicy()),
        new AmlogicDeviceSessionFactory(new AmlogicBringUpPolicy()),
        new WindowsPhoneDeviceSessionFactory(new WindowsPhoneBringUpPolicy()),
        new IpOverUsbDeviceSessionFactory(new IpOverUsbBringUpPolicy()),
        new TegraDeviceSessionFactory()
    ];
}

internal static class LeasedTransport
{
    public static bool TryUnwrap<T>(IAsyncDisposable transport, [NotNullWhen(true)] out T? value)
        where T : class, IDisposable
    {
        value = transport switch
        {
            OwnedDeviceTransport<T> owned => owned.Value,
            T direct => direct,
            _ => null
        };
        return value is not null;
    }

    public static T Require<T>(IAsyncDisposable transport, DeviceSessionKind kind) where T : class, IDisposable =>
        TryUnwrap<T>(transport, out var value)
            ? value
            : throw new InvalidOperationException($"The lease does not carry the exact transport required for a {kind} session.");

    /// <summary>Only an observed protocol on the endpoint authorizes the session; never re-infers from serials.
    /// <para>只有端点上观测到的协议才能授权该会话；绝不按序列号重新推断。</para></summary>
    /// <param name="endpoint">The endpoint carrying the observed protocol. <para>携带已观测协议的端点。</para></param>
    /// <param name="protocol">The protocol string the endpoint must match. <para>端点必须匹配的协议字符串。</para></param>
    public static void RequireProtocol(DeviceEndpoint endpoint, string protocol)
    {
        if (!string.Equals(endpoint.Protocol, protocol, StringComparison.Ordinal))
        {
            throw new NotSupportedException($"The endpoint does not carry an observed {protocol} protocol.");
        }
    }

    /// <summary>
    /// Requires the endpoint to carry the canonical observed protocol identity.
    /// <para>要求端点携带规范的已观测协议身份。</para>
    /// </summary>
    /// <param name="endpoint">The endpoint carrying the observed protocol. <para>携带已观测协议的端点。</para></param>
    /// <param name="protocol">The canonical protocol identity to require. <para>必须匹配的规范协议身份。</para></param>
    public static void RequireProtocol(DeviceEndpoint endpoint, ProtocolId protocol)
    {
        if (endpoint.ProtocolIdentity != protocol)
        {
            throw new NotSupportedException($"The endpoint does not carry an observed {protocol} protocol.");
        }
    }

    /// <summary>
    /// Verifies that a leased USB interface is the protocol's debug-bridge interface before a session sends its
    /// handshake on that bulk pipe. An unavailable descriptor is left to the endpoint's observed protocol; an
    /// observed but different triple means the lease named the wrong interface and is rejected.
    /// <para>在会话向批量管道发送握手之前，校验已租约的 USB 接口是否为该协议的调试桥接口。描述符不可用时以端点上
    /// 已观测的协议为准；描述符存在但三元组不同表示租约指错了接口，必须拒绝。</para>
    /// </summary>
    /// <param name="usb">The leased USB session. <para>已租约的 USB 会话。</para></param>
    /// <param name="protocol">The protocol whose interface triple is required. <para>要求其接口三元组的协议。</para></param>
    /// <exception cref="IOException">The leased interface was observed and does not carry that protocol.
    /// <para>租约接口已被观测但不承载该协议。</para></exception>
    public static void RequireInterface(IUsbDeviceSession usb, string protocol)
    {
        var info = usb.DeviceInfo;
        if (!info.InterfaceMetadataObserved)
        {
            return;
        }

        foreach (var iface in info.Interfaces)
        {
            if (string.Equals(UsbProtocolClassifier.ClassifyInterface(iface.Class, iface.SubClass, iface.Protocol),
                    protocol, StringComparison.Ordinal))
            {
                return;
            }
        }

        if (info.Interfaces.Count == 0 &&
            string.Equals(UsbProtocolClassifier.ClassifyInterface(info.InterfaceClass, info.InterfaceSubClass,
                info.InterfaceProtocol), protocol, StringComparison.Ordinal))
        {
            return;
        }

        throw new IOException(
            $"The leased USB interface {info.InterfaceClass:X2}/{info.InterfaceSubClass:X2}/{info.InterfaceProtocol:X2} " +
            $"is not the {protocol} interface; the direct session was not opened.");
    }
}

internal sealed class AdbDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Adb;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Adb);
        if (LeasedTransport.TryUnwrap<AdbSession>(transport, out var serverSession))
        {
            return Task.FromResult<object>(serverSession);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        LeasedTransport.RequireInterface(usb, "adb");
        return Task.FromResult<object>(AdbSession.ForDirectUsb(usb));
    }
}

internal sealed class HdcDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Hdc;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Hdc);
        if (LeasedTransport.TryUnwrap<HdcSession>(transport, out var serverSession))
        {
            return Task.FromResult<object>(serverSession);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        LeasedTransport.RequireInterface(usb, "hdc");
        if (usb.EndpointIn == 0 || usb.EndpointOut == 0)
        {
            throw new IOException("The leased HDC interface does not expose a bound bulk endpoint pair.");
        }

        return Task.FromResult<object>(HdcSession.ForDirectUsb(usb));
    }
}

internal sealed class FastbootDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Fastboot;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Fastboot);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        if (FastbootDeviceProfiles.IsKnown(usb.DeviceInfo.VendorId, usb.DeviceInfo.ProductId))
        {
            if (usb.EndpointIn == 0 || usb.EndpointOut == 0)
            {
                throw new IOException("The known fastboot device exposes no bulk endpoint pair.");
            }
        }
        else
        {
            LeasedTransport.RequireInterface(usb, "fastboot");
        }
        return Task.FromResult<object>(new FastbootSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class EdlDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Edl;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Edl);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            return Task.FromResult<object>(new EdlSession(serial));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new EdlSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class BootromDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Bootrom;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Rkdl);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new RkdlSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class DiagnosticDeviceSessionFactory : IDeviceSessionFactory
{
    internal IDeviceBringUpPolicy BringUpPolicy { get; } = new DiagBringUpPolicy();
    public DeviceSessionKind Kind => DeviceSessionKind.Diagnostic;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Diag);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            return Task.FromResult<object>(new DiagSession(serial));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new DiagSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class SunxiDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Sunxi;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    public async Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Sunxi);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await SunxiDeviceSession.OpenAsync(new SunxiEfexUsbTransport(usb), cancellationToken)
            .ConfigureAwait(false);
    }
}

internal sealed class UnisocDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Unisoc;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
        => CreateWithOptionsAsync(endpoint, transport, null, cancellationToken);

    /// <inheritdoc/>
    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, object? options,
        CancellationToken cancellationToken)
        => CreateWithOptionsAsync(endpoint, transport, options as UnisocSessionOptions, cancellationToken);

    /// <summary>Opens with explicit session options, used by the fast arrival path to fit a short download window.
    /// <para>用显式会话选项打开，供快速到达路径在短暂下载窗口内完成握手。</para></summary>
    internal async Task<object> CreateWithOptionsAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        UnisocSessionOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Unisoc);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            return await UnisocDeviceSession.OpenAsync(new UnisocSerialTransport(serial), options, cancellationToken)
                .ConfigureAwait(false);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await UnisocDeviceSession.OpenAsync(new UnisocUsbTransport(usb), options, cancellationToken)
            .ConfigureAwait(false);
    }
}

internal sealed class AmlogicDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Amlogic;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    public async Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Amlogic);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await AmlogicDeviceSession.OpenAsync(new AmlogicUsbTransport(usb), cancellationToken)
            .ConfigureAwait(false);
    }
}

internal sealed class TegraDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Tegra;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Tegra);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new TegraRcmSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class MtkDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Mtk;

    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Mtk);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            var serialSession = new MtkSession(serial);
            if (endpoint.Usb is { } usbDetails)
            {
                serialSession.NoteUsbIdentity(usbDetails.VendorId, usbDetails.ProductId);
            }
            else
            {
                serialSession.NoteDescriptorlessSerial();
            }

            return Task.FromResult<object>(serialSession);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        var classification = MtkModeClassifier.Classify(usb.DeviceInfo);
        if (classification.Mode == MtkUsbMode.LoggingOnly)
        {
            throw new NotSupportedException($"The endpoint must not receive MTK commands: {classification.Reason}");
        }

        var selection = MtkCommandInterfacePolicy.Select(usb.DeviceInfo, null,
            usb.EndpointIn, usb.EndpointOut);
        if (selection.Status is not (MtkCommandInterfaceStatus.Selected or MtkCommandInterfaceStatus.NoMetadata))
        {
            throw new NotSupportedException(
                $"The endpoint does not expose a usable MTK command interface: {selection.Reason}");
        }

        var session = new MtkSession(new UsbDeviceTransport(usb));
        session.NoteUsbDescriptor(usb.DeviceInfo);
        session.NoteModeDiscovery(classification);
        session.NoteCommandInterfaceSelection(selection);
        return Task.FromResult<object>(session);
    }
}