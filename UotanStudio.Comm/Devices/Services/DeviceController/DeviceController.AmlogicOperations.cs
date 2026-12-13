using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Protocols.Amlogic;

namespace UotanStudio.Comm.Devices.Services;

/// <summary>
/// Amlogic multi-step work orchestrated inside Comm: the host states what it wants done and Comm owns the device,
/// the session and the release, so no lease crosses the boundary.
/// <para>在 Comm 内部编排的 Amlogic 多步工作：宿主只说明要做什么，Comm 持有设备、会话与释放，因此没有租约跨过边界。</para>
/// </summary>
public sealed partial class DeviceController
{
    /// <summary>
    /// Reads the burning status a status row shows: the identified stage, the version tuple and, at the boot-ROM
    /// stage, the chip id.
    /// <para>读取状态行显示的烧录状态：已识别阶段、版本元组，以及在 boot ROM 阶段读取的芯片 ID。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the Amlogic endpoint. <para>Amlogic 端点的稳定键。</para></param>
    /// <param name="cancellationToken">Cancels the query. <para>取消本次查询。</para></param>
    /// <returns>The reported status. <para>上报的状态。</para></returns>
    public Task<AmlogicDeviceStatus> QueryAmlogicStatusAsync(string deviceKey,
        CancellationToken cancellationToken = default)
        => RunAmlogicAsync(deviceKey, (session, token) => session.ReadStatusAsync(token), cancellationToken);

    /// <summary>
    /// Runs one Amlogic flash plan against a settled endpoint, applying the given scope and confirmation.
    /// <para>对已稳定端点执行一个 Amlogic 烧录计划，应用给定的范围与确认。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="plan">Loaded plan to execute. <para>已加载的待执行计划。</para></param>
    /// <param name="options">Run scope, confirmation and completion action. <para>运行范围、确认与完成动作。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the operation and the plan work. <para>取消本次操作与计划工作。</para></param>
    /// <returns>A task completing when the stage work finished. <para>阶段工作完成后完成的任务。</para></returns>
    public Task FlashAmlogicAsync(string deviceKey, AmlogicFlashPlan plan, AmlogicFlashOptions options,
        IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        return RunAmlogicAsync(deviceKey, async (session, token) =>
        {
            await session.FlashAsync(plan, options, progress, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Verifies the stored partitions a plan names without writing anything.
    /// <para>校验计划点名的已存分区，不写入任何内容。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="plan">Plan whose storage partitions are checked. <para>其存储分区待校验的计划。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the operation. <para>取消本次操作。</para></param>
    /// <returns>A task completing when every record was checked. <para>每条记录都校验后完成的任务。</para></returns>
    public Task VerifyAmlogicAsync(string deviceKey, AmlogicFlashPlan plan,
        IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return RunAmlogicAsync(deviceKey, async (session, token) =>
        {
            await session.VerifyAsync(plan, progress, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Leaves the burning stage by rebooting or powering the device off.
    /// <para>通过重启或关机离开烧录阶段。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="mode">How the device leaves the stage. <para>设备离开阶段的方式。</para></param>
    /// <param name="cancellationToken">Cancels the commands. <para>取消本次命令。</para></param>
    /// <returns>A task completing once the commands were sent. <para>命令发出后完成的任务。</para></returns>
    public Task RebootAmlogicAsync(string deviceKey, AmlogicRebootMode mode,
        CancellationToken cancellationToken = default)
        => RunAmlogicAsync(deviceKey, async (session, token) =>
        {
            await session.RebootAsync(mode, token).ConfigureAwait(false);
            return true;
        }, cancellationToken);

    private Task<TResult> RunAmlogicAsync<TResult>(string deviceKey,
        Func<AmlogicDeviceSession, CancellationToken, Task<TResult>> body, CancellationToken cancellationToken)
        => Operations.RunAsync(new DeviceOperationRequest
        {
            DeviceKey = deviceKey,
            Kind = DeviceSessionKind.Amlogic,
        }, async (lease, token) =>
        {
            if (!lease.TryGetSession<AmlogicDeviceSession>(out var session))
            {
                throw new IOException("The selected device does not expose an Amlogic session.");
            }

            return await body(session, token).ConfigureAwait(false);
        }, cancellationToken);
}