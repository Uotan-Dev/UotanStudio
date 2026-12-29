using UotanStudio.Comm.Transports.Abstractions;

namespace UotanStudio.Comm.Protocols.Edl;

/// <summary>
/// Firehose protocol health-probe, power and storage-management operations.
/// <para>Firehose 协议的健康探测、电源与存储管理操作。</para>
/// </summary>
public sealed partial class FirehoseProtocol
{
    private const int MinimumPowerObservationSliceMs = 1000;

    private volatile FirehosePowerStatus _powerStatus;

    /// <summary>
    /// Gets the evidence observed for the most recent power command, without claiming a successful boot.
    /// <para>获取最近一次电源命令的观测证据，不声称已成功引导。</para>
    /// </summary>
    /// <value>
    /// The status tracked by the latest <see cref="PowerAsync"/> attempt on this instance;
    /// <see cref="FirehosePowerStatus.NotRequested"/> when none has been attempted.
    /// <para>本实例最近一次 <see cref="PowerAsync"/> 尝试所跟踪的状态；从未尝试时为
    /// <see cref="FirehosePowerStatus.NotRequested"/>。</para>
    /// </value>
    public FirehosePowerStatus LastPowerStatus => _powerStatus;

    /// <summary>
    /// Sends a &lt;nop value="ping"/&gt; health probe to the programmer.
    /// <para>向 programmer 发送 &lt;nop value="ping"/&gt; 健康探测。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public async Task<FirehoseResponse> NopAsync(CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await SendCommandAndWaitResponseAsync(FirehoseXmlBuilder.BuildNop(), cancellationToken);
    }

    /// <summary>Resets the device (reboot into the system).<para>复位设备（重启进入系统）。</para></summary>
    /// <remarks>
    /// The command carries no boot-drive preparation; callers that need a specific bootable unit send
    /// <see cref="SetBootableStorageDriveAsync"/> separately.
    /// <para>该命令不带启动驱动器准备；需要指定可引导单元的调用方应单独调用
    /// <see cref="SetBootableStorageDriveAsync"/>。</para>
    /// </remarks>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The Firehose response.<para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> ResetAsync(CancellationToken cancellationToken = default)
        => PowerAsync(RebootOption.Reset, cancellationToken);

    /// <summary>
    /// Powers off the device.
    /// <para>关闭设备电源。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> PowerOffAsync(CancellationToken cancellationToken = default)
        => PowerAsync(RebootOption.PowerOff, cancellationToken);

    /// <summary>
    /// Resets the device back into EDL (emergency download) mode.
    /// <para>将设备复位回 EDL（紧急下载）模式。</para>
    /// </summary>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public Task<FirehoseResponse> ResetToEdlAsync(CancellationToken cancellationToken = default)
        => PowerAsync(RebootOption.ResetToEdl, cancellationToken);

    /// <summary>Sends a &lt;power&gt; command and returns only its actual ACK or NAK.
    /// <para>发送 &lt;power&gt; 命令，且只返回其真实的 ACK 或 NAK。</para></summary>
    /// <remarks>
    /// An ACK retires the session and keeps the link drained while the target executes the reset; the observed
    /// disconnection is reported through <see cref="LastPowerStatus"/> but never claims a successful boot.
    /// Missing, malformed, timed-out or raw-mode responses fail with an uncertain outcome and are never converted
    /// into a successful acknowledgement.
    /// <para>ACK 会使本会话退役，并在目标执行复位期间持续排空链路；观测到的断开只通过
    /// <see cref="LastPowerStatus"/> 如实上报，不声称已成功引导。缺失、格式错误、超时或处于原始模式的响应
    /// 都以结果不确定失败，绝不被转换成成功确认。</para>
    /// </remarks>
    /// <param name="option">The reboot option.<para>复位选项。</para></param>
    /// <param name="cancellationToken">Cancellation token.<para>取消令牌。</para></param>
    /// <returns>The Firehose response.<para>Firehose 响应。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="option"/> is not a defined <see cref="RebootOption"/>, or the configured power timeouts are out of range.
    /// <para><paramref name="option"/> 不是已定义的 <see cref="RebootOption"/>，或配置的电源超时越界。</para></exception>
    /// <exception cref="FirehoseException">The boot-drive preparation or the power response is raw-mode or otherwise uncertain, leaving the outcome unknown.
    /// <para>启动驱动器准备或电源响应处于原始模式或结果无法判定，命令结果不确定。</para></exception>
    /// <exception cref="EdlException">Waiting for the complete response times out or the transport fails.
    /// <para>等待完整响应超时，或传输层失败。</para></exception>
    public async Task<FirehoseResponse> PowerAsync(RebootOption option, CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        if (!Enum.IsDefined(option))
        {
            throw new ArgumentOutOfRangeException(nameof(option));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(Configuration.PowerResponseTimeoutMs);
        ArgumentOutOfRangeException.ThrowIfNegative(Configuration.PowerResetVerifyTimeoutMs);

        var xml = FirehoseXmlBuilder.BuildPower(option);
        cancellationToken.ThrowIfCancellationRequested();
        _powerStatus = FirehosePowerStatus.AwaitingResponse;
        FirehoseResponse response;
        try
        {
            response = await SendCommandAndWaitResponseAsync(xml, cancellationToken, Configuration.PowerResponseTimeoutMs).ConfigureAwait(false);
            if (response.IsRawMode || (!response.IsAck && !response.IsNak))
            {
                throw new FirehoseException("Power returned neither a normal-mode ACK nor a normal-mode NAK.");
            }
        }
        catch
        {
            _powerStatus = FirehosePowerStatus.Unknown;
            _faulted = true;
            throw;
        }

        if (response.IsNak)
        {
            _powerStatus = FirehosePowerStatus.Rejected;
            return response;
        }

        _powerStatus = FirehosePowerStatus.Acknowledged;
        _faulted = true;
        if (await ObservePowerDisconnectAsync(Configuration.PowerResetVerifyTimeoutMs, cancellationToken)
            .ConfigureAwait(false))
        {
            _powerStatus = FirehosePowerStatus.AcknowledgedAndDisconnected;
        }

        Log(_powerStatus == FirehosePowerStatus.AcknowledgedAndDisconnected
            ? "Power acknowledged and transport disconnected; successful boot is unverified."
            : "Power acknowledged; transport disconnection and successful boot are unverified.");
        return response;
    }

    /// <summary>
    /// Keeps one bounded read outstanding after a power ACK until the transport reports a disconnect or the
    /// observation budget ends, so the programmer can emit its trailing logs and execute the reset. Polling
    /// <see cref="ICommTransport.IsConnected"/> alone is not observation: on Linux a lost USB device only shows up
    /// as a failed read, and a host that stops reading leaves programmers blocked before the reset.
    /// <para>在 power ACK 之后保持一次有界读取，直到传输层报告断开或观察预算耗尽，使 programmer 能发完尾随日志
    /// 并执行复位。只轮询 <see cref="ICommTransport.IsConnected"/> 不构成观察：Linux 上 USB 设备丢失只会表现为
    /// 读取失败，而主机停止读取会让 programmer 在复位之前一直阻塞。</para>
    /// </summary>
    /// <param name="budgetMs">Observation budget in milliseconds; values at or below zero keep a single slice.
    /// <para>观察预算（毫秒）；小于等于零时仍保留一个读取切片。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns><see langword="true"/> when a transport loss was observed. <para>观测到传输断开时为 <see langword="true"/>。</para></returns>
    private async Task<bool> ObservePowerDisconnectAsync(int budgetMs, CancellationToken cancellationToken)
    {
        var budget = Math.Max(0, budgetMs);
        var start = Environment.TickCount64;
        var buffer = new byte[EdlConstants.ProbeReadChunkBytes];
        var firstRead = true;
        while (_transport.IsConnected && (firstRead || Environment.TickCount64 - start < budget))
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = Math.Max(1, budget - (Environment.TickCount64 - start));
            var readBudget = firstRead ? Math.Max(remaining, MinimumPowerObservationSliceMs) : remaining;
            var slice = (int)Math.Max(1, Math.Min(_cmdTimeoutMs, readBudget));
            firstRead = false;
            try
            {
                await _transport.ReadAsync(buffer, 0, buffer.Length, slice, cancellationToken).ConfigureAwait(false);
                await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                Log($"The transport disconnected after the power ACK: {ex.Message}");
                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                Log("The transport read was cancelled by the closing handle after the power ACK.");
                return true;
            }
            catch (ObjectDisposedException)
            {
                Log("The transport was disposed after the power ACK.");
                return true;
            }
            catch (TimeoutException)
            {
                await Task.Delay((int)Math.Min(25, remaining), cancellationToken).ConfigureAwait(false);
            }
            catch (EdlException ex) when (ex.ErrorCode is EdlErrorCode.ReadPortTimeout or EdlErrorCode.TransportTimeout)
            {
                await Task.Delay((int)Math.Min(25, remaining), cancellationToken).ConfigureAwait(false);
            }
        }

        return !_transport.IsConnected;
    }

    private async Task<FirehoseResponse> SetBootableStorageDriveCoreAsync(int value, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        var xml = FirehoseXmlBuilder.BuildSetBootableStorageDrive(value);
        return await SendCommandAndWaitResponseAsync(xml, cancellationToken);
    }

    /// <summary>
    /// Sets which storage drive the target boots from via &lt;setbootablestoragedrive&gt;, independently of any
    /// power command, and surfaces the real device acknowledgement while rejecting a NAK.
    /// <para>通过 &lt;setbootablestoragedrive&gt; 独立于电源命令设置目标从哪个存储驱动器引导；本方法会返回设备
    /// 真实确认并对 NAK 予以拒绝。</para>
    /// </summary>
    /// <param name="value">The bootable storage drive number; UFS boot LUN 1 and eMMC LUN 0 are the common
    /// values, and the accepted range is 0 through 255. <para>可引导存储驱动器编号；常见值为 UFS 引导 LUN 1
    /// 与 eMMC LUN 0，可接受范围为 0 至 255。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The acknowledged device response. <para>设备确认的响应。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is outside 0 through 255.
    /// <para><paramref name="value"/> 超出 0 至 255。</para></exception>
    /// <exception cref="EdlException">The target returned a NAK or the transport failed.
    /// <para>目标返回 NAK，或传输层失败。</para></exception>
    /// <exception cref="OperationCanceledException">The lease wait or response reception is cancelled.
    /// <para>租约等待或响应接收被取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The protocol has been disposed.
    /// <para>协议已被释放。</para></exception>
    public async Task<FirehoseResponse> SetBootableStorageDriveAsync(int value, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 255);
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        var response = await SetBootableStorageDriveCoreAsync(value, cancellationToken).ConfigureAwait(false);
        if (!response.IsAck)
        {
            throw new EdlException(EdlErrorCode.NotSupported,
                $"The target rejected <setbootablestoragedrive value=\"{value}\". Response: {response.RawValue}");
        }

        return response;
    }

    /// <summary>
    /// Retrieves storage information via &lt;getstorageinfo&gt; (e.g. the sector_size
    /// attribute used for sector-size auto-detection).
    /// <para>通过 &lt;getstorageinfo&gt; 获取存储信息（如用于扇区大小自动检测的 sector_size
    /// 属性）。</para>
    /// </summary>
    /// <param name="physicalPartitionNumber">The physical partition number. <para>物理分区编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public async Task<FirehoseResponse> GetStorageInfoAsync(int physicalPartitionNumber = 0, CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await GetStorageInfoCoreAsync(physicalPartitionNumber, cancellationToken).ConfigureAwait(false);
    }

    private async Task<FirehoseResponse> GetStorageInfoCoreAsync(int physicalPartitionNumber, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        ArgumentOutOfRangeException.ThrowIfNegative(physicalPartitionNumber);
        var report = new FirehoseStorageReport();
        var xml = FirehoseXmlBuilder.BuildGetStorageInfo(physicalPartitionNumber);
        var response = await SendCommandAndWaitResponseAsync(xml, cancellationToken, logObserver: report.Observe).ConfigureAwait(false);
        if (response.IsRawMode)
        {
            _faulted = true;
            throw new FirehoseException("Storage query unexpectedly entered raw mode.");
        }
        if (response.IsAck)
        {
            response.StorageGeometry = report.Parse(physicalPartitionNumber);
            if (response.StorageGeometry is { } geometry)
            {
                _lastGeometry = geometry;
            }
            _lastStorageDetails = report.ParseDetails() ?? _lastStorageDetails;
        }
        return response;
    }

    /// <summary>Queries validated physical capacity. When the target acknowledges the query without the
    /// <c>storage_info</c> JSON, the capacity is derived from the LUN's validated GPT; a rejected or silent query is
    /// never replaced with a default.
    /// <para>查询经过校验的物理容量。目标确认查询但未携带 <c>storage_info</c> JSON 时，容量由该 LUN 已校验的
    /// GPT 推导；被拒绝或无应答的查询绝不会被默认值替代。</para></summary>
    /// <param name="physicalPartitionNumber">The physical region or LUN to query.
    /// <para>要查询的物理区域或 LUN。</para></param>
    /// <param name="cancellationToken">The operation cancellation token.<para>操作取消令牌。</para></param>
    /// <returns>The target-reported geometry associated with this query.
    /// <para>与本次查询相关联的、由目标上报的几何信息。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="physicalPartitionNumber"/> is negative.
    /// <para><paramref name="physicalPartitionNumber"/> 为负数。</para></exception>
    /// <exception cref="FirehoseException">The target NAKs the query, enters raw mode, or reports no usable geometry.
    /// <para>目标对该查询返回 NAK、进入原始模式，或未能报告可用几何信息。</para></exception>
    /// <exception cref="OperationCanceledException">The lease wait or response reception is cancelled.
    /// <para>租约等待或响应接收被取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The protocol has been disposed.
    /// <para>协议已被释放。</para></exception>
    public async Task<FirehoseStorageGeometry> GetStorageGeometryAsync(int physicalPartitionNumber = 0,
        CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        return await GetStorageGeometryOwnedAsync(physicalPartitionNumber, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Queries geometry while the caller holds the operation lease. <para>在调用方持有操作租约时查询存储几何信息。</para></summary>
    internal async Task<FirehoseStorageGeometry> GetStorageGeometryOwnedAsync(int physicalPartitionNumber,
        CancellationToken cancellationToken)
    {
        FirehoseResponse response;
        try
        {
            response = await GetStorageInfoCoreAsync(physicalPartitionNumber, cancellationToken).ConfigureAwait(false);
        }
        catch (FirehoseException ex) when (!RequiresReconnect)
        {
            if (await TryDeriveStorageGeometryOwnedAsync(physicalPartitionNumber, cancellationToken)
                    .ConfigureAwait(false) is { } fromMalformed)
            {
                Log($"The target returned malformed storage geometry for LUN {physicalPartitionNumber} ({ex.Message}); using the geometry derived from its validated GPT ({fromMalformed.SectorSize}-byte sectors, {fromMalformed.SectorCount} blocks).");
                _lastGeometry = fromMalformed;
                return fromMalformed;
            }

            throw;
        }

        if (response.IsAck && response.StorageGeometry is { } reported)
        {
            return reported;
        }

        if (response.IsAck
            && await TryDeriveStorageGeometryOwnedAsync(physicalPartitionNumber, cancellationToken).ConfigureAwait(false)
                is { } derived)
        {
            Log($"The target reported no storage_info JSON for LUN {physicalPartitionNumber}; using the geometry derived from its validated GPT ({derived.SectorSize}-byte sectors, {derived.SectorCount} blocks).");
            _lastGeometry = derived;
            return derived;
        }

        throw new FirehoseException("The target did not acknowledge usable storage geometry for the requested partition.");
    }

    /// <summary>
    /// Sets the active A/B slot via &lt;setactivepartition&gt;, accepting the fastboot-style suffix and
    /// normalizing it to the decimal slot number the wire format carries (0 = slot a, 1 = slot b).
    /// <para>通过 &lt;setactivepartition&gt; 设置活跃 A/B 槽位，接受 fastboot 风格的后缀并归一化为线上格式
    /// 携带的十进制槽位编号（0 = 槽位 a，1 = 槽位 b）。</para>
    /// </summary>
    /// <param name="slot">The slot suffix ("a" or "b", case-insensitive) or a decimal slot number.
    /// <para>槽位后缀（"a" 或 "b"，不区分大小写）或十进制槽位编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    /// <exception cref="ArgumentException"><paramref name="slot"/> is empty or names no known slot.
    /// <para><paramref name="slot"/> 为空或不是已知槽位。</para></exception>
    public async Task<FirehoseResponse> SetActivePartitionAsync(string slot, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            throw new ArgumentException("Slot cannot be null or empty.", nameof(slot));
        }

        return await SetActivePartitionAsync(NormalizeActiveSlot(slot), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sets the active A/B slot via &lt;setactivepartition&gt; using the decimal slot number the command
    /// carries on the wire (0 = slot a, 1 = slot b).
    /// <para>通过 &lt;setactivepartition&gt; 以命令在线上携带的十进制槽位编号设置活跃 A/B 槽位
    /// （0 = 槽位 a，1 = 槽位 b）。</para>
    /// </summary>
    /// <param name="slot">The zero-based slot number.<para>从零开始的槽位编号。</para></param>
    /// <param name="cancellationToken">Cancellation token. <para>取消令牌。</para></param>
    /// <returns>The Firehose response. <para>Firehose 响应。</para></returns>
    public async Task<FirehoseResponse> SetActivePartitionAsync(int slot, CancellationToken cancellationToken = default)
    {
        using var operation = await EnterOperationAsync(cancellationToken).ConfigureAwait(false);
        Log($"Sending <setactivepartition> slot={slot}");
        var response = await SendCommandAndWaitResponseAsync(FirehoseXmlBuilder.BuildSetActivePartition(slot), cancellationToken);

        if (!response.IsAck)
        {
            throw new EdlException(EdlErrorCode.SetActivePartitionFailed,
                $"Set active partition failed for slot {slot}. Response: {response.RawValue}");
        }

        Log($"Active partition set to slot {slot} successfully.");
        return response;
    }

    /// <summary>
    /// Normalizes a slot label to the decimal slot number: "a" maps to 0, "b" maps to 1, and a decimal
    /// string passes through; any other label is refused because the command carries no such value.
    /// <para>把槽位标签归一化为十进制槽位编号："a" 映射为 0，"b" 映射为 1，十进制数字串原样通过；
    /// 其他标签一律拒绝，因为该命令不携带此类取值。</para>
    /// </summary>
    /// <param name="slot">The slot label or number text.<para>槽位标签或编号文本。</para></param>
    /// <returns>The zero-based slot number.<para>从零开始的槽位编号。</para></returns>
    private static int NormalizeActiveSlot(string slot)
    {
        if (string.Equals(slot.Trim(), "a", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (string.Equals(slot.Trim(), "b", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        if (int.TryParse(slot.Trim(), out var number))
        {
            return number;
        }

        throw new ArgumentException($"Slot '{slot}' is neither a known suffix (a/b) nor a slot number.", nameof(slot));
    }
}