using System.Buffers.Binary;
using UotanStudio.FileSystem.F2fs.Models;
using UotanStudio.FileSystem.F2fs.Planner;

namespace UotanStudio.FileSystem.F2fs.Maintenance;

internal sealed record F2fsRebuildResult(long ImageBytes, uint SegmentCountMain, int MovedBlocks, int ReclaimedSegments,
    F2fsPlannerLayout Layout);

internal static class F2fsMaintenanceRebuilder
{
    internal static F2fsPlannerLayout PrepareLayout(F2fsMaintenanceVolume sourceVolume, long targetSizeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targetSizeBytes);
        if (targetSizeBytes % F2fsMaintenanceConstants.BlockSize != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(targetSizeBytes), "F2FS image size must be a multiple of 4096 bytes.");
        }

        if ((ulong)targetSizeBytes > (ulong)F2fsPlannerConstants.MaximumDeviceBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(targetSizeBytes), "F2FS image size must not exceed 16 TiB.");
        }

        var geometry = sourceVolume.Geometry!;
        var sb = geometry.Superblock;
        var root = sourceVolume.TryReadNatEntry(sb.RootIno, out var rootNat) && rootNat.BlockAddress != 0
            ? sourceVolume.ReadBlockBytes(rootNat.BlockAddress)
            : new byte[F2fsMaintenanceConstants.NodeSize];
        var config = new F2fsPlannerConfiguration
        {
            DeviceSizeBytes = (ulong)targetSizeBytes,
            VolumeLabel = sb.VolumeName,
            Uuid = new Guid(sb.Uuid, bigEndian: true),
            FixedTime = 0,
            FakeSeed = true,
            RootUid = root.Length >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(4)) : 0u,
            RootGid = root.Length >= 12 ? BinaryPrimitives.ReadUInt32LittleEndian(root.AsSpan(8)) : 0u,
            Features = (F2fsPlannerFeature)sb.Feature,
            Encoding = sb.Encoding,
            EncodingFlags = sb.EncodingFlags,
            OverprovisionPercent = 0,
            LargeNatBitmap = (sourceVolume.Checkpoint!.CkptFlags & F2fsMaintenanceConstants.FlagLargeNatBitmap) != 0,
            Trimmed = (sourceVolume.Checkpoint.CkptFlags & F2fsMaintenanceConstants.FlagTrimmed) != 0,
            Version = string.Empty,
            AndroidDefaults = false,
            WithAndroid = false,
        };
        F2fsPlannerLayout layout;
        try
        {
            layout = F2fsPlannerGeometry.Prepare(config);
        }
        catch (InvalidOperationException ex)
        {
            throw new F2fsPlannerCapacityExceededException($"Target image size {targetSizeBytes} is not sufficient for F2FS geometry: {ex.Message}");
        }

        if (layout.ImageBytes != (ulong)targetSizeBytes)
        {
            throw new F2fsPlannerCapacityExceededException($"Target image size {targetSizeBytes} does not form a complete F2FS layout.");
        }

        return layout;
    }

    internal static long FindMinimalLayoutSize(F2fsMaintenanceVolume sourceVolume, int dataBlocks, int nodeBlocks,
        ulong compressedExtra, CancellationToken cancellationToken)
    {
        var geometry = sourceVolume.Geometry!;
        var readOnly = (geometry.Superblock.Feature & 0x4000) != 0;
        var zoneAlign = readOnly ? 2L * F2fsMaintenanceConstants.BlockSize : F2fsMaintenanceConstants.SegmentSize;
        var segmentSize = F2fsMaintenanceConstants.SegmentSize;
        var validBlocks = (ulong)(dataBlocks + nodeBlocks) + compressedExtra;
        var usedSegments = (uint)((dataBlocks + 511) / 512 + (nodeBlocks + 511) / 512);
        var minimumSegments = Math.Max((uint)F2fsPlannerConstants.F2fsMinSegments, usedSegments + 6);
        for (uint segmentCount = minimumSegments; segmentCount <= 1_000_000; segmentCount++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var size = checked(zoneAlign + (long)segmentCount * segmentSize);
            if (size > (long)F2fsPlannerConstants.MaximumDeviceBytes)
            {
                break;
            }

            F2fsPlannerLayout layout;
            try
            {
                layout = PrepareLayout(sourceVolume, size);
            }
            catch (Exception ex) when (ex is F2fsPlannerCapacityExceededException or InvalidOperationException or ArgumentOutOfRangeException)
            {
                continue;
            }

            if (layout.SegmentCountMain < usedSegments + 6)
            {
                continue;
            }

            var overprovRaw = (uint)((layout.UsableSegments - layout.ReservedSegments) * layout.Overprovision / 100.0);
            var overprovSegments = Math.Max(layout.ReservedSegments, overprovRaw) + 6u;
            if (layout.UsableSegments <= overprovSegments)
            {
                continue;
            }

            var userBlocks = (ulong)(layout.UsableSegments - overprovSegments) * 512UL;
            if (userBlocks < validBlocks)
            {
                continue;
            }

            return size;
        }

        throw new F2fsPlannerCapacityExceededException("No feasible minimal F2FS image size was found.");
    }

    internal static F2fsRebuildResult Rebuild(F2fsMaintenanceVolume sourceVolume, F2fsScanModel model, Stream destination,
        long targetSizeBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceVolume);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(destination);
        var layout = PrepareLayout(sourceVolume, targetSizeBytes);
        if (layout.SegmentCountMain <= 6)
        {
            throw new F2fsPlannerCapacityExceededException("Target image has too few main segments for F2FS current segments.");
        }

        var dataBlocks = model.Blocks.Values.Count(static use => !use.IsNode);
        var nodeBlocks = model.Blocks.Values.Count(static use => use.IsNode);
        var overprovRaw = (uint)((layout.UsableSegments - layout.ReservedSegments) * layout.Overprovision / 100.0);
        var overprovSegments = Math.Max(layout.ReservedSegments, overprovRaw) + 6u;
        if (layout.UsableSegments <= overprovSegments)
        {
            throw new F2fsPlannerCapacityExceededException("Target image has no usable blocks after overprovision.");
        }

        var compressedExtra = model.CompressedBlockExtra;
        var validBlocks = (ulong)(dataBlocks + nodeBlocks) + compressedExtra;
        var userBlocks = (ulong)(layout.UsableSegments - overprovSegments) * 512UL;
        if (validBlocks > userBlocks)
        {
            throw new F2fsPlannerCapacityExceededException(
                $"Target image holds {userBlocks} user blocks but {validBlocks} live blocks are required.");
        }

        var segmentCountMain = layout.SegmentCountMain;
        var allocationLimit = segmentCountMain - 6;
        var dataSegment = 0u;
        var dataOffset = 0;
        var nodeSegment = allocationLimit - 1;
        var nodeOffset = 0;
        destination.SetLength(checked((long)layout.ImageBytes));
        destination.Position = 0;
        var device = new F2fsPlannerBlockDevice(destination, layout.ImageBytes, 0);
        var zeroBlock = new byte[F2fsMaintenanceConstants.BlockSize];

        uint AllocateData()
        {
            if (dataSegment >= allocationLimit)
            {
                throw new F2fsPlannerCapacityExceededException("Target image has no free data segments for the live data blocks.");
            }

            var address = checked(layout.MainBlkaddr + dataSegment * (uint)F2fsMaintenanceConstants.BlocksPerSegment + (uint)dataOffset);
            dataOffset++;
            if (dataOffset == F2fsMaintenanceConstants.BlocksPerSegment)
            {
                dataOffset = 0;
                dataSegment++;
            }

            return address;
        }

        var minNodeSegment = dataOffset > 0 ? dataSegment + 1 : dataSegment;
        if (nodeSegment < minNodeSegment)
        {
            throw new F2fsPlannerCapacityExceededException("Target image has no free node segments for the live node blocks.");
        }

        uint AllocateNode()
        {
            if (nodeSegment < minNodeSegment)
            {
                throw new F2fsPlannerCapacityExceededException("Target image has no free node segments for the live node blocks.");
            }

            var address = checked(layout.MainBlkaddr + nodeSegment * (uint)F2fsMaintenanceConstants.BlocksPerSegment + (uint)nodeOffset);
            nodeOffset++;
            if (nodeOffset == F2fsMaintenanceConstants.BlocksPerSegment)
            {
                nodeOffset = 0;
                nodeSegment--;
            }

            return address;
        }

        var dataMap = new Dictionary<uint, uint>(dataBlocks);
        var newBlocks = new Dictionary<uint, F2fsLiveBlockUse>(dataBlocks + nodeBlocks);
        foreach (var use in model.Blocks.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (use.IsNode)
            {
                continue;
            }

            var oldBlock = sourceVolume.ReadBlockBytes(use.BlockAddress);
            var newAddress = AllocateData();
            device.WriteBlock(newAddress, oldBlock);
            dataMap[use.BlockAddress] = newAddress;
            newBlocks[newAddress] = new F2fsLiveBlockUse
            {
                BlockAddress = newAddress,
                SummaryNid = use.SummaryNid,
                SummaryVersion = use.SummaryVersion,
                SummaryOfs = use.SummaryOfs,
                IsNode = false,
                OwnerInode = use.OwnerInode,
            };
        }

        var nodeMap = new Dictionary<uint, uint>(nodeBlocks);
        foreach (var node in model.Nodes.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var newAddress = AllocateNode();
            nodeMap[node.Nid] = newAddress;
            newBlocks[newAddress] = new F2fsLiveBlockUse
            {
                BlockAddress = newAddress,
                SummaryNid = node.Nid,
                SummaryVersion = node.NatVersion,
                SummaryOfs = 0,
                IsNode = true,
                OwnerInode = node.OwnerInode,
            };
        }

        var feature = layout.FeatureWord;
        var checksumSeed = (feature & 0x0020) != 0
            ? F2fsPlannerChecksum.Crc32(0xFFFFFFFFu, layout.Uuid)
            : 0u;
        foreach (var node in model.Nodes.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = sourceVolume.ReadBlockBytes(node.BlockAddress);
            switch (node.Role)
            {
                case F2fsNodeRole.Inode:
                    {
                        var live = model.Inodes[node.Nid];
                        var inode = live.Inode;
                        var addressBase = 360 + Math.Max(0, inode.ExtraIsizeWords) * 4;
                        var addressCount = Math.Max(0, inode.AddressCount);
                        for (var i = 0; i < addressCount; i++)
                        {
                            var offset = addressBase + i * 4;
                            var oldAddress = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(offset));
                            if (dataMap.TryGetValue(oldAddress, out var newAddress))
                            {
                                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(offset), newAddress);
                            }
                        }

                        var extent = inode.Extent;
                        if (extent.Len > 0 && dataMap.TryGetValue(extent.Blk, out var newExtentBlock))
                        {
                            var contiguous = extent.Len <= 4_000_000u && (ulong)newExtentBlock + extent.Len <= uint.MaxValue;
                            if (contiguous)
                            {
                                for (var i = 0u; i < extent.Len; i++)
                                {
                                    if (!dataMap.TryGetValue(extent.Blk + i, out var newRunBlock)
                                        || newRunBlock != newExtentBlock + i)
                                    {
                                        contiguous = false;
                                        break;
                                    }
                                }
                            }

                            if (contiguous)
                            {
                                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(348), extent.Fofs);
                                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(352), newExtentBlock);
                                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(356), extent.Len);
                            }
                            else
                            {
                                page.AsSpan(348, 12).Clear();
                            }
                        }
                        else if (extent.Len > 0)
                        {
                            page.AsSpan(348, 12).Clear();
                        }

                        if ((feature & 0x0020) != 0)
                        {
                            var checksum = F2fsPlannerChecksum.InodeChecksum(checksumSeed, page);
                            BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(368), checksum);
                        }

                        break;
                    }
                case F2fsNodeRole.Direct:
                    {
                        var owner = model.Inodes[node.OwnerInode];
                        var addressesPerNode = Math.Min(F2fsNode.AddrsPerBlock, Math.Max(0, owner.Inode.DataAddressesPerNode));
                        for (var i = 0; i < addressesPerNode; i++)
                        {
                            var offset = i * 4;
                            var oldAddress = BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(offset));
                            if (dataMap.TryGetValue(oldAddress, out var newAddress))
                            {
                                BinaryPrimitives.WriteUInt32LittleEndian(page.AsSpan(offset), newAddress);
                            }
                        }

                        break;
                    }
            }

            device.WriteBlock(nodeMap[node.Nid], page);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var newSegments = new F2fsMaintenanceSegment[segmentCountMain];
        for (var i = 0; i < segmentCountMain; i++)
        {
            newSegments[i] = new F2fsMaintenanceSegment { Type = 0, ValidBlocks = 0 };
        }

        foreach (var use in newBlocks.Values)
        {
            var relative = use.BlockAddress - layout.MainBlkaddr;
            var segno = relative / (uint)F2fsMaintenanceConstants.BlocksPerSegment;
            var offset = (int)(relative % (uint)F2fsMaintenanceConstants.BlocksPerSegment);
            var segment = newSegments[segno];
            if (segment.IsValidBlock(offset))
            {
                continue;
            }

            F2fsMaintenanceConstants.SetMsbBit(offset, segment.ValidMap);
            segment.ValidBlocks++;
            segment.Type = use.IsNode ? (byte)3 : (byte)0;
        }

        var curDataSegno = new uint[3];
        var curNodeSegno = new uint[3];
        var curDataBlkoff = new ushort[3];
        var curNodeBlkoff = new ushort[3];
        var curSegments = new HashSet<uint>();
        for (var type = 0; type < 6; type++)
        {
            var segno = segmentCountMain - 6 + (uint)type;
            newSegments[segno].Type = (byte)type;
            newSegments[segno].ValidBlocks = 0;
            newSegments[segno].ValidMap.AsSpan().Clear();
            curSegments.Add(segno);
            if (type < 3)
            {
                curDataSegno[type] = segno;
            }
            else
            {
                curNodeSegno[type - 3] = segno;
            }
        }

        var usedSegments = 0;
        for (var i = 0; i < segmentCountMain; i++)
        {
            if (newSegments[i].ValidBlocks > 0)
            {
                usedSegments++;
            }
        }

        var freeSegments = checked((uint)(segmentCountMain - usedSegments - 6));
        var oldImageSize = sourceVolume.ImageLength;
        var reclaimedSegments = 0;
        if ((ulong)oldImageSize == layout.ImageBytes)
        {
            var oldSegments = sourceVolume.Segments;
            var oldUsed = 0;
            for (var i = 0; i < oldSegments.Length; i++)
            {
                if (oldSegments[i].ValidBlocks > 0)
                {
                    oldUsed++;
                }
            }

            reclaimedSegments = Math.Max(0, oldUsed - usedSegments);
        }

        WriteSit(device, layout, newSegments, cancellationToken);
        WriteNat(device, layout, model, nodeMap, sourceVolume, cancellationToken);
        WriteSsa(device, layout, newSegments, curSegments, newBlocks, cancellationToken);
        WriteCheckpoint(device, layout, sourceVolume, newSegments, curSegments, freeSegments, newBlocks, compressedExtra,
            curDataSegno, curDataBlkoff, curNodeSegno, curNodeBlkoff, cancellationToken);
        WriteSuperblock(device, layout, sourceVolume);
        device.Flush();
        destination.Position = 0;
        return new F2fsRebuildResult(checked((long)layout.ImageBytes), layout.SegmentCountMain,
            dataBlocks + nodeBlocks, reclaimedSegments, layout);
    }

    private static void WriteSit(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout,
        F2fsMaintenanceSegment[] segments, CancellationToken cancellationToken)
    {
        var blocksPerCopy = (layout.SegmentCountSit / 2) * F2fsPlannerConstants.BlocksPerSegment;
        for (var blockOffset = 0u; blockOffset < blocksPerCopy; blockOffset++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = new byte[F2fsMaintenanceConstants.BlockSize];
            var any = false;
            var first = (ulong)blockOffset * F2fsMaintenanceConstants.SitEntryPerBlock;
            for (var slot = 0; slot < F2fsMaintenanceConstants.SitEntryPerBlock; slot++)
            {
                var segno = first + (ulong)slot;
                if (segno >= (ulong)segments.Length)
                {
                    break;
                }

                var segment = segments[segno];
                if (segment.ValidBlocks == 0 && segment.Type == 0)
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.SitEntrySize;
                BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(offset),
                    (ushort)(segment.ValidBlocks | (segment.Type << 10)));
                segment.ValidMap.CopyTo(block.AsSpan(offset + 2));
                BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(offset + 66), segment.ModificationTimestamp);
                any = true;
            }

            if (any)
            {
                device.WriteBlock(layout.SitBlkaddr + blockOffset, block);
            }
        }
    }

    private static void WriteNat(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout, F2fsScanModel model,
        Dictionary<uint, uint> nodeMap, F2fsMaintenanceVolume sourceVolume, CancellationToken cancellationToken)
    {
        var blocksPerCopy = (layout.SegmentCountNat / 2) * F2fsPlannerConstants.BlocksPerSegment;
        for (var blockOffset = 0u; blockOffset < blocksPerCopy; blockOffset++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = new byte[F2fsMaintenanceConstants.BlockSize];
            var any = false;
            if (blockOffset == 0)
            {
                for (var reserved = 1u; reserved < 3u; reserved++)
                {
                    if (sourceVolume.TryReadNatEntry(reserved, out var reservedEntry) && reservedEntry.BlockAddress != 0)
                    {
                        var offset = (int)reserved * F2fsMaintenanceConstants.NatEntrySize;
                        block[offset] = reservedEntry.Version;
                        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 1), reservedEntry.Ino);
                        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 5), reservedEntry.BlockAddress);
                        any = true;
                    }
                }
            }

            var baseNid = (ulong)blockOffset * F2fsMaintenanceConstants.NatEntryPerBlock;
            for (var slot = 0; slot < F2fsMaintenanceConstants.NatEntryPerBlock; slot++)
            {
                var nid = baseNid + (ulong)slot;
                if (nid < 3 || !nodeMap.TryGetValue((uint)nid, out var newBlock)
                    || !model.Nodes.TryGetValue((uint)nid, out var node))
                {
                    continue;
                }

                var offset = slot * F2fsMaintenanceConstants.NatEntrySize;
                block[offset] = node.NatVersion;
                var ino = node.Role == F2fsNodeRole.Inode ? node.Nid : node.OwnerInode;
                BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 1), ino);
                BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset + 5), newBlock);
                any = true;
            }

            if (any)
            {
                var segmentOffset = blockOffset / (uint)F2fsPlannerConstants.BlocksPerSegment;
                var inSegment = blockOffset % (uint)F2fsPlannerConstants.BlocksPerSegment;
                var address = layout.NatBlkaddr
                    + (segmentOffset * (uint)F2fsPlannerConstants.BlocksPerSegment * 2) + inSegment;
                device.WriteBlock(address, block);
            }
        }
    }

    private static void WriteSsa(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout,
        F2fsMaintenanceSegment[] segments, HashSet<uint> curSegments, Dictionary<uint, F2fsLiveBlockUse> blocks,
        CancellationToken cancellationToken)
    {
        if (layout.IsReadOnly && layout.SegmentCountSsa == 0)
        {
            return;
        }

        for (var segno = 0u; segno < (uint)segments.Length; segno++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segment = segments[segno];
            if (segment.ValidBlocks == 0 && !curSegments.Contains(segno))
            {
                continue;
            }

            var summary = new byte[F2fsMaintenanceConstants.BlockSize];
            summary[F2fsMaintenanceConstants.BlockSize - F2fsMaintenanceConstants.SummaryFooterSize] =
                segment.Type >= 3 ? F2fsPlannerSummaryCodec.SummaryTypeNode : F2fsPlannerSummaryCodec.SummaryTypeData;
            for (var offset = 0; offset < F2fsMaintenanceConstants.BlocksPerSegment; offset++)
            {
                if (!segment.IsValidBlock(offset))
                {
                    continue;
                }

                var blockAddress = checked(layout.MainBlkaddr
                    + segno * (uint)F2fsMaintenanceConstants.BlocksPerSegment + (uint)offset);
                if (!blocks.TryGetValue(blockAddress, out var use))
                {
                    continue;
                }

                var entryOffset = offset * 7;
                BinaryPrimitives.WriteUInt32LittleEndian(summary.AsSpan(entryOffset), use.SummaryNid);
                summary[entryOffset + 4] = use.SummaryVersion;
                BinaryPrimitives.WriteUInt16LittleEndian(summary.AsSpan(entryOffset + 5), (ushort)use.SummaryOfs);
            }

            device.WriteBlock(layout.SsaBlkaddr + segno, summary);
        }
    }

    private static void WriteCheckpoint(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout,
        F2fsMaintenanceVolume sourceVolume, F2fsMaintenanceSegment[] segments, HashSet<uint> curSegments,
        uint freeSegments, Dictionary<uint, F2fsLiveBlockUse> blocks, ulong compressedExtra, uint[] curDataSegno,
        ushort[] curDataBlkoff, uint[] curNodeSegno, ushort[] curNodeBlkoff, CancellationToken cancellationToken)
    {
        var cp = sourceVolume.Checkpoint!;
        var cpPayload = layout.CpPayload;
        var overprovRaw = (uint)((layout.UsableSegments - layout.ReservedSegments) * layout.Overprovision / 100.0);
        var overprovSegments = Math.Max(layout.ReservedSegments, overprovRaw) + 6u;
        var userBlocks = checked((ulong)(layout.UsableSegments - overprovSegments) * (ulong)F2fsMaintenanceConstants.BlocksPerSegment);
        var validBlocks = (ulong)blocks.Count + compressedExtra;
        var validNodes = (uint)blocks.Values.Count(static use => use.IsNode);
        var maxInode = 0u;
        foreach (var inode in blocks.Values)
        {
            if (UseIsInode(inode, out var inodeNid) && inodeNid > maxInode)
            {
                maxInode = inodeNid;
            }
        }

        var nextFree = maxInode + 1;
        if (nextFree < 4)
        {
            nextFree = 4;
        }

        var maxNid = (ulong)(layout.SegmentCountNat / 2) * (ulong)F2fsPlannerConstants.BlocksPerSegment * F2fsMaintenanceConstants.NatEntryPerBlock;
        if (layout.SegmentCountMain > 0 && nextFree >= maxNid)
        {
            nextFree = 3;
        }

        var totalBlocks = 8 + cpPayload;
        var header = new byte[F2fsMaintenanceConstants.BlockSize];
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCheckpointVer), cp.CheckpointVer);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetUserBlockCount), userBlocks);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidBlockCount), validBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetRsvdSegmentCount), layout.ReservedSegments);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetOverprovSegmentCount), overprovSegments);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetFreeSegmentCount), freeSegments);
        for (var i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurDataSegno + i * 4),
                i < 3 ? curDataSegno[i] : uint.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurDataBlkoff + i * 2),
                i < 3 ? curDataBlkoff[i] : (ushort)0);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurNodeSegno + i * 4),
                i < 3 ? curNodeSegno[i] : uint.MaxValue);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetCurNodeBlkoff + i * 2),
                i < 3 ? curNodeBlkoff[i] : (ushort)0);
        }

        var flags = F2fsMaintenanceConstants.FlagUnmount;
        if (layout.Trimmed)
        {
            flags |= F2fsMaintenanceConstants.FlagTrimmed;
        }

        if (layout.LargeNatBitmap)
        {
            flags |= F2fsMaintenanceConstants.FlagLargeNatBitmap;
        }

        var checksumOffset = layout.LargeNatBitmap
            ? F2fsMaintenanceConstants.CpOffsetVersionBitmap
            : F2fsMaintenanceConstants.BlockSize - 4;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetFlags), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackTotalBlockCount), (uint)totalBlocks);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetPackStartSum), 1 + cpPayload);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidNodeCount), validNodes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetValidInodeCount),
            (uint)blocks.Values.Count(static use => use.IsNode && use.SummaryNid == use.OwnerInode && use.OwnerInode != 0));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetNextFreeNid), nextFree);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetSitVerBitmapBytesize), layout.SitVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetNatVerBitmapBytesize), layout.NatVersionBitmapBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetChecksumOffset), (uint)checksumOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(header.AsSpan(F2fsMaintenanceConstants.CpOffsetElapsedTime), cp.ElapsedTime);
        var checksum = F2fsPlannerChecksum.CheckpointChecksum(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(checksumOffset), checksum);
        var zero = new byte[F2fsMaintenanceConstants.BlockSize];
        for (var pack = 0; pack < 2; pack++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var start = (ulong)layout.CpBlkaddr + (ulong)(pack * F2fsMaintenanceConstants.BlocksPerSegment);
            device.WriteBlock((uint)start, header);
            for (var i = 0u; i < cpPayload; i++)
            {
                device.WriteBlock((uint)(start + 1 + i), zero);
            }

            var summaryStart = (uint)(start + 1 + cpPayload);
            for (var type = 0; type < 6; type++)
            {
                var summary = new byte[F2fsMaintenanceConstants.BlockSize];
                summary[F2fsMaintenanceConstants.BlockSize - F2fsMaintenanceConstants.SummaryFooterSize] =
                    type < 3 ? F2fsPlannerSummaryCodec.SummaryTypeData : F2fsPlannerSummaryCodec.SummaryTypeNode;
                device.WriteBlock(summaryStart + (uint)type, summary);
            }

            device.WriteBlock(summaryStart + 6, header);
        }
    }

    private static bool UseIsInode(F2fsLiveBlockUse use, out uint inode)
    {
        inode = 0;
        if (!use.IsNode || use.SummaryNid != use.OwnerInode)
        {
            return false;
        }

        inode = use.SummaryNid;
        return true;
    }

    private static void WriteSuperblock(F2fsPlannerBlockDevice device, F2fsPlannerLayout layout,
        F2fsMaintenanceVolume sourceVolume)
    {
        var region = (byte[])sourceVolume.Geometry!.SuperblockBytes.Clone();
        BinaryPrimitives.WriteUInt64LittleEndian(region.AsSpan(36), layout.BlockCount);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(44), layout.SectionCount);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(48), layout.SegmentCount);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(52), layout.SegmentCountCkpt);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(56), layout.SegmentCountSit);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(60), layout.SegmentCountNat);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(64), layout.SegmentCountSsa);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(68), layout.SegmentCountMain);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(72), layout.Segment0Blkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(76), layout.CpBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(80), layout.SitBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(84), layout.NatBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(88), layout.SsaBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(92), layout.MainBlkaddr);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(1664), layout.CpPayload);
        BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(32), layout.ChecksumOffset);
        var storedCrc = BinaryPrimitives.ReadUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4));
        if ((layout.FeatureWord & 0x0800) != 0)
        {
            var crc = F2fsPlannerChecksum.Crc32(F2fsSuperblock.Magic, region.AsSpan(0, F2fsSuperblock.SuperblockSize - 4));
            BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4), crc);
        }
        else if (storedCrc != 0)
        {
            var crc = F2fsPlannerChecksum.Crc32(F2fsSuperblock.Magic, region.AsSpan(0, F2fsSuperblock.SuperblockSize - 4));
            BinaryPrimitives.WriteUInt32LittleEndian(region.AsSpan(F2fsSuperblock.SuperblockSize - 4), crc);
        }

        var block = new byte[F2fsMaintenanceConstants.BlockSize];
        region.CopyTo(block, F2fsSuperblock.SuperblockOffset);
        device.WriteBlock(0, block);
        device.WriteBlock(1, block);
    }
}