using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Comm.Transports.Usb.Backend.Windows;
using UotanStudio.Comm.Transports.Usb.Core;

namespace UotanStudio.Comm.Protocols.Sunxi;

internal sealed class SunxiBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => "sunxi";

    /// <summary>
    /// Answers <see langword="false"/>: the FEL/FES handshake needs true bulk transfers, which the vendor driver
    /// exposes and a VCOM/CDC pipe cannot emulate, so a serial transport is not a legal shape for this protocol.
    /// <para>返回 <see langword="false"/>：FEL/FES 握手需要真正的批量传输，厂商驱动提供该能力而 VCOM/CDC 管道无法模拟，
    /// 因此串口传输不是本协议的合法形态。</para>
    /// </summary>
    public bool SupportsSerialTransport => false;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Sunxi;

    /// <summary>
    /// Opens the vendor's legacy bulk driver for the endpoint whose enumerated node no native backend could open,
    /// and validates that the opened session is still the exact discovered device.
    /// <para>为原生后端无法打开其已枚举节点的端点打开厂商旧式批量驱动，并校验已打开的会话仍是那台精确的已发现设备。</para>
    /// </summary>
    /// <param name="request">The exact endpoint and its observed USB identity.
    /// <para>精确端点及其已观测的 USB 身份。</para></param>
    /// <param name="cancellationToken">Cancels the open before a session is handed back.
    /// <para>在交回会话之前取消打开。</para></param>
    /// <returns>The owned session, or <see langword="null"/> when the vendor interface is absent or a different
    /// endpoint answered. <para>受管会话；厂商接口不存在或应答的是另一个端点时为 <see langword="null"/>。</para></returns>
    /// <exception cref="IOException">The vendor driver answered for a different endpoint than the one discovery
    /// recorded. <para>厂商驱动应答的端点与发现阶段记录的端点不同。</para></exception>
    public IAsyncDisposable? TryOpenFallbackTransport(BootPortFallbackRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var awUsb = AwUsbDevice.TryOpen(request.Usb);
        if (awUsb is null)
        {
            return null;
        }

        var session = new UsbDeviceSession("awusb", request.Usb.Backend, awUsb);
        if (!UsbDeviceIdentity.MatchesOpenedKey(request.Endpoint.Address, session.DeviceInfo.DeviceKey))
        {
            session.Dispose();
            throw new IOException("USB opener returned a different endpoint.");
        }

        if (cancellationToken.IsCancellationRequested)
        {
            session.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return new OwnedDeviceTransport<IUsbDeviceSession>(session);
    }
}