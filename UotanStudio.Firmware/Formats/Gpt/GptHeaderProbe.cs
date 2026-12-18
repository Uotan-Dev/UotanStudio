using System.Buffers.Binary;
using UotanStudio.Hash.Crc32Ieee;

namespace UotanStudio.Firmware.Formats.Gpt;

/// <summary>
/// Bounded whole-disk GPT probe used when a disk image is embedded in an archive: using only the image prefix and its
/// declared length, the primary header must pass the <see cref="GptReader"/> rules, the partition entry array must match
/// its stored CRC, and every non-empty entry must declare a valid range inside the usable area with at least one such
/// partition present. A bare <c>EFI PART</c> signature somewhere in the bytes is not enough.
/// <para>归档内嵌整盘镜像所用有界 GPT 探测：只凭镜像前缀与声明长度，主头部必须满足 <see cref="GptReader"/> 规则，
/// 分区条目数组必须与存储的 CRC 一致，每个非空条目必须声明可用区域内的一段有效范围，且至少存在一个这样的分区。
/// 仅仅在字节里出现 <c>EFI PART</c> 签名不足以通过。</para>
/// </summary>
internal static class GptHeaderProbe
{
    /// <summary>Logical block sizes probed for the primary header at LBA 1.
    /// <para>在 LBA 1 探测主头部时尝试的逻辑块大小。</para></summary>
    private static readonly int[] CandidateBlockSizes = [512, 4096, 16384, 65536];

    /// <summary>Largest prefix one probe reads: the biggest candidate block's header plus its entry array.
    /// <para>单次探测读取的最大前缀：最大候选块的头部及其条目数组。</para></summary>
    internal const int MaximumProbeLength = 3 * 65536;

    /// <summary>
    /// Reports whether the prefix describes a real GPT whole-disk image of the given total length.
    /// <para>判断前缀是否描述一个总长度如给定值真实 GPT 整盘镜像。</para>
    /// </summary>
    /// <param name="prefix">Leading image bytes, at least the header block and entry array. <para>镜像起始字节，至少包含头部块与条目数组。</para></param>
    /// <param name="totalLength">Declared total image length in bytes. <para>声明的镜像总字节数。</para></param>
    /// <param name="blockSize">The matched logical block size when valid. <para>通过时命中的逻辑块大小。</para></param>
    /// <returns><see langword="true"/> only when header, entry array and partitions all validate.
    /// <para>仅当头部、条目数组与分区全部通过校验时为 <see langword="true"/>。</para></returns>
    internal static bool TryIdentify(ReadOnlySpan<byte> prefix, long totalLength, out int blockSize)
    {
        blockSize = 0;
        if (totalLength <= 0 || prefix.Length < 1024)
        {
            return false;
        }

        foreach (var candidate in CandidateBlockSizes)
        {
            if (prefix.Length < candidate * 2)
            {
                continue;
            }

            var blockCount = (ulong)(totalLength / candidate);
            if (blockCount < 3)
            {
                continue;
            }

            var header = prefix.Slice(candidate, candidate);
            if (!header[..8].SequenceEqual("EFI PART"u8))
            {
                continue;
            }

            if (!GptReader.TryValidatePrimaryHeader(header.ToArray(), candidate, blockCount))
            {
                continue;
            }

            var firstUsable = BinaryPrimitives.ReadUInt64LittleEndian(header[40..]);
            var lastUsable = BinaryPrimitives.ReadUInt64LittleEndian(header[48..]);
            var entryLba = BinaryPrimitives.ReadUInt64LittleEndian(header[72..]);
            var entryCount = BinaryPrimitives.ReadUInt32LittleEndian(header[80..]);
            var entrySize = BinaryPrimitives.ReadUInt32LittleEndian(header[84..]);
            var arrayCrc = BinaryPrimitives.ReadUInt32LittleEndian(header[88..]);
            var arrayBytes = (long)entryCount * entrySize;
            if (arrayBytes <= 0 || arrayBytes > 16 * 1024 * 1024 || entryLba > (ulong)long.MaxValue / (uint)candidate)
            {
                continue;
            }

            var arrayOffset = (long)entryLba * candidate;
            if (arrayOffset > prefix.Length || arrayBytes > prefix.Length - arrayOffset)
            {
                continue;
            }

            var entries = prefix.Slice((int)arrayOffset, (int)arrayBytes);
            if (Crc32Ieee.Compute(entries) != arrayCrc)
            {
                continue;
            }

            if (!ValidatePartitions(entries, (int)entryCount, (int)entrySize, firstUsable, lastUsable))
            {
                continue;
            }

            blockSize = candidate;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Requires every non-empty partition entry to carry a non-zero unique identifier and a range inside the usable
    /// area, and at least one such partition to exist.
    /// <para>要求每个非空分区条目携带非零唯一标识符与位于可用区域内的范围，且至少存在一个这样的分区。</para>
    /// </summary>
    private static bool ValidatePartitions(ReadOnlySpan<byte> entries, int entryCount, int entrySize,
        ulong firstUsable, ulong lastUsable)
    {
        var present = 0;
        var identifiers = new HashSet<Guid>();
        for (var index = 0; index < entryCount; index++)
        {
            var entry = entries.Slice(index * entrySize, entrySize);
            if (new Guid(entry[..16]) == Guid.Empty)
            {
                continue;
            }

            var identifier = new Guid(entry[16..32]);
            var first = BinaryPrimitives.ReadUInt64LittleEndian(entry[32..]);
            var last = BinaryPrimitives.ReadUInt64LittleEndian(entry[40..]);
            if (identifier == Guid.Empty || !identifiers.Add(identifier)
                || first > last || first < firstUsable || last > lastUsable
                || (entrySize > 128 && entry[128..].ContainsAnyExcept((byte)0)))
            {
                return false;
            }

            present++;
        }

        return present > 0;
    }
}