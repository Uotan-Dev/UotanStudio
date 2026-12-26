using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;

namespace UotanStudio.Comm.Protocols.Diag;

internal sealed class DiagBringUpPolicy : IDeviceBringUpPolicy
{
    public string ProtocolToken => ProtocolId.Diag.Value;
    public bool SupportsSerialTransport => true;
    public DeviceSessionKind SessionKind => DeviceSessionKind.Diagnostic;
}