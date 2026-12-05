using System.Diagnostics;
using UotanStudio.Comm.Protocols.Common.Evidence;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>
/// Cross-cutting policy shared by the Legacy, XFlash and XML flash-plan executors.
/// <para>Legacy、XFlash 与 XML 刷写计划执行器共享的横切策略。</para>
/// </summary>
/// <remarks>
/// The helper owns only protocol-family-neutral work: argument bounds, the single session operation lease,
/// cancellation checks, a linked deadline for one bounded exchange, and neutral outcome evidence. Partition
/// validation, source retention and the actual storage exchanges stay in each family's executor.
/// <para>该辅助类型只负责与协议族无关的工作：参数边界、唯一的会话操作租约、取消检查、单次有界交互的
/// 关联期限以及中性的结果证据。分区验证、源持有与实际存储交互仍留在各族执行器中。</para>
/// </remarks>
internal static class MtkFlashPlanCrossCutting
{
    /// <summary>The maximum accepted erase timeout, in milliseconds.
    /// <para>可接受的最大擦除超时，单位毫秒。</para></summary>
    internal const int MaxEraseTimeoutMs = 86_400_000;

    /// <summary>
    /// Creates an operation gate that joins the session's cancellation state with neutral outcome evidence.
    /// <para>创建一个操作门，把会话的取消状态与中性的结果证据合并在一起。</para>
    /// </summary>
    /// <param name="cancellationToken">The caller's cancellation token.<para>调用方的取消令牌。</para></param>
    /// <returns>A gate exposing cancellation checks and evidence recording.
    /// <para>暴露取消检查与证据记录的操作门。</para></returns>
    internal static MtkFlashPlanOperationGate CreateOperationGate(CancellationToken cancellationToken)
        => new(cancellationToken, static (phase, outcome, elapsedMs, detail)
            => CreateEvidence(phase, outcome, elapsedMs, detail));

    /// <summary>
    /// Validates the family-neutral arguments of a one-shot plan execution.
    /// <para>校验一次性计划执行的、与协议族无关的参数。</para>
    /// </summary>
    /// <param name="eraseTimeoutMs">The caller-supplied erase budget.<para>调用方提供的擦除预算。</para></param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="eraseTimeoutMs"/> is outside 1 ms to 24 hours.
    /// <para><paramref name="eraseTimeoutMs"/> 超出 1 毫秒到 24 小时的范围。</para></exception>
    internal static void ValidateEraseTimeout(int eraseTimeoutMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(eraseTimeoutMs);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(eraseTimeoutMs, MaxEraseTimeoutMs);
    }

    /// <summary>
    /// Runs a bounded exchange with a cooperative deadline and records one outcome evidence entry.
    /// <para>在协作式期限下运行一次有界交互，并记录一条结果证据。</para>
    /// </summary>
    /// <param name="phase">The evidence phase label.<para>证据阶段标签。</para></param>
    /// <param name="timeoutMs">The deadline budget in milliseconds; must be positive and at most 24 hours.
    /// <para>期限预算（毫秒）；必须为正且不超过 24 小时。</para></param>
    /// <param name="exchange">The work that receives the deadline token.<para>接收期限令牌的工作。</para></param>
    /// <param name="cancellationToken">The caller's cancellation token.<para>调用方的取消令牌。</para></param>
    /// <param name="onExpired">Called once when the deadline, rather than the caller, wins.
    /// <para>当期限（而非调用方）先到期时调用一次。</para></param>
    /// <param name="record">Receives the classified evidence entry.<para>接收分类后的证据条目。</para></param>
    /// <returns>A task that completes after the exchange and its evidence entry.
    /// <para>在交互及其证据条目完成后完成的任务。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeoutMs"/> is outside 1 ms to 24 hours.
    /// <para><paramref name="timeoutMs"/> 超出 1 毫秒到 24 小时的范围。</para></exception>
    /// <exception cref="TimeoutException">The deadline expired before the exchange confirmed completion.
    /// <para>在交互确认完成前期限已到期。</para></exception>
    internal static async Task RunBoundedExchangeAsync(string phase, int timeoutMs,
        Func<CancellationToken, Task> exchange, CancellationToken cancellationToken,
        Action? onExpired, Action<ProtocolEvidence> record)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(exchange);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMs);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeoutMs, MaxEraseTimeoutMs);

        var started = Stopwatch.StartNew();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeoutMs);
        try
        {
            await exchange(deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            started.Stop();
            record(MtkFlashPlanEvidence.Create(phase, CommandOutcomeKind.Completed, started.ElapsedMilliseconds));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            started.Stop();
            record(MtkFlashPlanEvidence.Create(phase, CommandOutcomeKind.Cancelled, started.ElapsedMilliseconds));
            throw;
        }
        catch (OperationCanceledException error) when (deadline.IsCancellationRequested)
        {
            started.Stop();
            record(MtkFlashPlanEvidence.Create(phase, CommandOutcomeKind.Timeout, started.ElapsedMilliseconds));
            onExpired?.Invoke();
            throw new TimeoutException(
                $"The {phase} exchange was not confirmed before its {timeoutMs} ms deadline.", error);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            started.Stop();
            record(MtkFlashPlanEvidence.Create(phase, ClassifyFailure(error), started.ElapsedMilliseconds,
                error.Message));
            throw;
        }
    }

    /// <summary>
    /// Classifies a failed exchange without turning a host-side refusal into a device acknowledgement.
    /// <para>对失败的交互分类，绝不把主机侧拒绝提升为设备已确认。</para>
    /// </summary>
    /// <param name="error">The observed failure.<para>观察到的失败。</para></param>
    /// <returns>The conservative outcome for evidence.
    /// <para>写入证据的保守结果。</para></returns>
    internal static CommandOutcomeKind ClassifyFailure(Exception error) => error switch
    {
        TimeoutException => CommandOutcomeKind.Timeout,
        OperationCanceledException => CommandOutcomeKind.Cancelled,
        IOException => CommandOutcomeKind.ConnectionLost,
        _ => CommandOutcomeKind.Rejected
    };

    /// <summary>
    /// Creates a bounded, localization-neutral evidence entry for a flash-plan phase.
    /// <para>为刷写计划阶段创建一条有界且与本地化无关的证据。</para>
    /// </summary>
    /// <param name="phase">The evidence phase label.<para>证据阶段标签。</para></param>
    /// <param name="outcome">The observed outcome.<para>观察到的结果。</para></param>
    /// <param name="elapsedMs">The measured elapsed milliseconds.<para>实测耗时毫秒。</para></param>
    /// <param name="detail">An optional unbounded detail string; bounded before storage.
    /// <para>可选的不限长详情文本；存储前会被限制长度。</para></param>
    /// <returns>The bounded evidence record.<para>有界证据记录。</para></returns>
    internal static ProtocolEvidence CreateEvidence(string phase, CommandOutcomeKind outcome,
        long elapsedMs, string? detail = null)
        => MtkFlashPlanEvidence.Create(phase, outcome, elapsedMs, detail);

    private static class MtkFlashPlanEvidence
    {
        internal static ProtocolEvidence Create(string phase, CommandOutcomeKind outcome,
            long elapsedMs, string? detail = null)
            => ProtocolEvidenceHelpers.CreateBounded(
                "mtk", phase, outcome, detail,
                maxDetailCharacters: 256)
            with
            {
                ElapsedMs = elapsedMs
            };
    }
}