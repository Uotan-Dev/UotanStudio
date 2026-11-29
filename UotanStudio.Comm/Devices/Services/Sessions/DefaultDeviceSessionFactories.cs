using System.Diagnostics.CodeAnalysis;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Apple;
using UotanStudio.Comm.Protocols.Bootrom;
using UotanStudio.Comm.Protocols.Diag;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Hdc;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Protocols.Sunxi;
using UotanStudio.Comm.Protocols.Tegra;
using UotanStudio.Comm.Protocols.Unisoc;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Devices.Services.Sessions;

/// <summary>Session factories registered by the controller by default. <para>控制器默认注册的会话工厂。</para></summary>
internal static class DefaultDeviceSessionFactories
{
    public static readonly IDeviceSessionFactory[] All =
    [
        new AdbDeviceSessionFactory(),
        new HdcDeviceSessionFactory(),
        new FastbootDeviceSessionFactory(),
        new EdlDeviceSessionFactory(),
        new BootromDeviceSessionFactory(),
        new MtkDeviceSessionFactory(),
        new AppleDeviceSessionFactory(),
        new DiagnosticDeviceSessionFactory(),
        new SunxiDeviceSessionFactory(),
        new UnisocDeviceSessionFactory(),
        new TegraDeviceSessionFactory()
    ];
}

/// <summary>Guards shared by session factories; failure must leave the leased transport untouched.
/// <para>会话工厂共用的守卫；失败时必须保持已租约的传输原样不动。</para></summary>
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
}

internal sealed class AdbDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Adb;

    /// <summary>
    /// Rejects a direct USB session whose lease is not bound to the ADB interface. The observed protocol on
    /// the endpoint comes from classification, while the lease binds whichever interface the discovered key
    /// names; when those disagree the CNXN frame would be written into an unrelated bulk pipe (a PTP/MTP
    /// interface, for example) and the device answers by closing it, which reads as a failed handshake
    /// instead of the wrong interface it actually is.
    /// <para>拒绝未绑定到 ADB 接口的直连 USB 会话。端点上的协议来自分类结果，而租约绑定的是发现键所指定的
    /// 接口；两者不一致时，CNXN 帧会被写进无关的 bulk 管道（例如 PTP/MTP 接口），设备以关闭管道作答，
    /// 表现为握手失败，而不是它真正的原因——接口选错了。</para>
    /// </summary>
    /// <param name="info">The device metadata carried by the leased session.
    /// <para>租约会话携带的设备元数据。</para></param>
    /// <exception cref="IOException">The leased interface is not an ADB interface and its metadata was
    /// observed, so the device genuinely does not expose one.
    /// <para>租约接口不是 ADB 接口且其元数据为实测所得，即设备确实没有暴露 ADB 接口。</para></exception>
    private static void RequireAdbInterface(UsbDeviceInfo info)
    {
        if (!info.InterfaceMetadataObserved)
        {
            return;
        }

        if (info.InterfaceClass == AdbConstants.InterfaceClass &&
            info.InterfaceSubClass == AdbConstants.InterfaceSubclass &&
            info.InterfaceProtocol == AdbConstants.InterfaceProtocol)
        {
            return;
        }

        throw new IOException(
            $"The leased USB interface {info.InterfaceClass:X2}/{info.InterfaceSubClass:X2}/{info.InterfaceProtocol:X2} " +
            "is not the ADB interface (FF/42/01); the direct ADB session was not opened.");
    }

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "adb");
        if (LeasedTransport.TryUnwrap<AdbSession>(transport, out var serverSession))
        {
            return Task.FromResult<object>(serverSession);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        RequireAdbInterface(usb.DeviceInfo);
        return Task.FromResult<object>(AdbSession.ForDirectUsb(usb));
    }
}

internal sealed class HdcDeviceSessionFactory : IDeviceSessionFactory
{
    private readonly HdcFactory _factory = new();

    public DeviceSessionKind Kind => DeviceSessionKind.Hdc;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "hdc");
        if (LeasedTransport.TryUnwrap<HdcSession>(transport, out var serverSession))
        {
            return Task.FromResult<object>(serverSession);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        if (!_factory.TryCreate(usb, out var session) || session is not HdcSession hdcSession)
        {
            throw new IOException("The device does not expose an HDC interface.");
        }

        return Task.FromResult<object>(hdcSession);
    }
}

internal sealed class FastbootDeviceSessionFactory : IDeviceSessionFactory
{
    private readonly FastbootFactory _factory = new();

    public DeviceSessionKind Kind => DeviceSessionKind.Fastboot;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "fastboot");
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        if (!_factory.TryCreate(usb, out var session) || session is not FastbootSession fastbootSession)
        {
            throw new IOException("The device does not expose a fastboot interface.");
        }

        return Task.FromResult<object>(fastbootSession);
    }
}

internal sealed class EdlDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Edl;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "edl");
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
        LeasedTransport.RequireProtocol(endpoint, "rkdl");
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new RkdlSession(new UsbDeviceTransport(usb)));
    }
}

internal sealed class AppleDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Apple;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "apple");
        if (LeasedTransport.TryUnwrap<AppleSession>(transport, out var session))
        {
            return Task.FromResult<object>(session);
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        if (string.IsNullOrWhiteSpace(endpoint.Serial))
        {
            throw new IOException("The endpoint does not carry an Apple device serial.");
        }

        return Task.FromResult<object>(AppleSession.ForDirectUsb(usb, endpoint.Serial));
    }
}

/// <summary>
/// Builds a DIAG session over the leased USB diagnostic interface or serial port.
/// <para>在已租用的 USB 诊断接口或串口之上构建 DIAG 会话。</para>
/// </summary>
internal sealed class DiagnosticDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Diagnostic;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "diag");
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            return Task.FromResult<object>(new DiagSession(serial));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new DiagSession(new UsbDeviceTransport(usb)));
    }
}

/// <summary>
/// Completes the Allwinner identity handshake over the leased USB endpoint and returns the mode-specific session.
/// <para>在已租用的 USB 端点之上完成全志身份握手，并返回对应模式的会话。</para>
/// </summary>
internal sealed class SunxiDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Sunxi;

    public async Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "sunxi");
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await SunxiDeviceSession.OpenAsync(new SunxiEfexUsbTransport(usb), cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>
/// Completes the UNISOC loader-stage handshake over the leased download transport and returns the session.
/// <para>在已租用的下载传输之上完成紫光展锐加载阶段握手，并返回会话。</para>
/// </summary>
internal sealed class UnisocDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Unisoc;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
        => CreateWithOptionsAsync(endpoint, transport, null, cancellationToken);

    /// <summary>Opens with explicit session options, used by the fast arrival path to fit a short download window.
    /// <para>用显式会话选项打开，供快速到达路径在短暂下载窗口内完成握手。</para></summary>
    internal async Task<object> CreateWithOptionsAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        UnisocSessionOptions? options, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "unisoc");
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

/// <summary>
/// Builds an NVIDIA Tegra RCM session over the leased USB transport; the session itself reports whether a
/// miniloader was accepted before it speaks nv3p.
/// <para>在已租用的 USB 传输之上构建 NVIDIA Tegra RCM 会话；会话自身报告在改用 nv3p 之前 miniloader 是否已被接受。</para>
/// </summary>
internal sealed class TegraDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Tegra;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "tegra");
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new TegraRcmSession(new UsbDeviceTransport(usb)));
    }
}

/// <summary>
/// Builds an MTK boot-protocol session over the leased USB command interface or, when the preloader is
/// bound to its VCOM serial driver, over the leased serial port.
/// <para>在已租用的 USB 命令接口之上构建 MTK 启动协议会话；当 preloader 绑定到其 VCOM 串口驱动时，则在
/// 已租用的串口之上构建。</para>
/// </summary>
/// <remarks>
/// The serial shape carries no USB descriptors, so the descriptor-level stage classification and command
/// interface selection cannot run and are deliberately skipped: identity comes from the boot handshake
/// itself. The USB shape keeps both guards, because an ambiguous or logging-only interface must never
/// receive MTK commands.
/// <para>串口形态不携带 USB 描述符，因此描述符级阶段分类与命令接口选择无法进行、被有意跳过：身份来自
/// 启动握手本身。USB 形态保留两道守卫，因为歧义或仅日志接口绝不能收到联科命令。</para>
/// </remarks>
internal sealed class MtkDeviceSessionFactory : IDeviceSessionFactory
{
    public DeviceSessionKind Kind => DeviceSessionKind.Mtk;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, "mtk");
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