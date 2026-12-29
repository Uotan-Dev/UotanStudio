using System.Diagnostics;

namespace UotanStudio.Core;

internal sealed class ProgressThrottle : IProgress<(long Processed, long Total)>
{
    private const long ReportWindowMilliseconds = 100;
    private const long NotEmitted = -1;

    private readonly Lock gate = new();
    private readonly IProgress<(long Processed, long Total)>? progress;
    private readonly CancellationToken token;
    private readonly long total;
    private long lastReport = Stopwatch.GetTimestamp();
    private long processed;
    private long emitted = NotEmitted;
    private bool completed;

    /// <summary>
    /// Creates a throttle whose terminal notification always carries <paramref name="total"/>.
    /// <para>创建一个节流器，其终止通知始终携带 <paramref name="total"/>。</para>
    /// </summary>
    /// <param name="total">Authoritative total attached to every notification, regardless of the value reported.
    /// <para>附加到每条通知上的权威总量，与上报携带的数值无关。</para></param>
    /// <param name="progress">The sink receiving the coalesced notifications; <see langword="null"/> discards them.
    /// <para>接收合并后通知的目标；为 <see langword="null"/> 时丢弃通知。</para></param>
    /// <param name="token">Cancels notifications alongside the measured work. <para>与计量工作一同响应取消。</para></param>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was already signalled.
    /// <para><paramref name="token"/> 已被触发。</para></exception>
    internal ProgressThrottle(long total, IProgress<(long Processed, long Total)>? progress, CancellationToken token = default)
    {
        this.total = total;
        this.progress = progress;
        this.token = token;
        token.ThrowIfCancellationRequested();
    }

    /// <inheritdoc />
    /// <exception cref="OperationCanceledException">The <see cref="CancellationToken"/> given to the constructor was signalled.
    /// <para>构造时传入的 <see cref="CancellationToken"/> 已被触发。</para></exception>
    public void Report((long Processed, long Total) value)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (completed)
            {
                return;
            }

            processed = Math.Max(processed, value.Processed);
            if (emitted != NotEmitted && Stopwatch.GetElapsedTime(lastReport).TotalMilliseconds < ReportWindowMilliseconds)
            {
                return;
            }

            Emit(processed);
        }
    }

    /// <summary>
    /// Publishes the terminal position once, unless the total has already been published.
    /// <para>发布一次终止位置；若总量已经发布则不再重复。</para>
    /// </summary>
    internal void Complete()
    {
        lock (gate)
        {
            if (completed)
            {
                return;
            }

            completed = true;
            if (emitted != total)
            {
                Emit(total);
            }
        }
    }

    private void Emit(long value)
    {
        lastReport = Stopwatch.GetTimestamp();
        emitted = value;
        progress?.Report((value, total));
    }
}

internal sealed class EntryCountProgress(IProgress<(int processed, int total)>? progress) : IProgress<(long Processed, long Total)>
{
    /// <inheritdoc />
    public void Report((long Processed, long Total) value) => progress?.Report((checked((int)value.Processed), checked((int)value.Total)));
}