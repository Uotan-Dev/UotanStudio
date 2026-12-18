namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal sealed class Ext4MaintenanceVolume : IDisposable
{
    private readonly Stream stream;
    private readonly bool writable;
    private readonly bool leaveOpen;
    private Ext4MaintenanceGroupDescriptor[] groups;

    private Ext4MaintenanceVolume(Stream stream, bool writable, bool leaveOpen, Ext4MaintenanceSuperblock superblock,
        Ext4MaintenanceGroupDescriptor[] groups)
    {
        this.stream = stream;
        this.writable = writable;
        this.leaveOpen = leaveOpen;
        Superblock = superblock;
        this.groups = groups;
        BlockSize = checked((int)superblock.BlockSize);
        InodeSize = superblock.InodeSize;
        DescriptorSize = superblock.EffectiveDescriptorSize;
        BlocksPerGroup = superblock.BlocksPerGroup;
        InodesPerGroup = superblock.InodesPerGroup;
        FirstDataBlock = superblock.FirstDataBlock;
        BlockSizeBits = BitOperationsLog2(BlockSize);
        InodeBlocksPerGroup = checked((int)(((long)InodesPerGroup * InodeSize + BlockSize - 1) / BlockSize));
        DescriptorsPerBlock = BlockSize / DescriptorSize;
    }

    internal static Ext4MaintenanceVolume Open(Stream stream, bool writable, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("The image stream must be readable and seekable.", nameof(stream));
        }

        if (writable && !stream.CanWrite)
        {
            throw new ArgumentException("The image stream must be writable.", nameof(stream));
        }

        if (stream.Length < Ext4MaintenanceConstants.MinimumImageBytes)
        {
            throw new FileSystemCorruptedException("Image is too small to contain an ext4 superblock.");
        }

        stream.Position = 0;
        var prefix = new byte[Ext4MaintenanceConstants.MinimumImageBytes];
        stream.ReadExactly(prefix);
        var superblock = Ext4MaintenanceSuperblock.Parse(prefix);
        var blockSize = superblock.BlockSize;
        if (blockSize is not (1024 or 2048 or 4096 or 8192 or 16384 or 32768 or 65536))
        {
            throw new FileSystemCorruptedException($"Unsupported ext4 block size {blockSize}.");
        }

        var inodeSize = superblock.InodeSize;
        if (inodeSize < 128 || inodeSize > blockSize || (inodeSize & (inodeSize - 1)) != 0)
        {
            throw new FileSystemCorruptedException($"Invalid ext4 inode size {inodeSize}.");
        }

        var descriptorSize = superblock.EffectiveDescriptorSize;
        if (descriptorSize < 32 || descriptorSize > blockSize || (descriptorSize & (descriptorSize - 1)) != 0)
        {
            throw new FileSystemCorruptedException($"Invalid ext4 group descriptor size {descriptorSize}.");
        }

        if (superblock.BlocksPerGroup == 0 || superblock.InodesPerGroup == 0)
        {
            throw new FileSystemCorruptedException("Invalid ext4 geometry: zero blocks or inodes per group.");
        }

        var blocksCount = superblock.BlocksCount;
        if (blocksCount == 0 || blocksCount <= superblock.FirstDataBlock)
        {
            throw new FileSystemCorruptedException("Invalid ext4 block count.");
        }

        if (blocksCount > (ulong)(long.MaxValue / blockSize))
        {
            throw new FileSystemCorruptedException("ext4 block count exceeds the supported image size.");
        }

        var groupCountLong = (blocksCount - superblock.FirstDataBlock + superblock.BlocksPerGroup - 1) / superblock.BlocksPerGroup;
        if (groupCountLong == 0 || groupCountLong > int.MaxValue)
        {
            throw new FileSystemCorruptedException("Invalid ext4 block group count.");
        }

        var groupCount = (int)groupCountLong;
        var gdtLength = checked((long)groupCount * descriptorSize);
        var gdtOffset = checked((long)(superblock.FirstDataBlock + 1) * blockSize);
        if (gdtLength > Ext4MaintenanceConstants.MaximumGroupDescriptorTableBytes || gdtOffset > stream.Length
            || gdtLength > stream.Length - gdtOffset)
        {
            throw new FileSystemCorruptedException("ext4 group descriptor table exceeds the image bounds.");
        }

        var groups = new Ext4MaintenanceGroupDescriptor[groupCount];
        var descriptorsPerRead = Math.Min(groupCount, Math.Max(1, 65536 / descriptorSize));
        var buffer = new byte[descriptorsPerRead * descriptorSize];
        stream.Position = gdtOffset;
        for (var first = 0; first < groupCount; first += descriptorsPerRead)
        {
            var count = Math.Min(descriptorsPerRead, groupCount - first);
            stream.ReadExactly(buffer.AsSpan(0, count * descriptorSize));
            for (var i = 0; i < count; i++)
            {
                var descriptor = buffer.AsSpan(i * descriptorSize, descriptorSize).ToArray();
                groups[first + i] = new Ext4MaintenanceGroupDescriptor(descriptor, descriptorSize);
            }
        }

        return new Ext4MaintenanceVolume(stream, writable, leaveOpen, superblock, groups);
    }

    internal Ext4MaintenanceSuperblock Superblock { get; }

    internal int GroupCount => groups.Length;

    internal int BlockSize { get; }

    internal int BlockSizeBits { get; }

    internal int InodeSize { get; }

    internal int InodeBlocksPerGroup { get; }

    internal int DescriptorSize { get; }

    internal int DescriptorsPerBlock { get; }

    internal int DescriptorBlocks => (GroupCount + DescriptorsPerBlock - 1) / DescriptorsPerBlock;

    internal long BlocksPerGroup { get; }

    internal long InodesPerGroup { get; }

    internal long FirstDataBlock { get; }

    internal bool Writable => writable;

    internal long StreamLength => stream.Length;

    internal Ext4MaintenanceGroupDescriptor Group(int group) => groups[group];

    internal Ext4MaintenanceGroupDescriptor[] Groups => groups;

    internal uint CsumSeed => Superblock.HasMetadataCsum
        ? Ext4MaintenanceChecksums.CsumSeed(Superblock.Uuid, Superblock.UsesChecksumSeed, Superblock.ChecksumSeed)
        : 0;

    internal void ReplaceGroups(Ext4MaintenanceGroupDescriptor[] newGroups)
    {
        groups = newGroups;
    }

    internal long GroupFirstBlock(int group) => checked((long)group * BlocksPerGroup + FirstDataBlock);

    internal long GroupLastBlock(int group)
    {
        var last = checked(((long)group + 1) * BlocksPerGroup + FirstDataBlock - 1);
        var blocksCount = (long)Superblock.BlocksCount;
        return Math.Min(last, blocksCount - 1);
    }

    internal long GroupBlockCount(int group) => GroupLastBlock(group) - GroupFirstBlock(group) + 1;

    internal int GroupOfBlock(long block)
    {
        if (block < FirstDataBlock || (ulong)block >= Superblock.BlocksCount)
        {
            return -1;
        }

        return (int)((block - FirstDataBlock) / BlocksPerGroup);
    }

    internal int GroupOfInode(uint inodeNumber)
    {
        if (inodeNumber == 0 || inodeNumber > Superblock.InodesCount)
        {
            return -1;
        }

        return checked((int)(((long)inodeNumber - 1) / InodesPerGroup));
    }

    internal long GetInodeOffset(uint inodeNumber)
    {
        if (inodeNumber == 0 || inodeNumber > Superblock.InodesCount)
        {
            throw new FileSystemCorruptedException($"Inode number {inodeNumber} is outside the filesystem.");
        }

        var group = checked((int)(((long)inodeNumber - 1) / InodesPerGroup));
        if (group >= groups.Length)
        {
            throw new FileSystemCorruptedException($"Inode {inodeNumber} maps outside the block groups.");
        }

        var local = ((long)inodeNumber - 1) % InodesPerGroup;
        var tableBlock = groups[group].InodeTable;
        if (tableBlock < 0 || (ulong)tableBlock >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Inode table of block group {group} lies outside the filesystem.");
        }

        var offset = checked(tableBlock * BlockSize + local * InodeSize);
        if (offset < 0 || offset > stream.Length - InodeSize)
        {
            throw new FileSystemCorruptedException($"Inode {inodeNumber} lies outside the image bounds.");
        }

        return offset;
    }

    internal void ReadBytes(long offset, Span<byte> destination)
    {
        if (offset < 0 || offset > stream.Length || destination.Length > stream.Length - offset)
        {
            throw new FileSystemCorruptedException($"Image read at {offset} of {destination.Length} bytes lies outside the image.");
        }

        stream.Position = offset;
        stream.ReadExactly(destination);
    }

    internal void WriteBytes(long offset, ReadOnlySpan<byte> source)
    {
        if (!writable)
        {
            throw new InvalidOperationException("The image is opened read-only.");
        }

        if (offset < 0 || offset > stream.Length || source.Length > stream.Length - offset)
        {
            throw new FileSystemCorruptedException($"Image write at {offset} of {source.Length} bytes lies outside the image.");
        }

        stream.Position = offset;
        stream.Write(source);
    }

    internal byte[] ReadBlock(long block)
    {
        var buffer = new byte[BlockSize];
        ReadBlockInto(block, buffer);
        return buffer;
    }

    internal void ReadBlockInto(long block, Span<byte> destination)
    {
        if (destination.Length != BlockSize)
        {
            throw new ArgumentException("Block buffers must equal the filesystem block size.", nameof(destination));
        }

        if (block < 0 || (ulong)block >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Block {block} is outside the filesystem bounds.");
        }

        ReadBytes(checked(block * BlockSize), destination);
    }

    internal void WriteBlock(long block, ReadOnlySpan<byte> source)
    {
        if (source.Length != BlockSize)
        {
            throw new ArgumentException("Block buffers must equal the filesystem block size.", nameof(source));
        }

        if (block < 0 || (ulong)block >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Block {block} is outside the filesystem bounds.");
        }

        WriteBytes(checked(block * BlockSize), source);
    }

    internal byte[] ReadInode(uint inodeNumber)
    {
        var buffer = new byte[InodeSize];
        ReadInodeInto(inodeNumber, buffer);
        return buffer;
    }

    internal void ReadInodeInto(uint inodeNumber, Span<byte> destination)
    {
        if (destination.Length != InodeSize)
        {
            throw new ArgumentException("Inode buffers must equal the filesystem inode size.", nameof(destination));
        }

        ReadBytes(GetInodeOffset(inodeNumber), destination);
    }

    internal void WriteInode(uint inodeNumber, ReadOnlySpan<byte> source)
    {
        if (source.Length != InodeSize)
        {
            throw new ArgumentException("Inode buffers must equal the filesystem inode size.", nameof(source));
        }

        WriteBytes(GetInodeOffset(inodeNumber), source);
    }

    internal byte[] ReadBlockBitmap(int group)
    {
        var bitmapBlock = groups[group].BlockBitmap;
        if (bitmapBlock < 0 || (ulong)bitmapBlock >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Block bitmap of block group {group} lies outside the filesystem.");
        }

        return ReadBlock(bitmapBlock);
    }

    internal void WriteBlockBitmap(int group, ReadOnlySpan<byte> bitmap)
    {
        var bitmapBlock = groups[group].BlockBitmap;
        if (bitmapBlock < 0 || (ulong)bitmapBlock >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Block bitmap of block group {group} lies outside the filesystem.");
        }

        WriteBlock(bitmapBlock, bitmap);
    }

    internal byte[] ReadInodeBitmap(int group)
    {
        var bitmapBlock = groups[group].InodeBitmap;
        if (bitmapBlock < 0 || (ulong)bitmapBlock >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Inode bitmap of block group {group} lies outside the filesystem.");
        }

        return ReadBlock(bitmapBlock);
    }

    internal void WriteInodeBitmap(int group, ReadOnlySpan<byte> bitmap)
    {
        var bitmapBlock = groups[group].InodeBitmap;
        if (bitmapBlock < 0 || (ulong)bitmapBlock >= Superblock.BlocksCount)
        {
            throw new FileSystemCorruptedException($"Inode bitmap of block group {group} lies outside the filesystem.");
        }

        WriteBlock(bitmapBlock, bitmap);
    }

    internal bool GroupHasBackupSuper(int group)
    {
        if (group <= 0 || group >= GroupCount)
        {
            return false;
        }

        if (Superblock.HasSparseSuper2)
        {
            return group == Superblock.BackupGroup1 || group == Superblock.BackupGroup2;
        }

        return Superblock.GroupHasSuper(group);
    }

    internal void WriteMetadataAndBackups()
    {
        if (!writable)
        {
            throw new InvalidOperationException("The image is opened read-only.");
        }

        Superblock.BlockGroupNumber = 0;
        Superblock.UpdateMetadataChecksum();
        for (var group = 0; group < groups.Length; group++)
        {
            groups[group].UpdateChecksum(Superblock, group, CsumSeed);
        }

        var descriptorBlocks = DescriptorBlocks;
        var gdt = new byte[checked(descriptorBlocks * BlockSize)];
        for (var group = 0; group < groups.Length; group++)
        {
            groups[group].RawSpan.CopyTo(gdt.AsSpan(group * DescriptorSize, DescriptorSize));
        }

        WriteBytes(Ext4MaintenanceConstants.SuperblockOffset, Superblock.RawSpan);
        WriteDescriptorTable(0, gdt, descriptorBlocks);
        for (var group = 1; group < groups.Length; group++)
        {
            if (!GroupHasBackupSuper(group))
            {
                continue;
            }

            var backup = Superblock.CloneForBackup(group);
            var offset = checked(GroupFirstBlock(group) * BlockSize);
            WriteBytes(offset, backup.RawSpan);
            WriteDescriptorTable(group, gdt, descriptorBlocks);
        }
    }

    internal void SetLength(long byteLength)
    {
        if (!writable)
        {
            throw new InvalidOperationException("The image is opened read-only.");
        }

        stream.SetLength(byteLength);
    }

    internal void Flush()
    {
        if (writable)
        {
            if (stream is FileStream fileStream)
            {
                fileStream.Flush(flushToDisk: true);
            }
            else
            {
                stream.Flush();
            }
        }
    }

    public void Dispose()
    {
        if (!leaveOpen)
        {
            stream.Dispose();
        }
    }

    private void WriteDescriptorTable(int group, byte[] gdt, int descriptorBlocks)
    {
        var firstBlock = checked(GroupFirstBlock(group) + 1);
        for (var blockIndex = 0; blockIndex < descriptorBlocks; blockIndex++)
        {
            var block = checked(firstBlock + blockIndex);
            if (block < 0 || (ulong)block >= Superblock.BlocksCount)
            {
                throw new FileSystemCorruptedException($"Group descriptor table of block group {group} lies outside the filesystem.");
            }

            WriteBlock(block, gdt.AsSpan(blockIndex * BlockSize, BlockSize));
        }
    }

    private static int BitOperationsLog2(int value)
    {
        var bits = 0;
        while ((1 << bits) < value)
        {
            bits++;
        }

        return bits;
    }
}

internal sealed class Ext4MaintenanceInodeTableReader
{
    private readonly Ext4MaintenanceVolume volume;
    private long cachedBlock = -1;
    private byte[] cached = [];

    internal Ext4MaintenanceInodeTableReader(Ext4MaintenanceVolume volume)
    {
        this.volume = volume;
    }

    internal byte[] Read(uint inodeNumber)
    {
        var offset = volume.GetInodeOffset(inodeNumber);
        var block = offset / volume.BlockSize;
        var within = (int)(offset % volume.BlockSize);
        if (within + volume.InodeSize <= volume.BlockSize)
        {
            if (cachedBlock != block)
            {
                cached = volume.ReadBlock(block);
                cachedBlock = block;
            }

            return cached.AsSpan(within, volume.InodeSize).ToArray();
        }

        var buffer = new byte[volume.InodeSize];
        volume.ReadBytes(offset, buffer);
        return buffer;
    }
}