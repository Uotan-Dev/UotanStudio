using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using UotanStudio.Hash.Simd;

namespace UotanStudio.Hash.Crc32Register;

/// <summary>
/// Reflected CRC-32 (polynomial <c>0xEDB88320</c>) with register seed semantics and no final XOR, so non-standard
/// initial values such as the F2FS superblock magic seed stay expressible.
/// <see cref="Crc32Ieee.Crc32Ieee"/> covers the IEEE 802.3 form instead; the two differ by exactly
/// one complement: <c>Crc32Ieee.Compute(data) == ~Compute(data, 0xFFFF_FFFF)</c>.
/// <para>反射式 CRC-32（多项式 <c>0xEDB88320</c>），寄存器 seed 语义且无最终异或，因此可以表达 F2FS 超级块魔数种子
/// 这类非标准初值。IEEE 802.3 标准式由 <see cref="Crc32Ieee.Crc32Ieee"/> 承担，两者只差一次取反：
/// <c>Crc32Ieee.Compute(data) == ~Compute(data, 0xFFFF_FFFF)</c>。</para>
/// </summary>
/// <remarks>
/// On ARM64 the whole span, including every non-standard seed, runs through the hardware <c>crc32</c> extension,
/// whose reflected-IEEE instruction follows exactly this register convention. On other processors a fresh
/// <c>0xFFFF_FFFF</c> seed of at least 512 bytes is complemented and forwarded to the hardware-accelerated
/// <c>System.IO.Hashing.Crc32</c>, and a continued register (any other seed) of at least 128 KiB reaches the same
/// hardware path through the linearity of the CRC update: <c>C(seed, data) == ~Crc32(data) ^ C(~seed, zeros^len)</c>,
/// where the zero-run term advances the complemented seed through a 32×32 GF(2) matrix power cached by length.
/// That matrix-vector product, and the matrix composition used to build the cached power, use PCLMULQDQ
/// carry-less multiplication when the processor reports it and <see cref="SimdOps.IsFamilyAllowed"/> permits the
/// AVX2 baseline; otherwise the identical scalar parity loop runs. Every hardware path is gated by
/// <see cref="SimdOps.IsFamilyAllowed"/>: a ceiling below <see cref="SimdIsa.ArmCrc"/> or
/// <see cref="SimdIsa.Avx2"/>, or either software fallback switch, selects the slice-by-8 table walk.
/// Everything else keeps the eight-table loop that consumes eight bytes per iteration (slice-by-8) and falls back to
/// the byte-at-a-time table for the trailing remainder, so the register semantics stay identical for every length
/// and seed.
/// <para>ARM64 上整段数据（含任意非标准 seed）都走硬件 <c>crc32</c> 扩展，该反射 IEEE 指令恰好遵循本寄存器约定。
/// 其他处理器上，初值 <c>0xFFFF_FFFF</c> 且长度不少于 512 字节的区间先取反再转发给硬件加速的
/// <c>System.IO.Hashing.Crc32</c>；其余 seed 的续算只要达到 128 KiB 也经 CRC 更新的线性性到达同一硬件路径：
/// <c>C(seed, data) == ~Crc32(data) ^ C(~seed, zeros^len)</c>，其中零串项把取反后的 seed 经 32×32 GF(2)
/// 矩阵幂推进（按长度缓存）。该矩阵向量乘以及构造缓存幂所用的矩阵复合，在处理器支持 PCLMULQDQ 且
/// <see cref="SimdOps.IsFamilyAllowed"/> 允许 AVX2 基线时使用无进位乘法；否则运行逐位等价的标量奇偶循环。
/// 所有硬件路径都受 <see cref="SimdOps.IsFamilyAllowed"/> 约束：上限低于 <see cref="SimdIsa.ArmCrc"/> 或
/// <see cref="SimdIsa.Avx2"/>，或任一软件回退开关打开时改走 slice-by-8 查表路径。其余情况仍走 8 张 256 项表的
/// 热循环（每轮消费 8 字节，slice-by-8），尾部余数字节回退到逐字节查表，因此任意长度与初值下的寄存器语义完全一致。</para>
/// </remarks>
public static class Crc32Register
{
    private const uint Polynomial = 0xEDB88320;
    private const uint AllOnesSeed = 0xFFFF_FFFF;
    private const int HardwareFastPathMinimumLength = 512;
    private const int HardwareContinuationMinimumLength = 128 * 1024;
    private const int SliceSize = 8;
    private const int TableEntries = 256;
    private const int SliceTableEntries = TableEntries * SliceSize;
    private const int MatrixRows = 32;

    private static readonly uint[] Table = InitTable();
    private static readonly uint[] SliceTable = InitSliceTable();

    private static ZeroMatrixCache? _cachedZeroMatrix;

    private sealed class ZeroMatrix
    {
        internal ZeroMatrix(uint[] rows, uint[] packed)
        {
            Rows = rows;
            Packed = packed;
        }

        internal uint[] Rows { get; }

        internal uint[] Packed { get; }
    }

    private sealed class ZeroMatrixCache
    {
        internal ZeroMatrixCache(long length, ZeroMatrix matrix)
        {
            Length = length;
            Matrix = matrix;
        }

        internal long Length { get; }

        internal ZeroMatrix Matrix { get; }
    }

    /// <summary>Computes the CRC-32 of the data starting from <paramref name="seed"/> (register semantics, no final XOR).
    /// <para>以 <paramref name="seed"/> 为寄存器初值计算数据的 CRC-32（寄存器语义，无最终异或）。</para></summary>
    /// <param name="data">Bytes to hash; an empty span returns <paramref name="seed"/> unchanged.
    /// <para>参与计算的字节；空区间原样返回 <paramref name="seed"/>。</para></param>
    /// <param name="seed">Register initial value, such as <c>0xFFFF_FFFF</c> or a format-specific constant.
    /// <para>寄存器初值，例如 <c>0xFFFF_FFFF</c> 或格式专属常量。</para></param>
    /// <returns>The CRC-32 register value after consuming the data.
    /// <para>消费完数据后的 CRC-32 寄存器值。</para></returns>
    public static uint Compute(ReadOnlySpan<byte> data, uint seed)
    {
        if (Crc32.IsSupported && SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc))
        {
            return ComputeArm(data, seed);
        }

        var hardwareCrcAllowed = (!Crc32.IsSupported || SimdOps.IsFamilyAllowed(SimdIsa.ArmCrc))
            && (!Sse42.IsSupported || SimdOps.IsFamilyAllowed(SimdIsa.Avx2));
        if (!hardwareCrcAllowed)
        {
            return ComputeSoftware(data, seed);
        }

        if (seed == AllOnesSeed && data.Length >= HardwareFastPathMinimumLength)
        {
            return ~System.IO.Hashing.Crc32.HashToUInt32(data);
        }

        if (data.Length >= HardwareContinuationMinimumLength)
        {
            return ~System.IO.Hashing.Crc32.HashToUInt32(data) ^ AdvanceOverZeros(~seed, data.Length);
        }

        return ComputeSoftware(data, seed);
    }

    /// <summary>
    /// Consumes the data through the ARM64 CRC extension, whose reflected-IEEE <c>crc32</c> instruction implements
    /// exactly this register semantics: the seed is the register value and no final XOR is applied.
    /// <para>经 ARM64 CRC 扩展消费数据，其反射 IEEE <c>crc32</c> 指令恰好实现本寄存器语义：seed 即寄存器值，
    /// 且无最终异或。</para>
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
            crc = Crc32.ComputeCrc32(crc, low);
            crc = Crc32.ComputeCrc32(crc, high);
            data = data[sizeof(ulong)..];
        }

        while (data.Length >= sizeof(uint))
        {
            crc = Crc32.ComputeCrc32(crc, BinaryPrimitives.ReadUInt32LittleEndian(data));
            data = data[sizeof(uint)..];
        }

        foreach (var b in data)
        {
            crc = Crc32.ComputeCrc32(crc, b);
        }

        return crc;
    }

    /// <summary>
    /// The platform-independent slice-by-8 table walk used whenever no hardware path applies; it produces the same
    /// register values as the hardware paths for every length and seed.
    /// <para>无可用硬件路径时使用的平台无关 slice-by-8 查表实现；对任意长度与 seed 都产出与硬件路径相同的寄存器值。</para>
    /// </summary>
    /// <param name="data">Bytes to consume. <para>要消费的字节。</para></param>
    /// <param name="seed">Register initial value. <para>寄存器初值。</para></param>
    /// <returns>The updated register value. <para>更新后的寄存器值。</para></returns>
    internal static uint ComputeSoftware(ReadOnlySpan<byte> data, uint seed)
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

    /// <summary>
    /// Advances a register over a run of zero bytes by applying the length-cached GF(2) matrix power, which is the
    /// linear half of the CRC update — the term that lets a continued seed reuse the hardware path. The matrix
    /// product uses PCLMULQDQ when available and allowed, and the scalar parity loop otherwise.
    /// <para>通过按长度缓存的 GF(2) 矩阵幂把寄存器推进一段零字节，即 CRC 更新的线性部分——正是让续算 seed 复用
    /// 硬件路径的那一项。矩阵乘在可用且允许时使用 PCLMULQDQ，否则走标量奇偶循环。</para>
    /// </summary>
    /// <param name="value">Register value to advance. <para>待推进的寄存器值。</para></param>
    /// <param name="length">Number of zero bytes. <para>零字节的个数。</para></param>
    /// <returns>The register after consuming <paramref name="length"/> zero bytes.
    /// <para>消费 <paramref name="length"/> 个零字节后的寄存器值。</para></returns>
    private static uint AdvanceOverZeros(uint value, long length)
    {
        if (length == 0 || value == 0)
        {
            return value;
        }

        return ApplyLinear(ObtainZeroMatrix(length), value);
    }

    /// <summary>
    /// Applies a cached GF(2) operator to a 32-bit vector. With PCLMULQDQ the two bit-reversed packed columns in each
    /// 64-bit half are multiplied by the vector in one carry-less product; bits 31 and 63 of that product carry the two
    /// result bits. The scalar branch XORs the rows indexed by the set bits of <paramref name="value"/>, which is the
    /// same linear map and therefore produces bit-identical results.
    /// <para>把缓存的 GF(2) 算子作用到 32 位向量。PCLMULQDQ 路径把两个按位反转的打包列放入 64 位半字，一次无进位
    /// 乘积同时给出两行点积，乘积的第 31 与第 63 位即两个结果位。标量分支对 <paramref name="value"/> 置位索引的
    /// 各行做异或，二者是同一线性映射，结果逐位一致。</para>
    /// </summary>
    /// <param name="matrix">Cached operator with row and packed-column views. <para>带行视图与打包列视图的缓存算子。</para></param>
    /// <param name="value">Vector to transform. <para>待变换的向量。</para></param>
    /// <returns>The transformed 32-bit vector. <para>变换后的 32 位向量。</para></returns>
    private static uint ApplyLinear(ZeroMatrix matrix, uint value)
    {
        if (Pclmulqdq.IsSupported && SimdOps.IsFamilyAllowed(SimdIsa.Avx2))
        {
            var vector = Vector128.Create((ulong)value);
            var result = 0u;
            for (var pair = 0; pair < MatrixRows; pair += 2)
            {
                var encoded = Vector128.Create((ulong)matrix.Packed[pair] | ((ulong)matrix.Packed[pair + 1] << 32));
                var product = Pclmulqdq.CarrylessMultiply(vector, encoded, 0x00);
                if (((product.GetElement(0) >> 31) & 1) != 0)
                {
                    result |= 1u << pair;
                }

                if (((product.GetElement(0) >> 63) & 1) != 0)
                {
                    result |= 1u << (pair + 1);
                }
            }

            return result;
        }

        var scalar = 0u;
        var bits = value;
        while (bits != 0)
        {
            scalar ^= matrix.Rows[BitOperations.TrailingZeroCount(bits)];
            bits &= bits - 1;
        }

        return scalar;
    }

    /// <summary>
    /// Returns the zero-run advance operator for the given length, memoizing the most recent power because callers
    /// continue block-shaped data whose lengths repeat. The cached entry is published as one immutable snapshot
    /// through a single field, so concurrent callers never pair one length with another length's matrix.
    /// <para>返回给定长度的零串推进算子并记忆最近一次结果，因为调用方按固定块长续算，长度高度重复。缓存条目以
    /// 不可变快照形式经单个字段原子发布，并发调用方不会把一个长度配上另一个长度的矩阵。</para>
    /// </summary>
    /// <param name="length">Number of zero bytes; must be positive. <para>零字节的个数；必须为正。</para></param>
    /// <returns>The operator whose row <c>i</c> is the register <c>1 &lt;&lt; i</c> after that many zero bytes.
    /// <para>行 <c>i</c> 为寄存器 <c>1 &lt;&lt; i</c> 推进相应零字节后的算子。</para></returns>
    private static ZeroMatrix ObtainZeroMatrix(long length)
    {
        var cached = Volatile.Read(ref _cachedZeroMatrix);
        if (cached is not null && cached.Length == length)
        {
            return cached.Matrix;
        }

        var matrix = BuildZeroMatrix(length);
        Volatile.Write(ref _cachedZeroMatrix, new ZeroMatrixCache(length, matrix));
        return matrix;
    }

    /// <summary>
    /// Raises the single-byte zero advance operator to <paramref name="length"/> by binary exponentiation of its
    /// 32×32 GF(2) matrix, so any run length costs only a logarithmic number of matrix products.
    /// <para>以 32×32 GF(2) 矩阵的二进制快速幂把单字节零推进算子提升到 <paramref name="length"/> 次方，任意长度只需
    /// 对数级的矩阵乘法次数。</para>
    /// </summary>
    /// <param name="length">Number of zero bytes; must be positive. <para>零字节的个数；必须为正。</para></param>
    /// <returns>The composed advance operator. <para>复合后的推进算子。</para></returns>
    private static ZeroMatrix BuildZeroMatrix(long length)
    {
        var result = IdentityZeroMatrix();
        var factor = OneByteZeroMatrix();
        while (length > 0)
        {
            if ((length & 1) != 0)
            {
                result = ComposeZeroMatrices(result, factor);
            }

            length >>= 1;
            if (length > 0)
            {
                factor = ComposeZeroMatrices(factor, factor);
            }
        }

        return result;
    }

    /// <summary>
    /// Builds the linear operator of one zero byte: row <c>i</c> is the table step applied to the register
    /// <c>1 &lt;&lt; i</c>.
    /// <para>构造推进一个零字节的线性算子：行 <c>i</c> 是寄存器 <c>1 &lt;&lt; i</c> 经查表步进后的结果。</para>
    /// </summary>
    /// <returns>The 32-row advance operator. <para>32 行推进算子。</para></returns>
    private static ZeroMatrix OneByteZeroMatrix()
    {
        var rows = new uint[MatrixRows];
        for (var bit = 0; bit < MatrixRows; bit++)
        {
            var state = 1u << bit;
            rows[bit] = Table[state & 0xFF] ^ (state >> 8);
        }

        return new ZeroMatrix(rows, BuildPacked(rows));
    }

    /// <summary>
    /// Composes two advance operators represented as rows of basis images, using the same PCLMULQDQ-or-scalar
    /// matrix-vector product as <see cref="ApplyLinear"/>.
    /// <para>复合两个以基向量为行的推进算子，使用与 <see cref="ApplyLinear"/> 相同的 PCLMULQDQ 或标量矩阵向量乘。</para>
    /// </summary>
    /// <param name="first">Operator applied last. <para>后施加的算子。</para></param>
    /// <param name="second">Operator applied first. <para>先施加的算子。</para></param>
    /// <returns>The operator of applying <paramref name="second"/> then <paramref name="first"/>.
    /// <para>先施加 <paramref name="second"/> 再施加 <paramref name="first"/> 的算子。</para></returns>
    private static ZeroMatrix ComposeZeroMatrices(ZeroMatrix first, ZeroMatrix second)
    {
        var rows = new uint[MatrixRows];
        for (var row = 0; row < MatrixRows; row++)
        {
            rows[row] = ApplyLinear(first, second.Rows[row]);
        }

        return new ZeroMatrix(rows, BuildPacked(rows));
    }

    /// <summary>
    /// Packs each column of the row-form operator as a bit-reversed 32-bit word, so a PCLMULQDQ product with a vector
    /// places that column's parity at bit 31; pairs of columns occupy the low and high halves of one 64-bit operand.
    /// <para>把行视图算子的每一列按位反转打包为一个 32 位字，使其与向量做 PCLMULQDQ 乘积时该列奇偶值落在第 31 位；
    /// 两列分别占据同一个 64 位操作数的低半与高半。</para>
    /// </summary>
    /// <param name="rows">Row-form operator. <para>行视图算子。</para></param>
    /// <returns>The packed column array. <para>打包后的列数组。</para></returns>
    private static uint[] BuildPacked(uint[] rows)
    {
        var packed = new uint[MatrixRows];
        for (var bit = 0; bit < MatrixRows; bit++)
        {
            var column = 0u;
            for (var row = 0; row < MatrixRows; row++)
            {
                if (((rows[row] >> bit) & 1) != 0)
                {
                    column |= 1u << row;
                }
            }

            packed[bit] = ReverseBits(column);
        }

        return packed;
    }

    /// <summary>
    /// The identity advance operator. <para>单位推进算子。</para>
    /// </summary>
    /// <returns>The identity operator. <para>单位算子。</para></returns>
    private static ZeroMatrix IdentityZeroMatrix()
    {
        var rows = new uint[MatrixRows];
        for (var bit = 0; bit < MatrixRows; bit++)
        {
            rows[bit] = 1u << bit;
        }

        return new ZeroMatrix(rows, BuildPacked(rows));
    }

    /// <summary>
    /// Reverses the 32 bits of a word so column bit <c>i</c> lands at position <c>31 - i</c> for the carry-less product.
    /// <para>把 32 位字逐位反转，使列的第 <c>i</c> 位落到位置 <c>31 - i</c>，以适配无进位乘积。</para>
    /// </summary>
    /// <param name="value">Word to reverse. <para>待反转的字。</para></param>
    /// <returns>The bit-reversed word. <para>逐位反转后的字。</para></returns>
    private static uint ReverseBits(uint value)
    {
        value = ((value >> 1) & 0x5555_5555u) | ((value & 0x5555_5555u) << 1);
        value = ((value >> 2) & 0x3333_3333u) | ((value & 0x3333_3333u) << 2);
        value = ((value >> 4) & 0x0F0F_0F0Fu) | ((value & 0x0F0F_0F0Fu) << 4);
        value = ((value >> 8) & 0x00FF_00FFu) | ((value & 0x00FF_00FFu) << 8);
        return (value >> 16) | (value << 16);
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