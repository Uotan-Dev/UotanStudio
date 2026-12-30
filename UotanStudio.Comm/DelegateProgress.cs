namespace UotanStudio.Comm;

/// <summary>
/// Forwards progress values to a callback on the reporting thread.
/// <para>在触发上报的线程上把进度值转发给回调。</para>
/// </summary>
/// <typeparam name="T">The progress value type. <para>进度值类型。</para></typeparam>
internal sealed class DelegateProgress<T>(Action<T> report) : IProgress<T>
{
    private readonly Action<T> _report = report ?? throw new ArgumentNullException(nameof(report));

    /// <summary>Forwards one value to the callback. <para>把一个值转发给回调。</para></summary>
    /// <param name="value">The value to forward. <para>要转发的值。</para></param>
    public void Report(T value) => _report(value);
}