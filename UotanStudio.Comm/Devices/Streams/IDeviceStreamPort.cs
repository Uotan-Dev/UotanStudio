using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// The one exception to command-only access: a caller may hold long-lived channels for shell, logcat, file transfer
/// or mirroring. Comm allocates and tracks every stream so concurrent ones never race on the shared session. When the
/// protocol's <see cref="DeviceStreamCapability.AllowsCommandsDuringStream"/> is <see langword="false"/>, the
/// command port refuses commands until every stream on that device is closed.
/// <para>“只发指令”的唯一例外：调用方可持有用于 shell、logcat、文件传输或投屏的长期通道。Comm 分配并跟踪每条流，
/// 使并发的流绝不在共享会话上相互竞争。当协议的
/// <see cref="DeviceStreamCapability.AllowsCommandsDuringStream"/> 为 <see langword="false"/> 时，指令端口在该设备
/// 所有流关闭之前拒绝执行指令。</para>
/// </summary>
public interface IDeviceStreamPort
{
    /// <summary>Streams currently open on one device. <para>某设备上当前开启的流。</para></summary>
    /// <param name="device">The device to inspect. <para>要检查的设备。</para></param>
    /// <returns>The live stream identifiers, in allocation order. <para>按分配顺序排列的在线流标识。</para></returns>
    IReadOnlyList<long> ActiveStreams(DeviceEndpointId device);

    /// <summary>Opens one long-lived channel on a settled device. <para>在已稳定设备上开启一条长期通道。</para></summary>
    /// <param name="request">The channel to open. <para>要开启的通道。</para></param>
    /// <param name="cancellationToken">Cancels the open; already-open streams are unaffected.
    /// <para>取消开启；已开启的流不受影响。</para></param>
    /// <returns>The held stream, which the caller must dispose.
    /// <para>被持有的流，调用方必须释放。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.
    /// <para><paramref name="request"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="DeviceStreamNotSupportedException">The device is not settled, its protocol exposes no
    /// streams, or the protocol does not offer this kind. <para>设备未稳定、其协议不提供流，或协议不提供该类型。</para></exception>
    /// <exception cref="DeviceStreamCapacityException">The device already holds the protocol's maximum number of
    /// streams. <para>该设备已持有协议允许的最大流数量。</para></exception>
    Task<IDeviceStreamSession> OpenStreamAsync(DeviceStreamRequest request,
        CancellationToken cancellationToken = default);
}