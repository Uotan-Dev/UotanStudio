using System.Diagnostics;
using UotanStudio.Comm.Protocols.Common.Evidence;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>
/// Holds the family-neutral cancellation gate and outcome evidence for one flash-plan execution.
/// <para>为一次刷写计划执行持有与协议族无关的取消门和结果证据。</para>
/// </summary>
/// <remarks>
/// The gate is deliberately small: it checks the caller's token and records one terminal evidence entry.
/// It does not own the session operation semaphore, which remains in each executor's <c>try/finally</c>, and
/// it does not own deadline wiring, which stays in <see cref="MtkFlashPlanCrossCutting.RunBoundedExchangeAsync"/>.
/// <para>操作门刻意保持精简：只检查调用方令牌并记录一条终止证据。会话操作信号量仍由各执行器的
/// <c>try/finally</c> 持有；期限关联仍由 <see cref="MtkFlashPlanCrossCutting.RunBoundedExchangeAsync"/> 负责。</para>
/// </remarks>
internal sealed class MtkFlashPlanOperationGate
{
    private readonly CancellationToken _cancellationToken;
    private readonly Action<string, CommandOutcomeKind, long, string?> _record;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private bool _recorded;

    internal MtkFlashPlanOperationGate(CancellationToken cancellationToken,
        Action<string, CommandOutcomeKind, long, string?> record)
    {
        _cancellationToken = cancellationToken;
        _record = record;
    }

    /// <summary>Throws when the caller has cancelled the operation.
    /// <para>调用方取消操作时抛出异常。</para></summary>
    /// <exception cref="OperationCanceledException">Cancellation was requested.
    /// <para>已请求取消。</para></exception>
    internal void ThrowIfCancelled() => _cancellationToken.ThrowIfCancellationRequested();

    /// <summary>
    /// Records one terminal evidence entry for the plan execution, at most once per gate.
    /// <para>为计划执行记录一条终止证据，每个操作门最多记录一次。</para>
    /// </summary>
    /// <param name="phase">The evidence phase label.<para>证据阶段标签。</para></param>
    /// <param name="outcome">The observed terminal outcome.<para>观察到的终止结果。</para></param>
    /// <param name="failure">The failure that decided the outcome, if any.
    /// <para>决定该结果的失败异常（若有）。</para></param>
    internal void RecordTerminal(string phase, CommandOutcomeKind outcome, Exception? failure = null)
    {
        if (_recorded)
        {
            return;
        }

        _recorded = true;
        _stopwatch.Stop();
        _record(phase, outcome, _stopwatch.ElapsedMilliseconds, failure?.Message);
    }
}