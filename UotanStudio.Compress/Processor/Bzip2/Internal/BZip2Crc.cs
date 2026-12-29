using System.Runtime.CompilerServices;

namespace UotanStudio.Compress.Processor.Bzip2.Internal
{
    internal sealed class BZip2Crc : IChecksum
    {
        #region Instance Fields

        private const uint crcInit = 0xFFFFFFFF;


        private static readonly uint[] crcTable = CrcUtilities.GenerateSlicingLookupTable(0x04C11DB7, isReversed: false);

        private uint checkValue;

        #endregion Instance Fields

        /// <summary>Initializes the block checksum. <para>初始化块校验和。</para></summary>
        public BZip2Crc()
        {
            Reset();
        }

        /// <summary>Resets the checksum register. <para>重置校验寄存器。</para></summary>
        public void Reset()
        {
            checkValue = crcInit;
        }

        /// <summary>Gets the complemented register value. <para>获取按位取反后的寄存器值。</para></summary>
        public long Value
        {
            get
            {




                return (long)(~checkValue);
            }
        }

        /// <summary>Updates the checksum with one byte. <para>用一个字节更新校验和。</para></summary>
        /// <param name="bval">Only the low eight bits are used. <para>只使用低八位。</para></param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Update(int bval)
        {
            checkValue = unchecked(crcTable[(byte)(((checkValue >> 24) & 0xFF) ^ bval)] ^ (checkValue << 8));
        }

        /// <summary>Updates the checksum with the entire buffer. <para>用整个缓冲区更新校验和。</para></summary>
        /// <param name="buffer">Input bytes. <para>输入字节。</para></param>
        /// <exception cref="ArgumentNullException">The buffer is null. <para>缓冲区为空引用。</para></exception>
        public void Update(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            Update(buffer, 0, buffer.Length);
        }

        /// <summary>Updates the checksum with an array segment. <para>用数组片段更新校验和。</para></summary>
        /// <param name="segment">Input range. <para>输入范围。</para></param>
        /// <exception cref="ArgumentNullException">The segment has no backing array. <para>片段没有底层数组。</para></exception>
        public void Update(ArraySegment<byte> segment)
        {
            if (segment.Array is null)
            {
                throw new ArgumentNullException(nameof(segment));
            }

            Update(segment.Array, segment.Offset, segment.Count);
        }

        /// <summary>Updates the checksum for a byte range, including any partial final slice. <para>更新指定字节区间的校验和，包括不足整片的尾部。</para></summary>
        /// <param name="data">Input bytes. <para>输入字节。</para></param>
        /// <param name="offset">Start index. <para>起始下标。</para></param>
        /// <param name="count">Number of bytes. <para>字节数。</para></param>
        private void Update(byte[] data, int offset, int count)
        {
            int remainder = count % CrcUtilities.SlicingDegree;
            int end = offset + count - remainder;

            while (offset != end)
            {
                checkValue = CrcUtilities.UpdateDataForNormalPoly(data, offset, crcTable, checkValue);
                offset += CrcUtilities.SlicingDegree;
            }

            if (remainder != 0)
            {
                SlowUpdateLoop(data, offset, end + remainder);
            }
        }

        /// <summary>Processes remaining bytes individually. <para>逐字节处理尾部。</para></summary>
        /// <param name="data">Input bytes. <para>输入字节。</para></param>
        /// <param name="offset">Start index. <para>起始下标。</para></param>
        /// <param name="end">Exclusive end index. <para>结束下标，不含该位置。</para></param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void SlowUpdateLoop(byte[] data, int offset, int end)
        {
            while (offset != end)
            {
                Update(data[offset++]);
            }
        }
    }
}