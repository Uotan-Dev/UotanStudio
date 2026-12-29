using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.Edl;

internal sealed class EdlBringUpPolicy : IDeviceBringUpPolicy
{
    /// <inheritdoc/>
    public string ProtocolToken => "edl";

    /// <inheritdoc/>
    public bool SupportsSerialTransport => true;

    /// <inheritdoc/>
    public DeviceSessionKind SessionKind => DeviceSessionKind.Edl;
}