namespace UotanStudio.Services.Flash;

internal sealed class SynchronousFlashProgress(Action<long> publish) : IProgress<long>
{
    /// <summary>
    /// Forwards the byte total immediately, so the caller observes one report per chunk in transfer order.
    /// <para>立即转发字节总数，使调用方按传输顺序观察到每个分块的一次上报。</para>
    /// </summary>
    /// <param name="value">The cumulative byte total. <para>累计字节总数。</para></param>
    public void Report(long value) => publish(value);
}