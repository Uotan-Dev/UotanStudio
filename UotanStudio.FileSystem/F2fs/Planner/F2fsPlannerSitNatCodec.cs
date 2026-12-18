using System.Buffers.Binary;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// One 9-byte NAT entry: version, inode number and block address.
/// <para>一条 9 字节 NAT 条目：版本、inode 号与块地址。</para>
/// </summary>
internal readonly record struct F2fsPlannerNatEntry(byte Version, uint Ino, uint BlockAddress)
{
    /// <summary>Alias for <see cref="BlockAddress"/> using the on-disk field name <c>block_addr</c>. <para>使用磁盘字段名 <c>block_addr</c> 的 <see cref="BlockAddress"/> 别名。</para></summary>
    internal uint BlockAddr => BlockAddress;
}

/// <summary>
/// SIT/NAT/SSA on-disk addressing and entry encoding for the shared 4096-byte block device.
/// <para>共享 4096 字节块设备上的 SIT/NAT/SSA 磁盘寻址与条目编码。</para>
/// </summary>
/// <remarks>
/// SIT and NAT version bitmaps use MSB-first bit order, unlike the LSB-first directory bitmap. The NAT area interleaves the two copies per segment:
/// copy 1 and copy 2 of a NAT segment are adjacent 512-block runs.
/// <para>SIT 与 NAT 版本位图使用每字节高位在前的位序，与每字节低位在前的目录位图不同。
/// NAT 区按段交错两个副本：同一 NAT 段的副本 1 与副本 2 是相邻的两个 512 块区间。</para>
/// </remarks>
internal static class F2fsPlannerSitNatCodec
{
    internal static uint SitBlocksPerCopy(F2fsPlannerLayout layout) => (layout.SegmentCountSit / 2) * F2fsPlannerConstants.BlocksPerSegment;

    internal static uint SitBlockOffset(uint segno) => segno / F2fsPlannerConstants.SitEntryPerBlock;

    internal static uint SitBlockAddress(F2fsPlannerLayout layout, uint segno, bool secondCopy)
        => layout.SitBlkaddr + SitBlockOffset(segno) + (secondCopy ? SitBlocksPerCopy(layout) : 0);

    internal static uint SitBlockAddress(F2fsPlannerLayout layout, uint segno, ReadOnlySpan<byte> sitVersionBitmap)
    {
        var offset = SitBlockOffset(segno);
        return layout.SitBlkaddr + offset + (TestF2fsBit(offset, sitVersionBitmap) ? SitBlocksPerCopy(layout) : 0);
    }

    internal static uint NatBlockOffset(uint nid) => nid / F2fsPlannerConstants.NatEntryPerBlock;

    internal static uint NatBlockAddress(F2fsPlannerLayout layout, uint nid, bool secondCopy)
    {
        var blockOffset = NatBlockOffset(nid);
        var segmentOffset = blockOffset >> F2fsPlannerConstants.BlocksPerSegmentBits;
        return layout.NatBlkaddr + (segmentOffset << F2fsPlannerConstants.BlocksPerSegmentBits << 1)
            + (blockOffset & (F2fsPlannerConstants.BlocksPerSegment - 1)) + (secondCopy ? (uint)F2fsPlannerConstants.BlocksPerSegment : 0u);
    }

    internal static uint NatBlockAddress(F2fsPlannerLayout layout, uint nid, ReadOnlySpan<byte> natVersionBitmap)
    {
        var blockOffset = NatBlockOffset(nid);
        var segmentOffset = blockOffset >> F2fsPlannerConstants.BlocksPerSegmentBits;
        return layout.NatBlkaddr + (segmentOffset << F2fsPlannerConstants.BlocksPerSegmentBits << 1)
            + (blockOffset & (F2fsPlannerConstants.BlocksPerSegment - 1))
            + (TestF2fsBit(blockOffset, natVersionBitmap) ? (uint)F2fsPlannerConstants.BlocksPerSegment : 0u);
    }

    /// <summary>Block address of the segment summary block in the SSA area. <para>SSA 区中段摘要块的块地址。</para></summary>
    internal static uint SsaBlockAddress(F2fsPlannerLayout layout, uint segno) => layout.SsaBlkaddr + segno;

    /// <summary>Tests a bit in the MSB-first bit order. <para>按每字节高位在前的位序测试一位。</para></summary>
    internal static bool TestF2fsBit(uint nr, ReadOnlySpan<byte> bitmap)
        => (bitmap[checked((int)(nr >> 3))] & (1 << (7 - (int)(nr & 7)))) != 0;

    /// <summary>Sets a bit in the MSB-first bit order. <para>按每字节高位在前的位序置位。</para></summary>
    internal static void SetF2fsBit(uint nr, Span<byte> bitmap)
        => bitmap[checked((int)(nr >> 3))] |= (byte)(1 << (7 - (int)(nr & 7)));

    /// <summary>Encodes one NAT entry into a NAT block at the slot of <paramref name="nid"/>. <para>把一条 NAT 条目编码进 NAT 块中 <paramref name="nid"/> 所在槽。</para></summary>
    internal static void WriteNatEntry(Span<byte> natBlock, uint nid, in F2fsPlannerNatEntry entry)
    {
        var offset = checked((int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize);
        natBlock[offset] = entry.Version;
        BinaryPrimitives.WriteUInt32LittleEndian(natBlock[(offset + 1)..], entry.Ino);
        BinaryPrimitives.WriteUInt32LittleEndian(natBlock[(offset + 5)..], entry.BlockAddress);
    }

    /// <summary>Decodes the NAT entry of <paramref name="nid"/> from a NAT block. <para>从 NAT 块解码 <paramref name="nid"/> 的 NAT 条目。</para></summary>
    internal static F2fsPlannerNatEntry ReadNatEntry(ReadOnlySpan<byte> natBlock, uint nid)
    {
        var offset = checked((int)(nid % F2fsPlannerConstants.NatEntryPerBlock) * F2fsPlannerConstants.NatEntrySize);
        return new F2fsPlannerNatEntry(natBlock[offset], BinaryPrimitives.ReadUInt32LittleEndian(natBlock[(offset + 1)..]),
            BinaryPrimitives.ReadUInt32LittleEndian(natBlock[(offset + 5)..]));
    }

    /// <summary>Reads-modifies-writes one NAT entry on the device at the addressed copy. <para>在设备上按寻址到的副本读改写一条 NAT 条目。</para></summary>
    internal static void WriteNatEntry(F2fsPlannerBlockDevice device, uint blockAddress, uint nid, in F2fsPlannerNatEntry entry)
    {
        ArgumentNullException.ThrowIfNull(device);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        device.ReadBlock(blockAddress, block);
        WriteNatEntry(block, nid, entry);
        device.WriteBlock(blockAddress, block);
    }

    /// <summary>Reads one NAT entry from the device block at the addressed copy. <para>从设备上寻址到的副本块读取一条 NAT 条目。</para></summary>
    internal static F2fsPlannerNatEntry ReadNatEntry(F2fsPlannerBlockDevice device, uint blockAddress, uint nid)
    {
        ArgumentNullException.ThrowIfNull(device);
        var block = new byte[F2fsPlannerConstants.BlockSize];
        device.ReadBlock(blockAddress, block);
        return ReadNatEntry(block, nid);
    }

    /// <summary>Encodes one SIT entry into a SIT block at the slot of <paramref name="segno"/>. <para>把一条 SIT 条目编码进 SIT 块中 <paramref name="segno"/> 所在槽。</para></summary>
    internal static void WriteSitEntry(Span<byte> sitBlock, uint segno, F2fsPlannerSitEntry entry)
    {
        var offset = checked((int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize);
        F2fsPlannerSummaryCodec.WriteSitEntry(sitBlock.Slice(offset, F2fsPlannerConstants.SitEntrySize), entry);
    }

    /// <summary>Decodes the SIT entry of <paramref name="segno"/> from a SIT block. <para>从 SIT 块解码 <paramref name="segno"/> 的 SIT 条目。</para></summary>
    internal static F2fsPlannerSitEntry ReadSitEntry(ReadOnlySpan<byte> sitBlock, uint segno)
    {
        var offset = checked((int)(segno % F2fsPlannerConstants.SitEntryPerBlock) * F2fsPlannerConstants.SitEntrySize);
        var entry = new F2fsPlannerSitEntry
        {
            VBlocks = BinaryPrimitives.ReadUInt16LittleEndian(sitBlock[offset..]),
            Mtime = BinaryPrimitives.ReadUInt64LittleEndian(sitBlock[(offset + 66)..]),
        };
        sitBlock.Slice(offset + 2, F2fsPlannerConstants.SitValidMapSize).CopyTo(entry.ValidMap);
        return entry;
    }
}