using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Knowledge.Ports;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Declares the bring-up capabilities of the Windows Phone IpOverUsb tunnel protocol: it runs only on the Lumia
/// normal-mode IpOverUsb bulk function, so a serial fallback is not a legal shape for it.
/// <para>声明 Windows Phone IpOverUsb 隧道协议的拉起能力：它只运行在 Lumia 正常模式 IpOverUsb 批量功能上，因此串口
/// 回退不是它的合法形态。</para>
/// </summary>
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