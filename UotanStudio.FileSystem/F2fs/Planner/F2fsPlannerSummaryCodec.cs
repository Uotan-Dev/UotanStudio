using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// One 7-byte summary entry: parent nid, version and offset in the parent node.
/// <para>一条 7 字节摘要项：父 nid、版本与父节点内偏移。</para>
/// </summary>
internal readonly record struct F2fsPlannerSummaryEntry(uint Nid, byte Version, ushort OfsInNode);

/// <summary>
/// One 13-byte NAT journal entry: nid plus the packed NAT entry.
/// <para>一条 13 字节 NAT 日志项：nid 加上紧凑的 NAT 条目。</para>
/// </summary>
internal readonly record struct F2fsPlannerNatJournalEntry(uint Nid, byte Version, uint Ino, uint BlockAddress);

/// <summary>
/// The mutable SIT entry carried by a SIT journal entry or a SIT block: vblocks word, 64-byte valid map (MSB-first bits) and mtime.
/// <para>SIT 日志项或 SIT 块携带的可变 SIT 条目：vblocks 字、64 字节有效位图（每字节高位在前）与 mtime。</para>
/// </summary>
internal sealed class F2fsPlannerSitEntry
{
    public ushort VBlocks { get; set; }

    public byte[] ValidMap { get; } = new byte[F2fsPlannerConstants.SitValidMapSize];

    public ulong Mtime { get; set; }
}

/// <summary>
/// One 78-byte SIT journal entry: segment number plus its SIT entry.
/// <para>一条 78 字节 SIT 日志项：段号与其 SIT 条目。</para>
/// </summary>
internal sealed class F2fsPlannerSitJournalEntry
{
    public uint SegNo { get; set; }

    public F2fsPlannerSitEntry Entry { get; } = new();
}

/// <summary>
/// Encodes summary entries, compact and standalone summary blocks, NAT/SIT journals and SIT entries in the F2FS on-disk layout.
/// <para>按 F2FS 磁盘布局编码摘要项、紧凑与独立摘要块、NAT/SIT 日志及 SIT 条目。</para>
/// </summary>
internal static class F2fsPlannerSummaryCodec
{
    internal const byte SummaryTypeData = 0;

    internal const byte SummaryTypeNode = 1;

    /// <summary>Writes one summary entry into a 7-byte destination. <para>把一条摘要项写入 7 字节目标。</para></summary>
    internal static void WriteSummaryEntry(Span<byte> destination, in F2fsPlannerSummaryEntry entry)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination, entry.Nid);
        destination[4] = entry.Version;
        BinaryPrimitives.WriteUInt16LittleEndian(destination[5..], entry.OfsInNode);
    }

    /// <summary>
    /// Builds a full summary block with the entry array at offset 0, a 507-byte journal at offset 3584 and the 5-byte footer at offset 4091.
    /// <para>构造完整摘要块：条目数组从偏移 0 开始，507 字节日志位于偏移 3584，5 字节页脚位于偏移 4091。</para>
    /// </summary>
    /// <param name="entries">At most 512 summary entries. <para>最多 512 条摘要项。</para></param>
    /// <param name="journal">Journal bytes copied at offset 3584 (at most 507). <para>复制到偏移 3584 的日志字节（最多 507）。</para></param>
    /// <param name="summaryType">Footer entry type (<see cref="SummaryTypeNode"/> or <see cref="SummaryTypeData"/>). <para>页脚条目类型（<see cref="SummaryTypeNode"/> 或 <see cref="SummaryTypeData"/>）。</para></param>
    internal static byte[] BuildSummaryBlock(ReadOnlySpan<F2fsPlannerSummaryEntry> entries, ReadOnlySpan<byte> journal, byte summaryType)
    {
        if (entries.Length > F2fsPlannerConstants.SummaryEntriesPerBlock)
        {
            throw new ArgumentOutOfRangeException(nameof(entries), "A summary block holds at most 512 entries.");
        }

        if (journal.Length > F2fsPlannerConstants.SummaryJournalSize)
        {
            throw new ArgumentOutOfRangeException(nameof(journal), "The summary journal area is 507 bytes.");
        }

        var block = new byte[F2fsPlannerConstants.BlockSize];
        for (var i = 0; i < entries.Length; i++)
        {
            WriteSummaryEntry(block.AsSpan(i * F2fsPlannerConstants.SummaryEntrySize, F2fsPlannerConstants.SummaryEntrySize), entries[i]);
        }

        journal.CopyTo(block.AsSpan(F2fsPlannerConstants.SummaryEntriesPerBlock * F2fsPlannerConstants.SummaryEntrySize));
        block[F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize] = summaryType;
        return block;
    }

    /// <summary>
    /// Builds the compact data summary block written at checkpoint pack offset 1 + cp_payload: NAT journal (507 bytes), SIT journal (507 bytes), then up to eight hot-data summaries at offset 1014.
    /// <para>构造写入 checkpoint 包偏移 1 + cp_payload 处的紧凑数据摘要块：NAT 日志（507 字节）、SIT 日志（507 字节），随后在偏移 1014 处放最多 8 条热数据摘要。</para>
    /// </summary>
    internal static byte[] BuildCompactDataSummaryBlock(ReadOnlySpan<byte> natJournal, ReadOnlySpan<byte> sitJournal, ReadOnlySpan<F2fsPlannerSummaryEntry> hotDataEntries)
    {
        if (natJournal.Length > F2fsPlannerConstants.SummaryJournalSize || sitJournal.Length > F2fsPlannerConstants.SummaryJournalSize)
        {
            throw new ArgumentOutOfRangeException(nameof(natJournal), "Each journal occupies 507 bytes.");
        }

        if (hotDataEntries.Length > F2fsPlannerConstants.MaxCachedSummaries)
        {
            throw new ArgumentOutOfRangeException(nameof(hotDataEntries), "At most eight hot data summaries are cached.");
        }

        var block = new byte[F2fsPlannerConstants.BlockSize];
        natJournal.CopyTo(block.AsSpan(0));
        sitJournal.CopyTo(block.AsSpan(F2fsPlannerConstants.SummaryJournalSize));
        var entriesOffset = 2 * F2fsPlannerConstants.SummaryJournalSize;
        for (var i = 0; i < hotDataEntries.Length; i++)
        {
            WriteSummaryEntry(block.AsSpan(entriesOffset + i * F2fsPlannerConstants.SummaryEntrySize, F2fsPlannerConstants.SummaryEntrySize), hotDataEntries[i]);
        }

        block[F2fsPlannerConstants.BlockSize - F2fsPlannerConstants.SummaryFooterSize] = SummaryTypeData;
        return block;
    }

    /// <summary>
    /// Serializes a NAT journal (<c>n_nats</c> then 13-byte entries) into the 507-byte journal area.
    /// <para>把 NAT 日志（<c>n_nats</c> 后跟 13 字节条目）序列化到 507 字节日志区。</para>
    /// </summary>
    internal static byte[] BuildNatJournalBytes(IReadOnlyList<F2fsPlannerNatJournalEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > F2fsPlannerConstants.NatJournalEntries)
        {
            throw new InvalidOperationException($"NAT journal holds at most {F2fsPlannerConstants.NatJournalEntries} entries, got {entries.Count}.");
        }

        var buffer = new byte[F2fsPlannerConstants.SummaryJournalSize];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, (ushort)entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var offset = 2 + i * 13;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), entry.Nid);
            buffer[offset + 4] = entry.Version;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 5), entry.Ino);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 9), entry.BlockAddress);
        }

        return buffer;
    }

    /// <summary>
    /// Serializes a SIT journal (<c>n_sits</c> then 78-byte entries) into the 507-byte journal area.
    /// <para>把 SIT 日志（<c>n_sits</c> 后跟 78 字节条目）序列化到 507 字节日志区。</para>
    /// </summary>
    internal static byte[] BuildSitJournalBytes(IReadOnlyList<F2fsPlannerSitJournalEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > F2fsPlannerConstants.SitJournalEntries)
        {
            throw new InvalidOperationException($"SIT journal holds at most {F2fsPlannerConstants.SitJournalEntries} entries, got {entries.Count}.");
        }

        var buffer = new byte[F2fsPlannerConstants.SummaryJournalSize];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, (ushort)entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var offset = 2 + i * 78;
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), entry.SegNo);
            WriteSitEntry(buffer.AsSpan(offset + 4, F2fsPlannerConstants.SitEntrySize), entry.Entry);
        }

        return buffer;
    }

    /// <summary>Writes one 74-byte SIT entry. <para>写入一条 74 字节 SIT 条目。</para></summary>
    internal static void WriteSitEntry(Span<byte> destination, F2fsPlannerSitEntry entry)
    {
        if (destination.Length < F2fsPlannerConstants.SitEntrySize)
        {
            throw new ArgumentException("SIT entry destination is too small.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt16LittleEndian(destination, entry.VBlocks);
        entry.ValidMap.CopyTo(destination[2..]);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[66..], entry.Mtime);
    }

    /// <summary>
    /// Builds one 4096-byte SIT block holding up to 55 entries starting at <paramref name="firstEntry"/>.
    /// <para>构造一个 4096 字节 SIT 块，从 <paramref name="firstEntry"/> 起最多容纳 55 条条目。</para>
    /// </summary>
    internal static byte[] BuildSitBlock(IReadOnlyList<F2fsPlannerSitEntry> entries, int firstEntry)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        var count = Math.Min(F2fsPlannerConstants.SitEntryPerBlock, entries.Count - firstEntry);
        for (var i = 0; i < count; i++)
        {
            WriteSitEntry(block.AsSpan(i * F2fsPlannerConstants.SitEntrySize, F2fsPlannerConstants.SitEntrySize), entries[firstEntry + i]);
        }

        return block;
    }
}