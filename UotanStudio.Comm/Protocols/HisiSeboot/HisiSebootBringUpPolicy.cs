using System.IO.Ports;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.HisiSeboot;

internal sealed class HisiSebootBringUpPolicy : IDeviceBringUpPolicy, ISerialLinePolicy
{
    internal const int FixedBaudRate = 115200;

    /// <inheritdoc/>
    public string ProtocolToken => ProtocolId.HisiSeboot.Value;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.HisiSeboot;

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public int BaudRate => FixedBaudRate;

    /// <inheritdoc/>
    public Handshake FlowControl => Handshake.None;

    /// <inheritdoc/>
    public bool DtrEnable => false;

    /// <summary>
    /// Validates the fixed 115200 baud download line shared by serial and VCOM paths.
    /// <para>校验串口与 VCOM 路径共用的固定 115200 波特下载线路。</para>
    /// </summary>
    /// <param name="usb">Observed USB details, or <see langword="null"/> for an explicit serial port.
    /// <para>已观测的 USB 详细信息；显式串口时为空。</para></param>
    /// <param name="baudRate">The serial baud rate. <para>串口波特率。</para></param>
    /// <exception cref="NotSupportedException">The baud rate is not 115200.
    /// <para>波特率不是 115200。</para></exception>
    public void ValidateArrival(UsbEndpointDetails? usb, int baudRate)
    {
        if (baudRate != FixedBaudRate)
        {
            throw new NotSupportedException("HiSilicon SEBOOT requires its exact 115200 baud download line.");
        }
    }
}