namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// Observed Qualcomm 05C6:90DB composite layout for classic DIAG discovery.
/// <para>已观测的高通 05C6:90DB 复合布局，用于 classic DIAG 发现。</para>
/// </summary>
/// <remarks>
/// The profile records only the interfaces confirmed by read-only PnP inspection: MI_00 is the qcwdfserial
/// DIAG endpoint and MI_05 is the WinUSB ADB endpoint. The remaining interfaces are intentionally not claimed.
/// <para>该配置只记录只读 PnP 检查确认的接口：MI_00 是 qcwdfserial DIAG 端点，MI_05 是 WinUSB ADB 端点；其余接口有意不认领。</para>
/// </remarks>
public static class QualcommDiagProfile
{
    /// <summary>Qualcomm USB vendor id. <para>高通 USB 厂商 ID。</para></summary>
    public const ushort VendorId = 0x05C6;

    /// <summary>Observed 90DB composite product id. <para>已观测的 90DB 复合产品 ID。</para></summary>
    public const ushort ProductId = 0x90DB;

    /// <summary>MI_00 interface carrying classic DIAG over qcwdfserial. <para>承载 qcwdfserial classic DIAG 的 MI_00 接口。</para></summary>
    public const byte DiagInterfaceNumber = 0;

    /// <summary>MI_05 interface carrying ADB over WinUSB. <para>承载 WinUSB ADB 的 MI_05 接口。</para></summary>
    public const byte AdbInterfaceNumber = 5;

    /// <summary>Reports whether the VID/PID is the observed 90DB composite. <para>报告 VID/PID 是否为已观测的 90DB 复合设备。</para></summary>
    public static bool IsComposite(ushort vendorId, ushort? productId)
        => vendorId == VendorId && productId == ProductId;

    /// <summary>Maps a confirmed interface number to its communication protocol. <para>把已确认接口号映射到通信协议。</para></summary>
    /// <param name="interfaceNumber">Observed interface number. <para>已观测的接口号。</para></param>
    /// <returns><c>diag</c> for MI_00, <c>adb</c> for MI_05, otherwise <see langword="null"/>.
    /// <para>MI_00 返回 <c>diag</c>，MI_05 返回 <c>adb</c>，其余返回 <see langword="null"/>。</para></returns>
    public static string? ProtocolForInterface(byte interfaceNumber) => interfaceNumber switch
    {
        DiagInterfaceNumber => "diag",
        AdbInterfaceNumber => "adb",
        _ => null
    };
}