namespace UotanStudio.FileSystem.F2fs.Planner;

/// <summary>
/// Result of resolving one logical block of an inode to its leaf node (inode page or direct node page) and address slot.
/// <para>把一个 inode 逻辑块解析到其叶节点（inode 页或直接节点页）与地址槽的结果。</para>
/// </summary>
internal sealed class F2fsSloadDnode
{
    public required byte[] InodeBlock { get; init; }

    public required byte[] NodeBlock { get; init; }

    public required uint NodeBlockAddr { get; init; }

    public required uint NodeNid { get; init; }

    public required bool NodeIsInode { get; init; }

    public int OfsInNode { get; set; }

    public bool NodeAllocated { get; init; }

    public bool InodeDirty { get; set; }

    public bool NodeDirty { get; set; }

    public uint DataBlockAddr { get; set; }
}

internal enum F2fsSloadWriteMode
{
    Normal,

    CompressData,

    AddressTag,
}

/// <summary>
/// Node and data block IO of the tree-loading stage: inode address arithmetic, dnode path allocation, data writes and extent computation.
/// <para>目录树装载阶段的节点与数据块 IO：inode 地址计算、dnode 路径分配、数据写入与 extent 计算。</para>
/// </summary>
internal sealed partial class F2fsSloadState
{
    internal const uint NullAddress = 0;

    internal const uint NewAddress = uint.MaxValue;

    internal const uint CompressAddress = uint.MaxValue - 1;

    private const int NidsPerBlock = 1018;

    private const int NodeDirect1Block = F2fsPlannerConstants.DefAddrsPerInode + 1;

    private const int NodeDirect2Block = F2fsPlannerConstants.DefAddrsPerInode + 2;

    private const int NodeIndirect1Block = F2fsPlannerConstants.DefAddrsPerInode + 3;

    private const int NodeIndirect2Block = F2fsPlannerConstants.DefAddrsPerInode + 4;

    private const int NodeDoubleIndirectBlock = F2fsPlannerConstants.DefAddrsPerInode + 5;

    private const int InodeNidArrayOffset = F2fsPlannerConstants.InodeAddrOffset + F2fsPlannerConstants.DefAddrsPerInode * 4;

    private const int InodeFlagCompress = 0x0000_0004;

    private const int InlineDataFlag = 0x02;

    private const int InlineXattrFlag = 0x01;

    private const int InlineDentryFlag = 0x04;

    private const int InlineExtraAttrFlag = 0x20;

    internal int GetExtraIsizeBytes(ReadOnlySpan<byte> node) => (node[3] & InlineExtraAttrFlag) != 0 ? ReadU16(node, F2fsPlannerConstants.ExtraIsizeOffset) : 0;

    internal int GetInlineXattrAddrs(ReadOnlySpan<byte> inode)
    {
        if ((FeatureWord & (uint)F2fsPlannerFeature.FlexibleInlineXattr) != 0)
        {
            return ReadU16(inode, 362);
        }

        if ((inode[3] & (InlineXattrFlag | InlineDentryFlag)) != 0)
        {
            return 50;
        }

        return 0;
    }

    internal int AddrsPerInode(ReadOnlySpan<byte> inode) => F2fsPlannerConstants.DefAddrsPerInode - GetExtraIsizeBytes(inode) / 4 - GetInlineXattrAddrs(inode);

    internal int AddrsPerBlock(ReadOnlySpan<byte> inode)
    {
        var addrs = F2fsPlannerConstants.BlockSize / 4 - F2fsPlannerConstants.NodeFooterSize / 4;
        if ((ReadU16(inode, 0) & 0xF000) == 0x8000 && (ReadU32(inode, 80) & InodeFlagCompress) != 0)
        {
            var clusterSize = 1 << inode[393];
            addrs &= ~(clusterSize - 1);
        }

        return addrs;
    }

    internal int MaxInlineData(ReadOnlySpan<byte> inode) => 4 * (F2fsPlannerConstants.DefAddrsPerInode - GetInlineXattrAddrs(inode) - GetExtraIsizeBytes(inode) / 4 - 1);

    internal int FirstAddressOffset(ReadOnlySpan<byte> inode) => F2fsPlannerConstants.InodeAddrOffset + GetExtraIsizeBytes(inode) / 4 * 4;

    private static bool IsValidDataAddress(uint address) => address != NullAddress && address != NewAddress && address != CompressAddress;

    private static bool IsInodePage(ReadOnlySpan<byte> node) => ReadU32(node, F2fsPlannerConstants.FooterNidOffset) == ReadU32(node, F2fsPlannerConstants.FooterInoOffset);

    private uint GetNid(ReadOnlySpan<byte> node, int offset, bool fromInode)
    {
        if (fromInode)
        {
            return ReadU32(node, InodeNidArrayOffset + (offset - NodeDirect1Block) * 4);
        }

        return ReadU32(node, offset * 4);
    }

    private static void SetNid(Span<byte> node, int offset, uint nid, bool fromInode)
    {
        if (fromInode)
        {
            WriteU32(node, InodeNidArrayOffset + (offset - NodeDirect1Block) * 4, nid);
        }
        else
        {
            WriteU32(node, offset * 4, nid);
        }
    }

    private int GetNodePath(ReadOnlySpan<byte> inode, uint block, int[] offsets, int[] noffsets)
    {
        var directIndex = (long)AddrsPerInode(inode);
        var directBlocks = (long)AddrsPerBlock(inode);
        var indirectBlocks = directBlocks * NidsPerBlock;
        var doubleIndirectBlocks = indirectBlocks * NidsPerBlock;
        long remaining = block;
        noffsets[0] = 0;
        if (remaining < directIndex)
        {
            offsets[0] = (int)remaining;
            return 0;
        }

        remaining -= directIndex;
        if (remaining < directBlocks)
        {
            offsets[0] = NodeDirect1Block;
            noffsets[1] = 1;
            offsets[1] = (int)remaining;
            return 1;
        }

        remaining -= directBlocks;
        if (remaining < directBlocks)
        {
            offsets[0] = NodeDirect2Block;
            noffsets[1] = 2;
            offsets[1] = (int)remaining;
            return 1;
        }

        remaining -= directBlocks;
        if (remaining < indirectBlocks)
        {
            offsets[0] = NodeIndirect1Block;
            noffsets[1] = 3;
            offsets[1] = (int)(remaining / directBlocks);
            noffsets[2] = 4 + offsets[1];
            offsets[2] = (int)(remaining % directBlocks);
            return 2;
        }

        remaining -= indirectBlocks;
        if (remaining < indirectBlocks)
        {
            offsets[0] = NodeIndirect2Block;
            noffsets[1] = 4 + NidsPerBlock;
            offsets[1] = (int)(remaining / directBlocks);
            noffsets[2] = 5 + NidsPerBlock + offsets[1];
            offsets[2] = (int)(remaining % directBlocks);
            return 2;
        }

        remaining -= indirectBlocks;
        if (remaining < doubleIndirectBlocks)
        {
            offsets[0] = NodeDoubleIndirectBlock;
            noffsets[1] = 5 + 2 * NidsPerBlock;
            offsets[1] = (int)(remaining / indirectBlocks);
            noffsets[2] = 6 + 2 * NidsPerBlock + offsets[1] * (NidsPerBlock + 1);
            offsets[2] = (int)((remaining / directBlocks) % NidsPerBlock);
            noffsets[3] = 7 + 2 * NidsPerBlock + offsets[1] * (NidsPerBlock + 1) + offsets[2];
            offsets[3] = (int)(remaining % directBlocks);
            return 3;
        }

        throw new InvalidOperationException("F2FS file offset exceeds the addressable range.");
    }

    private static bool IsDnodeOffset(int offset)
    {
        if (offset == 3 || offset == 4 + NidsPerBlock || offset == 5 + 2 * NidsPerBlock)
        {
            return false;
        }

        if (offset >= 6 + 2 * NidsPerBlock)
        {
            offset -= 6 + 2 * NidsPerBlock;
            if (offset % (NidsPerBlock + 1) == 0)
            {
                return false;
            }
        }

        return true;
    }

    private uint DnodeAddress(ReadOnlySpan<byte> node, bool nodeIsInode, int ofsInNode)
    {
        return nodeIsInode
            ? ReadU32(node, FirstAddressOffset(node) + ofsInNode * 4)
            : ReadU32(node, ofsInNode * 4);
    }

    private static void SetDnodeAddress(F2fsSloadDnode dnode, uint address)
    {
        if (dnode.NodeIsInode)
        {
            WriteU32(dnode.NodeBlock, FirstAddressOffsetStatic(dnode.NodeBlock) + dnode.OfsInNode * 4, address);
            dnode.InodeDirty = true;
        }
        else
        {
            WriteU32(dnode.NodeBlock, dnode.OfsInNode * 4, address);
            dnode.NodeDirty = true;
        }

        dnode.DataBlockAddr = address;
    }

    private static int FirstAddressOffsetStatic(ReadOnlySpan<byte> inode) => F2fsPlannerConstants.InodeAddrOffset + ((inode[3] & InlineExtraAttrFlag) != 0 ? ReadU16(inode, F2fsPlannerConstants.ExtraIsizeOffset) : 0) / 4 * 4;

    private F2fsSloadDnode GetDnode(byte[] inodeBlock, uint inodeBlockAddr, uint ino, uint logicalBlock, bool allocate)
    {
        var offsets = new int[4];
        var noffsets = new int[4];
        var level = GetNodePath(inodeBlock, logicalBlock, offsets, noffsets);
        var nids = new uint[4];
        var nblk = new uint[4];
        nids[0] = ino;
        var inodeDirty = false;
        byte[]? leafBuffer = null;
        var leafAddress = 0u;
        var leafNid = ino;
        var leafIsInode = false;
        var leafAllocated = false;
        var firstInfo = GetNodeInfo(ino);
        nblk[0] = firstInfo.BlockAddr;
        byte[] parentBuffer = inodeBlock;
        if (level == 0)
        {
            leafBuffer = inodeBlock;
            leafAddress = nblk[0];
            leafNid = ino;
            leafIsInode = true;
        }
        else
        {
            nids[1] = GetNid(inodeBlock, offsets[0], true);
        }

        for (var i = 1; i <= level; i++)
        {
            if (nids[i] == 0 && allocate)
            {
                var newNid = AllocateNid();
                nids[i] = newNid;
                SetNid(parentBuffer, offsets[i - 1], newNid, i == 1);
                _device.WriteBlock(nblk[i - 1], parentBuffer);
                var node = new byte[F2fsPlannerConstants.NodeSize];
                var ownerIno = ReadU32(inodeBlock, F2fsPlannerConstants.FooterInoOffset);
                var ownerIsDirectory = (ReadU16(inodeBlock, 0) & 0xF000) == 0x4000;
                var offsetFlag = noffsets[i];
                WriteU32(node, F2fsPlannerConstants.FooterNidOffset, newNid);
                WriteU32(node, F2fsPlannerConstants.FooterInoOffset, ownerIno);
                var flag = (uint)offsetFlag << 3;
                if (!ownerIsDirectory)
                {
                    flag |= 1;
                }

                WriteU32(node, F2fsPlannerConstants.FooterFlagOffset, flag);
                WriteU64(node, F2fsPlannerConstants.FooterCpVersionOffset, CheckpointVer);
                var type = IsDnodeOffset(offsetFlag)
                    ? (ownerIsDirectory ? (int)F2fsPlannerCursegType.HotNode : (int)F2fsPlannerCursegType.WarmNode)
                    : (int)F2fsPlannerCursegType.ColdNode;
                var version = GetNodeInfo(newNid).Version;
                var address = 0u;
                ReserveNewBlock(ref address, newNid, version, 0, type, offsetFlag == 0);
                WriteNatEntry(newNid, ownerIno, address);
                WriteU64(inodeBlock, 24, ReadU64(inodeBlock, 24) + 1);
                inodeDirty = true;
                nblk[i] = address;
                if (i == level)
                {
                    leafBuffer = node;
                    leafAddress = address;
                    leafNid = newNid;
                    leafIsInode = false;
                    leafAllocated = true;
                }
                else
                {
                    parentBuffer = node;
                    nids[i + 1] = GetNid(node, offsets[i], false);
                }
            }
            else
            {
                var info = GetNodeInfo(nids[i]);
                nblk[i] = info.BlockAddr;
                var node = new byte[F2fsPlannerConstants.NodeSize];
                _device.ReadBlock(info.BlockAddr, node);
                if (i == level)
                {
                    leafBuffer = node;
                    leafAddress = info.BlockAddr;
                    leafNid = nids[i];
                    leafIsInode = false;
                    leafAllocated = false;
                }
                else
                {
                    parentBuffer = node;
                    nids[i + 1] = GetNid(node, offsets[i], false);
                }
            }
        }

        if (leafBuffer is null)
        {
            throw new InvalidOperationException("F2FS dnode lookup produced no leaf node.");
        }

        var ofsInNode = offsets[level];
        var dnode = new F2fsSloadDnode
        {
            InodeBlock = inodeBlock,
            NodeBlock = leafBuffer,
            NodeBlockAddr = leafAddress,
            NodeNid = leafNid,
            NodeIsInode = leafIsInode,
            OfsInNode = ofsInNode,
            NodeAllocated = leafAllocated,
            InodeDirty = inodeDirty,
            DataBlockAddr = DnodeAddress(leafBuffer, leafIsInode, ofsInNode),
        };
        if (!leafIsInode && leafAllocated && nblk[level] != leafAddress)
        {
            throw new InvalidOperationException("F2FS allocated dnode address mismatch.");
        }

        return dnode;
    }

    private void NewDataBlock(F2fsSloadDnode dnode, int type)
    {
        var oldAddress = dnode.DataBlockAddr;
        var nodeInfo = GetNodeInfo(dnode.NodeNid);
        var address = oldAddress;
        ReserveNewBlock(ref address, dnode.NodeNid, nodeInfo.Version, (ushort)dnode.OfsInNode, type, false);
        dnode.DataBlockAddr = address;
        if (oldAddress == NullAddress)
        {
            WriteU64(dnode.InodeBlock, 24, ReadU64(dnode.InodeBlock, 24) + 1);
            dnode.InodeDirty = true;
        }
        else if (oldAddress == NewAddress)
        {
            dnode.InodeDirty = true;
        }

        SetDnodeAddress(dnode, address);
    }

    private void WriteNodeBlock(F2fsSloadDnode dnode) => _device.WriteBlock(dnode.NodeBlockAddr, dnode.NodeBlock);

    internal void UpdateInodeBlock(byte[] inodeBlock, uint blockAddress)
    {
        if ((FeatureWord & (uint)F2fsPlannerFeature.InodeChecksum) != 0)
        {
            var checksum = F2fsPlannerChecksum.InodeChecksum(ChecksumSeed, inodeBlock);
            WriteU32(inodeBlock, F2fsPlannerConstants.InodeChecksumOffset, checksum);
        }

        _device.WriteBlock(blockAddress, inodeBlock);
    }

    private ulong WriteData(uint ino, ReadOnlySpan<byte> buffer, int count, ulong offset, F2fsSloadWriteMode mode, uint addressTag = 0)
    {
        if (count == 0)
        {
            return 0;
        }

        var hasData = mode != F2fsSloadWriteMode.AddressTag;
        var nodeInfo = GetNodeInfo(ino);
        var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(nodeInfo.BlockAddr, inodeBlock);
        var position = offset;
        var remaining = count;
        var bufferPosition = 0;
        var written = 0ul;
        F2fsSloadDnode? dnode = null;
        var remainedBlkentries = 0;
        var inodeDirty = false;
        while (remaining > 0)
        {
            if (remainedBlkentries == 0)
            {
                dnode = GetDnode(inodeBlock, nodeInfo.BlockAddr, ino, (uint)(position >> F2fsPlannerConstants.BlockSizeBits), true);
                inodeDirty |= dnode.InodeDirty;
                remainedBlkentries = (dnode.NodeIsInode ? AddrsPerInode(dnode.NodeBlock) : AddrsPerBlock(dnode.InodeBlock)) - dnode.OfsInNode;
            }

            if (!hasData)
            {
                SetDnodeAddress(dnode!, addressTag);
                inodeDirty |= dnode!.InodeDirty;
                if (dnode.NodeDirty)
                {
                    WriteNodeBlock(dnode);
                    dnode.NodeDirty = false;
                }

                written = 0;
                break;
            }

            dnode!.DataBlockAddr = DnodeAddress(dnode.NodeBlock, dnode.NodeIsInode, dnode.OfsInNode);
            var blockAddress = dnode.DataBlockAddr;
            if (blockAddress == NullAddress || blockAddress == NewAddress)
            {
                NewDataBlock(dnode, (int)F2fsPlannerCursegType.WarmData);
                blockAddress = dnode.DataBlockAddr;
                inodeDirty |= dnode.InodeDirty;
            }

            var offsetInBlock = (int)(position & (F2fsPlannerConstants.BlockSize - 1));
            var lengthInBlock = Math.Min(F2fsPlannerConstants.BlockSize - offsetInBlock, remaining);
            var writeBuffer = new byte[F2fsPlannerConstants.BlockSize];
            if (lengthInBlock < F2fsPlannerConstants.BlockSize)
            {
                _device.ReadBlock(blockAddress, writeBuffer);
                buffer.Slice(bufferPosition, lengthInBlock).CopyTo(writeBuffer.AsSpan(offsetInBlock));
            }
            else
            {
                buffer.Slice(bufferPosition, F2fsPlannerConstants.BlockSize).CopyTo(writeBuffer);
            }

            _device.WriteBlock(blockAddress, writeBuffer);
            position += (ulong)lengthInBlock;
            remaining -= lengthInBlock;
            bufferPosition += lengthInBlock;
            written += (ulong)lengthInBlock;
            dnode.OfsInNode++;
            remainedBlkentries--;
            if ((remainedBlkentries == 0 || remaining == 0) && dnode.NodeDirty)
            {
                WriteNodeBlock(dnode);
                dnode.NodeDirty = false;
            }
        }

        if (mode == F2fsSloadWriteMode.Normal && position > ReadU64(inodeBlock, 16))
        {
            WriteU64(inodeBlock, 16, position);
            inodeDirty = true;
        }

        if (inodeDirty)
        {
            UpdateInodeBlock(inodeBlock, nodeInfo.BlockAddr);
        }

        return written;
    }

    private void UpdateLargestExtent(uint ino)
    {
        var nodeInfo = GetNodeInfo(ino);
        var inodeBlock = new byte[F2fsPlannerConstants.NodeSize];
        _device.ReadBlock(nodeInfo.BlockAddr, inodeBlock);
        if ((inodeBlock[3] & InlineDataFlag) != 0)
        {
            return;
        }

        var clusterSize = 1 << inodeBlock[393];
        var size = ReadU64(inodeBlock, 16);
        var maxOffset = size;
        if ((ReadU16(inodeBlock, 0) & 0xF000) == 0x8000 && (ReadU32(inodeBlock, 80) & InodeFlagCompress) != 0)
        {
            maxOffset = (size + (ulong)clusterSize - 1) / (ulong)clusterSize * (ulong)clusterSize;
        }

        var endBlock = maxOffset >> F2fsPlannerConstants.BlockSizeBits;
        var curBlock = 0ul;
        var prevAddress = 0u;
        var curFofs = 0ul;
        var curAddress = 0u;
        var curLength = 0ul;
        var largestFofs = 0ul;
        var largestAddress = 0u;
        var largestLength = 0ul;
        var remainedBlkentries = 0;
        F2fsSloadDnode? dnode = null;
        while (curBlock <= endBlock)
        {
            if (remainedBlkentries == 0)
            {
                dnode = GetDnode(inodeBlock, nodeInfo.BlockAddr, ino, (uint)curBlock, false);
                remainedBlkentries = dnode.NodeIsInode ? AddrsPerInode(dnode.NodeBlock) : AddrsPerBlock(dnode.InodeBlock);
            }

            var blockAddress = DnodeAddress(dnode!.NodeBlock, dnode.NodeIsInode, dnode.OfsInNode);
            if (curLength > 0)
            {
                if (IsValidDataAddress(blockAddress) && blockAddress == prevAddress + 1)
                {
                    curLength++;
                }
                else
                {
                    if (curLength > largestLength)
                    {
                        largestFofs = curFofs;
                        largestAddress = curAddress;
                        largestLength = curLength;
                    }

                    curLength = 0;
                }
            }

            if (curLength == 0 && IsValidDataAddress(blockAddress))
            {
                curFofs = curBlock;
                curLength = 1;
                curAddress = blockAddress;
            }

            prevAddress = blockAddress;
            var count = blockAddress == CompressAddress ? clusterSize : 1;
            curBlock += (ulong)count;
            dnode.OfsInNode += count;
            remainedBlkentries -= count;
        }

        if (curLength > largestLength)
        {
            largestFofs = curFofs;
            largestAddress = curAddress;
            largestLength = curLength;
        }

        if (largestLength > 0)
        {
            WriteU32(inodeBlock, 348, (uint)largestFofs);
            WriteU32(inodeBlock, 352, largestAddress);
            WriteU32(inodeBlock, 356, (uint)largestLength);
            UpdateInodeBlock(inodeBlock, nodeInfo.BlockAddr);
        }
    }
}