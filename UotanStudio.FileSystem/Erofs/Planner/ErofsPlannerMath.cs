namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Rounding and comparison helpers the allocator relies on: rounding up to a power-of-two or arbitrary
/// alignment, truncating down to one, and a three-way comparison of unsigned values.
/// <para>分配器依赖的取整与比较助手：向上取整到二次幂或任意对齐、向下截断到对齐，以及无符号值的三路比较。</para>
/// </summary>
internal static class ErofsPlannerMath
{
    /// <summary>Rounds a byte offset up to the next multiple of a power-of-two alignment.
    /// <para>把字节偏移向上取整到二次幂对齐的倍数。</para></summary>
    /// <param name="value">Offset to round. <para>待取整的偏移。</para></param>
    /// <param name="alignment">Power-of-two alignment in bytes. <para>以字节计的二次幂对齐。</para></param>
    /// <returns>The smallest multiple of <paramref name="alignment"/> that is at least
    /// <paramref name="value"/>. <para>不小于 <paramref name="value"/> 的最小对齐倍数。</para></returns>
    internal static ulong RoundUpPowerOfTwo(ulong value, ulong alignment)
        => (value + (alignment - 1)) & ~(alignment - 1);

    /// <summary>Rounds a byte offset up to the next multiple of an arbitrary alignment.
    /// <para>把字节偏移向上取整到任意对齐的倍数。</para></summary>
    /// <param name="value">Offset to round. <para>待取整的偏移。</para></param>
    /// <param name="alignment">Alignment in bytes, not required to be a power of two.
    /// <para>以字节计的对齐，不要求为二次幂。</para></param>
    /// <returns>The smallest multiple of <paramref name="alignment"/> that is at least
    /// <paramref name="value"/>. <para>不小于 <paramref name="value"/> 的最小对齐倍数。</para></returns>
    internal static ulong RoundUpMultiple(ulong value, ulong alignment)
        => (((value + (alignment - 1)) / alignment) * alignment);

    /// <summary>Truncates a count down to a multiple of an alignment.
    /// <para>把计数向下截断到对齐的倍数。</para></summary>
    /// <param name="value">Count to truncate. <para>待截断的计数。</para></param>
    /// <param name="alignment">Alignment, not required to be a power of two.
    /// <para>对齐，不要求为二次幂。</para></param>
    /// <returns>The largest multiple of <paramref name="alignment"/> that is at most
    /// <paramref name="value"/>. <para>不大于 <paramref name="value"/> 的最大对齐倍数。</para></returns>
    internal static int RoundDownMultiple(int value, int alignment) => value - (value % alignment);

    /// <summary>Truncates a byte offset down to a multiple of a power-of-two alignment.
    /// <para>把字节偏移向下截断到二次幂对齐的倍数。</para></summary>
    /// <param name="value">Offset to truncate. <para>待截断的偏移。</para></param>
    /// <param name="alignment">Power-of-two alignment in bytes. <para>以字节计的二次幂对齐。</para></param>
    /// <returns>The largest multiple of <paramref name="alignment"/> that is at most
    /// <paramref name="value"/>. <para>不大于 <paramref name="value"/> 的最大对齐倍数。</para></returns>
    internal static int RoundDownPowerOfTwo(int value, int alignment) => value & ~(alignment - 1);

    /// <summary>Three-way comparison of two unsigned values.
    /// <para>两个无符号值的三路比较。</para></summary>
    /// <param name="left">Left operand. <para>左操作数。</para></param>
    /// <param name="right">Right operand. <para>右操作数。</para></param>
    /// <returns><c>1</c> when <paramref name="left"/> is larger, <c>0</c> when equal and <c>-1</c> otherwise.
    /// <para><paramref name="left"/> 较大时为 <c>1</c>，相等为 <c>0</c>，否则为 <c>-1</c>。</para></returns>
    internal static int CompareSign(ulong left, ulong right) => left > right ? 1 : (left == right ? 0 : -1);
}