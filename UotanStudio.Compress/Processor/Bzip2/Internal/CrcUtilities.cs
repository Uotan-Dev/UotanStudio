using System.Runtime.CompilerServices;

namespace UotanStudio.Compress.Processor.Bzip2.Internal
{
    internal static class CrcUtilities
    {
        internal const int SlicingDegree = 16;

        /// <summary>Generates consecutive CRC lookup tables in one linear array. <para>在线性数组中生成连续的 CRC 查找表。</para></summary>
        /// <param name="polynomial">CRC polynomial. <para>CRC 多项式。</para></param>
        /// <param name="isReversed">True for reversed bit order. <para>反向位序时为 true。</para></param>
        /// <returns>256 entries per slice. <para>每片包含 256 项。</para></returns>
        internal static uint[] GenerateSlicingLookupTable(uint polynomial, bool isReversed)
        {
            var table = new uint[256 * SlicingDegree];
            uint one = isReversed ? 1 : (1U << 31);

            for (int i = 0; i < 256; i++)
            {
                uint res = (uint)(isReversed ? i : i << 24);
                for (int j = 0; j < SlicingDegree; j++)
                {
                    for (int k = 0; k < 8; k++)
                    {
                        if (isReversed)
                        {
                            res = (res & one) == 1 ? polynomial ^ (res >> 1) : res >> 1;
                        }
                        else
                        {
                            res = (res & one) != 0 ? polynomial ^ (res << 1) : res << 1;
                        }
                    }

                    table[(256 * j) + i] = res;
                }
            }

            return table;
        }

        /// <summary>Updates the CRC with a normal polynomial. <para>按正向多项式更新 CRC。</para></summary>
        /// <param name="input">Input bytes. <para>输入字节。</para></param>
        /// <param name="offset">Start of a 16-byte slice. <para>16 字节切片起点。</para></param>
        /// <param name="crcTable">Slicing lookup tables. <para>切片查找表。</para></param>
        /// <param name="checkValue">Current register. <para>当前寄存器值。</para></param>
        /// <returns>Updated register. <para>更新后的寄存器值。</para></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint UpdateDataForNormalPoly(byte[] input, int offset, uint[] crcTable, uint checkValue)
        {
            byte x1 = (byte)((byte)(checkValue >> 24) ^ input[offset]);
            byte x2 = (byte)((byte)(checkValue >> 16) ^ input[offset + 1]);
            byte x3 = (byte)((byte)(checkValue >> 8) ^ input[offset + 2]);
            byte x4 = (byte)((byte)checkValue ^ input[offset + 3]);

            return UpdateDataCommon(input, offset, crcTable, x1, x2, x3, x4);
        }

        /// <summary>Updates the CRC with a reversed polynomial. <para>按反向多项式更新 CRC。</para></summary>
        /// <param name="input">Input bytes. <para>输入字节。</para></param>
        /// <param name="offset">Start of a 16-byte slice. <para>16 字节切片起点。</para></param>
        /// <param name="crcTable">Slicing lookup tables. <para>切片查找表。</para></param>
        /// <param name="checkValue">Current register. <para>当前寄存器值。</para></param>
        /// <returns>Updated register. <para>更新后的寄存器值。</para></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint UpdateDataForReversedPoly(byte[] input, int offset, uint[] crcTable, uint checkValue)
        {
            byte x1 = (byte)((byte)checkValue ^ input[offset]);
            byte x2 = (byte)((byte)(checkValue >>= 8) ^ input[offset + 1]);
            byte x3 = (byte)((byte)(checkValue >>= 8) ^ input[offset + 2]);
            byte x4 = (byte)((byte)(checkValue >>= 8) ^ input[offset + 3]);

            return UpdateDataCommon(input, offset, crcTable, x1, x2, x3, x4);
        }

        /// <summary>Combines a slice with its first four bytes already mixed into the register. <para>合并前四字节已与寄存器混合的切片。</para></summary>
        /// <param name="input">Input bytes. <para>输入字节。</para></param>
        /// <param name="offset">Start of a 16-byte slice. <para>16 字节切片起点。</para></param>
        /// <param name="crcTable">Slicing lookup tables. <para>切片查找表。</para></param>
        /// <param name="x1">Mixed byte 1. <para>第 1 个混合字节。</para></param>
        /// <param name="x2">Mixed byte 2. <para>第 2 个混合字节。</para></param>
        /// <param name="x3">Mixed byte 3. <para>第 3 个混合字节。</para></param>
        /// <param name="x4">Mixed byte 4. <para>第 4 个混合字节。</para></param>
        /// <returns>Updated register. <para>更新后的寄存器值。</para></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint UpdateDataCommon(byte[] input, int offset, uint[] crcTable, byte x1, byte x2, byte x3, byte x4)
        {
            uint result;
            uint a1 = crcTable[x1 + 3840] ^ crcTable[x2 + 3584];
            uint a2 = crcTable[x3 + 3328] ^ crcTable[x4 + 3072];

            result = crcTable[input[offset + 4] + 2816];
            result ^= crcTable[input[offset + 5] + 2560];
            a1 ^= crcTable[input[offset + 9] + 1536];
            result ^= crcTable[input[offset + 6] + 2304];
            result ^= crcTable[input[offset + 7] + 2048];
            result ^= crcTable[input[offset + 8] + 1792];
            a2 ^= crcTable[input[offset + 13] + 512];
            result ^= crcTable[input[offset + 10] + 1280];
            result ^= crcTable[input[offset + 11] + 1024];
            result ^= crcTable[input[offset + 12] + 768];
            result ^= a1;
            result ^= crcTable[input[offset + 14] + 256];
            result ^= crcTable[input[offset + 15]];
            result ^= a2;

            return result;
        }
    }
}