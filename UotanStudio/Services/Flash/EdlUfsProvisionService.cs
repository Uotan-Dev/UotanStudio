using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Services.Devices;

namespace UotanStudio.Services.Flash;

/// <summary>
/// Applies a UFS provisioning descriptor file to a device, writing descriptor slots only after explicit
/// confirmation and reporting the LUN table it would send.
/// <para>把一份 UFS provisioning 描述符文件落到设备，只在显式确认后写出描述符槽位，并报告将要发送的 LUN 表。</para>
/// </summary>
internal static class EdlUfsProvisionService
{
    /// <summary>
    /// Reports the UFS configuration that would be sent without touching the device: it reads the storage
    /// geometry once and never frames a <c>&lt;ufs&gt;</c> command.
    /// <para>报告将要发送的 UFS 配置而不接触设备：只读取一次存储几何，绝不成帧任何
    /// <c>&lt;ufs&gt;</c> 命令。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="profilePath">Path to the descriptor profile file. <para>描述符文件路径。</para></param>
    /// <param name="progress">Phase progress. <para>阶段进度。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <returns>A result describing what would be sent. <para>描述将要发送内容的结果。</para></returns>
    internal static async Task<FlashResult> PreviewAsync(DeviceTarget device, string profilePath,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null)
    {
        var profile = await UfsProvisionProfileLoader.LoadAsync(profilePath, ct).ConfigureAwait(false);
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.PreviewUfsProvisioningAsync(session, profile, programmerPath, initialization,
                EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }

    /// <summary>
    /// Writes the descriptor slots; an unconfirmed call is refused before any byte is issued.
    /// <para>写入描述符槽位；未确认时在发出任何字节之前拒绝。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="profilePath">Path to the descriptor profile file. <para>描述符文件路径。</para></param>
    /// <param name="confirmed">Whether the write was explicitly confirmed. <para>是否已显式确认写入。</para></param>
    /// <param name="progress">Phase progress. <para>阶段进度。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <returns>The provisioning result. <para>写入结果。</para></returns>
    internal static async Task<FlashResult> ProvisionAsync(DeviceTarget device, string profilePath, bool confirmed,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null)
    {
        var profile = await UfsProvisionProfileLoader.LoadAsync(profilePath, ct).ConfigureAwait(false);
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.ProvisionUfsAsync(session, profile, confirmed, programmerPath, initialization,
                EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }

    /// <summary>
    /// Discards the pending UFS configuration on the target; an unconfirmed call is refused before any byte
    /// is issued.
    /// <para>丢弃目标上待生效的 UFS 配置；未确认时在发出任何字节之前拒绝。</para>
    /// </summary>
    /// <param name="device">The target EDL device. <para>目标 EDL 设备。</para></param>
    /// <param name="confirmed">Whether the reset was explicitly confirmed. <para>是否已显式确认复位。</para></param>
    /// <param name="progress">Phase progress. <para>阶段进度。</para></param>
    /// <param name="ct">Cancellation token. <para>取消令牌。</para></param>
    /// <param name="programmerPath">Optional programmer override path. <para>可选的编程器覆盖路径。</para></param>
    /// <param name="initialization">Optional session authentication options. <para>可选的会话认证选项。</para></param>
    /// <returns>The reset result. <para>复位结果。</para></returns>
    internal static async Task<FlashResult> ResetAsync(DeviceTarget device, bool confirmed,
        IProgress<FlashProgress>? progress, CancellationToken ct, string? programmerPath = null,
        EdlInitializationOptions? initialization = null)
    {
        var outcome = await App.DeviceMonitor.RunEdlAsync(device.Endpoint, session =>
            EdlMaintenanceOperations.ResetUfsProvisioningAsync(session, confirmed, programmerPath, initialization,
                EdlMaintenanceProgressBridge.Relay(progress), ct), ct).ConfigureAwait(false);
        return new FlashResult { Success = outcome.Success, Summary = outcome.Summary };
    }
}