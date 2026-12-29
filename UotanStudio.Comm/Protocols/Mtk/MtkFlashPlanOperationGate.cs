using System.Diagnostics;
using UotanStudio.Comm.Protocols.Common.Evidence;

namespace UotanStudio.Comm.Protocols.Mtk;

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