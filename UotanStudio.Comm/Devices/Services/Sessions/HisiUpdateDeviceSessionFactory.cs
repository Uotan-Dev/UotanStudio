using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.HisiUpdate;
using UotanStudio.Comm.Transports.Abstractions;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Devices.Services.Sessions;

internal sealed class HisiUpdateDeviceSessionFactory : IDeviceSessionFactory
{
    internal HisiUpdateBringUpPolicy BringUpPolicy { get; } = new();

    public DeviceSessionKind Kind => DeviceSessionKind.HisiUpdate;

    public Task<object> CreateAsync(DeviceEndpoint endpoint, IAsyncDisposable transport,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LeasedTransport.RequireProtocol(endpoint, ProtocolId.HisiUpdate);
        if (LeasedTransport.TryUnwrap<SerialTransport>(transport, out var serial))
        {
            var named = endpoint.Transport == "Serial" &&
                string.Equals(endpoint.Address, serial.PortName, StringComparison.Ordinal);
            BringUpPolicy.ValidateArrival(
                named ? null : endpoint.Usb ?? throw new NotSupportedException("Missing USB identity."),
                serial.BaudRate);
            return Task.FromResult<object>(new HisiUpdateSession(serial));
        }

        var usb = LeasedTransport.Require<IUsbDeviceSession>(transport, Kind);
        ValidateUsb(usb);
        return Task.FromResult<object>(new HisiUpdateSession(new UsbDeviceTransport(usb)));
    }

    private void ValidateUsb(IUsbDeviceSession usb)
    {
        var info = usb.DeviceInfo;
        BringUpPolicy.ValidateArrival(
            new UsbEndpointDetails(info.SourceApiKind, info.DevicePath, info.VendorId, info.ProductId,
                info.InterfaceClass, info.InterfaceSubClass, info.InterfaceProtocol),
            BringUpPolicy.BaudRate);
        byte? selected = null;
        byte inAddress = 0;
        byte outAddress = 0;
        foreach (var iface in info.Interfaces)
        {
            if (!string.Equals(UsbProtocolClassifier.ClassifyInterface(iface.Class, iface.SubClass, iface.Protocol),
                    ProtocolId.HisiUpdate.Value, StringComparison.Ordinal))
            {
                continue;
            }

            if (selected is not null)
            {
                throw new IOException("The leased USB device exposes more than one HiSilicon USB Update interface.");
            }

            if (!TryResolveBulkPair(iface, out inAddress, out outAddress))
            {
                throw new IOException(
                    "The HiSilicon USB Update interface must expose exactly one bulk IN and one bulk OUT endpoint.");
            }

            selected = iface.InterfaceNumber;
        }

        if (selected is null)
        {
            throw new IOException("The leased USB interface is not the HiSilicon USB Update ff/13/23 interface.");
        }

        if (usb.EndpointIn != inAddress || usb.EndpointOut != outAddress)
        {
            throw new IOException("The leased USB session did not bind the HiSilicon USB Update bulk endpoint pair.");
        }
    }

    private static bool TryResolveBulkPair(UsbInterfaceInfo iface, out byte inAddress, out byte outAddress)
    {
        inAddress = 0;
        outAddress = 0;
        if (iface.Endpoints.Count != 2)
        {
            return false;
        }

        foreach (var endpoint in iface.Endpoints)
        {
            if ((endpoint.Attributes & 3) != 2)
            {
                return false;
            }

            if ((endpoint.EndpointAddress & 0x80) != 0)
            {
                if (inAddress != 0)
                {
                    return false;
                }

                inAddress = endpoint.EndpointAddress;
            }
            else
            {
                if (outAddress != 0)
                {
                    return false;
                }

                outAddress = endpoint.EndpointAddress;
            }
        }

        return inAddress != 0 && outAddress != 0;
    }
}