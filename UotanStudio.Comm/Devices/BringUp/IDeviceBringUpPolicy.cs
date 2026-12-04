using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.BringUp;

/// <summary>
/// Declares the bring-up capabilities a protocol owns, so the unified device-discovery lifecycle never needs a
/// vendor list of its own.
/// <para>声明协议自身拥有的拉起能力，使统一的设备发现生命周期不再需要自己的厂商清单。</para>
/// </summary>
/// <remarks>
/// Every member describes what the protocol can do rather than which vendor it belongs to. A new protocol plugs in
/// by shipping one implementation beside its wire code, so no central switch, table or vendor identifier has to
/// change.
/// <para>每个成员描述协议能做什么，而不是它属于哪个厂商。新协议只需在自身线路代码旁提供一个实现即可接入，
/// 无需修改任何中心分支、表或厂商标识。</para>
/// </remarks>
public interface IDeviceBringUpPolicy
{
    /// <summary>
    /// Canonical lower-case protocol tag, identical to the token the shared USB classifier reports.
    /// <para>规范的小写协议标记，与共享 USB 分类器上报的标记完全一致。</para>
    /// </summary>
    /// <value>A non-blank lower-case token such as <c>mtk</c>.
    /// <para>非空的小写标记，例如 <c>mtk</c>。</para></value>
    string ProtocolToken { get; }

    /// <summary>
    /// Whether the protocol's on-wire handshake also runs unchanged over a vendor serial (VCOM/CDC) pipe, so a
    /// driver-occupancy probe may resolve that exact port as the endpoint's transport.
    /// <para>协议的线路握手是否也能在厂商串口（VCOM/CDC）管道上原样运行，从而使驱动占用探测可以把该精确端口
    /// 解析为端点的传输。</para>
    /// </summary>
    /// <value><see langword="true"/> when a serial transport is a valid shape for this protocol.
    /// <para>串口传输对该协议是合法形态时为 <see langword="true"/>。</para></value>
    bool SupportsSerialTransport { get; }

    /// <summary>
    /// Session kind the controller builds for this protocol's endpoints, so bring-up never maps a token to a kind
    /// through a central table.
    /// <para>控制器为该协议端点构建的会话类型，使拉起无需经中心表把标记映射为类型。</para>
    /// </summary>
    /// <value>The session kind this protocol owns. <para>该协议拥有的会话类型。</para></value>
    DeviceSessionKind SessionKind { get; }
}