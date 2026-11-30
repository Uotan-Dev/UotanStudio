using System.Threading;

namespace UotanStudio.Comm.Routing;

/// <summary>
/// Event-triggered, bounded probe of the local adb/HDC server endpoints. It keeps the tri-state contract of
/// <see cref="DebugBridgeRoute.TryProbeAsync"/>: only a refusal means the server is absent, while an unknown
/// outcome is returned unchanged so the caller retains its last known state. Concurrent triggers share one
/// in-flight pass instead of opening several sockets for the same event burst.
/// <para>由事件触发、带时长上限的本机 adb/HDC server 端点探测。它保持
/// <see cref="DebugBridgeRoute.TryProbeAsync"/> 的三态契约：只有连接被拒绝才表示 server 不存在；
/// 无结论结果原样返回，由调用方保持上次已知状态。并发触发共享同一次在途轮次，
/// 不会为同一批事件重复建立多个连接。</para>
/// </summary>
internal sealed class DebugBridgeEventProbe
{
    /// <summary>Default overall deadline of one event probe pass.
    /// <para>一次事件探测轮次的默认总时限。</para></summary>
    internal static readonly TimeSpan DefaultDeadline = TimeSpan.FromMilliseconds(500);

    private readonly Func<int, CancellationToken, Task<DebugBridgeProbeOutcome>> _probe;
    private readonly TimeSpan _deadline;
    private readonly Lock _gate = new();
    private Task<DebugBridgeEventProbeResult>? _inFlight;

    /// <summary>Creates a probe over the supplied tri-state port probe.
    /// <para>基于给定的三态端口探测器创建实例。</para></summary>
    /// <param name="probe">Tri-state probe invoked for each port.
    /// <para>对每个端口调用的三态探测器。</para></param>
    /// <param name="deadline">Overall deadline; <see langword="null"/> or a non-positive value uses
    /// <see cref="DefaultDeadline"/>.
    /// <para>总时限；为 <see langword="null"/> 或非正值时使用 <see cref="DefaultDeadline"/>。</para></param>
    internal DebugBridgeEventProbe(
        Func<int, CancellationToken, Task<DebugBridgeProbeOutcome>> probe,
        TimeSpan? deadline = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _deadline = deadline is { } value && value > TimeSpan.Zero ? value : DefaultDeadline;
    }

    /// <summary>Starts one bounded probe pass, sharing an in-flight pass with concurrent callers.
    /// <para>启动一次有界探测轮次；与并发调用方共享同一次在途轮次。</para></summary>
    /// <param name="adbPort">Default adb server port. <para>默认 adb server 端口。</para></param>
    /// <param name="hdcPort">Default HDC server port. <para>默认 HDC server 端口。</para></param>
    /// <param name="cancellationToken">Caller cancellation; it aborts the pass instead of reporting unknown.
    /// <para>调用方取消令牌；触发时会中止本轮，而不是报告为无结论。</para></param>
    /// <returns>The tri-state outcome of both endpoints. <para>两个端点的三态结果。</para></returns>
    internal Task<DebugBridgeEventProbeResult> ProbeAsync(int adbPort, int hdcPort, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_inFlight is not null && !_inFlight.IsCompleted)
            {
                return _inFlight;
            }

            _inFlight = Task.Run(() => ProbeCoreAsync(adbPort, hdcPort, cancellationToken));
            return _inFlight;
        }
    }

    /// <summary>Reduces one tri-state outcome to a live flag; unknown keeps the retained value.
    /// <para>把一次三态结果归约为存活标志；无结论时保持保留值。</para></summary>
    /// <param name="outcome">Tri-state probe outcome. <para>三态探测结果。</para></param>
    /// <param name="retained">Last known live flag used when the outcome is inconclusive.
    /// <para>结果无结论时采用的上次已知存活标志。</para></param>
    /// <returns>The resolved live flag. <para>归约后的存活标志。</para></returns>
    internal static bool Resolve(DebugBridgeProbeOutcome outcome, bool retained) => outcome switch
    {
        DebugBridgeProbeOutcome.Listening => true,
        DebugBridgeProbeOutcome.Refused => false,
        _ => retained,
    };

    private async Task<DebugBridgeEventProbeResult> ProbeCoreAsync(
        int adbPort, int hdcPort, CancellationToken callerToken)
    {
        // One budget covers both ports: if the first connect consumes it, the second is inconclusive
        // and the caller keeps its state instead of treating the timeout as an absent server.
        // 两个端口共用一份预算：若首个连接耗尽预算，第二个结果为无结论，调用方保持原状态，
        // 不会把超时误判为 server 不存在。
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        deadline.CancelAfter(_deadline);
        var adb = await ProbeOneAsync(adbPort, deadline.Token, callerToken).ConfigureAwait(false);
        var hdc = await ProbeOneAsync(hdcPort, deadline.Token, callerToken).ConfigureAwait(false);
        return new DebugBridgeEventProbeResult(adb, hdc);
    }

    private async Task<DebugBridgeProbeOutcome> ProbeOneAsync(
        int port, CancellationToken deadlineToken, CancellationToken callerToken)
    {
        try
        {
            return await _probe(port, deadlineToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (deadlineToken.IsCancellationRequested && !callerToken.IsCancellationRequested)
        {
            // The bounded deadline elapsed: inconclusive, never "server absent".
            // 有界时限到期属于无结论，绝不等于「server 不存在」。
            return DebugBridgeProbeOutcome.Unknown;
        }
    }
}

/// <summary>Tri-state outcomes of one event-triggered debug bridge probe pass.
/// <para>一次事件触发的调试桥探测轮次的三态结果。</para></summary>
/// <param name="Adb">Outcome of the default adb endpoint. <para>默认 adb 端点的结果。</para></param>
/// <param name="Hdc">Outcome of the default HDC endpoint. <para>默认 HDC 端点的结果。</para></param>
internal readonly record struct DebugBridgeEventProbeResult(
    DebugBridgeProbeOutcome Adb,
    DebugBridgeProbeOutcome Hdc);