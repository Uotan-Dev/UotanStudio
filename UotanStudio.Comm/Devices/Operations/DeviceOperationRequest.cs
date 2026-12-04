using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Operations;

/// <summary>
/// Identifies the device an operation runs against, and how Comm should reach it when it is not settled yet.
/// <para>标识一次操作所针对的设备，以及设备尚未稳定时 Comm 该如何访问它。</para>
/// </summary>
public sealed record DeviceOperationRequest
{
    /// <summary>Stable key used to open the device when it is not settled.
    /// <para>设备尚未稳定时用于打开它的稳定键。</para></summary>
    /// <value>The USB device key accepted by <c>OpenLeaseByKeyAsync</c>.
    /// <para><c>OpenLeaseByKeyAsync</c> 接受的 USB 设备键。</para></value>
    public required string DeviceKey { get; init; }

    /// <summary>Session kind the operation needs. <para>操作需要的会话类型。</para></summary>
    /// <value>The protocol session the caller will use. <para>调用方将使用的协议会话。</para></value>
    public required DeviceSessionKind Kind { get; init; }

    /// <summary>Known endpoint identity, when discovery already projected one.
    /// <para>发现源已投影过时的已知端点身份。</para></summary>
    /// <value>The endpoint identity used to find an already-settled device, or <see langword="null"/>.
    /// <para>用于查找已稳定设备的端点身份；没有时为 <see langword="null"/>。</para></value>
    public DeviceEndpointId? Device { get; init; }

    /// <summary>How long to wait for another operation to release the device.
    /// <para>等待另一操作释放该设备的时长。</para></summary>
    /// <value>A positive wait, or <see langword="null"/> for the port's default.
    /// <para>正数等待时长；为 <see langword="null"/> 时使用端口默认值。</para></value>
    public TimeSpan? Wait { get; init; }
}