using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal sealed class WindowsPhoneDeviceSessionFactory(IDeviceBringUpPolicy? bringUpPolicy = null) : IDeviceSessionFactory
{
    /// <inheritdoc/>
    public DeviceSessionKind Kind => DeviceSessionKind.WindowsPhone;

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