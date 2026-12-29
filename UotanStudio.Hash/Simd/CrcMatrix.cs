using System.Numerics;

namespace UotanStudio.Hash.Simd;

internal sealed class CrcMatrix32
{
    private const int Width = 32;
    private readonly uint[][] _powers = new uint[64][];

    /// <summary>Builds the transition matrices from a one-zero-byte step.
    /// <para>由单零字节步进构造转移矩阵。</para></summary>
    /// <param name="zeroByteStep">Linear step that advances a register by one zero byte.
    /// <para>把一个寄存器推进一个零字节的线性步进。</para></param>
    internal CrcMatrix32(Func<uint, uint> zeroByteStep)
    {
        var rows = new uint[Width];
        for (var bit = 0; bit < Width; bit++)
        {
            rows[bit] = zeroByteStep(1u << bit);
        }

        _powers[0] = rows;
        for (var level = 1; level < _powers.Length; level++)
        {
            _powers[level] = Square(_powers[level - 1]);
        }
    }

    /// <summary>Advances a register by <paramref name="bytes"/> zero bytes.
    /// <para>把寄存器推进 <paramref name="bytes"/> 个零字节。</para></summary>
    /// <param name="state">Register value before the run.<para>零串之前的寄存器值。</para></param>
    /// <param name="bytes">Nonnegative run length.<para>非负的零串长度。</para></param>
    /// <returns>The register after the run.<para>零串之后的寄存器值。</para></returns>
    internal uint Advance(uint state, long bytes)
    {
        var remaining = (ulong)bytes;
        var level = 0;
        while (remaining != 0)
        {
            if ((remaining & 1) != 0)
            {
                state = Times(_powers[level], state);
            }

            remaining >>= 1;
            level++;
        }

        return state;
    }

    private static uint[] Square(uint[] matrix)
    {
        var square = new uint[Width];
        for (var row = 0; row < Width; row++)
        {
            square[row] = Times(matrix, matrix[row]);
        }

        return square;
    }

    private static uint Times(uint[] matrix, uint vector)
    {
        var sum = 0u;
        while (vector != 0)
        {
            var bit = BitOperations.TrailingZeroCount(vector);
            sum ^= matrix[bit];
            vector &= vector - 1;
        }

        return sum;
    }
}

internal sealed class CrcMatrix16
{
    private const int Width = 16;
    private readonly ushort[][] _powers = new ushort[64][];

    /// <summary>Builds the transition matrices from a one-zero-byte step.
    /// <para>由单零字节步进构造转移矩阵。</para></summary>
    /// <param name="zeroByteStep">Linear step that advances a register by one zero byte.
    /// <para>把一个寄存器推进一个零字节的线性步进。</para></param>
    internal CrcMatrix16(Func<ushort, ushort> zeroByteStep)
    {
        var rows = new ushort[Width];
        for (var bit = 0; bit < Width; bit++)
        {
            rows[bit] = zeroByteStep((ushort)(1 << bit));
        }

        _powers[0] = rows;
        for (var level = 1; level < _powers.Length; level++)
        {
            _powers[level] = Square(_powers[level - 1]);
        }
    }

    /// <summary>Advances a register by <paramref name="bytes"/> zero bytes.
    /// <para>把寄存器推进 <paramref name="bytes"/> 个零字节。</para></summary>
    /// <param name="state">Register value before the run.<para>零串之前的寄存器值。</para></param>
    /// <param name="bytes">Nonnegative run length.<para>非负的零串长度。</para></param>
    /// <returns>The register after the run.<para>零串之后的寄存器值。</para></returns>
    internal ushort Advance(ushort state, long bytes)
    {
        var remaining = (ulong)bytes;
        var level = 0;
        while (remaining != 0)
        {
            if ((remaining & 1) != 0)
            {
                state = Times(_powers[level], state);
            }

            remaining >>= 1;
            level++;
        }

        return state;
    }

    private static ushort[] Square(ushort[] matrix)
    {
        var square = new ushort[Width];
        for (var row = 0; row < Width; row++)
        {
            square[row] = Times(matrix, matrix[row]);
        }

        return square;
    }

    private static ushort Times(ushort[] matrix, ushort vector)
    {
        var sum = 0;
        var bits = (uint)vector;
        while (bits != 0)
        {
            var bit = BitOperations.TrailingZeroCount(bits);
            sum ^= matrix[bit];
            bits &= bits - 1;
        }

        return (ushort)sum;
    }
}