using System.Buffers.Binary;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using UotanStudio.Hash.Simd;

namespace UotanStudio.Hash.Crc32c;

/// <summary>
/// CRC32c (Castagnoli, polynomial <c>0x82F63B78</c>) following the Linux kernel's <c>crc32c_le</c> convention:
/// register seed semantics, no final XOR, so callers can continue a checksum across disjoint spans.
/// <para>CRC32c（Castagnoli，多项式 <c>0x82F63B78</c>），与 Linux 内核 <c>crc32c_le</c> 约定一致：寄存器 seed 语义、
/// 无最终异或，调用方可以对不相邻的数据分段续算。</para>
/// </summary>
/// <remarks>
/// The small lengths are always consumed byte-at-a-time so the register semantics stay identical for every
/// length and seed. On x86-64-v3 the SSE4.2 <c>crc32</c> instruction is part of the baseline, and on ARM64 the CRC
/// extension provides the same crc32c_le register convention, so full words go through the matching instruction and
/// evaluate bit-identically to the table walk. Other processors keep the eight-table loop that consumes eight bytes
/// per iteration (slice-by-8) and the byte-at-a-time table for the trailing remainder. Both hardware paths honour
/// <see cref="SimdOps.IsFamilyAllowed"/>: a process ceiling below <see cref="SimdIsa.Avx2"/> or
/// <see cref="SimdIsa.ArmCrc"/> (or either software fallback switch) routes the same data through the table walk.
/// <para>尾部不足一个字的字节始终逐字节消费，保证任意长度与 seed 下的寄存器语义一致。x86-64-v3 的 SSE4.2
/// <c>crc32</c> 指令属于基线，ARM64 的 CRC 扩展提供同一 crc32c_le 寄存器约定，因此整字经对应指令处理，结果与查表法
/// 逐位相同。其他处理器保留 8 张 256 项表每轮消费 8 字节（slice-by-8）的热循环，尾部余数回退到逐字节查表。两条硬件
/// 路径都遵守 <see cref="SimdOps.IsFamilyAllowed"/>：进程上限低于 <see cref="SimdIsa.Avx2"/> 或
/// <see cref="SimdIsa.ArmCrc"/>，或任一软件回退开关打开时，同一数据改走查表路径。</para>
/// </remarks>
public static class Crc32c
{
    private const uint Polynomial = 0x82F63B78;
    private const int SliceSize = 8;
    private const int TableEntries = 256;
    private const int SliceTableEntries = TableEntries * SliceSize;

    /// <summary>
    /// Register initial value (<c>~0</c>) used to start a fresh CRC32c checksum under the crc32c_le convention.
    /// <para>crc32c_le 约定下开始一次全新 CRC32c 计算所用的寄存器初值（<c>~0</c>）。</para>
    /// </summary>
    public const uint InitialSeed = 0xFFFF_FFFF;

    private static readonly uint[] Table = InitTable();
    private static readonly uint[] SliceTable = InitSliceTable();

    /// <summary>Computes the CRC32c of the data starting from <paramref name="seed"/> (crc32c_le register semantics).
    /// <para>以 <paramref name="seed"/> 为寄存器初值计算数据的 CRC32c（crc32c_le 寄存器语义）。</para></summary>
    /// <param name="data">Bytes to hash; an empty span returns <paramref name="seed"/> unchanged.
    /// <para>参与计算的字节；空区间原样返回 <paramref name="seed"/>。</para></param>
    /// <param name="seed">Register initial value; use <c>0xFFFF_FFFF</c> to start a fresh checksum or a previous result to continue it.
    /// <para>寄存器初值；首次计算用 <c>0xFFFF_FFFF</c>，续算传入上一次的结果。</para></param>
    /// <returns>The CRC32c register value after consuming the data.
    /// <para>消费完数据后的 CRC32c 寄存器值。</para></returns>
    public static uint Compute(ReadOnlySpan<byte> data, uint seed = InitialSeed)
        => Sse42.IsSupported && SimdOps.IsFamilyAllowed(SimdIsa.Avx2)
            ? ComputeHardware(data, seed)
            : Crc32.IsSupported && SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc)
                ? ComputeArm(data, seed)
                : ComputeSoftware(data, seed);

    /// <summary>
    /// Consumes the data through the SSE4.2 <c>crc32</c> instruction, which implements exactly the
    /// crc32c_le register semantics: the seed is the register value and no final XOR is applied.
    /// <para>经 SSE4.2 <c>crc32</c> 指令消费数据，该指令恰好实现 crc32c_le 寄存器语义：seed 即寄存器值，且无最终异或。</para>
    /// </summary>
    /// <param name="data">Bytes to consume. <para>要消费的字节。</para></param>
    /// <param name="seed">Register initial value carried through unchanged. <para>原样带入的寄存器初值。</para></param>
    /// <returns>The updated register value. <para>更新后的寄存器值。</para></returns>
    private static uint ComputeHardware(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        while (data.Length >= sizeof(ulong))
        {
            var low = BinaryPrimitives.ReadUInt32LittleEndian(data);
            var high = BinaryPrimitives.ReadUInt32LittleEndian(data[sizeof(uint)..]);
            crc = Sse42.Crc32(crc, low);
            crc = Sse42.Crc32(crc, high);
            data = data[sizeof(ulong)..];
        }

        while (data.Length >= sizeof(uint))
        {
            crc = Sse42.Crc32(crc, BinaryPrimitives.ReadUInt32LittleEndian(data));
            data = data[sizeof(uint)..];
        }

        foreach (var b in data)
        {
            crc = Sse42.Crc32(crc, b);
        }

        return crc;
    }

    /// <summary>
    /// Consumes the data through the ARM64 CRC extension, whose crc32c operations implement the same
    /// crc32c_le register semantics as the x86 hardware path: the seed is the register value and no final
    /// XOR is applied.
    /// <para>经 ARM64 CRC 扩展消费数据，其 crc32c 指令实现与 x86 硬件路径相同的 crc32c_le 寄存器语义：seed 即
    /// 寄存器值，且无最终异或。</para>
    /// </summary>
    /// <param name="data">Bytes to consume. <para>要消费的字节。</para></param>
    /// <param name="seed">Register initial value carried through unchanged. <para>原样带入的寄存器初值。</para></param>
    /// <returns>The updated register value. <para>更新后的寄存器值。</para></returns>
    private static uint ComputeArm(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        while (data.Length >= sizeof(ulong))
        {
            var low = BinaryPrimitives.ReadUInt32LittleEndian(data);
            var high = BinaryPrimitives.ReadUInt32LittleEndian(data[sizeof(uint)..]);
            crc = Crc32.ComputeCrc32C(crc, low);
            crc = Crc32.ComputeCrc32C(crc, high);
            data = data[sizeof(ulong)..];
        }

        while (data.Length >= sizeof(uint))
        {
            crc = Crc32.ComputeCrc32C(crc, BinaryPrimitives.ReadUInt32LittleEndian(data));
            data = data[sizeof(uint)..];
        }

        foreach (var b in data)
        {
            crc = Crc32.ComputeCrc32C(crc, b);
        }

        return crc;
    }

    /// <summary>
    /// Platform-independent slice-by-8 table walk used whenever no hardware CRC extension is available; it produces the
    /// same register values as the hardware paths for every length and seed.
    /// <para>无可用硬件 CRC 扩展时使用的平台无关 slice-by-8 查表实现；对任意长度与 seed 都产出与硬件路径相同的寄存器值。</para>
    /// </summary>
    /// <param name="data">Bytes to consume. <para>要消费的字节。</para></param>
    /// <param name="seed">Register initial value. <para>寄存器初值。</para></param>
    /// <returns>The updated register value. <para>更新后的寄存器值。</para></returns>
    private static uint ComputeSoftware(ReadOnlySpan<byte> data, uint seed)
    {
        var crc = seed;
        var slice = SliceTable;
        while (data.Length >= SliceSize)
        {
            var head = BinaryPrimitives.ReadUInt32LittleEndian(data);
            var tail = BinaryPrimitives.ReadUInt32LittleEndian(data[sizeof(uint)..]);
            var mixed = crc ^ head;
            var m0 = (byte)mixed;
            var m1 = (byte)(mixed >> 8);
            var m2 = (byte)(mixed >> 16);
            var m3 = (byte)(mixed >> 24);
            var n0 = (byte)tail;
            var n1 = (byte)(tail >> 8);
            var n2 = (byte)(tail >> 16);
            var n3 = (byte)(tail >> 24);
            crc = slice[0x700 + m0]
                ^ slice[0x600 + m1]
                ^ slice[0x500 + m2]
                ^ slice[0x400 + m3]
                ^ slice[0x300 + n0]
                ^ slice[0x200 + n1]
                ^ slice[0x100 + n2]
                ^ slice[n3];
            data = data[SliceSize..];
        }

        foreach (var b in data)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] InitTable()
    {
        var table = new uint[TableEntries];
        for (uint i = 0; i < TableEntries; i++)
        {
            var crc = i;
            for (var j = 0; j < 8; j++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ Polynomial : crc >> 1;
            }

            table[i] = crc;
        }

        return table;
    }

    private static uint[] InitSliceTable()
    {
        var slice = new uint[SliceTableEntries];
        Table.CopyTo(slice, 0);
        for (var step = 1; step < SliceSize; step++)
        {
            var previous = (step - 1) * TableEntries;
            var current = step * TableEntries;
            for (var i = 0; i < TableEntries; i++)
            {
                var carry = slice[previous + i];
                slice[current + i] = (carry >> 8) ^ Table[carry & 0xFF];
            }
        }

        return slice;
    }
}