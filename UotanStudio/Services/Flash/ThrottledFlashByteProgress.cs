using System.Diagnostics;

namespace UotanStudio.Services.Flash;

internal sealed class ThrottledFlashByteProgress(Action<long> publish) : IProgress<long>
{
    private const int WindowMilliseconds = 100;

    private const long NoValue = -1L;

    private long lastPublishedBytes = NoValue;
    private long latestBytes = NoValue;
    private long lastPublishedTimestamp = Stopwatch.GetTimestamp();

    /// <summary>Forwards the byte total unless it repeats the value just published or the window has not
    /// elapsed yet.
    /// <para>除非该字节总数与刚刚发布的值重复或窗口尚未到期，否则将其转发。</para></summary>
    /// <param name="value">The cumulative byte total. <para>累计字节总数。</para></param>
    public void Report(long value)
    {
        latestBytes = value;
        if (value == lastPublishedBytes)
        {
            return;
        }

        if (Stopwatch.GetElapsedTime(lastPublishedTimestamp).TotalMilliseconds < WindowMilliseconds)
        {
            return;
        }

        Publish(value);
    }

    /// <summary>
    /// Publishes the newest byte total when the window suppressed it, so a finished, faulted or cancelled
    /// operation never leaves the sink on a stale count. Repeating the value already published is a no-op,
    /// which keeps the terminal flush from emitting a second copy of the last window's report.
    /// <para>当窗口抑制了最新的字节总数时就把它发布出去，因此已结束、已失败或已取消的操作不会让接收方停留在
    /// 过期的计数上。与已发布取值重复时不做事，这样终局刷新就不会再发一份上一个窗口报告的副本。</para>
    /// </summary>
    internal void Flush()
    {
        if (latestBytes != lastPublishedBytes)
        {
            Publish(latestBytes);
        }
    }

    private void Publish(long value)
    {
        lastPublishedBytes = value;
        lastPublishedTimestamp = Stopwatch.GetTimestamp();
        publish(value);
    }
}