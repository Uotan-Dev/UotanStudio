using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// Declares the bring-up capabilities of the Amlogic WorldCup burning protocol: it runs only on the USB vendor
/// request pipe the gadget publishes, so a serial fallback is not a legal shape for it.
/// <para>声明 Amlogic WorldCup 烧录协议的拉起能力：它只运行在设备公布的 USB 厂商请求管道上，因此串口回退不是它的合法形态。</para>
/// </summary>
internal sealed class AmlogicBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => "amlogic";

    /// <summary>
    /// Answers <see langword="false"/>: every exchange is a vendor control or bulk transfer on the vendor-specific
    /// interface, which a VCOM/CDC pipe cannot carry.
    /// <para>返回 <see langword="false"/>：每次交互都是厂商特有接口上的厂商控制或批量传输，VCOM/CDC 管道无法承载。</para>
    /// </summary>
    public bool SupportsSerialTransport => false;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Amlogic;
}