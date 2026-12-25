using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Builds a Windows Phone IpOverUsb device session over the leased IpOverUsb USB interface.
/// <para>在已租用的 IpOverUsb USB 接口之上构建 Windows Phone IpOverUsb 设备会话。</para>
/// </summary>
/// <param name="bringUpPolicy">Bring-up policy owned by this protocol, or <see langword="null"/> for a bare factory.
/// <para>本协议拥有的拉起策略；纯工厂为 <see langword="null"/>。</para></param>
internal sealed class IpOverUsbDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    /// <inheritdoc/>
    public DeviceSessionKind Kind => DeviceSessionKind.IpOverUsb;

    /// <summary>Gets the bring-up policy carried by this factory, when one was supplied.
    /// <para>获取本工厂携带的拉起策略（如提供）。</para></summary>
    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    /// <inheritdoc/>
    public async Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.IpOverUsb);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await IpOverUsbDeviceSession.OpenAsync(usb, cancellationToken).ConfigureAwait(false);
    }
}