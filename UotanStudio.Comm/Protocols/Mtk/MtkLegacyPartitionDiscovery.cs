using UotanStudio.Firmware.Formats.PartitionTable;

namespace UotanStudio.Comm.Protocols.Mtk;

/// <summary>Identifies which partition-table source resolved a Legacy physical region.
/// <para>标识解析某个 Legacy 物理区域的分区表来源。</para></summary>
public enum MtkPartitionDiscoveryKind
{
    /// <summary>A UEFI GPT, including the protective MBR at its base.
    /// <para>UEFI GPT，包括其基址处的保护性 MBR。</para></summary>
    Gpt = 1,

    /// <summary>A classic MBR and its extended boot record chain.
    /// <para>经典 MBR 及其扩展引导记录链。</para></summary>
    Mbr = 2,

    /// <summary>A <c>PTv1</c>/<c>MPT1</c> or <c>PTv3</c>/<c>MPT3</c> block at the tail of the user region.
    /// <para>位于用户区尾部的 <c>PTv1</c>/<c>MPT1</c> 或 <c>PTv3</c>/<c>MPT3</c> 块。</para></summary>
    DiskPmt = 3,

    /// <summary>A partition table returned by the Legacy DA 0xA5 command.
    /// <para>Legacy DA 通过 0xA5 命令返回的分区表。</para></summary>
    DaPmt = 4,

    /// <summary>A GPT recovered solely from its strictly validated backup copy when the primary header failed.
    /// <para>当主 GPT 头部失效时，仅由通过严格校验的备份副本恢复出的 GPT。</para></summary>
    GptBackup = 5
}

/// <summary>
/// The result of discovering a Legacy region's partition table through the full read-only chain: GPT or MBR
/// at the region head or a bounded forward window, then an on-disk PMT at the tail, then the Legacy DA 0xA5
/// PMT response.
/// <para>通过完整的只读链路发现某个 Legacy 区域分区表的结果：区域头部或有界前向窗口中的 GPT/MBR，随后尾部磁盘 PMT，
/// 最后 Legacy DA 0xA5 PMT 应答。</para>
/// </summary>
public sealed class MtkLegacyPartitionDiscovery
{
    internal MtkLegacyPartitionDiscovery(MtkPartitionDiscoveryKind kind, byte partitionId, long tableOffset,
        MtkLegacyPartitionTableSnapshot? table, MtkPmtTable? pmt)
    {
        Kind = kind;
        PartitionId = partitionId;
        TableOffset = tableOffset;
        Table = table;
        Pmt = pmt;
    }

    /// <summary>Gets the source that resolved the table.
    /// <para>获取解析出分区表的来源。</para></summary>
    public MtkPartitionDiscoveryKind Kind { get; }

    /// <summary>Gets the discovered Legacy physical region.
    /// <para>获取已发现的 Legacy 物理区域。</para></summary>
    public byte PartitionId { get; }

    /// <summary>Gets the region-relative byte offset where the table was found, or <c>-1</c> for a DA response.
    /// <para>获取找到分区表的区域内相对字节偏移；DA 应答为 <c>-1</c>。</para></summary>
    public long TableOffset { get; }

    /// <summary>Gets the GPT or MBR observation when <see cref="Kind"/> is <see cref="MtkPartitionDiscoveryKind.Gpt"/>
    /// or <see cref="MtkPartitionDiscoveryKind.Mbr"/>.
    /// <para>当 <see cref="Kind"/> 为 <see cref="MtkPartitionDiscoveryKind.Gpt"/> 或
    /// <see cref="MtkPartitionDiscoveryKind.Mbr"/> 时获取 GPT/MBR 观测。</para></summary>
    public MtkLegacyPartitionTableSnapshot? Table { get; }

    /// <summary>Gets the PMT observation when <see cref="Kind"/> is <see cref="MtkPartitionDiscoveryKind.DiskPmt"/>
    /// or <see cref="MtkPartitionDiscoveryKind.DaPmt"/>.
    /// <para>当 <see cref="Kind"/> 为 <see cref="MtkPartitionDiscoveryKind.DiskPmt"/> 或
    /// <see cref="MtkPartitionDiscoveryKind.DaPmt"/> 时获取 PMT 观测。</para></summary>
    public MtkPmtTable? Pmt { get; }

    /// <summary>Gets the number of populated partitions the resolved table declares.
    /// <para>获取已解析表声明的已填充分区数。</para></summary>
    public int PartitionCount => EnumerateExtents().Count;

    /// <summary>Resolves every addressable partition extent in ascending offset order, with region-relative byte
    /// coordinates, regardless of which table source supplied it.
    /// <para>按偏移升序解析每个可寻址分区区间，坐标相对于区域字节偏移，不依赖分区表的具体来源。</para></summary>
    /// <returns>The extents ordered by ascending offset, empty when no table was resolved.
    /// <para>按偏移升序排列的区间；未解析出表时为空。</para></returns>
    public IReadOnlyList<MtkLegacyPartitionExtent> EnumerateExtents()
    {
        if (Table is not null)
        {
            return Table.EnumerateExtents();
        }

        if (Pmt is null)
        {
            return [];
        }

        return [.. Pmt.Entries
            .Select(static entry => new MtkLegacyPartitionExtent(entry.Name, entry.Offset, entry.Size, null, false))
            .OrderBy(static extent => extent.ByteOffset)];
    }
}