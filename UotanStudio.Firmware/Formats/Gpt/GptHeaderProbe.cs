using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using UotanStudio.Hash.Crc32Ieee;

namespace UotanStudio.Firmware.Formats.Gpt;

/// <summary>
/// Bounded whole-disk GPT probe used when a disk image is embedded in an archive: using only the image prefix and its
/// declared length, the primary header must pass the <see cref="GptReader"/> rules, the partition entry array must match
/// its stored CRC, every non-empty entry must carry a unique identifier and a valid range inside the usable area, and
/// at least one such partition must exist. A bare <c>EFI PART</c> signature somewhere in the bytes is not enough.
/// <para>归档内嵌整盘镜像所用有界 GPT 探测：只凭镜像前缀与声明长度，主头部必须满足 <see cref="GptReader"/> 规则，
/// 分区条目数组必须与存储的 CRC 一致，每个非空条目必须携带唯一标识符与位于可用区域内的有效范围，且至少存在一个
/// 这样的分区。仅仅在字节里出现 <c>EFI PART</c> 签名不足以通过。</para>
/// </summary>
internal static class GptHeaderProbe
{
    /// <summary>Logical block sizes probed for the primary header at LBA 1.
    /// <para>在 LBA 1 探测主头部时尝试的逻辑块大小。</para></summary>
    private static readonly int[] CandidateBlockSizes = [512, 4096, 16384, 65536];

    /// <summary>Strict UTF-16 decoder for partition names, matching <see cref="GptReader"/>.
    /// <para>用于分区名的严格 UTF-16 解码器，与 <see cref="GptReader"/> 一致。</para></summary>
    private static readonly UnicodeEncoding NameEncoding = new(false, false, true);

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
        if (TryReadLayout(prefix, totalLength, out var layout))
        {
            blockSize = layout.BlockSize;
            return true;
        }

        blockSize = 0;
        return false;
    }

    /// <summary>
    /// Reads the GPT layout from the leading bytes of a disk image: the valid primary header, its partition entry array
    /// and the derived backup entry-array position. The backup header itself is not present in the prefix and is
    /// validated later when the whole disk image is available.
    /// <para>从磁盘镜像起始字节读取 GPT 布局：通过校验的主头部、其分区条目数组以及推导出的备份条目数组位置。
    /// 备份头部不在前缀中，在取得完整磁盘镜像时再校验。</para>
    /// </summary>
    /// <param name="prefix">Leading image bytes. <para>镜像起始字节。</para></param>
    /// <param name="totalLength">Declared total image length in bytes. <para>声明的镜像总字节数。</para></param>
    /// <param name="layout">The validated carving layout when present. <para>通过校验时的切分布局。</para></param>
    /// <returns><see langword="true"/> when a supported block alignment yields a valid layout.
    /// <para>某个受支持的块对齐产生有效布局时为 <see langword="true"/>。</para></returns>
    internal static bool TryReadLayout(ReadOnlySpan<byte> prefix, long totalLength, out GptDiskLayout layout)
    {
        layout = null!;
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

            if (!TryReadPartitions(entries, (int)entryCount, (int)entrySize, firstUsable, lastUsable, candidate,
                    out var partitions))
            {
                continue;
            }

            var arrayBlocks = (ulong)((arrayBytes + candidate - 1) / candidate);
            if (blockCount - 1 <= arrayBlocks)
            {
                continue;
            }

            try
            {
                layout = new GptDiskLayout(candidate, blockCount, firstUsable, lastUsable, entryCount, entrySize,
                    entryLba, blockCount - 1 - arrayBlocks, partitions);
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or OverflowException)
            {
                continue;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Reads a disk-layout prefix from an open ZIP member without materializing the member.
    /// <para>从打开的 ZIP 成员读取磁盘布局前缀，不物化该成员。</para>
    /// </summary>
    /// <param name="entry">ZIP member to probe. <para>待探测的 ZIP 成员。</para></param>
    /// <param name="layout">The validated layout when accepted. <para>通过校验时的布局。</para></param>
    /// <returns><see langword="true"/> when the member prefix describes a GPT disk image.
    /// <para>成员前缀描述 GPT 整盘镜像时为 <see langword="true"/>。</para></returns>
    internal static bool TryReadZipMemberLayout(ZipArchiveEntry entry, out GptDiskLayout layout)
    {
        layout = null!;
        if (entry.Length <= 0 || entry.Length < 1024)
        {
            return false;
        }

        try
        {
            using var stream = entry.Open();
            var buffer = new byte[(int)Math.Min(MaximumProbeLength, entry.Length)];
            var read = 0;
            while (read < buffer.Length)
            {
                var count = stream.Read(buffer, read, buffer.Length - read);
                if (count <= 0)
                {
                    break;
                }

                read += count;
            }

            if (TryReadLayout(buffer.AsSpan(0, read), entry.Length, out var parsed))
            {
                layout = parsed;
                return true;
            }

            return false;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or ObjectDisposedException or ArgumentException)
        {
            return false;
        }
    }

    private static bool TryReadPartitions(ReadOnlySpan<byte> entries, int entryCount, int entrySize,
        ulong firstUsable, ulong lastUsable, int blockSize, out List<GptPartition> partitions)
    {
        partitions = [];
        var identifiers = new HashSet<Guid>();
        for (var index = 0; index < entryCount; index++)
        {
            var entry = entries.Slice(index * entrySize, entrySize);
            var type = new Guid(entry[..16]);
            if (type == Guid.Empty)
            {
                continue;
            }

            var identifier = new Guid(entry[16..32]);
            var first = BinaryPrimitives.ReadUInt64LittleEndian(entry[32..]);
            var last = BinaryPrimitives.ReadUInt64LittleEndian(entry[40..]);
            var attributes = BinaryPrimitives.ReadUInt64LittleEndian(entry[48..]);
            if (identifier == Guid.Empty || !identifiers.Add(identifier)
                || first > last || first < firstUsable || last > lastUsable
                || (attributes & 0x0000FFFFFFFFFFF8UL) != 0
                || (entrySize > 128 && entry[128..].ContainsAnyExcept((byte)0)))
            {
                return false;
            }

            string name;
            try
            {
                name = ReadName(entry.Slice(56, 72));
            }
            catch (DecoderFallbackException)
            {
                return false;
            }

            long byteOffset;
            long byteLength;
            try
            {
                byteOffset = checked((long)(first * (ulong)blockSize));
                byteLength = checked((long)((last - first + 1) * (ulong)blockSize));
            }
            catch (OverflowException)
            {
                return false;
            }

            partitions.Add(new GptPartition(index, type, identifier, first, last, attributes, name,
                byteOffset, byteLength));
        }

        if (partitions.Count == 0)
        {
            return false;
        }

        var ordered = partitions.ToArray();
        Array.Sort(ordered, static (left, right) => left.FirstLba.CompareTo(right.FirstLba));
        for (var index = 1; index < ordered.Length; index++)
        {
            if (ordered[index].FirstLba <= ordered[index - 1].LastLba)
            {
                return false;
            }
        }

        return true;
    }

    private static string ReadName(ReadOnlySpan<byte> nameBytes)
    {
        var length = 0;
        while (length < nameBytes.Length
            && BinaryPrimitives.ReadUInt16LittleEndian(nameBytes[length..]) != 0)
        {
            length += 2;
        }

        return NameEncoding.GetString(nameBytes[..length]);
    }
}