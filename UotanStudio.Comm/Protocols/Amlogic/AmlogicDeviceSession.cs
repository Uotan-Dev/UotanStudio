using System.Text;

namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>
/// Identity, stage and chip facts one Amlogic burning endpoint reported.
/// <para>一个 Amlogic 烧录端点上报的身份、阶段与芯片事实。</para>
/// </summary>
/// <param name="Stage">The burning stage the identify answer named. <para>身份应答所指的烧录阶段。</para></param>
/// <param name="UsbMode">The USB identity shape the endpoint enumerated as. <para>端点枚举时的 USB 身份形态。</para></param>
/// <param name="MajorVersion">Major firmware version byte. <para>固件主版本字节。</para></param>
/// <param name="MinorVersion">Minor firmware version byte. <para>固件次版本字节。</para></param>
/// <param name="StageMajor">Stage-major version byte. <para>阶段主版本字节。</para></param>
/// <param name="StageMinor">Stage-minor version byte. <para>阶段次版本字节。</para></param>
/// <param name="ChipId">Printable chip id read at the boot-ROM stage, or <see langword="null"/> when the stage does
/// not expose it. <para>在 boot ROM 阶段读取的可打印芯片 ID；阶段不提供该信息时为 <see langword="null"/>。</para></param>
public sealed record AmlogicDeviceStatus(AmlogicBootStage Stage, AmlogicUsbMode UsbMode, int MajorVersion,
    int MinorVersion, int StageMajor, int StageMinor, string? ChipId)
{
    /// <summary>Gets the identify tuple formatted as <c>major-minor-stageMajor-stageMinor</c>.
    /// <para>获取格式化为 <c>major-minor-stageMajor-stageMinor</c> 的身份元组。</para></summary>
    public string VersionText => $"{MajorVersion}-{MinorVersion}-{StageMajor}-{StageMinor}";

    /// <summary>Gets whether the endpoint is the WorldCup gadget rather than the ADNL gadget.
    /// <para>获取端点是否为 WorldCup 设备而非 ADNL 设备。</para></summary>
    public bool IsWorldCup => UsbMode == AmlogicUsbMode.WorldCup;

    /// <summary>Gets or sets whether the identify answer marked a password-protected chip.
    /// <para>获取或设置身份应答是否标记了受密码保护的芯片。</para></summary>
    public bool RequiresPassword { get; init; }
}

/// <summary>
/// One Amlogic burning endpoint after its identify exchange: it exposes the reported status, runs a flash plan,
/// verifies stored partitions and leaves the burning stage.
/// <para>完成身份交互后的一个 Amlogic 烧录端点：它暴露上报的状态、执行烧录计划、校验已存分区并离开烧录阶段。</para>
/// </summary>
/// <remarks>
/// The session owns no transport: it runs on the USB session the controller leased and never re-opens a device by
/// itself. A handoff that re-enumerates the device therefore ends in <see cref="AmlogicStageTransitionException"/>
/// so the controller can release the endpoint and open the re-enumerated one.
/// <para>会话不持有传输：它运行在控制器租用的 USB 会话上，绝不自行重新打开设备。会让设备重新枚举的切换因此以
/// <see cref="AmlogicStageTransitionException"/> 结束，使控制器可以释放端点并打开重新枚举后的设备。</para>
/// </remarks>
public sealed class AmlogicDeviceSession
{
    private readonly AmlogicSession _session;
    private AmlogicDeviceStatus _status;

    private AmlogicDeviceSession(AmlogicSession session, AmlogicDeviceStatus status)
    {
        _session = session;
        _status = status;
    }

    /// <summary>Gets the status the last identify exchange reported. <para>获取最近一次身份交互上报的状态。</para></summary>
    public AmlogicDeviceStatus Status => _status;

    /// <summary>
    /// Re-reads the status from the device: the identify exchange always runs, and the chip id is read only at the
    /// boot-ROM stage, which is the stage that exposes it.
    /// <para>重新从设备读取状态：始终执行身份交互；芯片 ID 只在提供该信息的 boot ROM 阶段读取。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancels the exchanges. <para>取消本次交互。</para></param>
    /// <returns>The refreshed status. <para>刷新后的状态。</para></returns>
    /// <exception cref="AmlogicProtocolException">The device did not answer the identify exchange.
    /// <para>设备未应答身份交互。</para></exception>
    public async Task<AmlogicDeviceStatus> ReadStatusAsync(CancellationToken cancellationToken = default)
    {
        var identify = await _session.IdentifyAsync(cancellationToken).ConfigureAwait(false);
        var stage = identify.Stage;
        string? chipId = null;
        if (stage == AmlogicBootStage.BootRom)
        {
            try
            {
                var raw = await _session.ReadMemoryAsync(AmlogicConstants.ChipIdAddress,
                    AmlogicConstants.ChipIdLength, cancellationToken).ConfigureAwait(false);
                chipId = DecodeChipId(raw);
            }
            catch (Exception exception) when (exception is AmlogicProtocolException or IOException
                or TimeoutException)
            {
            }
        }

        _status = new AmlogicDeviceStatus(stage, _status.UsbMode, identify.Major, identify.Minor,
            identify.StageMajor, identify.StageMinor, chipId)
        {
            RequiresPassword = identify.RequiresPassword
        };
        return _status;
    }

    /// <summary>
    /// Executes a flash plan. The plan must be armed through <see cref="AmlogicFlashPlan.ConfirmWrites"/>, which is
    /// this overload confirmation gate; an unarmed plan is refused before any device I/O.
    /// <para>执行烧录计划。计划必须经 <see cref="AmlogicFlashPlan.ConfirmWrites"/> 置为可写，这是本重载的确认门；
    /// 未置为可写的计划在任何设备 I/O 之前被拒绝。</para>
    /// </summary>
    /// <param name="plan">Plan to execute. <para>待执行的计划。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the run. <para>取消本次运行。</para></param>
    /// <returns>A task that completes when the stage work finished. <para>阶段工作完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="plan"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The plan was not armed for writing. <para>计划未置为可写。</para></exception>
    public Task FlashAsync(AmlogicFlashPlan plan, IProgress<AmlogicFlashProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.IsWriteConfirmed)
        {
            throw new InvalidOperationException(
                $"Writing storage requires a plan armed with '{AmlogicFlashOptions.RequiredConfirmation}' through "
                + "AmlogicFlashPlan.ConfirmWrites.");
        }

        var options = new AmlogicFlashOptions { FlashConfirmation = AmlogicFlashOptions.RequiredConfirmation };
        return new AmlogicFlasher(plan, options, _session).ExecuteAsync(progress, cancellationToken);
    }

    /// <summary>
    /// Executes a flash plan with explicit scope and confirmation. The options carry the confirmation phrase, so an
    /// unarmed plan is accepted only through this overload.
    /// <para>以显式范围与确认执行烧录计划。选项携带确认短语，因此只有本重载接受未置为可写的计划。</para>
    /// </summary>
    /// <param name="plan">Plan to execute. <para>待执行的计划。</para></param>
    /// <param name="options">Run scope, confirmation and completion action. <para>运行范围、确认与完成动作。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the run. <para>取消本次运行。</para></param>
    /// <returns>A task that completes when the stage work finished. <para>阶段工作完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentNullException">The plan or the options are <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The options are not confirmed. <para>选项未确认。</para></exception>
    public Task FlashAsync(AmlogicFlashPlan plan, AmlogicFlashOptions options,
        IProgress<AmlogicFlashProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);
        return new AmlogicFlasher(plan, options, _session).ExecuteAsync(progress, cancellationToken);
    }

    /// <summary>
    /// Verifies the stored partitions a plan names against their SHA-1 records, without writing anything.
    /// <para>按 SHA-1 记录校验计划点名的已存分区，不写入任何内容。</para>
    /// </summary>
    /// <param name="plan">Plan whose storage partitions are checked. <para>其存储分区待校验的计划。</para></param>
    /// <param name="progress">Optional progress sink. <para>可选的进度接收器。</para></param>
    /// <param name="cancellationToken">Cancels the run. <para>取消本次运行。</para></param>
    /// <returns>A task that completes when every record was checked. <para>每条记录都校验后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage carries no media channel, or a record did not match.
    /// <para>阶段没有媒体通道，或某条记录不匹配。</para></exception>
    public Task VerifyAsync(AmlogicFlashPlan plan, IProgress<AmlogicFlashProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new AmlogicFlasher(plan, new AmlogicFlashOptions(), _session)
            .VerifyAsync(progress, cancellationToken);
    }

    /// <summary>
    /// Leaves the burning stage by rebooting or powering the device off. The device may drop the pipe before it
    /// answers, which is the expected outcome of the request.
    /// <para>通过重启或关机离开烧录阶段。设备可能在应答前断开管道，这是该请求的预期结果。</para>
    /// </summary>
    /// <param name="mode">How the device leaves the stage. <para>设备离开阶段的方式。</para></param>
    /// <param name="cancellationToken">Cancels the commands. <para>取消本次命令。</para></param>
    /// <returns>A task that completes once the commands were sent. <para>命令发出后完成的任务。</para></returns>
    /// <exception cref="AmlogicProtocolException">The stage does not answer textual commands.
    /// <para>阶段不应答文本命令。</para></exception>
    public async Task RebootAsync(AmlogicRebootMode mode, CancellationToken cancellationToken = default)
    {
        var flag = mode == AmlogicRebootMode.PowerOff ? "0" : "1";
        try
        {
            await _session.SendCommandAsync($"burn_complete {flag}", cancellationToken).ConfigureAwait(false);
            await _session.LeaveStageAsync(mode, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException
            || (exception is IOException and not AmlogicProtocolException))
        {
        }
    }

    /// <summary>
    /// Completes the identify exchange over one transport and returns the session.
    /// <para>在一条传输之上完成身份交互并返回会话。</para>
    /// </summary>
    /// <param name="transport">Transport the session runs on. <para>会话所使用的传输。</para></param>
    /// <param name="cancellationToken">Cancels the handshake. <para>取消本次握手。</para></param>
    /// <returns>The session carrying the reported status. <para>携带上报状态的会话。</para></returns>
    /// <exception cref="NotSupportedException">The endpoint enumerated as ADNL, whose bulk text protocol this build
    /// does not implement. <para>端点以 ADNL 枚举，其批量文本协议本版本未实现。</para></exception>
    /// <exception cref="AmlogicProtocolException">The device did not answer the identify exchange.
    /// <para>设备未应答身份交互。</para></exception>
    internal static async Task<AmlogicDeviceSession> OpenAsync(IAmlogicTransport transport,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var mode = transport.ProductId switch
        {
            AmlogicConstants.AdnlProductId => throw new NotSupportedException(
                $"The endpoint enumerated as ADNL ({AmlogicConstants.VendorId:X4}:{transport.ProductId:X4}), which "
                + "speaks a bulk text command protocol rather than the WorldCup vendor requests; this build "
                + $"implements the WorldCup request set of {AmlogicConstants.VendorId:X4}:"
                + $"{AmlogicConstants.WorldCupProductId:X4}."),
            _ => AmlogicUsbMode.WorldCup
        };

        var session = new AmlogicSession(transport);
        var identify = await session.IdentifyAsync(cancellationToken).ConfigureAwait(false);
        var device = new AmlogicDeviceSession(session, new AmlogicDeviceStatus(identify.Stage, mode,
            identify.Major, identify.Minor, identify.StageMajor, identify.StageMinor, null)
        {
            RequiresPassword = identify.RequiresPassword
        });
        if (identify.Stage == AmlogicBootStage.BootRom)
        {
            await device.ReadStatusAsync(cancellationToken).ConfigureAwait(false);
        }

        return device;
    }

    private static string? DecodeChipId(byte[] raw)
    {
        var terminator = Array.IndexOf(raw, (byte)0);
        var span = terminator >= 0 ? raw.AsSpan(0, terminator) : raw.AsSpan();
        var text = Encoding.ASCII.GetString(span).Trim();
        return text.Length > 0 ? text : null;
    }
}