using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UotanStudio.Hash.Simd;

namespace UotanStudio.Hash.RockchipCrc32;

/// <summary>
/// Non-reflected CRC-32 (polynomial <c>0x04C10DB7</c>, MSB-first, init 0, no final XOR) that RKAF/RKFW
/// container and loader image checksums require.
/// <para>非反射式 CRC-32（多项式 <c>0x04C10DB7</c>，高位优先，初值 0，无最终异或），RKAF/RKFW 容器与 loader
/// 镜像校验要求该形式。</para>
/// </summary>
/// <remarks>
/// The hot loop consumes eight bytes per iteration through eight 256-entry tables (slice-by-8) and falls back to the
/// byte-at-a-time table for the trailing remainder, so a caller-supplied seed and any trailing length keep the exact
/// register semantics of a byte-at-a-time table walk. Inputs of at least 8 KiB are split into four equal slice-by-8
/// lanes processed in one interleaved loop and recombined with the 32-bit GF(2) zero-byte operator, so the result is
/// identical to the single-lane form for every length and seed. On RISC-V hosts that advertise Zbc and Zbb, spans of
/// at least 256 bytes use a Zbc carry-less-multiply kernel emitted into executable memory; its activation self-test
/// falls back to the managed lanes on any mismatch.
/// <para>热循环借助 8 张 256 项表每轮消费 8 字节（slice-by-8），尾部余数字节回退到逐字节查表，
/// 因此调用方给定的 seed 与任意尾部长度都保持逐字节查表的寄存器语义。输入达到 8 KiB 时拆成四条等长的
/// slice-by-8 通道，在同一个交错循环里处理，再用 32 位 GF(2) 零字节算子合并；任意长度与 seed 下结果都与单流一致。
/// 在宣告 Zbc 与 Zbb 的 RISC-V 主机上，至少 256 字节的区间改用发射到可执行内存的 Zbc 进位乘法内核；其激活自测
/// 若不一致即回退到托管通道。</para>
/// </remarks>
public static class RockchipCrc32
{
    private const uint Polynomial = 0x04C10DB7;
    private const int SliceSize = 8;
    private const int TableEntries = 256;
    private const int SliceTableEntries = TableEntries * SliceSize;
    private const int ParallelThreshold = 8 * 1024;
    private const int ZbcMinimumBytes = 256;

    private static readonly uint[] SliceTable = BuildSliceTable();

    private static readonly CrcMatrix32 Matrix = new(ZeroByteStep);

    /// <summary>Computes the Rockchip CRC-32 of the data starting from <paramref name="seed"/>. To checksum a stream in chunks, pass the previous return value as the next <paramref name="seed"/>.
    /// <para>以 <paramref name="seed"/> 为初值计算数据的 Rockchip CRC-32。分块计算流数据时，把上一次的 返回值作为下一次的 <paramref name="seed"/> 传入即可续算。</para></summary>
    /// <param name="data">Bytes to hash; an empty span returns <paramref name="seed"/> unchanged.
    /// <para>参与计算的字节；空区间原样返回 <paramref name="seed"/>。</para></param>
    /// <param name="seed">Register initial value; the convention for full images is 0, and the previous return value for chunked continuation.
    /// <para>寄存器初值；整图计算按约定取 0，分块续算时取上一次的返回值。</para></param>
    /// <returns>The Rockchip CRC-32 register value after consuming the data.
    /// <para>消费完数据后的 Rockchip CRC-32 寄存器值。</para></returns>
    public static uint Compute(ReadOnlySpan<byte> data, uint seed = 0)
    {
        if (data.Length >= ZbcMinimumBytes
            && RuntimeInformation.ProcessArchitecture == Architecture.RiscV64
            && BitConverter.IsLittleEndian
            && SimdOps.IsFamilyAllowed(SimdIsa.RiscVVector)
            && NativeVectorKernels.TryActivateRiscVZbc())
        {
            return ComputeRiscVZbc(data, seed);
        }

        return data.Length >= ParallelThreshold
            ? ComputeParallel(data, seed)
            : ComputeScalar(data, seed);
    }

    internal static unsafe uint ComputeRiscVZbc(ReadOnlySpan<byte> data, uint seed)
    {
        fixed (byte* pointer = data)
        {
            var head = (int)((8 - ((nuint)pointer & 7)) & 7);
            var state = seed;
            for (var index = 0; index < head; index++)
            {
                state = Step(state, data[index]);
            }

            var body = (data.Length - head) & ~7;
            if (body > 0)
            {
                state = NativeVectorKernels.RiscVZbcCrc32(pointer + head, (nuint)body, state);
            }

            return ComputeScalar(data[(head + body)..], state);
        }
    }

    /// <summary>
    /// The slice-by-8 scalar form; also the path for inputs below the parallel threshold and for the tail after the
    /// interleaved lanes.
    /// <para>slice-by-8 标量形态；也是低于并行阈值输入与交错通道之后尾部的路径。</para>
    /// </summary>
    /// <param name="data">Bytes to fold.<para>参与折叠的字节。</para></param>
    /// <param name="seed">Register initial value.<para>寄存器初值。</para></param>
    /// <returns>The updated register.<para>更新后的寄存器。</para></returns>
    internal static uint ComputeScalar(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        var offset = 0;
        while (data.Length - offset >= SliceSize)
        {
            crc = Step8(crc, data, offset);
            offset += SliceSize;
        }

        for (; offset < data.Length; offset++)
        {
            crc = Step(crc, data[offset]);
        }

        return crc;
    }

    private static uint ComputeParallel(ReadOnlySpan<byte> data, uint seed)
    {
        var laneLength = data.Length / 4 / SliceSize * SliceSize;
        var second = laneLength;
        var third = laneLength * 2;
        var fourth = laneLength * 3;
        var s0 = seed;
        var s1 = 0u;
        var s2 = 0u;
        var s3 = 0u;
        for (var offset = 0; offset < laneLength; offset += SliceSize)
        {
            s0 = Step8(s0, data, offset);
            s1 = Step8(s1, data, second + offset);
            s2 = Step8(s2, data, third + offset);
            s3 = Step8(s3, data, fourth + offset);
        }

        var state = Matrix.Advance(s0, laneLength) ^ s1;
        state = Matrix.Advance(state, laneLength) ^ s2;
        state = Matrix.Advance(state, laneLength) ^ s3;
        return ComputeScalar(data[(laneLength * 4)..], state);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Step8(uint crc, ReadOnlySpan<byte> data, int offset)
    {
        var head = BinaryPrimitives.ReverseEndianness(
            Unsafe.ReadUnaligned<uint>(ref Unsafe.AsRef(in data[offset])));
        var tail = BinaryPrimitives.ReverseEndianness(
            Unsafe.ReadUnaligned<uint>(ref Unsafe.AsRef(in data[offset + sizeof(uint)])));
        var mixed = crc ^ head;
        return SliceTable[0x700 + (byte)(mixed >> 24)]
            ^ SliceTable[0x600 + (byte)(mixed >> 16)]
            ^ SliceTable[0x500 + (byte)(mixed >> 8)]
            ^ SliceTable[0x400 + (byte)mixed]
            ^ SliceTable[0x300 + (byte)(tail >> 24)]
            ^ SliceTable[0x200 + (byte)(tail >> 16)]
            ^ SliceTable[0x100 + (byte)(tail >> 8)]
            ^ SliceTable[(byte)tail];
    }

    private static uint Step(uint crc, byte value)
        => (crc << 8) ^ SliceTable[(byte)(crc >> 24) ^ value];

    private static uint ZeroByteStep(uint crc)
        => (crc << 8) ^ SliceTable[(byte)(crc >> 24)];

    private static uint[] BuildSliceTable()
    {
        var table = new uint[SliceTableEntries];
        for (var value = 0; value < TableEntries; value++)
        {
            var entry = (uint)value << 24;
            for (var bit = 0; bit < 8; bit++)
            {
                entry = (entry & 0x80000000) != 0 ? (entry << 1) ^ Polynomial : entry << 1;
            }

            table[value] = entry;
        }

        for (var step = 1; step < SliceSize; step++)
        {
            var previous = (step - 1) * TableEntries;
            var current = step * TableEntries;
            for (var index = 0; index < TableEntries; index++)
            {
                var carry = table[previous + index];
                table[current + index] = (carry << 8) ^ table[carry >> 24];
            }
        }

        return table;
    }
}