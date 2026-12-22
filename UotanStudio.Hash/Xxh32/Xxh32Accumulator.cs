using System.IO.Hashing;

namespace UotanStudio.Hash.Xxh32;

/// <summary>
/// Incremental XXH32 computation over arbitrary byte chunks with a fixed seed, forwarding to the hardware-accelerated
/// <see cref="XxHash32"/> implementation shipped by <c>System.IO.Hashing</c>.
/// <para>按固定种子对任意字节块增量计算 XXH32，转发给 <c>System.IO.Hashing</c> 提供的硬件加速实现
/// <see cref="XxHash32"/>。</para>
/// </summary>
/// <remarks>
/// The checksum frames of LZ4 concatenate block checksums across a frame, so callers need to append disjoint spans
/// and read the running value without materializing the whole content. One instance is not thread-safe.
/// <para>LZ4 帧的校验和跨块累积，调用方需要追加互不相交的区间并读取当前值，而无须物化完整内容。单个实例并非线程安全。</para>
/// </remarks>
public sealed class Xxh32Accumulator
{
    private readonly XxHash32 _hash;

    /// <summary>
    /// Creates an accumulator initialized with the given seed.
    /// <para>创建以给定种子初始化的累加器。</para>
    /// </summary>
    /// <param name="seed">Seed mixed into the accumulator; the unsigned value is passed through as the same bit pattern.
    /// <para>混入累加器的种子；无符号值按相同位模式传入。</para></param>
    public Xxh32Accumulator(uint seed = 0) => _hash = new XxHash32(unchecked((int)seed));

    /// <summary>
    /// Appends more bytes to the running XXH32 state.
    /// <para>向当前 XXH32 状态追加更多字节。</para>
    /// </summary>
    /// <param name="data">Bytes to append; an empty span changes nothing.
    /// <para>要追加的字节；空区间不产生变化。</para></param>
    public void Append(ReadOnlySpan<byte> data) => _hash.Append(data);

    /// <summary>
    /// Returns the XXH32 of everything appended so far without resetting the accumulator.
    /// <para>返回至今已输入的全部字节的 XXH32，且不重置累加器。</para>
    /// </summary>
    /// <returns>The 32-bit digest.<para>32 位摘要。</para></returns>
    public uint GetCurrentHash() => _hash.GetCurrentHashAsUInt32();

    /// <summary>
    /// Resets the accumulator to its initial seed state.
    /// <para>把累加器重置到初始种子状态。</para>
    /// </summary>
    public void Reset() => _hash.Reset();
}