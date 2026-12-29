using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.Amlogic;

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