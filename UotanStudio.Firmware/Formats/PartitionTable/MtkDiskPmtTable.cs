using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Firmware.Formats.PartitionTable;

/// <summary>Identifies the on-disk MediaTek PMT layout family.
/// <para>标识磁盘上的联发科 PMT 布局家族。</para></summary>
public enum MtkPmtLayout
{
    /// <summary>The 88-byte-entry v1 layout used by <c>PTv1</c> and <c>MPT1</c> disk headers.
    /// <para><c>PTv1</c> 与 <c>MPT1</c> 磁盘头使用的 88 字节条目布局。</para></summary>
    DiskV1 = 1,

    /// <summary>The 96-byte-entry v3 layout used by <c>PTv3</c> and <c>MPT3</c> disk headers.
    /// <para><c>PTv3</c> 与 <c>MPT3</c> 磁盘头使用的 96 字节条目布局。</para></summary>
    DiskV3 = 2,

    /// <summary>The 0xA5 command response returned by a Legacy download agent.
    /// <para>Legacy 下载代理对 0xA5 命令返回的分区表布局。</para></summary>
    LegacyDa = 3
}

/// <summary>Identifies whether a disk PMT block came from the primary or mirrored copy.
/// <para>标识磁盘 PMT 块来自主副本还是镜像副本。</para></summary>
public enum MtkPmtCopy
{
    /// <summary>The primary <c>PTv1</c> or <c>PTv3</c> copy.
    /// <para>主 <c>PTv1</c> 或 <c>PTv3</c> 副本。</para></summary>
    Primary = 1,

    /// <summary>The mirrored <c>MPT1</c> or <c>MPT3</c> copy.
    /// <para>镜像 <c>MPT1</c> 或 <c>MPT3</c> 副本。</para></summary>
    Backup = 2
}

/// <summary>One validated MediaTek PMT partition entry.
/// <para>一条经过校验的联发科 PMT 分区条目。</para></summary>
/// <param name="Name">The printable UTF-8 name stored in the entry. <para>条目中存储的可打印 UTF-8 名称。</para></param>
/// <param name="Offset">The partition start byte offset inside the selected physical region.
/// <para>分区在所选物理区域内的起始字节偏移。</para></param>
/// <param name="Size">The partition byte length. <para>分区的字节长度。</para></param>
/// <param name="Flags">The raw entry mask/flags word. <para>条目原始的 mask/flags 字。</para></param>
/// <param name="Sequence">The PMT sequence number, when the header carries one.
/// <para>头部携带时的 PMT 序号。</para></param>
public sealed record MtkPmtEntry(string Name, long Offset, long Size, ulong Flags, byte Sequence)
{
    /// <summary>Gets the exclusive end offset of this partition.
    /// <para>获取该分区的独占结束偏移。</para></summary>
    public long EndOffset => checked(Offset + Size);
}

/// <summary>A validated MediaTek PMT snapshot together with the layout and copy it came from.
/// <para>经过校验的联发科 PMT 快照，连同其布局与副本来源。</para></summary>
public sealed class MtkPmtTable
{
    internal MtkPmtTable(MtkPmtLayout layout, MtkPmtCopy copy, byte sequence, IReadOnlyList<MtkPmtEntry> entries)
    {
        Layout = layout;
        Copy = copy;
        Sequence = sequence;
        Entries = entries;
    }

    /// <summary>Gets the layout family of the parsed table.
    /// <para>获取已解析表的布局家族。</para></summary>
    public MtkPmtLayout Layout { get; }

    /// <summary>Gets the copy that supplied the table, or <see cref="MtkPmtCopy.Primary"/> for a DA response.
    /// <para>获取提供该表的副本；DA 响应记为 <see cref="MtkPmtCopy.Primary"/>。</para></summary>
    public MtkPmtCopy Copy { get; }

    /// <summary>Gets the sequence byte declared by the header, or zero when absent.
    /// <para>获取头部声明的序号字节；不存在时为零。</para></summary>
    public byte Sequence { get; }

    /// <summary>Gets the validated entries in declaration order.
    /// <para>获取按声明顺序排列的已校验条目。</para></summary>
    public IReadOnlyList<MtkPmtEntry> Entries { get; }

    /// <summary>Gets the number of populated entries.
    /// <para>获取已填充分区条目数。</para></summary>
    public int Count => Entries.Count;
}

/// <summary>
/// Parses the MediaTek disk PMT blocks stored at the tail of the user region, as well as the Legacy DA 0xA5
/// partition-table response. Every candidate must pass structural validation before it is returned.
/// <para>解析存储在用户区尾部的联发科磁盘 PMT 块，以及 Legacy DA 的 0xA5 分区表应答。每个候选都必须通过结构校验
/// 才会返回。</para>
/// </summary>
/// <remarks>
/// The v1 layout comes from a 4096-byte block with a <c>PTv1</c> or <c>MPT1</c> magic at offset zero and a
/// matching magic at <c>0xFFC</c>, followed by up to 40 entries of 88 bytes starting at offset 8. The v3 layout
/// uses a <c>PTv3</c> or <c>MPT3</c> magic and up to 128 entries of 96 bytes starting at offset 8. Both magics
/// are accepted either as ASCII bytes or as the little-endian DWORD form seen in some vendor layouts. The
/// Legacy DA response has no magic and uses one of three observed entry strides (0x4C, 0x58 or 0x60). Names must
/// be printable NUL-terminated UTF-8, ranges must be non-overlapping and inside the region when its capacity is
/// known, and the table must declare at least one entry. Nothing is repaired or inferred.
/// <para>v1 布局来自 4096 字节块：偏移 0 处为 <c>PTv1</c> 或 <c>MPT1</c> 魔数，<c>0xFFC</c> 处为匹配的魔数，
/// 随后自偏移 8 起最多 40 条 88 字节条目。v3 布局使用 <c>PTv3</c> 或 <c>MPT3</c> 魔数，自偏移 8 起最多 128 条
/// 96 字节条目。两种魔数均接受 ASCII 字节形式与部分厂商布局中出现的小端 DWORD 形式。Legacy DA 应答没有魔数，
/// 使用三种已观察到的条目步长之一（0x4C、0x58 或 0x60）。名称必须是可打印的 NUL 结尾 UTF-8；已知区域容量时区间
/// 不得重叠且不得越界；表必须至少声明一个条目。不修复、不推断。</para>
/// </remarks>
public static class MtkDiskPmtReader
{
    /// <summary>The exact byte length of one disk PMT block.
    /// <para>一个磁盘 PMT 块的精确字节长度。</para></summary>
    public const int BlockBytes = 4096;

    /// <summary>The largest number of entries accepted in disk PMT v3 or a DA response.
    /// <para>磁盘 PMT v3 或 DA 应答中接受的最大条目数。</para></summary>
    public const int MaximumEntryCount = 128;

    /// <summary>The maximum DA 0xA5 response length accepted before parsing.
    /// <para>解析前接受的 DA 0xA5 应答最大长度。</para></summary>
    public const int MaximumDaResponseBytes = 1024 * 1024;

    private const int V1EntryOffset = 8;
    private const int V1EntryStride = 88;
    private const int V1MaximumEntryCount = 40;
    private const int V1VersionOffset = 4;
    private const int V1SequenceOffset = 0xFF8;
    private const int V1TrailerMagicOffset = 0xFFC;
    private const uint MagicV1PrimaryLittleEndian = 0x50547631;
    private const uint MagicV1BackupLittleEndian = 0x4D505431;
    private const uint MagicV3PrimaryLittleEndian = 0x33765450;
    private const uint MagicV3BackupLittleEndian = 0x33744D50;
    private const int V3EntryOffset = 8;
    private const int V3EntryStride = 96;
    private const int DaCompactStride = 0x4C;
    private const int DaMidStride = 0x58;
    private const int DaWideStride = 0x60;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Parses one 4096-byte disk PMT block without a region capacity bound.
    /// <para>在不受区域容量约束的情况下解析一个 4096 字节磁盘 PMT 块。</para></summary>
    /// <remarks>Use the capacity-bound overload whenever the physical region size is known, so a corrupt entry
    /// cannot declare a range extending past the storage.
    /// <para>已知物理区域大小时应使用带容量约束的重载，避免损坏条目声明超出存储的区间。</para></remarks>
    /// <param name="block">The 4096-byte block read from the user region. <para>从用户区读取的 4096 字节块。</para></param>
    /// <param name="table">The validated table, or <see langword="null"/> on rejection.
    /// <para>通过校验的表；拒绝时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a valid disk PMT was parsed. <para>解析出有效磁盘 PMT 时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(ReadOnlySpan<byte> block, out MtkPmtTable? table) =>
        TryParse(block, long.MaxValue, out table);

    /// <summary>Parses one 4096-byte disk PMT block and validates every entry against <paramref name="regionCapacityBytes"/>.
    /// <para>解析一个 4096 字节磁盘 PMT 块，并按 <paramref name="regionCapacityBytes"/> 校验每条分区区间。</para></summary>
    /// <param name="block">The 4096-byte block read from the user region. <para>从用户区读取的 4096 字节块。</para></param>
    /// <param name="regionCapacityBytes">The positive capacity of the physical region containing the block.
    /// <para>包含该块的物理区域的正数容量。</para></param>
    /// <param name="table">The validated table, or <see langword="null"/> on rejection.
    /// <para>通过校验的表；拒绝时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a valid disk PMT was parsed. <para>解析出有效磁盘 PMT 时为 <see langword="true"/>。</para></returns>
    public static bool TryParse(ReadOnlySpan<byte> block, long regionCapacityBytes, out MtkPmtTable? table)
    {
        table = null;
        if (regionCapacityBytes <= 0 || block.Length != BlockBytes)
        {
            return false;
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(block);
        if (magic is MagicV1PrimaryLittleEndian or MagicV1BackupLittleEndian)
        {
            return TryParseV1(block, regionCapacityBytes, magic, out table);
        }

        if (magic is MagicV3PrimaryLittleEndian or MagicV3BackupLittleEndian)
        {
            return TryParseV3(block, regionCapacityBytes, magic, out table);
        }

        var ascii = block[..4];
        if (ascii.SequenceEqual("PTv3"u8) || ascii.SequenceEqual("MPT3"u8))
        {
            return TryParseV3(block, regionCapacityBytes, magic, out table);
        }

        if (ascii.SequenceEqual("PTv1"u8) || ascii.SequenceEqual("MPT1"u8))
        {
            return TryParseV1(block, regionCapacityBytes, magic, out table);
        }

        return false;
    }

    /// <summary>Parses the byte payload returned by a Legacy DA 0xA5 partition-table request.
    /// <para>解析 Legacy DA 对 0xA5 分区表请求返回的字节负载。</para></summary>
    /// <param name="data">The exact DA response payload. <para>DA 应答的完整负载。</para></param>
    /// <param name="regionCapacityBytes">The positive capacity of the region the offsets refer to.
    /// <para>偏移所指向区域的正数容量。</para></param>
    /// <param name="table">The validated table, or <see langword="null"/> on rejection.
    /// <para>通过校验的表；拒绝时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a valid Legacy DA PMT was parsed. <para>解析出有效 Legacy DA PMT 时为 <see langword="true"/>。</para></returns>
    public static bool TryParseDaResponse(ReadOnlySpan<byte> data, long regionCapacityBytes, out MtkPmtTable? table)
    {
        table = null;
        if (regionCapacityBytes <= 0 || data.Length < DaCompactStride || data.Length > MaximumDaResponseBytes)
        {
            return false;
        }

        var (stride, offsetPosition, flagsPosition, offsetWidth, sizeWidth, flagsWidth) = ResolveDaLayout(data);
        var entries = new List<MtkPmtEntry>();
        for (var position = 0; position + stride <= data.Length; position += stride)
        {
            var entry = data.Slice(position, stride);
            if (!TryReadName(entry[..0x40], out var name))
            {
                continue;
            }

            var size = sizeWidth == 8
                ? BinaryPrimitives.ReadUInt64LittleEndian(entry[0x40..])
                : BinaryPrimitives.ReadUInt32LittleEndian(entry[0x40..]);
            var offset = offsetWidth == 8
                ? BinaryPrimitives.ReadUInt64LittleEndian(entry[offsetPosition..])
                : BinaryPrimitives.ReadUInt32LittleEndian(entry[offsetPosition..]);
            var flags = flagsWidth == 8
                ? BinaryPrimitives.ReadUInt64LittleEndian(entry[flagsPosition..])
                : BinaryPrimitives.ReadUInt32LittleEndian(entry[flagsPosition..]);
            if (!TryBuildEntry(name, offset, size, flags, 0, regionCapacityBytes, entries))
            {
                return false;
            }

            if (entries.Count > MaximumEntryCount)
            {
                return false;
            }
        }

        return Finish(entries, MtkPmtLayout.LegacyDa, MtkPmtCopy.Primary, 0, out table);
    }

    private static bool TryParseV1(ReadOnlySpan<byte> block, long regionCapacityBytes, uint magic,
        out MtkPmtTable? table)
    {
        table = null;
        if (!block.Slice(V1VersionOffset, 4).SequenceEqual("1.0\0"u8)
            || BinaryPrimitives.ReadUInt32LittleEndian(block[V1TrailerMagicOffset..]) != magic)
        {
            return false;
        }

        var copy = magic == MagicV1BackupLittleEndian ? MtkPmtCopy.Backup : MtkPmtCopy.Primary;
        if (magic is not (MagicV1PrimaryLittleEndian or MagicV1BackupLittleEndian))
        {
            copy = block[..4].SequenceEqual("MPT1"u8) ? MtkPmtCopy.Backup : MtkPmtCopy.Primary;
        }

        var sequence = block[V1SequenceOffset];
        var entries = new List<MtkPmtEntry>();
        for (var index = 0; index < V1MaximumEntryCount; index++)
        {
            var entry = block.Slice(V1EntryOffset + (index * V1EntryStride), V1EntryStride);
            if (entry.IndexOfAnyExcept((byte)0) < 0)
            {
                continue;
            }

            if (!TryReadName(entry[..0x40], out var name))
            {
                return false;
            }

            var size = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x40..]);
            var offset = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x48..]);
            var flags = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x50..]);
            if (!TryBuildEntry(name, offset, size, flags, sequence, regionCapacityBytes, entries))
            {
                return false;
            }
        }

        return Finish(entries, MtkPmtLayout.DiskV1, copy, sequence, out table);
    }

    private static bool TryParseV3(ReadOnlySpan<byte> block, long regionCapacityBytes, uint magic,
        out MtkPmtTable? table)
    {
        table = null;
        var copy = block[..4].SequenceEqual("MPT3"u8) || magic == MagicV3BackupLittleEndian
            ? MtkPmtCopy.Backup
            : MtkPmtCopy.Primary;
        var entries = new List<MtkPmtEntry>();
        var maximum = Math.Min(MaximumEntryCount, (BlockBytes - V3EntryOffset) / V3EntryStride);
        for (var index = 0; index < maximum; index++)
        {
            var entry = block.Slice(V3EntryOffset + (index * V3EntryStride), V3EntryStride);
            if (entry[..0x40].IndexOfAnyExcept((byte)0) < 0)
            {
                break;
            }

            if (!TryReadName(entry[..0x40], out var name))
            {
                return false;
            }

            var size = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x40..]);
            var offset = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x50..]);
            var flags = BinaryPrimitives.ReadUInt64LittleEndian(entry[0x58..]);
            if (!TryBuildEntry(name, offset, size, flags, 0, regionCapacityBytes, entries))
            {
                return false;
            }
        }

        return Finish(entries, MtkPmtLayout.DiskV3, copy, 0, out table);
    }

    private static (int Stride, int OffsetPosition, int FlagsPosition, int OffsetWidth, int SizeWidth, int FlagsWidth)
        ResolveDaLayout(ReadOnlySpan<byte> data)
    {
        if (data.Length >= DaWideStride && data[0x48] == 0xFF)
        {
            return (DaWideStride, 0x50, 0x48, 8, 8, 8);
        }

        if (data.Length >= DaMidStride)
        {
            var flags = BinaryPrimitives.ReadUInt64LittleEndian(data[0x48..]);
            if (flags is > 0 and < 10)
            {
                return (DaMidStride, 0x48, 0x50, 8, 8, 8);
            }
        }

        return (DaCompactStride, 0x44, 0x48, 4, 4, 4);
    }

    private static bool TryReadName(ReadOnlySpan<byte> rawName, out string name)
    {
        name = string.Empty;
        var end = rawName.IndexOf((byte)0);
        if (end <= 0 || rawName[end..].IndexOfAnyExcept((byte)0) >= 0)
        {
            return false;
        }

        try
        {
            name = StrictUtf8.GetString(rawName[..end]);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        return name.Length is > 0 and <= 64
            && !string.IsNullOrWhiteSpace(name)
            && !name.Any(char.IsControl);
    }

    private static bool TryBuildEntry(string name, ulong offset, ulong size, ulong flags, byte sequence,
        long regionCapacityBytes, List<MtkPmtEntry> entries)
    {
        if (size == 0 || offset > long.MaxValue || size > long.MaxValue)
        {
            return false;
        }

        var start = (long)offset;
        var length = (long)size;
        if (length > regionCapacityBytes - start)
        {
            return false;
        }

        var end = checked(start + length);
        foreach (var existing in entries)
        {
            if (string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)
                || start < existing.EndOffset && existing.Offset < end)
            {
                return false;
            }
        }

        entries.Add(new MtkPmtEntry(name, start, length, flags, sequence));
        return true;
    }

    private static bool Finish(List<MtkPmtEntry> entries, MtkPmtLayout layout, MtkPmtCopy copy, byte sequence,
        out MtkPmtTable? table)
    {
        if (entries.Count is > 0 and <= MaximumEntryCount)
        {
            table = new MtkPmtTable(layout, copy, sequence, entries.AsReadOnly());
            return true;
        }

        table = null;
        return false;
    }
}