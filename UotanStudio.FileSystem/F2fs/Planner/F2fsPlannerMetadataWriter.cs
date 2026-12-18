namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Mutable allocation and metadata state shared by the format and tree-loading planners: curseg pointers, cached summaries, the NAT and SIT journals, and inode writes.
/// <para>格式化与目录树装载规划器共享的可变分配与元数据状态：curseg 指针、缓存摘要、NAT 与 SIT 日志以及 inode 写入。</para>
/// </summary>
internal sealed class F2fsPlannerMetadataWriter
{
    private readonly F2fsPlannerBlockDevice _device;

    /// <summary>
    /// Creates writer state initialized from a resolved layout: curseg pointers copied from the layout, zero block offsets, empty summaries and journals.
    /// <para>从解析后的布局创建写入状态：curseg 指针复制自布局，块偏移为零，摘要与日志为空。</para>
    /// </summary>
    internal F2fsPlannerMetadataWriter(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(layout);
        _device = device;
        Layout = layout;
        CurSeg = (uint[])layout.CurSeg.Clone();
        CurSegOffset = new uint[F2fsPlannerConstants.NrCursegTypes];
        Summaries = new F2fsPlannerSummaryEntry[F2fsPlannerConstants.NrCursegTypes][];
        for (var i = 0; i < Summaries.Length; i++)
        {
            Summaries[i] = new F2fsPlannerSummaryEntry[F2fsPlannerConstants.MaxCachedSummaries];
        }

        SitJournal = new F2fsPlannerSitJournalEntry[F2fsPlannerConstants.NrCursegTypes];
        for (var i = 0; i < SitJournal.Length; i++)
        {
            SitJournal[i] = new F2fsPlannerSitJournalEntry();
        }
    }

    internal F2fsPlannerBlockDevice Device => _device;

    internal F2fsPlannerLayout Layout { get; }

    internal uint[] CurSeg { get; }

    internal uint[] CurSegOffset { get; }

    internal F2fsPlannerSummaryEntry[][] Summaries { get; }

    internal F2fsPlannerSitJournalEntry[] SitJournal { get; }

    internal List<F2fsPlannerNatJournalEntry> NatJournal { get; } = [];

    internal uint EffectiveTime32 => unchecked((uint)Layout.MkfsTime);

    /// <summary>
    /// Allocates the next block of a curseg: main block address of the curseg plus its current offset, then advances the offset.
    /// <para>分配 curseg 的下一个块：curseg 的 main 起始块地址加当前偏移，然后递增偏移。</para>
    /// </summary>
    internal uint AllocateBlock(F2fsPlannerCursegType cursegType)
    {
        var index = (int)cursegType;
        var blockAddress = Layout.MainBlkaddr + CurSeg[index] * F2fsPlannerConstants.BlocksPerSegment + CurSegOffset[index];
        CurSegOffset[index]++;
        return blockAddress;
    }

    /// <summary>
    /// Marks the most recently allocated block valid in the SIT journal entry of a curseg, using the MSB-first bit order.
    /// <para>在 curseg 的 SIT 日志条目中把最近分配的块标为有效，使用每字节高位在前的位序。</para>
    /// </summary>
    internal void UpdateSitJournal(F2fsPlannerCursegType cursegType)
    {
        var offset = CurSegOffset[(int)cursegType] - 1;
        if (offset >= F2fsPlannerConstants.SitValidMapSize * 8)
        {
            throw new InvalidOperationException("SIT journal valid map overflow.");
        }

        var index = (int)cursegType;
        if ((Layout.Features & F2fsPlannerFeature.ReadOnly) != 0)
        {
            index = cursegType < F2fsPlannerCursegType.HotNode ? 0 : 1;
        }

        var entry = SitJournal[index].Entry;
        entry.ValidMap[offset >> 3] |= (byte)(1 << (7 - (int)(offset & 7)));
        entry.VBlocks = unchecked((ushort)(entry.VBlocks + 1));
    }

    /// <summary>
    /// Appends a NAT journal entry mapping <paramref name="nid"/> to <paramref name="blockAddress"/>.
    /// <para>追加一条把 <paramref name="nid"/> 映射到 <paramref name="blockAddress"/> 的 NAT 日志项。</para>
    /// </summary>
    internal void UpdateNatJournal(uint nid, uint blockAddress)
    {
        if (NatJournal.Count >= F2fsPlannerConstants.NatJournalEntries)
        {
            throw new InvalidOperationException($"NAT journal holds at most {F2fsPlannerConstants.NatJournalEntries} entries.");
        }

        NatJournal.Add(new F2fsPlannerNatJournalEntry(nid, 0, nid, blockAddress));
    }

    /// <summary>
    /// Records the summary entry of the most recently allocated block of a curseg; at most eight cached entries per curseg.
    /// <para>记录 curseg 最近分配块的摘要项；每个 curseg 最多缓存 8 条。</para>
    /// </summary>
    internal void UpdateSummaryEntry(F2fsPlannerCursegType cursegType, uint nid, ushort ofsInNode)
    {
        var index = (int)cursegType;
        var offset = CurSegOffset[index] - 1;
        if (offset >= F2fsPlannerConstants.MaxCachedSummaries)
        {
            throw new InvalidOperationException("Summary entry cache overflow.");
        }

        Summaries[index][offset] = new F2fsPlannerSummaryEntry(nid, 0, ofsInNode);
    }

    /// <summary>Writes an inode node page, applying the inode checksum when the feature is enabled. <para>写入 inode 节点页，启用特性时计算 inode 校验和。</para></summary>
    internal void WriteInode(uint blockAddress, Span<byte> node) => F2fsPlannerInodeCodec.WriteInode(_device, Layout, blockAddress, node);
}