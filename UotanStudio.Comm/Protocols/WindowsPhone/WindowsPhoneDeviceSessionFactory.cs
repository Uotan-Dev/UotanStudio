using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Builds a read-only Nokia Care Suite JSON-RPC session over the leased NewCombi USB interface.
/// <para>在已租用的 NewCombi USB 接口之上构建只读 Nokia Care Suite JSON-RPC 会话。</para>
/// </summary>
/// <param name="bringUpPolicy">Bring-up policy owned by this protocol, or <see langword="null"/> for a bare factory.
/// <para>本协议拥有的拉起策略；纯工厂为 <see langword="null"/>。</para></param>
internal sealed class WindowsPhoneDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    /// <inheritdoc/>
    public DeviceSessionKind Kind => DeviceSessionKind.WindowsPhone;

    /// <summary>Gets the bring-up policy carried by this factory, when one was supplied.
    /// <para>获取本工厂携带的拉起策略（如提供）。</para></summary>
    internal IDeviceBringUpPolicy? BringUpPolicy { get; } = bringUpPolicy;

    /// <inheritdoc/>
    public async Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.WindowsPhone);
        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return await WindowsPhoneDeviceSession.OpenAsync(usb, cancellationToken).ConfigureAwait(false);
    }
}