namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// Lifecycle state of a device Comm holds after a successful bring-up.
/// <para>Comm 在拉起成功后持有的设备所处生命周期状态。</para>
/// </summary>
public enum DeviceSettledState
{
    /// <summary>The device is handshaken and available for borrow. <para>设备已完成握手，可被借用。</para></summary>
    Settled,

    /// <summary>A release is draining borrows; new borrows are refused.
    /// <para>释放正在等待借用归还；新的借用被拒绝。</para></summary>
    Releasing,

    /// <summary>The device was released and its lease is gone.
    /// <para>设备已释放，其租约不复存在。</para></summary>
    Released,
}