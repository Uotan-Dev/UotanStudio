using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Hisi;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Devices.Services.Sessions;

internal sealed class HisiDeviceSessionFactory : IDeviceSessionFactory
{
    internal HisiDeviceSessionFactory(HisiBringUpPolicy? bringUpPolicy = null)
        => BringUpPolicy = bringUpPolicy ?? new HisiBringUpPolicy();

    internal HisiBringUpPolicy BringUpPolicy { get; }
    public DeviceSessionKind Kind => DeviceSessionKind.Hisi;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.Hisi);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            var named = endpoint.Transport == "Serial" && string.Equals(endpoint.Address, serial.PortName, StringComparison.Ordinal);
            BringUpPolicy.ValidateArrival(named ? null : endpoint.Usb ?? throw new NotSupportedException("Missing USB identity."), serial.BaudRate);
            return Task.FromResult<object>(new HisiSession(serial));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        var number = BringUpPolicy.ResolveInterface(usb);
        return Task.FromResult<object>(new HisiSession(new UsbDeviceTransport(usb),
            token => BringUpPolicy.PrepareUsb(usb, number, token)));
    }
}