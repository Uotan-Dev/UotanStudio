using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;

namespace UotanStudio.Comm.Devices.Settling;

/// <summary>
/// A device Comm brought up and now holds. Callers borrow it for the duration of one operation; nobody else may own
/// the lease, which is what keeps a single writer per device without the host tracking ownership.
/// <para>Comm 已拉起并正在持有的设备。调用方仅在一次操作期间借用它；其他任何方都不得拥有该租约，这正是
/// 在宿主不跟踪所有权的前提下保证每设备单写入者的方式。</para>
/// </summary>
public interface ISettledDevice
{
    /// <summary>Exact endpoint identity this device was settled under.
    /// <para>该设备稳定时所依据的精确端点身份。</para></summary>
    /// <value>The leased endpoint identity. <para>被租用的端点身份。</para></value>
    DeviceEndpointId Id { get; }

    /// <summary>The endpoint this device was opened on. <para>该设备的开启端点。</para></summary>
    /// <value>The exact endpoint record, including any observed USB details.
    /// <para>精确端点记录，含已观测的 USB 详细信息。</para></value>
    DeviceEndpoint Endpoint { get; }

    /// <summary>Kind of protocol session Comm keeps alive for this device.
    /// <para>Comm 为该设备保持存活的协议会话类型。</para></summary>
    /// <value>The negotiated session kind. <para>已协商确定的会话类型。</para></value>
    DeviceSessionKind Kind { get; }

    /// <summary>Current settlement state. <para>当前稳定状态。</para></summary>
    /// <value>The lifecycle state. <para>生命周期状态。</para></value>
    DeviceSettledState State { get; }

    /// <summary>Instant the device finished its handshake. <para>设备完成握手的时刻。</para></summary>
    /// <value>A UTC timestamp. <para>UTC 时间戳。</para></value>
    DateTimeOffset SettledAt { get; }

    /// <summary>Number of live claims on this device. <para>该设备当前的在线认领数。</para></summary>
    /// <value>A non-negative count. <para>非负计数。</para></value>
    int ActiveBorrows { get; }

    /// <summary>
    /// Borrows the device, waiting up to <paramref name="wait"/> for a release that is already draining.
    /// <para>借用该设备；若已有释放正在排空，最多等待 <paramref name="wait"/>。</para>
    /// </summary>
    /// <param name="wait">How long to wait for a draining release, or <see langword="null"/> to wait for it to
    /// finish without a bound. <para>等待排空中释放的时长；为 <see langword="null"/> 时无界等待其结束。</para></param>
    /// <param name="cancellationToken">Cancels the wait. <para>取消等待。</para></param>
    /// <returns>An owned claim that must be disposed. <para>必须释放的认领句柄。</para></returns>
    /// <exception cref="ObjectDisposedException">The device is no longer settled.
    /// <para>设备已不再处于稳定状态。</para></exception>
    /// <exception cref="TimeoutException">The release did not drain inside <paramref name="wait"/>.
    /// <para>释放在 <paramref name="wait"/> 内未排空。</para></exception>
    IDeviceBorrow Borrow(TimeSpan? wait = null, CancellationToken cancellationToken = default);
}