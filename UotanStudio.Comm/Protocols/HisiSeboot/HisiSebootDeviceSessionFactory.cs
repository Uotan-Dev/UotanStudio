using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services.Sessions;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.HisiSeboot;

internal sealed class HisiSebootDeviceSessionFactory : IDeviceSessionFactory
{
    internal HisiSebootBringUpPolicy BringUpPolicy { get; } = new();

    /// <inheritdoc/>
    public DeviceSessionKind Kind => DeviceSessionKind.HisiSeboot;

    /// <inheritdoc/>
    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.HisiSeboot);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            var named = endpoint.Transport == "Serial" &&
                string.Equals(endpoint.Address, serial.PortName, StringComparison.Ordinal);
            BringUpPolicy.ValidateArrival(named ? null : endpoint.Usb ?? throw new NotSupportedException("Missing USB identity."),
                serial.BaudRate);
            return Task.FromResult<object>(new HisiSebootSession(serial));
        }

        if (LeasedTransport.TryUnwrap<ICommTransport>(transport, out var raw))
        {
            return Task.FromResult<object>(new HisiSebootSession(raw));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        return Task.FromResult<object>(new HisiSebootSession(new UsbDeviceTransport(usb)));
    }
}