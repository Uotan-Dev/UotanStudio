// The BZip2 implementation is distributed under the MIT license.
// BZip2 实现按 MIT 许可分发。

namespace UotanStudio.Compress.Processor.Bzip2.Internal
{
    internal interface IChecksum
    {
        /// <summary>Resets the checksum as if no update was ever applied.
        /// <para>重置校验和，如同从未应用过更新。</para></summary>
        void Reset();

        /// <summary>Gets the checksum computed so far.
        /// <para>获取目前已计算的校验和。</para></summary>
        long Value { get; }

        /// <summary>Adds one byte to the checksum.
        /// <para>向校验和加入一个字节。</para></summary>
        /// <param name="bval">Value to add; only the low eight bits are used.
        /// <para>要加入的值；只使用低八位。</para></param>
        void Update(int bval);

        /// <summary>Adds a whole array to the checksum.
        /// <para>向校验和加入整个数组。</para></summary>
        /// <param name="buffer">Buffer holding the bytes to add. <para>保存待加入字节的缓冲区。</para></param>
        void Update(byte[] buffer);

        /// <summary>Adds one segment of an array to the checksum.
        /// <para>向校验和加入数组的一个区间。</para></summary>
        /// <param name="segment">Segment holding the bytes to add; its array must not be null.
        /// <para>保存待加入字节的区间；其数组不得为 null。</para></param>
        void Update(ArraySegment<byte> segment);
    }
}