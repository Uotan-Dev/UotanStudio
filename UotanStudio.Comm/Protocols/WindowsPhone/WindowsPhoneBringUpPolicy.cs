using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Declares the bring-up capabilities of the Nokia Care Suite JSON-RPC protocol: it runs only on the Lumia
/// normal-mode NewCombi bulk interface, so a serial fallback is not a legal shape for it.
/// <para>声明 Nokia Care Suite JSON-RPC 协议的拉起能力：它只运行在 Lumia 正常模式 NewCombi 批量接口上，因此串口回退
/// 不是它的合法形态。</para>
/// </summary>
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