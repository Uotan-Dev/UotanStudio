using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Formats an empty F2FS image: superblock geometry and feature bits, SIT/NAT initialization, root/quota/lost+found inodes and dentry blocks, checkpoint packs with journals, NAT bits and superblock copies.
/// <para>格式化空 F2FS 镜像：超级块几何与特性位、SIT/NAT 初始化、root/quota/lost+found inode 与目录项块、带日志的 checkpoint 包、NAT 位图与超级块副本。</para>
/// </summary>
/// <remarks>
/// Only the blocks the format stage writes are touched on a fresh zero image; the SSA area and unused main segments stay zero. The stream must start zero-filled
/// at the image region (an empty or newly truncated stream does); the format leaves the stream positioned at the image base so later stages can continue from block 0.
/// <para>在新全零镜像上只写入格式化阶段写入的块；SSA 区与未使用的主区域保持为零。镜像区必须为零填充（空流或新截断的流满足）；
/// 格式化结束后流停在镜像基址，便于后续阶段从块 0 继续。</para>
/// </remarks>
internal static class F2fsMkfsPlanner
{
    private const int CpOffsetCheckpointVer = 0;

    private const int CpOffsetUserBlockCount = 8;

    private const int CpOffsetValidBlockCount = 16;

    private const int CpOffsetRsvdSegmentCount = 24;

    private const int CpOffsetOverprovSegmentCount = 28;

    private const int CpOffsetFreeSegmentCount = 32;

    private const int CpOffsetCurNodeSegno = 36;

    private const int CpOffsetCurNodeBlkoff = 68;

    private const int CpOffsetCurDataSegno = 84;

    private const int CpOffsetCurDataBlkoff = 116;

    private const int CpOffsetCkptFlags = 132;

    private const int CpOffsetPackTotalBlockCount = 136;

    private const int CpOffsetPackStartSum = 140;

    private const int CpOffsetValidNodeCount = 144;

    private const int CpOffsetValidInodeCount = 148;

    private const int CpOffsetNextFreeNid = 152;

    private const int CpOffsetSitVerBitmapBytesize = 156;

    private const int CpOffsetNatVerBitmapBytesize = 160;

    private const int CpOffsetChecksumOffset = 164;

    private const uint CpFlagUmount = 0x0000_0001;

    private const uint CpFlagCompactSum = 0x0000_0004;

    private const uint CpFlagNatBits = 0x0000_0080;

    private const uint CpFlagTrimmed = 0x0000_0100;

    private const uint CpFlagLargeNatBitmap = 0x0000_0400;

    /// <summary>
    /// Formats an empty image into an open seekable stream starting at its current position, returning the resolved layout.
    /// <para>从可定位流的当前位置开始格式化空镜像并返回解析后的布局。</para>
    /// </summary>
    /// <param name="stream">Writable seekable stream; its current position is the image base and the image region must be zero-filled. <para>可写可定位流；当前位置为镜像基址，镜像区域必须为零填充。</para></param>
    /// <param name="configuration">Format inputs. <para>格式化输入。</para></param>
    /// <returns>The resolved layout, suitable for a subsequent tree-loading stage on the same stream.</returns>
    internal static F2fsPlannerLayout Format(Stream stream, F2fsPlannerConfiguration configuration)
        => Format(stream, configuration, out _);

    /// <summary>
    /// Formats an empty image into an open seekable stream starting at its current position and hands back the block device for incremental use.
    /// <para>从可定位流的当前位置开始格式化空镜像，并返回块设备以供增量读写。</para>
    /// </summary>
    internal static F2fsPlannerLayout Format(Stream stream, F2fsPlannerConfiguration configuration, out F2fsPlannerBlockDevice device)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(configuration);
        if (!stream.CanRead || !stream.CanWrite || !stream.CanSeek)
        {
            throw new ArgumentException("F2FS planner image stream must be readable, writable and seekable.", nameof(stream));
        }

        var layout = F2fsPlannerGeometry.Prepare(configuration);
        var baseOffset = stream.Position;
        var hadContent = stream.Length > baseOffset;
        device = new F2fsPlannerBlockDevice(stream, layout.ImageBytes, baseOffset);
        if (hadContent && baseOffset != 0)
        {
            device.FillBlocks(0, device.TotalBlocks, 0);
        }

        FormatCore(device, layout);
        stream.Position = baseOffset;
        return layout;
    }

    /// <summary>
    /// Creates or truncates <paramref name="path"/>, formats the empty image into it and returns the resolved layout.
    /// <para>创建或截断 <paramref name="path"/>，把空镜像格式化写入并返回解析后的布局。</para>
    /// </summary>
    internal static F2fsPlannerLayout Format(string path, F2fsPlannerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(configuration);
        var layout = F2fsPlannerGeometry.Prepare(configuration);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var device = new F2fsPlannerBlockDevice(stream, layout.ImageBytes, 0);
        FormatCore(device, layout);
        device.Flush();
        return layout;
    }

    /// <summary>
    /// Formats an empty image into an existing block device whose size matches the layout, then flushes it.
    /// <para>把空镜像格式化进尺寸与布局匹配的现有块设备，然后刷新。</para>
    /// </summary>
    internal static F2fsPlannerLayout Format(F2fsPlannerBlockDevice device, F2fsPlannerConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(configuration);
        var layout = F2fsPlannerGeometry.Prepare(configuration);
        if (device.TotalBytes != layout.ImageBytes)
        {
            throw new ArgumentException("Block device byte length does not match the configuration.", nameof(device));
        }

        FormatCore(device, layout);
        device.Flush();
        return layout;
    }

    private static void FormatCore(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout)
    {
        InitializeSitArea(device, layout);
        InitializeNatArea(device, layout);
        var writer = new F2fsPlannerMetadataWriter(device, layout);
        CreateRootDirectory(writer);
        WriteCheckpointPack(writer);
        F2fsPlannerSuperblockCodec.WriteCopies(device, layout);
    }

    private static void InitializeSitArea(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout)
    {
        var segments = layout.SegmentCountSit / 2;
        device.FillBlocks(layout.SitBlkaddr, segments * F2fsPlannerConstants.BlocksPerSegment, 0);
    }

    private static void InitializeNatArea(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout)
    {
        var segments = layout.SegmentCountNat / 2;
        for (var index = 0u; index < segments; index++)
        {
            device.FillBlocks(layout.NatBlkaddr + index * 2 * F2fsPlannerConstants.BlocksPerSegment, F2fsPlannerConstants.BlocksPerSegment, 0);
        }
    }

    private static void CreateRootDirectory(F2fsPlannerMetadataWriter writer)
    {
        WriteRootInode(writer);
        for (var qtype = 0; qtype < F2fsPlannerConstants.MaxQuotas; qtype++)
        {
            if (((1u << qtype) & writer.Layout.QuotaBits) == 0)
            {
                continue;
            }

            WriteQuotaInode(writer, qtype);
        }

        if (writer.Layout.LpfIno != 0)
        {
            WriteLostFoundInode(writer);
        }

        var layout = writer.Layout;
        if (!layout.IsReadOnly && !layout.WithAndroid)
        {
            DiscardObsoleteDnode(writer);
        }

        UpdateNatDefault(writer);
    }

    private static void WriteRootInode(F2fsPlannerMetadataWriter writer)
    {
        var layout = writer.Layout;
        var node = new byte[F2fsPlannerConstants.NodeSize];
        F2fsPlannerInodeCodec.InitializeInode(node, layout, F2fsPlannerConstants.RootIno, layout.MkfsTime, F2fsPlannerConstants.ModeRootDirectory);
        if (layout.LpfIno != 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(12), 3);
        }

        var entries = new List<(string Name, uint Ino, byte FileType)>
        {
            (".", F2fsPlannerConstants.RootIno, F2fsPlannerConstants.FileTypeDirectory),
            ("..", F2fsPlannerConstants.RootIno, F2fsPlannerConstants.FileTypeDirectory),
        };
        if (layout.LpfIno != 0)
        {
            entries.Add((F2fsPlannerConstants.LostFoundName, layout.LpfIno, F2fsPlannerConstants.FileTypeDirectory));
        }

        var dentryBlock = F2fsPlannerDentryCodec.BuildBlock(entries);
        var dataBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotData);
        writer.Device.WriteBlock(dataBlock, dentryBlock);
        writer.UpdateSitJournal(F2fsPlannerCursegType.HotData);
        writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotData, F2fsPlannerConstants.RootIno, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(F2fsPlannerInodeCodec.FirstAddressOffset(node)), dataBlock);
        var nodeBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotNode);
        F2fsPlannerInodeCodec.SetNextBlockAddress(node, nodeBlock + 1);
        writer.WriteInode(nodeBlock, node);
        writer.UpdateNatJournal(F2fsPlannerConstants.RootIno, nodeBlock);
        writer.UpdateSitJournal(F2fsPlannerCursegType.HotNode);
        writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotNode, F2fsPlannerConstants.RootIno, 0);
    }

    private static void WriteQuotaInode(F2fsPlannerMetadataWriter writer, int quotaType)
    {
        var layout = writer.Layout;
        var ino = layout.QuotaInodeNumbers[quotaType];
        var node = new byte[F2fsPlannerConstants.NodeSize];
        F2fsPlannerInodeCodec.InitializeInode(node, layout, ino, layout.MkfsTime, F2fsPlannerConstants.ModeQuotaFile);
        BinaryPrimitives.WriteUInt64LittleEndian(node.AsSpan(16), 1024UL * 6);
        BinaryPrimitives.WriteUInt64LittleEndian(node.AsSpan(24), 1 + F2fsPlannerConstants.QuotaDataBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(80), F2fsPlannerConstants.InodeFlagNoAtime | F2fsPlannerConstants.InodeFlagImmutable);
        var nodeBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotNode);
        F2fsPlannerInodeCodec.SetNextBlockAddress(node, nodeBlock + 1);
        var rawId = F2fsPlannerQuotaCodec.RawQuotaId(layout, quotaType);
        var quotaFile = F2fsPlannerQuotaCodec.BuildFile(layout, quotaType, rawId);
        var firstDataBlock = 0u;
        for (var i = 0; i < F2fsPlannerConstants.QuotaDataBlocks; i++)
        {
            var dataBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotData);
            if (i == 0)
            {
                firstDataBlock = dataBlock;
            }

            writer.Device.WriteBlock(dataBlock, quotaFile.AsSpan(i * F2fsPlannerConstants.BlockSize, F2fsPlannerConstants.BlockSize));
            writer.UpdateSitJournal(F2fsPlannerCursegType.HotData);
            writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotData, ino, (ushort)i);
        }

        var addressOffset = F2fsPlannerInodeCodec.FirstAddressOffset(node);
        for (var i = 0; i < F2fsPlannerConstants.QuotaDataBlocks; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(addressOffset + i * 4), firstDataBlock + (uint)i);
        }

        writer.WriteInode(nodeBlock, node);
        writer.UpdateNatJournal(ino, nodeBlock);
        writer.UpdateSitJournal(F2fsPlannerCursegType.HotNode);
        writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotNode, ino, 0);
    }

    private static void WriteLostFoundInode(F2fsPlannerMetadataWriter writer)
    {
        var layout = writer.Layout;
        var node = new byte[F2fsPlannerConstants.NodeSize];
        F2fsPlannerInodeCodec.InitializeInode(node, layout, layout.LpfIno, layout.MkfsTime, F2fsPlannerConstants.ModeLostFound);
        BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(84), F2fsPlannerConstants.RootIno);
        var nameBytes = Encoding.ASCII.GetBytes(F2fsPlannerConstants.LostFoundName);
        BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(88), (uint)nameBytes.Length);
        nameBytes.CopyTo(node.AsSpan(F2fsPlannerConstants.InodeNameOffset));
        var nodeBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotNode);
        F2fsPlannerInodeCodec.SetNextBlockAddress(node, nodeBlock + 1);
        var entries = new List<(string Name, uint Ino, byte FileType)>
        {
            (".", layout.LpfIno, F2fsPlannerConstants.FileTypeDirectory),
            ("..", layout.LpfIno, F2fsPlannerConstants.FileTypeDirectory),
        };
        var dentryBlock = F2fsPlannerDentryCodec.BuildBlock(entries);
        var dataBlock = writer.AllocateBlock(F2fsPlannerCursegType.HotData);
        writer.Device.WriteBlock(dataBlock, dentryBlock);
        writer.UpdateSitJournal(F2fsPlannerCursegType.HotData);
        writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotData, layout.LpfIno, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(node.AsSpan(F2fsPlannerInodeCodec.FirstAddressOffset(node)), dataBlock);
        writer.WriteInode(nodeBlock, node);
        writer.UpdateNatJournal(layout.LpfIno, nodeBlock);
        writer.UpdateSitJournal(F2fsPlannerCursegType.HotNode);
        writer.UpdateSummaryEntry(F2fsPlannerCursegType.HotNode, layout.LpfIno, 0);
    }

    private static void DiscardObsoleteDnode(F2fsPlannerMetadataWriter writer)
    {
        var layout = writer.Layout;
        var device = writer.Device;
        var rawNode = new byte[F2fsPlannerConstants.NodeSize];
        var offset = (ulong)layout.MainBlkaddr + (ulong)writer.CurSeg[(int)F2fsPlannerCursegType.WarmNode] * F2fsPlannerConstants.BlocksPerSegment;
        var endBlkaddr = ((ulong)layout.SegmentCountMain << F2fsPlannerConstants.BlocksPerSegmentBits) + layout.MainBlkaddr;
        var startInodePos = (ulong)layout.MainBlkaddr;
        var lastInodePos = startInodePos + (ulong)writer.CurSeg[(int)F2fsPlannerCursegType.HotNode] * F2fsPlannerConstants.BlocksPerSegment
            + unchecked((uint)(writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdNode] - 1));
        while (true)
        {
            if (offset < layout.MainBlkaddr || offset >= endBlkaddr)
            {
                break;
            }

            device.ReadBlock((uint)offset, rawNode);
            var nextBlkaddr = BinaryPrimitives.ReadUInt32LittleEndian(rawNode.AsSpan(F2fsPlannerConstants.FooterNextBlkaddrOffset));
            rawNode.AsSpan().Clear();
            device.WriteBlock((uint)offset, rawNode);
            offset = nextBlkaddr;
            if (offset >= startInodePos || offset <= lastInodePos)
            {
                break;
            }
        }
    }

    private static void UpdateNatDefault(F2fsPlannerMetadataWriter writer)
    {
        var layout = writer.Layout;
        var natBlock = new byte[F2fsPlannerConstants.BlockSize];
        SetNatEntry(natBlock, F2fsPlannerConstants.NodeIno, F2fsPlannerConstants.NodeIno, 1);
        SetNatEntry(natBlock, F2fsPlannerConstants.MetaIno, F2fsPlannerConstants.MetaIno, 1);
        writer.Device.WriteBlock(layout.NatBlkaddr, natBlock);
    }

    private static void SetNatEntry(Span<byte> natBlock, uint index, uint ino, uint blockAddress)
    {
        var offset = checked((int)index * F2fsPlannerConstants.NatEntrySize);
        natBlock[offset] = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(natBlock[(offset + 1)..], ino);
        BinaryPrimitives.WriteUInt32LittleEndian(natBlock[(offset + 5)..], blockAddress);
    }

    private static void WriteCheckpointPack(F2fsPlannerMetadataWriter writer)
    {
        var layout = writer.Layout;
        var device = writer.Device;
        var checkpoint = new byte[F2fsPlannerConstants.BlockSize];
        var checkpointVersion = layout.Configuration.FakeSeed
            ? F2fsPlannerConstants.FakeSeedCheckpointVersion
            : unchecked((uint)Random.Shared.Next() | 1u);
        var overprovRaw = (uint)(unchecked(layout.UsableSegments - layout.ReservedSegments) * layout.Overprovision / 100.0);
        var overprovSegmentCount = Math.Max(layout.ReservedSegments, overprovRaw) + 6 * F2fsPlannerConstants.SegmentsPerSection;
        if (layout.UsableSegments <= overprovSegmentCount)
        {
            throw new InvalidOperationException("Not enough segments to create an F2FS volume.");
        }

        var usedSegments = layout.IsReadOnly ? 2u : 6u;

        var validBlockCount = (ulong)(writer.CurSegOffset[(int)F2fsPlannerCursegType.HotNode]
            + writer.CurSegOffset[(int)F2fsPlannerCursegType.HotData]
            + writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdNode]
            + writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdData]);
        var validNodeCount = writer.CurSegOffset[(int)F2fsPlannerCursegType.HotNode] + writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdNode];
        var curNodeSegno = new uint[8];
        var curDataSegno = new uint[8];
        var curNodeBlkoff = new ushort[8];
        var curDataBlkoff = new ushort[8];
        for (var i = 0; i < 8; i++)
        {
            curNodeSegno[i] = uint.MaxValue;
            curDataSegno[i] = uint.MaxValue;
        }

        for (var i = 0; i < 3; i++)
        {
            curNodeSegno[i] = writer.CurSeg[(int)F2fsPlannerCursegType.HotNode + i];
            curDataSegno[i] = writer.CurSeg[(int)F2fsPlannerCursegType.HotData + i];
        }

        curNodeBlkoff[0] = (ushort)writer.CurSegOffset[(int)F2fsPlannerCursegType.HotNode];
        curNodeBlkoff[2] = (ushort)writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdNode];
        curDataBlkoff[0] = (ushort)writer.CurSegOffset[(int)F2fsPlannerCursegType.HotData];
        curDataBlkoff[2] = (ushort)writer.CurSegOffset[(int)F2fsPlannerCursegType.ColdData];
        var cpPackTotalBlockCount = 6 + layout.CpPayload;
        var natBitsBytes = unchecked(layout.SegmentCountNat << F2fsPlannerConstants.NatBitsBytesShift);
        var natBitsBlocks = unchecked(((natBitsBytes << 1) + 8 + F2fsPlannerConstants.BlockSize - 1) >> F2fsPlannerConstants.BlockSizeBits);
        var flags = CpFlagUmount | CpFlagCompactSum;
        if ((layout.DisabledFeature & 1) == 0 && cpPackTotalBlockCount <= (1u << F2fsPlannerConstants.BlocksPerSegmentBits) - natBitsBlocks)
        {
            flags |= CpFlagNatBits;
        }

        if (layout.Trimmed)
        {
            flags |= CpFlagTrimmed;
        }

        if (layout.LargeNatBitmap)
        {
            flags |= CpFlagLargeNatBitmap;
        }

        var checksumOffset = (uint)(layout.LargeNatBitmap ? F2fsPlannerConstants.CheckpointMinimumChecksumOffset : F2fsPlannerConstants.CheckpointChecksumOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(checkpoint.AsSpan(CpOffsetCheckpointVer), checkpointVersion);
        BinaryPrimitives.WriteUInt64LittleEndian(checkpoint.AsSpan(CpOffsetUserBlockCount), (ulong)(layout.UsableSegments - overprovSegmentCount) * F2fsPlannerConstants.BlocksPerSegment);
        BinaryPrimitives.WriteUInt64LittleEndian(checkpoint.AsSpan(CpOffsetValidBlockCount), validBlockCount);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetRsvdSegmentCount), layout.ReservedSegments);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetOverprovSegmentCount), overprovSegmentCount);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetFreeSegmentCount), layout.UsableSegments - usedSegments);
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetCurNodeSegno + i * 4), curNodeSegno[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(checkpoint.AsSpan(CpOffsetCurNodeBlkoff + i * 2), curNodeBlkoff[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetCurDataSegno + i * 4), curDataSegno[i]);
            BinaryPrimitives.WriteUInt16LittleEndian(checkpoint.AsSpan(CpOffsetCurDataBlkoff + i * 2), curDataBlkoff[i]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetCkptFlags), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetPackTotalBlockCount), cpPackTotalBlockCount);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetPackStartSum), 1 + layout.CpPayload);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetValidNodeCount), validNodeCount);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetValidInodeCount), validNodeCount);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetNextFreeNid), layout.NextFreeNid);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetSitVerBitmapBytesize), layout.SitVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetNatVerBitmapBytesize), layout.NatVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan(CpOffsetChecksumOffset), checksumOffset);
        var crc = F2fsPlannerChecksum.CheckpointChecksum(checkpoint);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint.AsSpan((int)checksumOffset), crc);
        var pack1Start = layout.Segment0Blkaddr;
        device.WriteBlock(pack1Start, checkpoint);
        for (var i = 0u; i < layout.CpPayload; i++)
        {
            device.FillBlocks(pack1Start + 1 + i, 1, 0);
        }

        var nextBlock = pack1Start + 1 + layout.CpPayload;
        var natJournal = F2fsPlannerSummaryCodec.BuildNatJournalBytes(writer.NatJournal);
        F2fsPlannerSitJournalEntry[] sitEntries;
        if (layout.IsReadOnly)
        {
            sitEntries = new F2fsPlannerSitJournalEntry[2];
            var dataSnapshot = new F2fsPlannerSitJournalEntry { SegNo = curDataSegno[0] };
            dataSnapshot.Entry.VBlocks = writer.SitJournal[0].Entry.VBlocks;
            writer.SitJournal[0].Entry.ValidMap.CopyTo(dataSnapshot.Entry.ValidMap, 0);
            dataSnapshot.Entry.Mtime = writer.SitJournal[0].Entry.Mtime;
            sitEntries[0] = dataSnapshot;

            var nodeSnapshot = new F2fsPlannerSitJournalEntry { SegNo = curNodeSegno[0] };
            var nodeVBlocks = writer.SitJournal[1].Entry.VBlocks;
            nodeSnapshot.Entry.VBlocks = (ushort)(nodeVBlocks | (nodeVBlocks | (3 << 10)));
            writer.SitJournal[1].Entry.ValidMap.CopyTo(nodeSnapshot.Entry.ValidMap, 0);
            nodeSnapshot.Entry.Mtime = writer.SitJournal[1].Entry.Mtime;
            sitEntries[1] = nodeSnapshot;
        }
        else
        {
            sitEntries = new F2fsPlannerSitJournalEntry[F2fsPlannerConstants.NrCursegTypes];
            for (var i = 0; i < F2fsPlannerConstants.NrCursegTypes; i++)
            {
                var snapshot = new F2fsPlannerSitJournalEntry
                {
                    SegNo = i < F2fsPlannerConstants.NrCursegDataTypes ? curDataSegno[i] : curNodeSegno[i - F2fsPlannerConstants.NrCursegDataTypes],
                };
                snapshot.Entry.VBlocks = (ushort)(writer.SitJournal[i].Entry.VBlocks | (i << 10));
                writer.SitJournal[i].Entry.ValidMap.CopyTo(snapshot.Entry.ValidMap, 0);
                snapshot.Entry.Mtime = writer.SitJournal[i].Entry.Mtime;
                sitEntries[i] = snapshot;
            }
        }

        var sitJournal = F2fsPlannerSummaryCodec.BuildSitJournalBytes(sitEntries);
        device.WriteBlock(nextBlock++, F2fsPlannerSummaryCodec.BuildCompactDataSummaryBlock(
            natJournal, sitJournal, writer.Summaries[(int)F2fsPlannerCursegType.HotData]));
        device.WriteBlock(nextBlock++, F2fsPlannerSummaryCodec.BuildSummaryBlock(
            writer.Summaries[(int)F2fsPlannerCursegType.HotNode], ReadOnlySpan<byte>.Empty, F2fsPlannerSummaryCodec.SummaryTypeNode));
        device.WriteBlock(nextBlock++, F2fsPlannerSummaryCodec.BuildSummaryBlock(
            ReadOnlySpan<F2fsPlannerSummaryEntry>.Empty, ReadOnlySpan<byte>.Empty, F2fsPlannerSummaryCodec.SummaryTypeNode));
        device.WriteBlock(nextBlock++, F2fsPlannerSummaryCodec.BuildSummaryBlock(
            writer.Summaries[(int)F2fsPlannerCursegType.ColdNode], ReadOnlySpan<byte>.Empty, F2fsPlannerSummaryCodec.SummaryTypeNode));
        device.WriteBlock(nextBlock++, checkpoint);
        if ((flags & CpFlagNatBits) != 0)
        {
            var natBits = new byte[checked((int)(natBitsBlocks * F2fsPlannerConstants.BlockSize))];
            BinaryPrimitives.WriteUInt64LittleEndian(natBits, F2fsPlannerChecksum.GetCheckpointCrcValue(checkpoint));
            if (natBitsBytes != 0)
            {
                var emptyOffset = 8 + (int)natBitsBytes;
                natBits.AsSpan(emptyOffset, (int)natBitsBytes).Fill(0xFF);
                natBits[emptyOffset] &= 0xFE;
            }

            var natBitsStart = layout.Segment0Blkaddr + F2fsPlannerConstants.BlocksPerSegment - natBitsBlocks;
            for (var i = 0u; i < natBitsBlocks; i++)
            {
                device.WriteBlock(natBitsStart + i, natBits.AsSpan((int)(i * F2fsPlannerConstants.BlockSize), F2fsPlannerConstants.BlockSize));
            }
        }

        var checkpoint2 = (byte[])checkpoint.Clone();
        BinaryPrimitives.WriteUInt64LittleEndian(checkpoint2.AsSpan(CpOffsetCheckpointVer), 0);
        var crc2 = F2fsPlannerChecksum.CheckpointChecksum(checkpoint2);
        BinaryPrimitives.WriteUInt32LittleEndian(checkpoint2.AsSpan((int)checksumOffset), crc2);
        var pack2Start = layout.Segment0Blkaddr + F2fsPlannerConstants.BlocksPerSegment;
        device.WriteBlock(pack2Start, checkpoint2);
        for (var i = 0u; i < layout.CpPayload; i++)
        {
            device.FillBlocks(pack2Start + 1 + i, 1, 0);
        }

        device.WriteBlock(pack2Start + cpPackTotalBlockCount - 1, checkpoint2);
    }
}