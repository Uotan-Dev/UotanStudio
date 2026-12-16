using System.Buffers.Binary;
using System.Numerics;
using UotanStudio.FileSystem.Erofs.Models;
using UotanStudio.FileSystem.Erofs.Models.Inodes;

namespace UotanStudio.FileSystem.Erofs.Planner;

/// <summary>
/// Byte geometry the index writer needs: the block shift and size, whether the image uses the 48-bit layout and
/// whether the big-pcluster feature is declared.
/// <para>索引写出方所需的字节几何：块位移与块大小、镜像是否使用 48 位布局，以及是否声明了 big pcluster 特性。</para>
/// </summary>
/// <param name="BlockBits">Block size as a bit shift (<c>sbi-&gt;blkszbits</c>).
/// <para>以位移表示的块大小（<c>sbi-&gt;blkszbits</c>）。</para></param>
/// <param name="BlockSize">Block size in bytes (<c>erofs_blksiz(sbi)</c>).
/// <para>以字节计的块大小（<c>erofs_blksiz(sbi)</c>）。</para></param>
/// <param name="Has48Bit">Whether <c>erofs_sb_has_48bit(sbi)</c> holds. <para><c>erofs_sb_has_48bit(sbi)</c> 是否成立。</para></param>
/// <param name="HasBigPcluster">Whether <c>erofs_sb_has_big_pcluster(sbi)</c> holds.
/// <para><c>erofs_sb_has_big_pcluster(sbi)</c> 是否成立。</para></param>
internal readonly record struct ErofsCompressGeometry(int BlockBits, int BlockSize, bool Has48Bit,
    bool HasBigPcluster);

/// <summary>
/// The compression metadata one commit produced: the buffer carrying it and the legacy (pre-conversion) length
/// that <c>z_erofs_commit_compressed_file()</c> measures with <c>ictx-&gt;metacur - compressmeta</c>.
/// <para>一次提交产生的压缩元数据：承载它的缓冲区，以及 <c>z_erofs_commit_compressed_file()</c> 用
/// <c>ictx-&gt;metacur - compressmeta</c> 量出的转换前长度。</para>
/// </summary>
internal readonly struct ErofsCompressIndexes
{
    /// <summary>Creates the result of one index pass.
    /// <para>创建一次索引写出的结果。</para></summary>
    /// <param name="buffer">Buffer holding the map header and its index rows.
    /// <para>承载映射头与其索引行的缓冲区。</para></param>
    /// <param name="legacySize">Bytes the legacy form occupied. <para>旧形态占用的字节数。</para></param>
    internal ErofsCompressIndexes(byte[] buffer, int legacySize)
    {
        Buffer = buffer;
        LegacySize = legacySize;
    }

    /// <summary>Buffer holding the map header and its index rows.
    /// <para>承载映射头与其索引行的缓冲区。</para></summary>
    internal byte[] Buffer { get; }

    /// <summary>Bytes the legacy form occupied (<c>legacymetasize</c>).
    /// <para>旧形态占用的字节数（<c>legacymetasize</c>）。</para></summary>
    internal int LegacySize { get; }
}

/// <summary>
/// The compression index writer: it decides the datalayout, the advise word and the exact bytes behind the inode
/// record, covering the extent rows, the full rows, the map header and the compacted and legacy index forms. Its
/// output fixes the record width of the inode and therefore every later nid.
/// <para>压缩索引写出方：决定数据布局、advise 字与 inode 记录之后的精确字节，覆盖 extent 行、完整行、映射头以及
/// 紧凑与旧式索引形态。它的输出固定了 inode 的记录宽度，从而固定了之后每个 nid。</para>
/// </summary>
internal static class ErofsCompressIndexWriter
{
    /// <summary><c>Z_EROFS_LEGACY_MAP_HEADER_SIZE</c>: the eight-byte map header plus the eight-byte
    /// <c>Z_EROFS_FULL_INDEX_START(0)</c> gap the full form starts its rows after.
    /// <para><c>Z_EROFS_LEGACY_MAP_HEADER_SIZE</c>：八字节映射头加上完整形态开始写行之前的八字节
    /// <c>Z_EROFS_FULL_INDEX_START(0)</c> 间隔。</para></summary>
    internal const int LegacyMapHeaderSize = 16;

    /// <summary>Size of <c>struct z_erofs_map_header</c>. <para><c>struct z_erofs_map_header</c> 的大小。</para></summary>
    private const int MapHeaderSize = 8;

    /// <summary>Size of one <c>struct z_erofs_lcluster_index</c> row.
    /// <para>一条 <c>struct z_erofs_lcluster_index</c> 行的大小。</para></summary>
    private const int LclusterIndexSize = 8;

    /// <summary>Largest number of index vectors one compacted pack holds (<c>cv[16]</c>).
    /// <para>一个紧凑包最多容纳的索引向量数（<c>cv[16]</c>）。</para></summary>
    private const int VectorCount = 16;

    /// <summary>Writes the indexes of one inode (<c>z_erofs_write_indexes()</c>, compress.c:1151).
    /// <para>写出单个 inode 的索引（<c>z_erofs_write_indexes()</c>，compress.c:1151）。</para></summary>
    /// <param name="state">Per-inode compression fields, updated with the final layout and advise word.
    /// <para>逐 inode 压缩字段，写入最终布局与 advise 字。</para></param>
    /// <param name="extents">Extents committed by the segment loop. <para>段循环提交的 extent。</para></param>
    /// <param name="geometry">Block geometry of the image. <para>镜像的块几何。</para></param>
    /// <param name="noZCompact">Whether the full index form is forced (<c>params-&gt;no_zcompact</c>).
    /// <para>是否强制完整索引形态（<c>params-&gt;no_zcompact</c>）。</para></param>
    /// <param name="deduplicated">Whether any extent was deduplicated, which forbids the compacted form.
    /// <para>是否有 extent 被去重，它禁止紧凑形态。</para></param>
    /// <returns>The metadata buffer and its legacy length. <para>元数据缓冲区及其旧形态长度。</para></returns>
    internal static ErofsCompressIndexes WriteIndexes(ErofsCompressInodeState state,
        List<ErofsInMemExtent> extents, ErofsCompressGeometry geometry, bool noZCompact, bool deduplicated)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(extents);
        if (geometry.Has48Bit && state.IdataSize == 0)
        {
            // 48-bit images without an inline tail start with the encoded extent form and only fall back to the
            // lcluster rows when the extent metadata would be larger than the legacy index area.
            // 48 位镜像在没有内联尾部时先尝试编码 extent 形态，只有 extent 元数据大于旧索引区时才回退到逻辑簇行。
            var encoded = WriteExtents(state, extents, geometry);
            if (encoded is { } result)
            {
                WriteMapHeader(state, geometry, result.Buffer);
                return result;
            }
        }

        if (state.FragmentSize != 0 && (state.FragmentOff >> 32) != 0)
        {
            state.DataLayout = ErofsDataLayout.Compressed;
        }
        else if (!noZCompact && !deduplicated && state.LclusterBits <= 14)
        {
            if (state.LclusterBits <= 12)
            {
                state.Advise |= ZErofsMapHeader.AdviseCompacted2B;
            }

            state.DataLayout = ErofsDataLayout.CompactIndexes;
        }
        else
        {
            state.DataLayout = ErofsDataLayout.Compressed;
        }

        if (geometry.HasBigPcluster)
        {
            state.Advise |= ZErofsMapHeader.AdviseBigPcluster1;
            if (state.DataLayout == ErofsDataLayout.CompactIndexes)
            {
                state.Advise |= ZErofsMapHeader.AdviseBigPcluster2;
            }
        }

        var rows = (int)BlockRoundUp(state.Size, geometry);
        var buffer = new byte[rows * LclusterIndexSize + LegacyMapHeaderSize];
        var cursor = LegacyMapHeaderSize;
        var clusterOfs = 0;
        foreach (var extent in extents)
        {
            WriteFullIndexes(state, geometry, extent, buffer, ref cursor, ref clusterOfs);
        }

        FiniFullIndexes(buffer, ref cursor, clusterOfs);
        WriteMapHeader(state, geometry, buffer);
        return new ErofsCompressIndexes(buffer, cursor);
    }

    /// <summary>Writes the encoded extent rows (<c>z_erofs_write_extents()</c>, compress.c:1058).
    /// <para>写出编码 extent 行（<c>z_erofs_write_extents()</c>，compress.c:1058）。</para></summary>
    /// <returns>The finished metadata, or <see langword="null"/> when the extent area would be larger than the
    /// legacy index area (<c>-EAGAIN</c>). <para>完成的元数据；extent 区将大于旧索引区时为
    /// <see langword="null"/>（<c>-EAGAIN</c>）。</para></returns>
    private static ErofsCompressIndexes? WriteExtents(ErofsCompressInodeState state,
        List<ErofsInMemExtent> extents, ErofsCompressGeometry geometry)
    {
        if (extents.Count == 0)
        {
            return null;
        }

        var blockMask = (ulong)(geometry.BlockSize - 1);
        var lclusterBits = Math.Max(Log2OrZero((uint)Math.Max(extents[0].Length - 1, 0)) + 1, geometry.BlockBits);
        var pend = extents[0].Pstart;
        var pstartHigh = false;
        var unaligned = false;
        var nexts = 0;
        foreach (var extent in extents)
        {
            pstartHigh |= extent.Pstart > uint.MaxValue;
            if (((extent.Pstart | (ulong)(uint)extent.Plen) & blockMask) != 0)
            {
                unaligned = true;
            }

            if (pend != extent.Pstart)
            {
                pend = ErofsLayoutConstants.NullAddress;
            }
            else
            {
                pend += (ulong)extent.Plen;
            }

            if (extent.Length != 1 << lclusterBits)
            {
                if (!ReferenceEquals(extent, extents[^1]) || extent.Length > 1 << lclusterBits)
                {
                    lclusterBits = 0;
                }
            }

            ++nexts;
        }

        var recordSize = state.Size > uint.MaxValue ? 32 : 16;
        if (lclusterBits != 0)
        {
            if (pend != ErofsLayoutConstants.NullAddress)
            {
                recordSize = 4;
            }
            else if (recordSize <= 16 && !pstartHigh)
            {
                recordSize = 8;
            }
        }

        var indexBase = (int)ErofsPlannerMath.RoundUpMultiple((ulong)(state.InodeIsize + state.XattrIsize), 8);
        var areaOffset = (int)(ErofsPlannerMath.RoundUpMultiple((ulong)(indexBase + MapHeaderSize), (ulong)recordSize)
            - (ulong)indexBase);
        var metadataSize = areaOffset + (recordSize * nexts) + (recordSize <= 4 ? 8 : 0);
        var legacySize = (int)(BlockRoundUp(state.Size, geometry) * LclusterIndexSize + LegacyMapHeaderSize);
        if (!unaligned && metadataSize > legacySize)
        {
            return null;
        }

        var buffer = new byte[metadataSize];
        state.LclusterBits = (byte)lclusterBits;
        state.ZExtents = (ulong)nexts;
        var cursor = areaOffset;
        if (recordSize <= 4)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(cursor), extents[0].Pstart);
            cursor += 8;
        }

        var lstart = 0UL;
        foreach (var extent in extents)
        {
            var plen = (uint)extent.Plen;
            if (plen == 0)
            {
                plen = (uint)state.FragmentOff;
                extent.Pstart = state.FragmentOff >> 32;
            }
            else
            {
                var format = extent.Raw ? 0U : (uint)(state.AlgorithmHead1 + 1);
                plen |= format << ZErofsMapHeader.ExtentPlenFmtBit;
                if (extent.Partial)
                {
                    plen |= ZErofsMapHeader.ExtentPlenPartial;
                }
            }

            // The record is the leading part of struct z_erofs_extent: plen, pstart_lo, pstart_hi, lstart_lo and
            // lstart_hi in declaration order. A four-byte record keeps only plen, because the whole file's first
            // physical address is stored once in the eight-byte prefix instead.
            // 记录是 struct z_erofs_extent 的前缀，按声明顺序为 plen、pstart_lo、pstart_hi、lstart_lo 与 lstart_hi。
            // 四字节记录只保留 plen，因为整个文件的首个物理地址改由八字节前缀统一存放。
            var row = buffer.AsSpan(cursor, recordSize);
            row.Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(row, plen);
            if (recordSize > 4)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(row[4..], (uint)extent.Pstart);
            }

            if (recordSize > 8)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(row[8..], (uint)(extent.Pstart >> 32));
            }

            if (recordSize > 12)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(row[12..], (uint)lstart);
            }

            if (recordSize > 16)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(row[16..], (uint)(lstart >> 32));
            }

            cursor += recordSize;
            lstart += (ulong)extent.Length;
        }

        state.DataLayout = ErofsDataLayout.Compressed;
        state.Advise |= ZErofsMapHeader.AdviseExtents;
        state.Advise = (ushort)((state.Advise & ~(ZErofsMapHeader.ExtRecSizeMask << ZErofsMapHeader.ExtRecSizeBit))
            | ((Log2OrZero((uint)recordSize) - 2) << ZErofsMapHeader.ExtRecSizeBit));
        return new ErofsCompressIndexes(buffer, cursor);
    }

    /// <summary>Writes the full eight-byte rows of one extent (<c>z_erofs_write_full_indexes()</c>, compress.c:160).
    /// <para>写出单个 extent 的完整八字节行（<c>z_erofs_write_full_indexes()</c>，compress.c:160）。</para></summary>
    private static void WriteFullIndexes(ErofsCompressInodeState state, ErofsCompressGeometry geometry,
        ErofsInMemExtent extent, byte[] buffer, ref int cursor, ref int clusterOfs)
    {
        var count = extent.Length;
        var blockBits = geometry.BlockBits;
        var d0 = 0;
        var d1 = (uint)((clusterOfs + count) >> blockBits);
        // Every emitted row records the extent's starting cluster offset: the value is set before the loop and the
        // local cursor advanced inside is never written back to the row; it is only meaningful for the head row, but
        // the bytes are visible.
        // 发出的每一行都写上该 extent 起始的簇偏移：该值在循环之前设置，循环里推进的局部游标从不回写到行；
        // 该值只对头行有意义，但字节是可见的。
        var rowClusterOfs = (ushort)clusterOfs;
        if (d1 == 0)
        {
            // The whole extent lives inside the current lcluster, so no trailing non-head row is written.
            // 整个 extent 位于当前逻辑簇内，因此不写出尾随 non-head 行。
            var type = extent.Raw ? ZErofsLclusterIndex.LclusterTypePlain : ZErofsLclusterIndex.LclusterTypeHead1;
            var blockAddress = (uint)(state.DataLayout == ErofsDataLayout.Compressed && extent.Plen == 0
                ? state.FragmentOff >> 32
                : extent.Pstart >> blockBits);
            WriteRow(buffer, ref cursor, (ushort)type, rowClusterOfs, blockAddress);
            clusterOfs = 0;
            return;
        }

        do
        {
            ushort advise = 0;
            ushort type;
            uint value;
            if (d0 == 1 && geometry.HasBigPcluster)
            {
                type = ZErofsLclusterIndex.LclusterTypeNonHead;
                value = (uint)(extent.Plen >> blockBits) | (uint)ZErofsLclusterIndex.LiD0CblkCnt
                    | ((uint)(ushort)d1 << 16);
            }
            else if (d0 != 0)
            {
                type = ZErofsLclusterIndex.LclusterTypeNonHead;
                // A distance of Z_EROFS_LI_D0_CBLKCNT or more would be read as a compressed block count.
                // 大于等于 Z_EROFS_LI_D0_CBLKCNT 的距离会被读成压缩块数。
                var delta = d0 >= ZErofsLclusterIndex.LiD0CblkCnt ? ZErofsLclusterIndex.LiD0CblkCnt - 1 : d0;
                value = (uint)((ushort)delta | ((uint)(ushort)d1 << 16));
            }
            else
            {
                type = extent.Raw ? ZErofsLclusterIndex.LclusterTypePlain : ZErofsLclusterIndex.LclusterTypeHead1;
                value = (uint)(state.DataLayout == ErofsDataLayout.Compressed && extent.Plen == 0
                    ? state.FragmentOff >> 32
                    : extent.Pstart >> blockBits);
                if (extent.Partial)
                {
                    advise |= ZErofsLclusterIndex.LiPartialRef;
                }
            }

            WriteRow(buffer, ref cursor, (ushort)(advise | type), rowClusterOfs, value);
            count -= (1 << blockBits) - clusterOfs;
            clusterOfs = 0;
            ++d0;
            --d1;
        }
        while (clusterOfs + count >= 1 << blockBits);

        clusterOfs += count;
    }

    /// <summary>Appends the trailing plain row a non-empty lcluster offset needs
    /// (<c>z_erofs_fini_full_indexes()</c>, compress.c:144). <para>非空逻辑簇偏移所需的尾随 plain 行
    /// （<c>z_erofs_fini_full_indexes()</c>，compress.c:144）。</para></summary>
    private static void FiniFullIndexes(byte[] buffer, ref int cursor, int clusterOfs)
    {
        if (clusterOfs == 0)
        {
            return;
        }

        WriteRow(buffer, ref cursor, ZErofsLclusterIndex.LclusterTypePlain, (ushort)clusterOfs, 0);
    }

    /// <summary>Writes one eight-byte lcluster row. <para>写出一条八字节逻辑簇行。</para></summary>
    private static void WriteRow(byte[] buffer, ref int cursor, ushort advise, ushort clusterOfs, uint value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(cursor), advise);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(cursor + 2), clusterOfs);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(cursor + 4), value);
        cursor += LclusterIndexSize;
    }

    /// <summary>Writes the map header in front of the rows (<c>z_erofs_write_mapheader()</c>, compress.c:1013).
    /// <para>在行之前写出映射头（<c>z_erofs_write_mapheader()</c>，compress.c:1013）。</para></summary>
    private static void WriteMapHeader(ErofsCompressInodeState state, ErofsCompressGeometry geometry, byte[] buffer)
    {
        if (state.DataLayout == ErofsDataLayout.Compressed
            && (state.Advise & ZErofsMapHeader.AdviseExtents) != 0)
        {
            var recordSize = ZErofsMapHeader.ExtentRecordSize(state.Advise);
            // The bytes between the header and the extent area are zeroed so the image does not depend on stale heap
            // contents. 映射头与 extent 区之间的字节被清零，使镜像不依赖堆中的残留内容。
            var extentBase = (int)ErofsPlannerMath.RoundUpMultiple((ulong)(state.InodeIsize + state.XattrIsize + MapHeaderSize),
                (ulong)recordSize) - (state.InodeIsize + state.XattrIsize);
            buffer.AsSpan(0, extentBase).Clear();
            if (recordSize > 8)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)state.ZExtents);
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), state.Advise);
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(6), (ushort)(state.ZExtents >> 32));
                return;
            }

            buffer.AsSpan(0, MapHeaderSize).Clear();
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), state.Advise);
            buffer[7] = (byte)(state.LclusterBits - geometry.BlockBits);
            return;
        }

        var algorithmType = (byte)((state.AlgorithmHead2 << 4) | state.AlgorithmHead1);
        var clusterBits = (byte)(state.LclusterBits - geometry.BlockBits);
        var header = (state.Advise & ZErofsMapHeader.AdviseFragmentPcluster) != 0
            ? new ZErofsMapHeader((uint)state.FragmentOff, state.Advise, algorithmType, clusterBits)
            : new ZErofsMapHeader(0, (ushort)state.IdataSize, state.Advise, algorithmType, clusterBits);
        buffer.AsSpan(0, LegacyMapHeaderSize).Clear();
        header.WriteTo(buffer);
    }

    /// <summary>Converts the legacy rows into the packed 4-byte/2-byte/4-byte form
    /// (<c>z_erofs_convert_to_compacted_format()</c>, compress.c:898).
    /// <para>把旧行转换成紧凑的 4 字节/2 字节/4 字节形态（<c>z_erofs_convert_to_compacted_format()</c>，compress.c:898）。</para></summary>
    /// <returns>The compacted metadata size (<c>inode-&gt;extent_isize</c>), or a negative status.
    /// <para>紧凑元数据尺寸（<c>inode-&gt;extent_isize</c>），或负状态。</para></returns>
    internal static int ConvertToCompactedFormat(ErofsCompressInodeState state, ErofsCompressGeometry geometry,
        ulong pstart, int legacyMetaSize, byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(buffer);
        if (state.LclusterBits < geometry.BlockBits)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if ((pstart & (ulong)(geometry.BlockSize - 1)) != 0)
        {
            return ErofsPlannerStatus.InvalidArgument;
        }

        if (state.LclusterBits > 14)
        {
            // The packed form spends no bits on a lcluster size above 16 KiB.
            // 紧凑形态没有为超过 16 KiB 的逻辑簇大小留位。
            return ErofsPlannerStatus.NotSupported;
        }

        var indexBase = (int)ErofsPlannerMath.RoundUpMultiple((ulong)(state.InodeIsize + state.XattrIsize), 8);
        var position = indexBase + MapHeaderSize;
        var totalIndex = (legacyMetaSize - LegacyMapHeaderSize) / LclusterIndexSize;
        int compacted4bInitial;
        int compacted2b;
        int compacted4bEnd;
        if ((state.Advise & ZErofsMapHeader.AdviseCompacted2B) != 0)
        {
            if (state.LclusterBits > 12)
            {
                return ErofsPlannerStatus.InvalidArgument;
            }

            compacted4bInitial = (32 - (position % 32)) / 4;
            if (compacted4bInitial == 8)
            {
                compacted4bInitial = 0;
            }

            if (compacted4bInitial > totalIndex)
            {
                compacted4bInitial = 0;
                compacted2b = 0;
                compacted4bEnd = totalIndex;
            }
            else
            {
                var rest = totalIndex - compacted4bInitial;
                compacted2b = rest - (rest % VectorCount);
                compacted4bEnd = totalIndex - compacted4bInitial - compacted2b;
            }
        }
        else
        {
            compacted4bInitial = 0;
            compacted2b = 0;
            compacted4bEnd = totalIndex;
        }

        var output = MapHeaderSize;
        var input = LegacyMapHeaderSize;
        var vectors = new ErofsCompressIndexVector[VectorCount];
        var dummyHead = false;
        var address = (uint)(pstart >> geometry.BlockBits);
        if (!geometry.HasBigPcluster)
        {
            // Prior to big pcluster the block address was bumped once coming into the first head.
            // big pcluster 之前，首个 head 进入时会先把块地址加一。
            address -= 1;
            dummyHead = true;
        }

        while (compacted4bInitial != 0)
        {
            input = ParseLegacyIndexes(vectors, 2, buffer, input);
            output = WriteCompactedIndexes(buffer, vectors, ref address, 4, state.LclusterBits, false,
                ref dummyHead, geometry.HasBigPcluster, output);
            compacted4bInitial -= 2;
        }

        if (compacted2b != 0)
        {
            if (compacted4bEnd == 0 && state.IdataSize != 0
                && state.IdataType != ErofsCompressIdataType.Raw)
            {
                // The reader derives the tail length from the trailing 2-byte pack instead of the map header.
                // 读取方改为从尾部 2 字节包推导尾部长度，而不是从映射头。
                state.IdataType = ErofsCompressIdataType.CompressedEndOf2B;
            }

            do
            {
                input = ParseLegacyIndexes(vectors, VectorCount, buffer, input);
                output = WriteCompactedIndexes(buffer, vectors, ref address, 2, state.LclusterBits, false,
                    ref dummyHead, geometry.HasBigPcluster, output);
                compacted2b -= VectorCount;
            }
            while (compacted2b != 0);
        }

        while (compacted4bEnd > 1)
        {
            input = ParseLegacyIndexes(vectors, 2, buffer, input);
            output = WriteCompactedIndexes(buffer, vectors, ref address, 4, state.LclusterBits, false,
                ref dummyHead, geometry.HasBigPcluster, output);
            compacted4bEnd -= 2;
        }

        if (compacted4bEnd != 0)
        {
            // The final pack is padded with zeroed vectors, which encode as plain rows with a zero offset.
            // 最后一个包用零向量填充，它们编码为偏移为零的 plain 行。
            Array.Clear(vectors);
            input = ParseLegacyIndexes(vectors, 1, buffer, input);
            output = WriteCompactedIndexes(buffer, vectors, ref address, 4, state.LclusterBits, true,
                ref dummyHead, geometry.HasBigPcluster, output);
        }

        _ = input;
        return output;
    }

    /// <summary>Reads legacy rows into the vector form (<c>parse_legacy_indexes()</c>, compress.c:807).
    /// <para>把旧行读入向量形态（<c>parse_legacy_indexes()</c>，compress.c:807）。</para></summary>
    /// <returns>The offset after the rows read. <para>已读行之后的位置。</para></returns>
    private static int ParseLegacyIndexes(ErofsCompressIndexVector[] vectors, int count, byte[] buffer, int offset)
    {
        for (var i = 0; i < count; i++)
        {
            var row = buffer.AsSpan(offset + (i * LclusterIndexSize), LclusterIndexSize);
            var advise = BinaryPrimitives.ReadUInt16LittleEndian(row);
            vectors[i].ClusterType = (byte)(advise & ZErofsLclusterIndex.LiTypeMask);
            vectors[i].ClusterOfs = BinaryPrimitives.ReadUInt16LittleEndian(row[2..]);
            vectors[i].Value = BinaryPrimitives.ReadUInt32LittleEndian(row[4..]);
        }

        return offset + (count * LclusterIndexSize);
    }

    /// <summary>Packs one group of vectors into the compacted form (<c>write_compacted_indexes()</c>, compress.c:830).
    /// <para>把一组向量打包成紧凑形态（<c>write_compacted_indexes()</c>，compress.c:830）。</para></summary>
    /// <returns>The offset after the pack written. <para>已写出包之后的位置。</para></returns>
    private static int WriteCompactedIndexes(byte[] buffer, ErofsCompressIndexVector[] vectors,
        ref uint address, int destinationSize, int lclusterBits, bool final, ref bool dummyHead,
        bool updateAddress, int output)
    {
        int vectorCount;
        if (destinationSize == 4)
        {
            vectorCount = 2;
        }
        else if (destinationSize == 2 && lclusterBits <= 12)
        {
            vectorCount = VectorCount;
        }
        else
        {
            throw new InvalidOperationException("A compacted pack must be four or two bytes wide.");
        }

        // ilog2(Z_EROFS_LI_D0_CBLKCNT) + 1.
        var loBits = Math.Max(lclusterBits, 12);
        var encodeBits = ((vectorCount * destinationSize * 8) - 32) / vectorCount;
        var blockAddress = address;
        var position = 0;
        for (var i = 0; i < vectorCount; i++)
        {
            uint offset;
            if (vectors[i].ClusterType == ZErofsLclusterIndex.LclusterTypeNonHead)
            {
                var delta0 = (ushort)vectors[i].Value;
                if ((delta0 & ZErofsLclusterIndex.LiD0CblkCnt) != 0)
                {
                    var blockCount = (uint)(delta0 & ~ZErofsLclusterIndex.LiD0CblkCnt);
                    offset = delta0;
                    blockAddress += blockCount;
                    dummyHead = false;
                }
                else if (i + 1 == vectorCount)
                {
                    offset = Math.Min((ushort)(vectors[i].Value >> 16),
                        (ushort)(ZErofsLclusterIndex.LiD0CblkCnt - 1));
                }
                else
                {
                    offset = delta0;
                }
            }
            else
            {
                offset = vectors[i].ClusterOfs;
                if (dummyHead)
                {
                    blockAddress += 1;
                    if (updateAddress)
                    {
                        address = blockAddress;
                    }
                }

                dummyHead = true;
                updateAddress = false;
            }

            var value = ((uint)vectors[i].ClusterType << loBits) | offset;
            var remainder = position & 7;
            var index = output + (position / 8);
            var carry = buffer[index] & ((1 << remainder) - 1);
            buffer[index] = (byte)((value << remainder) | (uint)carry);
            buffer[index + 1] = (byte)(value >> (8 - remainder));
            buffer[index + 2] = (byte)(value >> (16 - remainder));
            position += encodeBits;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(output + (destinationSize * vectorCount) - 4),
            address);
        address = blockAddress;
        _ = final;
        return output + (destinationSize * vectorCount);
    }

    /// <summary>One vector of the compacted pack (<c>struct z_erofs_compressindex_vec</c>).
    /// <para>紧凑包中的一个向量（<c>struct z_erofs_compressindex_vec</c>）。</para></summary>
    private struct ErofsCompressIndexVector
    {
        /// <summary>Block address for a head row, or <c>delta[0] | delta[1] &lt;&lt; 16</c> for a non-head row.
        /// <para>头行的块地址，或 non-head 行的 <c>delta[0] | delta[1] &lt;&lt; 16</c>。</para></summary>
        internal uint Value;

        /// <summary>Logical offset inside the head lcluster (<c>di_clusterofs</c>).
        /// <para>头逻辑簇内的逻辑偏移（<c>di_clusterofs</c>）。</para></summary>
        internal ushort ClusterOfs;

        /// <summary>Lcluster type of the row. <para>该行的逻辑簇类型。</para></summary>
        internal byte ClusterType;
    }

    /// <summary>Floor of the base-two logarithm, or zero for an input below two.
    /// <para>以二为底的对数向下取整；输入小于二时为零。</para></summary>
    private static int Log2OrZero(uint value) => value < 2 ? 0 : BitOperations.Log2(value);

    /// <summary>Number of blocks a byte length needs (<c>BLK_ROUND_UP(sbi, addr)</c>).
    /// <para>一个字节长度所需的块数（<c>BLK_ROUND_UP(sbi, addr)</c>）。</para></summary>
    private static ulong BlockRoundUp(ulong length, ErofsCompressGeometry geometry)
        => (length + (ulong)(geometry.BlockSize - 1)) >> geometry.BlockBits;
}