using System.IO.Hashing;

namespace UotanStudio.Hash.Xxh32;

/// <summary>
/// XXH32 as the on-disk EROFS xattr name filter requires, in the variant the Linux kernel and the fsck
/// implementations compute. The computation is forwarded to <see cref="XxHash32"/>, the hardware-accelerated
/// implementation shipped by <c>System.IO.Hashing</c>, so every consumer reads the same on-disk value.
/// <para>EROFS xattr 名称过滤器所固定的磁盘格式变体，即 Linux 内核与 fsck 实现所计算的 XXH32。计算转发给
/// <c>System.IO.Hashing</c> 提供的硬件加速实现 <see cref="XxHash32"/>，使每个消费方读到的落盘值一致。</para>
/// </summary>
public static class Xxh32
{
    /// <summary>
    /// Computes the 32-bit xxHash of the input with the given seed.
    /// <para>以给定种子计算输入的 32 位 xxHash。</para>
    /// </summary>
    /// <param name="input">Bytes to hash.<para>待哈希的字节。</para></param>
    /// <param name="seed">Seed mixed into the accumulator; the unsigned value is passed through as the same bit pattern.
    /// <para>混入累加器的种子；无符号值按相同位模式传入。</para></param>
    /// <returns>The 32-bit digest.<para>32 位摘要。</para></returns>
    public static uint Compute(ReadOnlySpan<byte> input, uint seed) =>
        XxHash32.HashToUInt32(input, unchecked((int)seed));
}