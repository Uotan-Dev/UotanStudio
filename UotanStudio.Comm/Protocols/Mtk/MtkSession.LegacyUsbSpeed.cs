using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk.Storage;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    /// <summary>Queries the USB speed reported by an active Legacy agent without changing device state.
    /// <para>查询活动 Legacy 代理上报的 USB 速度，不改变设备状态。</para></summary>
    /// <remarks>The exchange sends the 0x72 USB status command, expects the 0x5A acknowledgement and reads one
    /// speed byte: 0 full-speed, 1 high-speed, 2 ultra-high-speed. The value describes the link the agent
    /// currently applies; it is not a host-side bus measurement.
    /// <para>该交换发送 0x72 USB 状态命令，期待 0x5A 确认并读取一个速度字节：0 全速、1 高速、2 超高速。该值描述代理
    /// 当前应用的链路，并非主机侧总线实测。</para></remarks>
    /// <param name="cancellationToken">Cancellation for the serialized query.
    /// <para>串行化查询的取消令牌。</para></param>
    /// <returns>The speed code reported by the agent, from 0 through 2.
    /// <para>代理上报的速度码，范围 0 至 2。</para></returns>
    /// <exception cref="InvalidOperationException">Legacy storage is not ready.
    /// <para>Legacy 存储未就绪。</para></exception>
    /// <exception cref="MtkProtocolException">The acknowledgement or speed byte is invalid.
    /// <para>确认字节或速度字节无效。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at any cooperative point.
    /// <para>调用方在任一协作点取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.
    /// <para>会话已被释放。</para></exception>
    public async Task<byte> QueryLegacyUsbSpeedAsync(CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.LegacyStorageReady);
            cancellationToken.ThrowIfCancellationRequested();
            return await QueryLegacyUsbSpeedOwnedAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operation.Release();
        }
    }

    /// <summary>Requests that an active Legacy agent re-enumerate its USB port at high speed.
    /// <para>请求活动 Legacy 代理以高速重新枚举其 USB 端口。</para></summary>
    /// <remarks>The exchange sends 0x72 followed by the 0x01 USB_HIGH_SPEED selector and expects the 0x5A
    /// acknowledgement. The agent may reset or re-enumerate the port immediately after acknowledging, so the
    /// caller must close the current transport, wait for re-enumeration and attach a fresh session to the
    /// running agent before issuing storage commands. No transport disposal or reconnection happens here.
    /// <para>该交换发送 0x72 与 0x01 USB_HIGH_SPEED 选择字节，并期待 0x5A 确认。代理在确认后可能立即复位或重新枚举端口，
    /// 因此调用方必须关闭当前传输、等待重新枚举，并将新会话附加到运行中的代理后才能继续发出存储命令。本方法不释放
    /// 传输，也不执行重连。</para></remarks>
    /// <param name="cancellationToken">Cancellation for the serialized exchange.
    /// <para>串行化交换的取消令牌。</para></param>
    /// <exception cref="InvalidOperationException">Legacy storage is not ready.
    /// <para>Legacy 存储未就绪。</para></exception>
    /// <exception cref="MtkProtocolException">The agent did not acknowledge the high-speed request.
    /// <para>代理未确认高速请求。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at any cooperative point.
    /// <para>调用方在任一协作点取消。</para></exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.
    /// <para>会话已被释放。</para></exception>
    public async Task RequestLegacyUsbHighSpeedAsync(CancellationToken cancellationToken = default)
    {
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.LegacyStorageReady);
            cancellationToken.ThrowIfCancellationRequested();
            await WriteAsync([0x72], _timeoutMs, cancellationToken).ConfigureAwait(false);
            await WriteAsync([0x01], _timeoutMs, cancellationToken).ConfigureAwait(false);
            await RequireLegacyByteAsync(0x5A, "USB high-speed request", cancellationToken).ConfigureAwait(false);
            RecordSecurityEvidence("legacy-usb-high-speed", CommandOutcomeKind.Completed,
                "The Legacy agent acknowledged the USB high-speed re-enumeration request.");
        }
        finally
        {
            _operation.Release();
        }
    }

    /// <summary>Attaches a fresh session to an explicitly selected running Legacy agent at an idle command boundary.
    /// <para>将全新会话附加到显式选定、处于空闲命令边界的运行中 Legacy 代理。</para></summary>
    /// <remarks>The caller must select and verify the reconnected transport, the DA protocol and the geometry
    /// captured before re-enumeration. A 0x72 USB status query proves the agent still answers the Legacy command
    /// boundary and returns its effective USB speed. No boot handshake, DA upload, DRAM setup, storage discovery
    /// or speed change occurs. Failure faults the session and requires a new connection.
    /// <para>调用方必须选择并验证重连传输、DA 协议以及重新枚举前采集的几何信息。0x72 USB 状态查询证明代理仍响应 Legacy
    /// 命令边界，并返回其生效的 USB 速度。不执行 boot 握手、DA 上传、DRAM 设置、存储发现或速度修改。失败会使会话故障并要求
    /// 新建连接。</para></remarks>
    /// <param name="storage">The validated geometry captured from the same running agent before re-enumeration.
    /// <para>重新枚举前从同一运行中代理采集的已校验几何信息。</para></param>
    /// <param name="options">The explicit wire profile and runtime configuration used by that agent.
    /// <para>该代理使用的显式线协议配置与运行时设置。</para></param>
    /// <param name="timeoutMs">The cooperative exchange deadline after acquiring the operation gate, from 1 ms to 24 hours.
    /// <para>取得操作门后的协作式交换截止时间，范围为 1 毫秒至 24 小时。</para></param>
    /// <param name="cancellationToken">Cancellation for waiting and the complete exchange.
    /// <para>用于等待与完整交换的取消令牌。</para></param>
    /// <returns>The USB speed code reported by the reconnected agent, from 0 through 2.
    /// <para>重连后代理上报的 USB 速度码，范围 0 至 2。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="storage"/> or <paramref name="options"/> is null.
    /// <para><paramref name="storage"/> 或 <paramref name="options"/> 为 null。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is outside 1 through 86,400,000.
    /// <para><paramref name="timeoutMs"/> 不在 1 至 86,400,000 之间。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not new or the transport is disconnected.
    /// <para>会话不是全新状态，或传输已断开。</para></exception>
    /// <exception cref="MtkProtocolException">The running agent did not answer the USB status query.
    /// <para>运行中的代理未响应 USB 状态查询。</para></exception>
    /// <exception cref="TimeoutException">The cooperative exchange deadline expired.
    /// <para>协作式交换截止时间已到期。</para></exception>
    public async Task<byte> AttachRunningLegacyAgentAsync(MtkLegacyStorageInfo storage, MtkLegacyOptions options,
        int timeoutMs = 120000, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        ValidateXmlSetupTimeout(timeoutMs);
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.Created);
            cancellationToken.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeoutMs);
            try
            {
                var usbSpeed = await QueryLegacyUsbSpeedOwnedAsync(deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                _legacyOptions = options;
                LegacyStorage = storage;
                _state = MtkSessionState.LegacyStorageReady;
                PublishStorageCapability(MtkStorageDiscoverySource.Legacy,
                    (generation, evidence) => MtkStorageCapabilitySnapshot.FromLegacy(storage, generation, evidence));
                return usbSpeed;
            }
            catch (OperationCanceledException error) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                FaultLegacy();
                throw new TimeoutException("The running Legacy agent attachment deadline expired; reconnect before continuing.", error);
            }
            catch
            {
                FaultLegacy();
                throw;
            }
        }
        finally
        {
            _operation.Release();
        }
    }
}