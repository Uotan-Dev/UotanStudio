using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.Edl;

/// <summary>
/// Declares that the Qualcomm Sahara/Firehose handshake runs unchanged over the vendor serial pipe a 9008-class
/// endpoint may be bound to, so a serial transport is a legal shape for this protocol.
/// <para>声明高通 Sahara/Firehose 握手可在 9008 类端点可能绑定的厂商串口管道上原样运行，因此串口传输是该协议的
/// 合法形态。</para>
/// </summary>
internal sealed class EdlBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => "edl";

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Edl;
}