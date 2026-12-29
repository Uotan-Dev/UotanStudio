using System.IO.Ports;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Transports.Usb;
using UotanStudio.Comm.Transports.Usb.Abstractions;

namespace UotanStudio.Comm.Protocols.Hisi;

internal sealed class HisiBringUpPolicy : IDeviceBringUpPolicy, ISerialLinePolicy
{
    private const int BaudRate = 115200;

    public string ProtocolToken => ProtocolId.Hisi.Value;
    public DeviceSessionKind SessionKind => DeviceSessionKind.Hisi;
    public bool SupportsSerialTransport => true;
    public Handshake FlowControl => Handshake.RequestToSend;
    public bool DtrEnable => true;

    public void ValidateArrival(UsbEndpointDetails? usb, int baudRate)
    {
        if (baudRate != BaudRate || (usb is not null && !BootPortTable.IsPortOf(usb.VendorId, usb.ProductId, ProtocolToken)))
        {
            throw new NotSupportedException("Kirin VCOM requires its exact download port and 115200 baud.");
        }
    }

    internal byte ResolveInterface(IUsbDeviceSession usb)
    {
        var info = usb.DeviceInfo;
        if (!BootPortTable.IsPortOf(info.VendorId, info.ProductId, ProtocolToken)
            || usb.EndpointIn is < 0x81 or > 0x8F || usb.EndpointOut is 0 or > 0x0F)
        {
            throw new NotSupportedException("Not a Kirin VCOM USB bulk endpoint.");
        }

        byte? selected = null;
        foreach (var iface in info.Interfaces)
        {
            if (!iface.Endpoints.Any(ep => ep.EndpointAddress == usb.EndpointIn && (ep.Attributes & 3) == 2)
                || !iface.Endpoints.Any(ep => ep.EndpointAddress == usb.EndpointOut && (ep.Attributes & 3) == 2))
            {
                continue;
            }

            if (selected is not null || UsbProtocolClassifier.ClassifyInterface(iface.Class, iface.SubClass, iface.Protocol) is not null)
            {
                throw new NotSupportedException("Ambiguous or conflicting Kirin VCOM interface.");
            }

            selected = iface.InterfaceNumber;
        }

        return selected ?? throw new NotSupportedException("Kirin VCOM requires a verified bulk interface pair.");
    }

    internal static void PrepareUsb(IUsbDeviceSession usb, byte number, CancellationToken cancellationToken)
    {
        const int timeoutMs = 2000;
        cancellationToken.ThrowIfCancellationRequested();
        if (usb.ControlWrite(0x21, 0x20, 0, number, UsbControlRequestExtensions.BuildLineCodingPayload(BaudRate, 0, 0, 8), timeoutMs) != 7)
        {
            throw new IOException("Incomplete Kirin VCOM line coding transfer.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (usb.ControlWrite(0x21, 0x22, 3, number, [], timeoutMs) != 0)
        {
            throw new IOException("Invalid Kirin VCOM control line response.");
        }
    }
}