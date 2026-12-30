using System.IO.Ports;
using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.BringUp;

internal interface ISerialLinePolicy
{
    int BaudRate { get; }
    Handshake FlowControl { get; }
    bool DtrEnable { get; }
    void ValidateArrival(UsbEndpointDetails? usb, int baudRate);
}