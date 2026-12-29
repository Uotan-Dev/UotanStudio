namespace UotanStudio.Core;

internal static class Alignment
{
    /// <summary>
    /// Rounds <paramref name="value"/> up to the next multiple of <paramref name="alignment"/>,
    /// which must be a power of two. Overflow wraps.
    /// <para>将 <paramref name="value"/> 向上取整到 <paramref name="alignment"/> 的下一个倍数（须为 2 的幂）。溢出时回绕。</para>
    /// </summary>
    internal static uint Up(uint value, uint alignment) => (value + alignment - 1) & ~(alignment - 1);

    /// <summary>
    /// Rounds <paramref name="value"/> up to the next multiple of <paramref name="alignment"/>,
    /// throwing <see cref="OverflowException"/> when the rounding would exceed <see cref="uint.MaxValue"/>.
    /// <para>将 <paramref name="value"/> 向上取整到 <paramref name="alignment"/> 的下一个倍数；当取整将超出 <see cref="uint.MaxValue"/> 时抛出 <see cref="OverflowException"/>。</para>
    /// </summary>
    internal static uint UpChecked(uint value, uint alignment) => checked((value + alignment - 1) / alignment * alignment);
}