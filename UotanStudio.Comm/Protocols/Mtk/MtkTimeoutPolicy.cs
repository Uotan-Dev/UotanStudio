namespace UotanStudio.Comm.Protocols.Mtk;

internal static class MtkTimeoutPolicy
{
    internal const int MinimumEraseTimeoutMs = 120_000;

    internal const int MaximumEraseTimeoutMs = 86_400_000;

    private const long EraseThroughputFloorBytesPerSecond = 512 * 1024;

    /// <summary>
    /// Computes the deadline for erasing <paramref name="bytes"/> bytes, never below
    /// <paramref name="floorMs"/> and never above the 24-hour ceiling.
    /// <para>计算擦除 <paramref name="bytes"/> 字节的期限，不低于 <paramref name="floorMs"/>，也不超过 24 小时上限。</para>
    /// </summary>
    /// <param name="bytes">The erase length in bytes; negative values are rejected.
    /// <para>擦除长度（字节）；负值会被拒绝。</para></param>
    /// <param name="floorMs">The caller-supplied minimum budget in milliseconds.
    /// <para>调用方提供的最小预算，单位毫秒。</para></param>
    /// <returns>The effective deadline in milliseconds.
    /// <para>生效的期限，单位毫秒。</para></returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bytes"/> is negative, or
    /// <paramref name="floorMs"/> is not positive. <para><paramref name="bytes"/> 为负，或
    /// <paramref name="floorMs"/> 不为正数。</para></exception>
    internal static int ComputeEraseTimeout(long bytes, int floorMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(floorMs);

        var scaled = MinimumEraseTimeoutMs + ((bytes / EraseThroughputFloorBytesPerSecond) * 1000);
        var effective = Math.Max(scaled, floorMs);
        return (int)Math.Min(effective, MaximumEraseTimeoutMs);
    }
}