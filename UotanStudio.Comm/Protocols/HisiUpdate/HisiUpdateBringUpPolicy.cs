using System.IO.Ports;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;

namespace UotanStudio.Comm.Protocols.HisiUpdate;

/// <summary>
/// Bring-up policy for HiSilicon USB Update: serial fallback runs at 9600 baud with no modem lines, and a USB
/// arrival must carry the Huawei vendor identity. Interface triple and endpoint-pair validation belong to the
/// classifier and the session factory.
/// <para>麒麟 USB Update 的拉起策略：串口回退以 9600 波特率且不驱动 modem 线路运行；USB 到达必须携带华为厂商身份；
/// 接口三元组与端点对校验由分类器与会话工厂负责。</para>
/// </summary>
internal sealed class HisiUpdateBringUpPolicy : IDeviceBringUpPolicy, ISerialLinePolicy
{
    internal const int FixedBaudRate = 9600;

    /// <inheritdoc/>
    public string ProtocolToken => ProtocolId.HisiUpdate.Value;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.HisiUpdate;

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public int BaudRate => FixedBaudRate;

    /// <inheritdoc/>
    public Handshake FlowControl => Handshake.None;

    /// <inheritdoc/>
    public bool DtrEnable => false;

    /// <inheritdoc/>
    public void ValidateArrival(UsbEndpointDetails? usb, int baudRate)
    {
        if (baudRate != FixedBaudRate)
        {
            throw new NotSupportedException("HiSilicon USB Update requires its exact 9600 baud download line.");
        }

        if (usb is not null && usb.VendorId != BootPortTable.HuaweiVendorId)
        {
            throw new NotSupportedException("HiSilicon USB Update requires the Huawei vendor identity.");
        }
    }
}