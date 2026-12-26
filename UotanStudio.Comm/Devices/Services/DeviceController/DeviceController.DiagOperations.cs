using UotanStudio.Comm.Devices.Operations;

namespace UotanStudio.Comm.Devices.Services;

public sealed partial class DeviceController
{
    private IDiagOperations? _diag;

    /// <summary>Runs Qualcomm DIAG work through scoped Comm-owned operations. <para>通过 Comm 持有的作用域操作执行高通 DIAG 工作。</para></summary>
    /// <value>The DIAG operation facade. <para>DIAG 操作门面。</para></value>
    public IDiagOperations Diag => _diag ??= new DiagOperations(Operations);
}