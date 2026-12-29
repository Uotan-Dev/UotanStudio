using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

internal sealed class WindowsPhoneBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => WindowsPhoneConstants.ProtocolToken;

    /// <summary>
    /// Answers <see langword="false"/>: the JSON-RPC exchange is bulk traffic on the NewCombi USB interface, which a
    /// VCOM/CDC serial pipe cannot carry.
    /// <para>返回 <see langword="false"/>：JSON-RPC 交互是 NewCombi USB 接口上的批量传输，VCOM/CDC 串口管道无法承载。</para>
    /// </summary>
    public bool SupportsSerialTransport => false;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.WindowsPhone;
}