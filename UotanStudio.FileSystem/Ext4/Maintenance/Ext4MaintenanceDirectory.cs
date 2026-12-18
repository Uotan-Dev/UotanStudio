using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal readonly record struct Ext4DirectoryRecord(uint Inode, int Offset, int RecordLength, byte NameLength, byte FileType, string Name);

internal readonly record struct Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind Kind, string Message, int Offset);

internal sealed class Ext4DirectoryBlockResult
{
    internal List<Ext4DirectoryRecord> Entries { get; } = [];

    internal List<Ext4DirectoryBlockProblem> Problems { get; } = [];

    internal int ContentEnd { get; init; }

    internal bool HasChecksumTail { get; init; }

    internal uint StoredChecksum { get; init; }

    internal bool IsEmptyFakeEntry { get; init; }
}

internal static class Ext4MaintenanceDirectory
{
    internal const int HeaderSize = Ext4MaintenanceConstants.DirEntryHeaderSize;

    internal static Ext4DirectoryBlockResult Parse(ReadOnlySpan<byte> block, int blockSize, bool metadataChecksum, bool indexedRootFirstBlock)
    {
        var result = new Ext4DirectoryBlockResult { ContentEnd = blockSize };
        if (block.Length < blockSize)
        {
            result.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                "Directory block is shorter than the filesystem block size.", 0));
            return result;
        }

        if (indexedRootFirstBlock)
        {
            ParseIndexedRoot(block, blockSize, result);
            return result;
        }

        var contentEnd = blockSize;
        var hasTail = false;
        var storedChecksum = 0u;
        if (metadataChecksum && blockSize >= Ext4MaintenanceConstants.DirTailSize)
        {
            var tailOffset = blockSize - Ext4MaintenanceConstants.DirTailSize;
            var tailInode = BinaryPrimitives.ReadUInt32LittleEndian(block[tailOffset..]);
            var tailRecordLength = BinaryPrimitives.ReadUInt16LittleEndian(block[(tailOffset + 4)..]);
            var tailNameLength = block[tailOffset + 6];
            var tailFileType = block[tailOffset + 7];
            if (tailInode == 0 && tailRecordLength == Ext4MaintenanceConstants.DirTailSize && tailNameLength == 0
                && tailFileType == Ext4MaintenanceConstants.DirTailFileType)
            {
                hasTail = true;
                contentEnd = tailOffset;
                storedChecksum = BinaryPrimitives.ReadUInt32LittleEndian(block[(tailOffset + 8)..]);
            }
            else
            {
                result.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryChecksumMismatch,
                    "Directory block is missing its checksum tail.", tailOffset));
            }
        }

        if (BinaryPrimitives.ReadUInt32LittleEndian(block[..4]) == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(block[4..]) is var fakeLength
            && fakeLength >= blockSize - 1
            && block[6] == 0
            && block[7] == 0)
        {
            return new Ext4DirectoryBlockResult
            {
                ContentEnd = contentEnd,
                HasChecksumTail = hasTail,
                StoredChecksum = storedChecksum,
                IsEmptyFakeEntry = true,
            };
        }

        var metadata = new Ext4DirectoryBlockResult
        {
            ContentEnd = contentEnd,
            HasChecksumTail = hasTail,
            StoredChecksum = storedChecksum,
        };
        metadata.Problems.AddRange(result.Problems);
        var offset = 0;
        while (offset + HeaderSize <= contentEnd)
        {
            var inode = BinaryPrimitives.ReadUInt32LittleEndian(block[offset..]);
            var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(block[(offset + 4)..]);
            var nameLength = block[offset + 6];
            var fileType = block[offset + 7];
            if (recordLength < HeaderSize || (recordLength & 3) != 0 || recordLength > contentEnd - offset)
            {
                metadata.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                    $"Directory entry at offset {offset} has an invalid record length {recordLength}.", offset));
                break;
            }

            var nameCapacity = recordLength - HeaderSize;
            if (nameLength > nameCapacity)
            {
                metadata.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                    $"Directory entry at offset {offset} declares a name length {nameLength} beyond its record.", offset));
                break;
            }

            if (nameLength == 0)
            {
                if (inode != 0)
                {
                    metadata.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                        $"Directory entry at offset {offset} references inode {inode} with an empty name.", offset));
                }

                offset += recordLength;
                continue;
            }

            var name = Encoding.UTF8.GetString(block.Slice(offset + HeaderSize, nameLength));
            if (name.Contains('/') || name.Contains('\0'))
            {
                metadata.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                    $"Directory entry at offset {offset} has an invalid name.", offset));
            }

            if (inode != 0)
            {
                metadata.Entries.Add(new Ext4DirectoryRecord(inode, offset, recordLength, nameLength, fileType, name));
            }

            offset += recordLength;
        }

        if (offset != contentEnd)
        {
            metadata.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                $"Directory block entries end at offset {offset} instead of {contentEnd}.", offset));
        }

        return metadata;
    }

    private static void ParseIndexedRoot(ReadOnlySpan<byte> block, int blockSize, Ext4DirectoryBlockResult result)
    {
        foreach (var offset in new[] { 0, 12 })
        {
            if (offset + HeaderSize > blockSize)
            {
                break;
            }

            var inode = BinaryPrimitives.ReadUInt32LittleEndian(block[offset..]);
            var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(block[(offset + 4)..]);
            var nameLength = block[offset + 6];
            var fileType = block[offset + 7];
            if (recordLength < HeaderSize || offset + recordLength > blockSize || nameLength > recordLength - HeaderSize)
            {
                result.Problems.Add(new Ext4DirectoryBlockProblem(Ext4MaintenanceIssueKind.DirectoryEntryInvalid,
                    $"Indexed directory root entry at offset {offset} is malformed.", offset));
                continue;
            }

            if (nameLength == 0 || inode == 0)
            {
                continue;
            }

            var name = Encoding.UTF8.GetString(block.Slice(offset + HeaderSize, nameLength));
            result.Entries.Add(new Ext4DirectoryRecord(inode, offset, recordLength, nameLength, fileType, name));
        }
    }

    internal static byte[]? Build(ReadOnlySpan<(string Name, uint Inode, byte FileType)> entries, int blockSize,
        bool metadataChecksum, uint checksumSeed, uint inodeNumber, uint generation)
    {
        var contentEnd = blockSize - (metadataChecksum ? Ext4MaintenanceConstants.DirTailSize : 0);
        if (contentEnd < HeaderSize)
        {
            return null;
        }

        var total = 0;
        var names = new byte[entries.Length][];
        for (var i = 0; i < entries.Length; i++)
        {
            var nameBytes = Encoding.UTF8.GetBytes(entries[i].Name);
            if (nameBytes.Length == 0 || nameBytes.Length > Ext4MaintenanceConstants.DirectoryNameMaxLength)
            {
                return null;
            }

            names[i] = nameBytes;
            total += (HeaderSize + nameBytes.Length + 3) & ~3;
        }

        if (total > contentEnd)
        {
            return null;
        }

        var block = new byte[blockSize];
        var offset = 0;
        if (entries.Length == 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(4), (ushort)contentEnd);
            offset = contentEnd;
        }

        for (var i = 0; i < entries.Length; i++)
        {
            var nameBytes = names[i];
            var recordLength = (HeaderSize + nameBytes.Length + 3) & ~3;
            var isLast = i == entries.Length - 1;
            if (isLast)
            {
                recordLength = contentEnd - offset;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(offset), entries[i].Inode);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(offset + 4), (ushort)recordLength);
            block[offset + 6] = (byte)nameBytes.Length;
            block[offset + 7] = entries[i].FileType;
            nameBytes.CopyTo(block.AsSpan(offset + 8));
            offset += recordLength;
        }

        if (metadataChecksum)
        {
            var tailOffset = contentEnd;
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(tailOffset), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(tailOffset + 4), Ext4MaintenanceConstants.DirTailSize);
            block[tailOffset + 6] = 0;
            block[tailOffset + 7] = Ext4MaintenanceConstants.DirTailFileType;
            var checksum = Ext4MaintenanceChecksums.DirectoryBlock(checksumSeed, inodeNumber, generation, block, contentEnd);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(tailOffset + 8), checksum);
        }

        return block;
    }

    internal static bool NameFitsWithEntry(int recordLength, int nameLength)
        => recordLength >= HeaderSize && (nameLength + HeaderSize + 3) / 4 * 4 <= recordLength;

    internal static void UpdateChecksum(Span<byte> block, int blockSize, bool metadataChecksum, uint checksumSeed, uint inodeNumber, uint generation)
    {
        if (!metadataChecksum || blockSize < Ext4MaintenanceConstants.DirTailSize)
        {
            return;
        }

        var tailOffset = blockSize - Ext4MaintenanceConstants.DirTailSize;
        BinaryPrimitives.WriteUInt32LittleEndian(block[tailOffset..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(block[(tailOffset + 4)..], Ext4MaintenanceConstants.DirTailSize);
        block[tailOffset + 6] = 0;
        block[tailOffset + 7] = Ext4MaintenanceConstants.DirTailFileType;
        var checksum = Ext4MaintenanceChecksums.DirectoryBlock(checksumSeed, inodeNumber, generation, block, tailOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(block[(tailOffset + 8)..], checksum);
    }
}