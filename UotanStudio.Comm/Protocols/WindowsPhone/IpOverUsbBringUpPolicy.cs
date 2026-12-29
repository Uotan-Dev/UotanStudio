using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal sealed class IpOverUsbBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;

    /// <summary>
    /// Answers <see langword="false"/>: IpOverUsb is bulk traffic on the vendor USB function, which a VCOM/CDC serial
    /// pipe cannot carry.
    /// <para>返回 <see langword="false"/>：IpOverUsb 是厂商 USB 功能上的批量传输，VCOM/CDC 串口管道无法承载。</para>
    /// </summary>
    public bool SupportsSerialTransport => false;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.IpOverUsb;
}