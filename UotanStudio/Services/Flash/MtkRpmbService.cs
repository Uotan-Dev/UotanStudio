using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>
/// Read-only RPMB capture entry point on devices the monitor leases: the session body lives in Comm, and this
/// service only adapts Comm's synchronous progress records to <see cref="FlashProgress"/>.
/// <para>设备监视器租约下的只读 RPMB 捕获入口：会话体位于 Comm，本服务只把 Comm 的同步进度记录适配为
/// <see cref="FlashProgress"/>。</para>
/// </summary>
internal static class MtkRpmbService
{
    /// <summary>Captures RPMB bytes on a session the device lease already owns.
    /// <para>在设备租约已持有的会话上捕获 RPMB 字节。</para></summary>
    /// <param name="session">A leased MTK session whose active family matches <see cref="MtkRpmbCaptureRequest.Family"/>.
    /// <para>已租用的联发科会话，其活动家族需与 <see cref="MtkRpmbCaptureRequest.Family"/> 一致。</para></param>
    /// <param name="request">The family, shape, range, bounds and destination.
    /// <para>家族、形态、范围、边界与目标文件。</para></param>
    /// <param name="progress">Optional phase progress labelled <c>rpmb</c>. <para>可选的、标签为 <c>rpmb</c> 的阶段进度。</para></param>
    /// <param name="cancellationToken">Cancellation for the exchange and the publish.
    /// <para>交换与落盘的取消令牌。</para></param>
    /// <returns>The published byte count, digest and device-reported numbers.
    /// <para>落盘字节数、摘要以及设备上报的数值。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> or <paramref name="request"/> is null.
    /// <para><paramref name="session"/> 或 <paramref name="request"/> 为 null。</para></exception>
    /// <exception cref="ArgumentException">The destination path is blank. <para>目标路径为空白。</para></exception>
    /// <exception cref="InvalidOperationException">The request carries the authenticated-write opt-in.
    /// <para>请求携带认证写入开关。</para></exception>
    internal static Task<MtkRpmbCaptureResult> CaptureAsync(MtkSession session, MtkRpmbCaptureRequest request,
        IProgress<FlashProgress>? progress, CancellationToken cancellationToken = default)
        => MtkMaintenanceOperations.CaptureRpmbAsync(session, request, AdaptProgress(progress), cancellationToken);

    /// <summary>Captures RPMB bytes on an enumerated MTK endpoint under the device monitor's lease.
    /// <para>在设备监视器租约下，为已枚举出的联发科端点捕获 RPMB 字节。</para></summary>
    /// <param name="endpoint">A discovered MTK endpoint. <para>已发现的联发科端点。</para></param>
    /// <param name="request">The family, shape, range, bounds and destination.
    /// <para>家族、形态、范围、边界与目标文件。</para></param>
    /// <param name="progress">Optional phase progress. <para>可选的阶段进度。</para></param>
    /// <param name="cancellationToken">Cancellation for the whole capture. <para>整个捕获的取消令牌。</para></param>
    /// <returns>The published byte count, digest and device-reported numbers.
    /// <para>落盘字节数、摘要以及设备上报的数值。</para></returns>
    /// <exception cref="InvalidOperationException">The request carries the authenticated-write opt-in.
    /// <para>请求携带认证写入开关。</para></exception>
    /// <exception cref="NotSupportedException">The family cannot speak the requested shape.
    /// <para>该家族无法表达所请求的形态。</para></exception>
    internal static async Task<MtkRpmbCaptureResult> CaptureOnEndpointAsync(DetectedDevice endpoint,
        MtkRpmbCaptureRequest request, IProgress<FlashProgress>? progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(request);
        MtkMaintenanceOperations.ValidateRpmbCaptureRequest(request);
        return await App.DeviceMonitor.RunMtkAsync(endpoint,
            session => MtkMaintenanceOperations.CaptureRpmbAsync(session, request, AdaptProgress(progress),
                cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Queries the RPMB capacity read-only under the device monitor's lease and requests the XFlash storage
    /// status, keeping the reply undecoded except for the capacity field of the discovered geometry.
    /// <para>在设备监视器租约下只读查询 RPMB 容量并请求 XFlash 存储状态，除已发现几何信息中的容量字段外
    /// 应答保持未解码。</para>
    /// </summary>
    /// <param name="endpoint">A discovered MTK endpoint. <para>已发现的联发科端点。</para></param>
    /// <param name="cancellationToken">Cancellation for the whole query. <para>整个查询的取消令牌。</para></param>
    /// <returns>The device-reported capacity and the undecoded status reply.
    /// <para>设备上报的容量与未解码的状态应答。</para></returns>
    /// <exception cref="InvalidOperationException">
    /// The session never reached the XFlash storage-ready state, or the storage family has no RPMB area.
    /// <para>会话未进入 XFlash 存储就绪状态，或该存储族没有 RPMB 区域。</para>
    /// </exception>
    /// <exception cref="MtkProtocolException">A control frame was malformed or rejected.
    /// <para>控制帧格式错误或被拒绝。</para></exception>
    /// <exception cref="TimeoutException">The exchange deadline expired.
    /// <para>交换截止时间到期。</para></exception>
    /// <exception cref="OperationCanceledException">The operation was cancelled at a cooperative point.
    /// <para>操作在任一协作点被取消。</para></exception>
    internal static Task<MtkRpmbStatusResult> QueryCapacityOnEndpointAsync(DetectedDevice endpoint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return App.DeviceMonitor.RunMtkAsync(endpoint,
            session => MtkMaintenanceOperations.QueryRpmbStatusAsync(session, null, cancellationToken),
            cancellationToken);
    }

    /// <summary>Wraps a host progress sink so Comm's synchronous records reach it unchanged.
    /// <para>包装宿主进度接收器，使 Comm 的同步记录原样抵达。</para></summary>
    /// <param name="progress">The host sink, or <see langword="null"/>.
    /// <para>宿主接收器，可为 <see langword="null"/>。</para></param>
    /// <returns>The adapted sink, or <see langword="null"/> when none was supplied.
    /// <para>适配后的接收器；未提供时为 <see langword="null"/>。</para></returns>
    private static IProgress<MtkMaintenanceProgress>? AdaptProgress(IProgress<FlashProgress>? progress) =>
        progress is null ? null : new FlashProgressAdapter(progress);

    /// <summary>Forwarding adapter that keeps progress delivery synchronous.
    /// <para>保持进度同步投递的转发适配器。</para></summary>
    /// <param name="inner">The host sink to forward into. <para>要转发到的宿主接收器。</para></param>
    private sealed class FlashProgressAdapter(IProgress<FlashProgress> inner) : IProgress<MtkMaintenanceProgress>
    {
        /// <summary>Forwards one Comm record as a host progress entry.
        /// <para>把一条 Comm 记录转发为宿主进度条目。</para></summary>
        /// <param name="value">The record to forward. <para>要转发的记录。</para></param>
        public void Report(MtkMaintenanceProgress value)
            => inner.Report(new FlashProgress(value.Partition, value.Percent, value.Message));
    }
}