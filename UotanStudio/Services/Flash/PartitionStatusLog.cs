namespace UotanStudio.Services.Flash;

internal sealed class PartitionStatusLog
{
    private readonly Dictionary<string, string> _lastStatusByKey = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Records the status and reports whether this is the first report of that text for the partition.
    /// <para>记录该状态并返回它是否为该分区此文本的首次上报。</para>
    /// </summary>
    /// <param name="partition">The partition the status belongs to, or <see langword="null"/> for a shared key.
    /// <para>该状态所属的分区；使用共享键时为 <see langword="null"/>。</para></param>
    /// <param name="status">The status text carried by the report. <para>上报携带的状态文本。</para></param>
    /// <returns><see langword="true"/> to log this report; <see langword="false"/> when the text repeats.
    /// <para>为 <see langword="true"/> 时记录本次上报；文本重复时为 <see langword="false"/>。</para></returns>
    internal bool TryAccept(string? partition, string status)
    {
        var key = partition ?? string.Empty;
        if (_lastStatusByKey.TryGetValue(key, out var previous) &&
            string.Equals(previous, status, StringComparison.Ordinal))
        {
            return false;
        }

        _lastStatusByKey[key] = status;
        return true;
    }
}