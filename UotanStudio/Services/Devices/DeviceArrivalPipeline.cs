using System.Collections.Concurrent;

namespace UotanStudio.Services.Devices;

/// <summary>Completion state of one stage of a device arrival.
/// <para>设备到达某一阶段的完成状态。</para>
/// </summary>
public enum ArrivalStageState
{
    /// <summary>The stage has not settled yet. <para>该阶段尚未结束。</para></summary>
    Pending,

    /// <summary>The stage settled inside its hard budget. <para>该阶段在硬预算内结束。</para></summary>
    Ready,

    /// <summary>The stage settled but its measured duration exceeded the hard budget.
    /// <para>该阶段已结束，但实测耗时超过硬预算。</para>
    /// </summary>
    OverBudget,

    /// <summary>The stage reported a fault. <para>该阶段报错。</para></summary>
    Failed,

    /// <summary>The stage was skipped because no work was supplied. <para>因无工作项而跳过该阶段。</para></summary>
    Skipped,

    /// <summary>The stage was cancelled by preemption or disposal. <para>该阶段因抢占或释放而取消。</para></summary>
    Cancelled,
}

/// <summary>
/// Source of one device-arrival signal that the pipeline classifies and handshakes.
/// <para>流水线要分类并握手的一条设备到达信号。</para>
/// </summary>
/// <param name="StableKey">Physical identity used to coalesce several arrival signals. <para>用于合并多条到达信号的物理身份。</para></param>
/// <param name="Protocol">Classified protocol, or <see langword="null"/> when classification must run first. <para>已分类的协议；需要先分类时为 <see langword="null"/>。</para></param>
/// <param name="Quality">Evidence quality; higher wins when signals race. <para>证据质量；信号竞争时数值高者胜出。</para></param>
/// <param name="NeedsHandshake">Whether this protocol must be handshaken to keep a transient port alive. <para>该协议是否需要握手以保活短暂端口。</para></param>
/// <param name="Classify">Optional pure classifier run once on the message thread. <para>可选纯分类器，在消息线程上运行一次。</para></param>
/// <param name="FallbackKey">Optional arrival path or port name used to park the lease. <para>可选的到达路径或端口名，用于暂存租约。</para></param>
/// <param name="ObservedAtUtc">Wall-clock time of the original event; <see langword="null"/> falls back to submit time.
/// <para>原始事件的墙上时间；为 <see langword="null"/> 时回退到提交时刻。</para></param>
/// <param name="ObservedTimestamp">Monotonic timestamp of the original event from the pipeline clock;
/// <see langword="null"/> falls back to submit time. <para>原始事件在流水线时钟下的单调时间戳；为 <see langword="null"/> 时回退到提交时刻。</para></param>
public sealed record DeviceArrival(
    string StableKey,
    DeviceProtocolKind? Protocol,
    int Quality,
    bool NeedsHandshake,
    Func<DeviceProtocolKind?>? Classify = null,
    string? FallbackKey = null,
    DateTimeOffset? ObservedAtUtc = null,
    long? ObservedTimestamp = null)
{
    /// <summary>Captures a monotonic timestamp from the same clock the pipeline uses.
    /// <para>从流水线所使用的同一时钟捕获单调时间戳。</para>
    /// </summary>
    /// <param name="clock">Clock to read; defaults to <see cref="TimeProvider.System"/>.
    /// <para>要读取的时钟；默认为 <see cref="TimeProvider.System"/>。</para></param>
    /// <returns>The monotonic timestamp. <para>单调时间戳。</para></returns>
    public static long CaptureTimestamp(TimeProvider? clock = null)
        => (clock ?? TimeProvider.System).GetTimestamp();
}

/// <summary>
/// Work the pipeline performs for one classified arrival: the bounded minimal handshake that publishes
/// HandshakeReady and the detached OperationReady pass that must never occupy the 500 ms critical path.
/// <para>流水线对一次已分类到达执行的工作：发布 HandshakeReady 的有界最小握手，以及绝不占用 500 ms
/// 关键路径的独立 OperationReady 阶段。</para>
/// </summary>
/// <param name="HandshakeAsync">Minimal readiness handshake; its completion ends the 500 ms critical path.
/// <para>最小就绪握手；其完成即结束 500 ms 关键路径。</para></param>
/// <param name="CollectDetailsAsync">Detached OperationReady work over the already-ready session.
/// <para>在已就绪会话上执行的独立 OperationReady 工作。</para></param>
/// <param name="Profile">Optional minimal-readiness profile used to verify the handshake.
/// <para>用于校验握手的可选最小就绪判据。</para></param>
/// <param name="ReadEvidence">Optional pure evidence snapshot reader supplied by the transport adapter.
/// <para>由传输适配器提供的可选纯证据快照读取器。</para></param>
public sealed record DeviceArrivalWork(
    Func<CancellationToken, Task> HandshakeAsync,
    Func<CancellationToken, Task>? CollectDetailsAsync = null,
    IProtocolHandshakeProfile? Profile = null,
    Func<ProtocolHandshakeEvidence>? ReadEvidence = null);

/// <summary>
/// Immutable outcome of one arrival stage, used by diagnostics and the real-device probe.
/// <para>到达阶段不可变的结果，供诊断与真机探针使用。</para>
/// </summary>
/// <param name="StableKey">Stable identity of the arrival. <para>到达设备的稳定身份。</para></param>
/// <param name="Protocol">Protocol the pipeline settled on. <para>流水线最终确定的协议。</para></param>
/// <param name="HandshakeState">Completion state of the HandshakeReady stage. <para>HandshakeReady 阶段的完成状态。</para></param>
/// <param name="HandshakeMilliseconds">Measured milliseconds from the observed event to handshake settlement.
/// <para>从观测事件到握手结束的实测毫秒数。</para></param>
/// <param name="OperationState">Completion state of the OperationReady stage. <para>OperationReady 阶段的完成状态。</para></param>
/// <param name="OperationMilliseconds">Measured milliseconds of the OperationReady stage.
/// <para>OperationReady 阶段的实测毫秒数。</para></param>
/// <param name="Reason">Localization-neutral explanation of a skip or failure. <para>说明跳过或失败原因的、与本地化无关的文本。</para></param>
/// <param name="OverLimitReason">Localization-neutral explanation of a hard-budget overrun; empty when in budget.
/// <para>说明硬预算超出的、与本地化无关的文本；未超出时为空。</para></param>
/// <param name="ProfileId">Identifier of the minimal-readiness profile, when one is attached.
/// <para>所附最小就绪判据的标识；未附时为空。</para></param>
public sealed record DeviceArrivalResult(
    string StableKey,
    DeviceProtocolKind? Protocol,
    ArrivalStageState HandshakeState,
    long HandshakeMilliseconds,
    ArrivalStageState OperationState,
    long OperationMilliseconds,
    string Reason,
    string OverLimitReason,
    string? ProfileId = null)
{
    /// <summary>Compatibility view of HandshakeReady success. <para>HandshakeReady 成功的兼容视图。</para></summary>
    public bool HandshakeCompleted => HandshakeState is ArrivalStageState.Ready;

    /// <summary>Compatibility view of OperationReady success. <para>OperationReady 成功的兼容视图。</para></summary>
    public bool DetailsCompleted => OperationState is ArrivalStageState.Ready;
}

/// <summary>
/// Coordinates device-arrival classification, the 500 ms HandshakeReady path and the detached OperationReady
/// pass so a short-lived port is claimed before it disappears. All device I/O is injected, keeping ordering,
/// de-duplication, monotonic budgeting and hard bounds independently testable.
/// <para>协调设备到达的分类、500 ms HandshakeReady 路径与独立 OperationReady 阶段，使短暂端口在消失前被占用。
/// 全部设备 I/O 均由外部注入，从而可独立测试顺序、去重、单调预算与硬上限。</para>
/// </summary>
public sealed class DeviceArrivalPipeline : IDisposable
{
    /// <summary>End-to-end budget measured from the observed event to HandshakeReady.
    /// <para>从观测事件到 HandshakeReady 的端到端预算。</para>
    /// </summary>
    public static readonly TimeSpan HandshakeBudget = TimeSpan.FromMilliseconds(500);

    /// <summary>Upper bound of the handshake delegate itself; the remainder is reserved for classification and scheduling.
    /// <para>握手委托本身的上限；其余部分留给分类与调度。</para>
    /// </summary>
    public static readonly TimeSpan HandshakeWorkSlice = TimeSpan.FromMilliseconds(400);

    /// <summary>Default hard bound of the detached OperationReady stage.
    /// <para>独立 OperationReady 阶段的默认硬上限。</para>
    /// </summary>
    public static readonly TimeSpan OperationBudget = TimeSpan.FromSeconds(30);

    private sealed class Operation
    {
        public required string Key { get; init; }
        public required DeviceArrival Arrival { get; set; }
        public required long SubmittedTimestamp { get; init; }
        public required TaskCompletionSource<DeviceArrivalResult> Completion { get; init; }
        public required CancellationTokenSource Budget { get; init; }
        public ArrivalStageState HandshakeState { get; set; }
        public long HandshakeMilliseconds { get; set; }
        public string Reason { get; set; } = string.Empty;
        public string OverLimitReason { get; set; } = string.Empty;
        public string? ProfileId { get; set; }
        public int Quality => Arrival.Quality;
    }

    private readonly ConcurrentDictionary<string, Operation> _operations = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Operation, byte> _operationStage = new();
    private readonly Func<DeviceArrival, DeviceArrivalWork?> _workFactory;
    private readonly Func<DeviceArrivalResult, Task> _onResult;
    private readonly Func<DeviceArrivalResult, Task>? _onOperationReady;
    private readonly Action<Exception> _onFault;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _lifetime = new();
    private int _disposed;

    /// <summary>
    /// Creates a pipeline with injected device work and result sinks.
    /// <para>用注入的设备工作与结果接收器创建流水线。</para>
    /// </summary>
    /// <param name="workFactory">Builds the handshake/OperationReady delegates for a classified arrival;
    /// <see langword="null"/> declines it. <para>为已分类到达构建握手/OperationReady 委托；返回 <see langword="null"/> 表示不处理。</para></param>
    /// <param name="onResult">Receives each HandshakeReady result. <para>接收每项 HandshakeReady 结果。</para></param>
    /// <param name="onFault">Receives unexpected pipeline faults. <para>接收流水线内部的意外故障。</para></param>
    /// <param name="onOperationReady">Optional sink for the detached OperationReady result.
    /// <para>可选的独立 OperationReady 结果接收器。</para></param>
    /// <param name="timeProvider">Monotonic clock used for budgets; defaults to <see cref="TimeProvider.System"/>.
    /// <para>预算使用的单调时钟；默认为 <see cref="TimeProvider.System"/>。</para></param>
    public DeviceArrivalPipeline(
        Func<DeviceArrival, DeviceArrivalWork?> workFactory,
        Func<DeviceArrivalResult, Task>? onResult = null,
        Action<Exception>? onFault = null,
        Func<DeviceArrivalResult, Task>? onOperationReady = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(workFactory);
        _workFactory = workFactory;
        _onResult = onResult ?? (static _ => Task.CompletedTask);
        _onFault = onFault ?? (static _ => { });
        _onOperationReady = onOperationReady;
        _clock = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Submits one arrival signal. Higher-quality evidence for the same physical key supersedes a running
    /// lower-quality operation; duplicate lower-quality signals are ignored. The call itself never performs
    /// device I/O and always returns immediately. Its task completes at HandshakeReady, not at OperationReady.
    /// <para>提交一条到达信号。同一物理身份下更高质量的证据会抢占正在运行的低质量操作；重复的低质量信号被忽略。
    /// 本调用本身从不执行设备 I/O，始终立即返回；返回的任务在 HandshakeReady 而非 OperationReady 时完成。</para>
    /// </summary>
    /// <param name="arrival">The arrival signal. <para>到达信号。</para></param>
    /// <returns>A task completing with the HandshakeReady result. <para>以 HandshakeReady 结果完成的任务。</para></returns>
    public Task<DeviceArrivalResult> Submit(DeviceArrival arrival)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        if (string.IsNullOrWhiteSpace(arrival.StableKey))
        {
            throw new ArgumentException("A stable key is required.", nameof(arrival));
        }

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var submitted = _clock.GetTimestamp();

        DeviceProtocolKind? protocol = arrival.Protocol;
        if (protocol is null && arrival.Classify is { } classify)
        {
            // Pure descriptor work on the caller's thread: no device I/O, no wait.
            try
            {
                protocol = classify();
            }
            catch (Exception ex)
            {
                _onFault(ex);
            }
        }

        var classified = arrival with { Protocol = protocol };
        while (true)
        {
            if (_operations.TryGetValue(classified.StableKey, out var existing))
            {
                if (classified.Quality <= existing.Quality)
                {
                    return existing.Completion.Task;
                }

                var successor = CreateOperation(classified, submitted);
                if (!_operations.TryUpdate(classified.StableKey, successor, existing))
                {
                    continue;
                }

                CancelQuietly(existing.Budget);
                existing.HandshakeState = ArrivalStageState.Cancelled;
                existing.Reason = "superseded by higher-quality evidence";
                existing.Completion.TrySetResult(Snapshot(existing, ArrivalStageState.Cancelled, 0));
                _ = RunAsync(successor);
                return successor.Completion.Task;
            }

            var created = CreateOperation(classified, submitted);
            if (!_operations.TryAdd(classified.StableKey, created))
            {
                continue;
            }

            _ = RunAsync(created);
            return created.Completion.Task;
        }
    }

    /// <summary>
    /// Reports whether a HandshakeReady operation is still active for the stable key.
    /// <para>报告该稳定身份是否仍有进行中的 HandshakeReady 操作。</para>
    /// </summary>
    /// <param name="stableKey">The identity to query. <para>要查询的身份。</para></param>
    public bool IsActive(string stableKey)
        => stableKey is not null && _operations.ContainsKey(stableKey);

    private Operation CreateOperation(DeviceArrival arrival, long submitted) => new()
    {
        Key = arrival.StableKey,
        Arrival = arrival,
        SubmittedTimestamp = submitted,
        Completion = new TaskCompletionSource<DeviceArrivalResult>(TaskCreationOptions.RunContinuationsAsynchronously),
        Budget = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token),
    };

    private async Task RunAsync(Operation operation)
    {
        var observed = operation.Arrival.ObservedTimestamp ?? operation.SubmittedTimestamp;
        var elapsedBeforeWork = Clamp(_clock.GetElapsedTime(observed, _clock.GetTimestamp()));
        var state = ArrivalStageState.Skipped;
        var milliseconds = (long)elapsedBeforeWork.TotalMilliseconds;
        var reason = string.Empty;
        var overLimit = string.Empty;
        DeviceArrivalWork? work = null;
        Func<CancellationToken, Task>? operationWork = null;

        try
        {
            var exhaustedBeforeStart = elapsedBeforeWork >= HandshakeBudget;
            work = exhaustedBeforeStart ? null : _workFactory(operation.Arrival);
            if (work is null)
            {
                if (exhaustedBeforeStart)
                {
                    state = ArrivalStageState.OverBudget;
                    overLimit = $"handshake budget exhausted before work started: measured {milliseconds} ms " +
                        $"from the observed event, budget {HandshakeBudget.TotalMilliseconds:0} ms";
                }
                else
                {
                    reason = "no work for this arrival";
                }
            }
            else
            {
                operation.ProfileId = work.Profile?.ProfileId;
                var remaining = HandshakeBudget - elapsedBeforeWork;
                if (remaining <= TimeSpan.Zero)
                {
                    state = ArrivalStageState.OverBudget;
                    overLimit = $"handshake budget exhausted before work started: measured {milliseconds} ms " +
                        $"from the observed event, budget {HandshakeBudget.TotalMilliseconds:0} ms";
                }
                else
                {
                    var slice = remaining < HandshakeWorkSlice ? remaining : HandshakeWorkSlice;
                    using var totalBudget = new CancellationTokenSource(remaining, _clock);
                    using var sliceBudget = new CancellationTokenSource(slice, _clock);
                    using var workBudget = CancellationTokenSource.CreateLinkedTokenSource(
                        operation.Budget.Token, totalBudget.Token, sliceBudget.Token);
                    try
                    {
                        await work.HandshakeAsync(workBudget.Token).ConfigureAwait(false);
                        milliseconds = (long)Clamp(_clock.GetElapsedTime(observed, _clock.GetTimestamp())).TotalMilliseconds;
                        if (milliseconds > HandshakeBudget.TotalMilliseconds)
                        {
                            state = ArrivalStageState.OverBudget;
                            overLimit = $"handshake finished after the hard budget: measured {milliseconds} ms " +
                                $"from the observed event, budget {HandshakeBudget.TotalMilliseconds:0} ms, " +
                                $"work slice {slice.TotalMilliseconds:0} ms";
                        }
                        else if (work.Profile is { } profile && work.ReadEvidence is { } readEvidence &&
                                 !profile.IsMinimallyReady(readEvidence()))
                        {
                            state = ArrivalStageState.Failed;
                            reason = $"minimal readiness unmet for profile '{profile.ProfileId}': {profile.DescribeCriteria()}";
                        }
                        else
                        {
                            state = ArrivalStageState.Ready;
                        }
                    }
                    catch (OperationCanceledException) when (operation.Budget.IsCancellationRequested)
                    {
                        state = ArrivalStageState.Cancelled;
                        reason = "superseded or disposed";
                    }
                    catch (OperationCanceledException)
                    {
                        milliseconds = (long)Clamp(_clock.GetElapsedTime(observed, _clock.GetTimestamp())).TotalMilliseconds;
                        state = ArrivalStageState.OverBudget;
                        overLimit = $"handshake work slice expired: measured {milliseconds} ms from the observed " +
                            $"event, slice {slice.TotalMilliseconds:0} ms, total budget {HandshakeBudget.TotalMilliseconds:0} ms";
                    }
                    catch (Exception ex)
                    {
                        state = ArrivalStageState.Failed;
                        reason = "handshake failed: " + ex.GetType().Name;
                        _onFault(ex);
                    }

                    if (state is ArrivalStageState.Ready && work.CollectDetailsAsync is { } collect)
                    {
                        operationWork = collect;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            state = ArrivalStageState.Failed;
            reason = "pipeline fault: " + ex.GetType().Name;
            _onFault(ex);
        }

        operation.HandshakeState = state;
        operation.HandshakeMilliseconds = milliseconds;
        operation.Reason = reason;
        operation.OverLimitReason = overLimit;

        var result = Snapshot(operation, ArrivalStageState.Pending, 0);
        operation.Completion.TrySetResult(result);
        _ = NotifyAsync(operation, result);

        if (operationWork is not null)
        {
            _ = RunOperationAsync(operation, operationWork, work!.Profile?.OperationBudget ?? OperationBudget);
        }
        else
        {
            operation.Budget.Dispose();
        }
    }

    private async Task RunOperationAsync(Operation operation, Func<CancellationToken, Task> collect, TimeSpan budget)
    {
        _operationStage[operation] = 0;
        var started = _clock.GetTimestamp();
        var state = ArrivalStageState.Ready;
        var milliseconds = 0L;
        var reason = string.Empty;
        var overLimit = string.Empty;
        using (var timer = new CancellationTokenSource(budget, _clock))
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(operation.Budget.Token, timer.Token))
        {
            try
            {
                await collect(linked.Token).ConfigureAwait(false);
                milliseconds = (long)Clamp(_clock.GetElapsedTime(started, _clock.GetTimestamp())).TotalMilliseconds;
                if (milliseconds > budget.TotalMilliseconds)
                {
                    state = ArrivalStageState.OverBudget;
                    overLimit = $"operation exceeded the {budget.TotalMilliseconds:0} ms hard budget: " +
                        $"measured {milliseconds} ms from OperationReady start";
                }
            }
            catch (OperationCanceledException) when (operation.Budget.IsCancellationRequested)
            {
                state = ArrivalStageState.Cancelled;
                milliseconds = (long)Clamp(_clock.GetElapsedTime(started, _clock.GetTimestamp())).TotalMilliseconds;
                reason = "superseded or disposed";
            }
            catch (OperationCanceledException)
            {
                state = ArrivalStageState.OverBudget;
                milliseconds = (long)Clamp(_clock.GetElapsedTime(started, _clock.GetTimestamp())).TotalMilliseconds;
                reason = "operation hard budget expired";
                overLimit = $"operation exceeded the {budget.TotalMilliseconds:0} ms hard budget: " +
                    $"measured {milliseconds} ms from OperationReady start";
            }
            catch (Exception ex)
            {
                state = ArrivalStageState.Failed;
                milliseconds = (long)Clamp(_clock.GetElapsedTime(started, _clock.GetTimestamp())).TotalMilliseconds;
                reason = "operation failed: " + ex.GetType().Name;
                _onFault(ex);
            }
        }

        _operationStage.TryRemove(operation, out _);
        var result = Snapshot(operation, state, milliseconds, reason, overLimit);
        if (_onOperationReady is not null)
        {
            try
            {
                await _onOperationReady(result).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _onFault(ex);
            }
        }

        operation.Budget.Dispose();
    }

    private static TimeSpan Clamp(TimeSpan elapsed) => elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;

    private static DeviceArrivalResult Snapshot(Operation operation, ArrivalStageState operationState,
        long operationMilliseconds, string? reason = null, string? overLimit = null)
        => new(operation.Key, operation.Arrival.Protocol, operation.HandshakeState, operation.HandshakeMilliseconds,
            operationState, operationMilliseconds, reason ?? operation.Reason,
            overLimit ?? operation.OverLimitReason, operation.ProfileId);

    internal static void CancelQuietly(CancellationTokenSource? source)
    {
        if (source is null)
        {
            return;
        }

        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException) { }
    }

    private async Task NotifyAsync(Operation operation, DeviceArrivalResult result)
    {
        try
        {
            await _onResult(result).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _onFault(ex);
        }
        finally
        {
            // A higher-quality arrival may have replaced this operation while its result was being delivered.
            ((ICollection<KeyValuePair<string, Operation>>)_operations)
                .Remove(new KeyValuePair<string, Operation>(operation.Key, operation));
        }
    }

    /// <summary>Disposes every budget and declines further submissions; in-flight stages are cancelled.
    /// <para>释放所有预算并拒绝后续提交；进行中的阶段被取消。</para></summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var operation in _operations.Values)
        {
            CancelQuietly(operation.Budget);
            var result = Snapshot(operation, ArrivalStageState.Cancelled, 0,
                "pipeline was disposed", string.Empty);
            operation.Completion.TrySetResult(result);
        }

        _operations.Clear();
        foreach (var operation in _operationStage.Keys)
        {
            CancelQuietly(operation.Budget);
        }

        CancelQuietly(_lifetime);
        _lifetime.Dispose();
    }
}