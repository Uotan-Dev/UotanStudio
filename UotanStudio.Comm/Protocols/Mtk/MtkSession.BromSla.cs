using System.Buffers.Binary;
using System.Security.Cryptography;
using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk.Sla;
using UotanStudio.Hash.Digests;

namespace UotanStudio.Comm.Protocols.Mtk;

public sealed partial class MtkSession
{
    internal const ushort DownloadAgentRequiresBromSlaStatus = 0x1D0D;

    private const ushort BromSlaSkippedStatus = 0x7017;
    private const int MaximumBromSlaChallengeLength = 4096;
    private const byte BromSlaCommand = 0xE3;

    /// <summary>
    /// Runs the byte-stream Boot ROM SLA exchange against an explicitly supplied key catalog.
    /// <para>使用显式提供的密钥目录执行字节流 Boot ROM SLA 交换。</para>
    /// </summary>
    /// <remarks>
    /// An accepted response authorizes only the subsequent DA upload on this session; it does not
    /// authorize any DA2 or device operation. The session faults if the wire exchange fails.
    /// <para>被接受的响应仅授权本会话随后的 DA 上传，不授权任何 DA2 或设备操作；线路交换失败时会话进入故障状态。</para>
    /// </remarks>
    /// <param name="provider">The ordered candidate key provider. <para>有序候选密钥提供程序。</para></param>
    /// <param name="cancellationToken">Cancellation for waiting, reading and communication.
    /// <para>用于等待、读取与通信的取消令牌。</para></param>
    /// <returns><see langword="true"/> when the Boot ROM waived or accepted the exchange;
    /// <see langword="false"/> when no candidate key was accepted.
    /// <para>Boot ROM 免除或接受交换时返回 <see langword="true"/>；没有候选密钥被接受时返回 <see langword="false"/>。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="provider"/> is null.
    /// <para><paramref name="provider"/> 为 null。</para></exception>
    /// <exception cref="InvalidOperationException">The session is not in the bootloader stage.
    /// <para>会话未处于 bootloader 阶段。</para></exception>
    /// <exception cref="MtkProtocolException">The exchange was malformed or rejected with a terminal status.
    /// <para>交换格式错误或以终止状态被拒绝。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled at a cooperative point.
    /// <para>调用方在协作点取消。</para></exception>
    public async Task<bool> AuthenticateBromSlaAsync(IMtkBromSlaProvider provider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireState(MtkSessionState.Bootloader);
            var accepted = await AuthenticateBromSlaCoreAsync(provider, cancellationToken).ConfigureAwait(false);
            if (!accepted)
            {
                _state = MtkSessionState.Faulted;
            }

            return accepted;
        }
        catch (Exception error)
        {
            var (stage, classification) = MtkSlaEvidence.ClassifyFailure(error, deadlineExpired: false);
            RecordSlaFailure(MtkSlaFlowKind.BootRomSla, stage, classification, null, error.Message);
            _state = MtkSessionState.Faulted;
            throw;
        }
        finally
        {
            _operation.Release();
        }
    }

    /// <summary>
    /// Drives one <c>0xE3</c> challenge per candidate key while the caller already holds
    /// <see cref="_operation"/>.
    /// <para>在调用方已持有 <see cref="_operation"/> 的前提下，为每把候选密钥执行一次 <c>0xE3</c> 挑战。</para>
    /// </summary>
    private async Task<bool> AuthenticateBromSlaCoreAsync(IMtkBromSlaProvider provider,
        CancellationToken cancellationToken)
    {
        RecordSlaEvidence(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.DeviceRequired, null,
            CommandOutcomeKind.Completed,
            "brom-sla-required; the Boot ROM requested a serial link authentication challenge.");

        var step = "start";
        var attemptedKeys = 0;
        try
        {
            foreach (var key in provider.Keys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attemptedKeys++;
                step = "command-echo";
                await EchoAsync([BromSlaCommand], cancellationToken).ConfigureAwait(false);
                step = "challenge-status";
                var status = BinaryPrimitives.ReadUInt16BigEndian(
                    await ReadAsync(2, _timeoutMs, cancellationToken).ConfigureAwait(false));
                if (status == BromSlaSkippedStatus)
                {
                    RecordSlaEvidence(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.ChallengeWaived, null,
                        CommandOutcomeKind.Completed,
                        $"challenge-waived; the Boot ROM reported 0x{status:X4} for the SLA command.");
                    return true;
                }

                if (status > 0xFF)
                {
                    continue;
                }

                step = "challenge-length";
                var challengeLength = BinaryPrimitives.ReadUInt32BigEndian(
                    await ReadAsync(4, _timeoutMs, cancellationToken).ConfigureAwait(false));
                if (challengeLength is < 16 or > MaximumBromSlaChallengeLength || (challengeLength & 1) != 0)
                {
                    throw new MtkProtocolException(
                        $"The Boot ROM SLA challenge length 0x{challengeLength:X8} is invalid.", challengeLength);
                }

                step = "challenge-data";
                var challenge = await ReadAsync((int)challengeLength, _timeoutMs, cancellationToken).ConfigureAwait(false);
                var digest = Sha256.ComputeHexLower(challenge);
                var response = key.SignChallenge(challenge);
                try
                {
                    var responseLength = new byte[4];
                    BinaryPrimitives.WriteUInt32LittleEndian(responseLength, (uint)response.Length);
                    step = "response-length-write";
                    await WriteAsync(responseLength, _timeoutMs, cancellationToken).ConfigureAwait(false);
                    step = "response-length-echo";
                    var echoedLength = BinaryPrimitives.ReadUInt32BigEndian(
                        await ReadAsync(4, _timeoutMs, cancellationToken).ConfigureAwait(false));
                    if (echoedLength != (uint)response.Length)
                    {
                        continue;
                    }

                    step = "pre-status";
                    var preStatus = BinaryPrimitives.ReadUInt16BigEndian(
                        await ReadAsync(2, _timeoutMs, cancellationToken).ConfigureAwait(false));
                    if (preStatus > 0xFF)
                    {
                        continue;
                    }

                    step = "response-write";
                    await WriteAsync(response, _timeoutMs, cancellationToken).ConfigureAwait(false);
                    step = "final-status";
                    var finalStatus = BinaryPrimitives.ReadUInt32BigEndian(
                        await ReadAsync(4, _timeoutMs, cancellationToken).ConfigureAwait(false));
                    if (finalStatus <= 0xFF)
                    {
                        RecordSlaEvidence(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.ResponseAccepted, digest,
                            CommandOutcomeKind.Completed,
                            $"brom-sla-accepted; key {key.Name} produced an accepted response after {attemptedKeys} attempts.");
                        return true;
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(response);
                }
            }

            RecordSlaFailure(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.Rejected, "SlaNoMatchingKey", null,
                $"none of the {attemptedKeys} supplied Boot ROM SLA keys was accepted by the target.");
            return false;
        }
        catch (TimeoutException error)
        {
            RecordSlaFailure(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.Timeout, "SlaWireTimeout", null,
                $"step '{step}' after {attemptedKeys} key attempts: {error.Message}");
            throw new TimeoutException($"Boot ROM SLA exchange timed out at '{step}' " +
                $"after {attemptedKeys} key attempts: {error.Message}", error);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            RecordSlaFailure(MtkSlaFlowKind.BootRomSla, MtkSlaEvidenceStage.Rejected, "SlaWireError", null,
                $"step '{step}' after {attemptedKeys} key attempts: {error.Message}");
            throw;
        }
    }
}