using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Discovery;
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
    private const int AmlogicReconnectPolicyTimeoutMs = 5_000;
    private const int AmlogicReconnectPollAttempts = 60;
    private const int AmlogicReconnectPollDelayMs = 250;
    private const int MaximumAmlogicStageRuns = 3;
    private static readonly TimeSpan AmlogicSettledBorrowWait = TimeSpan.FromSeconds(30);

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
    /// Runs one Amlogic flash plan against a settled endpoint, applying the given scope and confirmation. A
    /// partition run that starts in the boot ROM or SPL follows the USB re-enumeration through a fresh session
    /// instead of returning the boot handoff as an error, so the storage phase runs only after identify reports
    /// <c>v2_burning</c>.
    /// <para>对已稳定端点执行一个 Amlogic 烧录计划，应用给定的范围与确认。从 boot ROM 或 SPL 开始的分区运行
    /// 会经新会话跟随 USB 重枚举，而不是把引导交接作为错误返回，因此存储阶段只在身份识别报告
    /// <c>v2_burning</c> 后执行。</para>
    /// </summary>
    /// <param name="deviceKey">Stable key of the endpoint. <para>端点的稳定键。</para></param>
    /// <param name="plan">Loaded plan to execute. <para>已加载的待执行计划。</para></param>
    /// <param name="options">Run scope, confirmation and completion action. <para>运行范围、确认与完成动作。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the operation and the plan work. <para>取消本次操作与计划工作。</para></param>
    /// <returns>A task completing when the stage work finished. <para>阶段工作完成后完成的任务。</para></returns>
    public async Task FlashAmlogicAsync(string deviceKey, AmlogicFlashPlan plan, AmlogicFlashOptions options,
        IProgress<AmlogicFlashProgress>? progress, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceKey);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Mode != AmlogicFlashMode.Partition)
        {
            await RunAmlogicAsync(deviceKey, async (session, token) =>
            {
                await session.FlashAsync(plan, options, progress, token).ConfigureAwait(false);
                return true;
            }, cancellationToken).ConfigureAwait(false);
            return;
        }

        DeviceLease? lease = null;
        try
        {
            lease = await LeaseAmlogicDeviceAsync(deviceKey, cancellationToken).ConfigureAwait(false);
            for (var run = 1; run <= MaximumAmlogicStageRuns; run++)
            {
                if (!lease.TryGetSession<AmlogicDeviceSession>(out var session))
                {
                    throw new IOException("The selected device does not expose an Amlogic session.");
                }

                var previous = lease.Endpoint;
                var locationChain = CaptureUsbLocationChain(previous.UsbInfo!);
                try
                {
                    if (run > 1)
                    {
                        progress?.Report(new AmlogicFlashProgress("identify",
                            $"Device re-enumerated in {session.Status.Stage}; continuing the flash.", 0, 0));
                    }

                    await session.FlashAsync(plan, options, progress, cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (AmlogicStageTransitionException transition) when (run < MaximumAmlogicStageRuns)
                {
                    progress?.Report(new AmlogicFlashProgress("identify",
                        $"Stage {transition.Stage} completed its boot handoff; waiting for v2_burning re-enumeration.", 0, 0));
                    ReturnLoan(lease);
                    lease = null;
                    await ReleaseSettledDeviceAsync(previous.Id, cancellationToken).ConfigureAwait(false);
                    lease = await WaitForAmlogicReconnectAsync(previous, locationChain, cancellationToken)
                        .ConfigureAwait(false);
                    if (lease is null)
                    {
                        throw new IOException(
                            "The Amlogic device did not re-enumerate into the v2_burning stage after its boot handoff.",
                            transition);
                    }
                }
            }
        }
        finally
        {
            if (lease is not null)
            {
                ReturnLoan(lease);
            }
        }
    }

    private async Task<DeviceLease> LeaseAmlogicDeviceAsync(string deviceKey, CancellationToken cancellationToken)
    {
        var settled = await EnsureSettledAsync(deviceKey, DeviceSessionKind.Amlogic, cancellationToken)
            .ConfigureAwait(false);
        if (TryBorrowSettled(settled.Id, AmlogicSettledBorrowWait, out var loan) && loan is not null)
        {
            return loan.Lease;
        }

        throw new IOException("The Amlogic device '" + deviceKey + "' is settled but cannot be borrowed.");
    }

    private async Task<DeviceLease?> WaitForAmlogicReconnectAsync(DeviceEndpoint previous, string? locationChain,
        CancellationToken cancellationToken)
    {
        foreach (var policy in new[]
        {
            UsbReconnectIdentityPolicy.PhysicalLocation,
            UsbReconnectIdentityPolicy.PhysicalPort,
            UsbReconnectIdentityPolicy.Container
        })
        {
            try
            {
                var lease = await WaitForUsbReconnectAsync(previous, DeviceSessionKind.Amlogic, policy,
                    AmlogicReconnectPolicyTimeoutMs, cancellationToken, locationChain).ConfigureAwait(false);
                if (AcceptAmlogicReplacement(lease) is { } accepted)
                {
                    return accepted;
                }
            }
            catch (Exception exception) when (exception is NotSupportedException or TimeoutException)
            {
            }
        }

        for (var attempt = 1; attempt <= AmlogicReconnectPollAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt > 1)
            {
                await Task.Delay(AmlogicReconnectPollDelayMs, cancellationToken).ConfigureAwait(false);
            }

            if (await TryLeaseAmlogicEndpointAsync(previous, locationChain, cancellationToken).ConfigureAwait(false)
                is { } lease)
            {
                return lease;
            }
        }

        return null;
    }

    private DeviceLease? AcceptAmlogicReplacement(DeviceLease lease)
    {
        if (!lease.TryGetSession<AmlogicDeviceSession>(out var session)
            || session.Status.Stage != AmlogicBootStage.V2Burning)
        {
            ReturnLoan(lease);
            return null;
        }

        SettleAndBorrow(lease, DeviceSessionKind.Amlogic);
        return lease;
    }

    private async Task<DeviceLease?> TryLeaseAmlogicEndpointAsync(DeviceEndpoint previous, string? locationChain,
        CancellationToken cancellationToken)
    {
        DeviceLease? lease = null;
        try
        {
            var snapshot = await RefreshAsync(cancellationToken).ConfigureAwait(false);
            var expectedUsb = previous.Usb!;
            var candidates = snapshot.Endpoints
                .Where(endpoint => endpoint.Source == UsbDiscoverySource.SourceName
                    && endpoint.Route == "direct-usb"
                    && endpoint.Protocol == "amlogic"
                    && endpoint.Transport == previous.Transport
                    && endpoint.Usb is { } usb
                    && usb.Backend == expectedUsb.Backend
                    && usb.VendorId == expectedUsb.VendorId
                    && usb.ProductId == expectedUsb.ProductId
                    && endpoint.UsbInfo is { } info
                    && (locationChain is null
                        || string.Equals(CaptureUsbLocationChain(info), locationChain, StringComparison.Ordinal)))
                .Take(2)
                .ToArray();
            if (candidates.Length != 1)
            {
                return null;
            }

            lease = await OpenAsync(snapshot, candidates[0].Id, DeviceSessionKind.Amlogic, cancellationToken)
                .ConfigureAwait(false);
            if (AcceptAmlogicReplacement(lease) is { } accepted)
            {
                lease = null;
                return accepted;
            }

            lease = null;
            return null;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException
            or TimeoutException or AmlogicProtocolException or NotSupportedException)
        {
            return null;
        }
        finally
        {
            if (lease is not null)
            {
                ReturnLoan(lease);
            }
        }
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