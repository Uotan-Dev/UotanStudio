using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.FileSystem.Ext4.Maintenance;

internal readonly record struct Ext4XattrEntry(string Name, string ShortName, int NameIndex, byte[] Value, uint ValueInode, uint ValueLength);

internal readonly record struct Ext4XattrProblem(Ext4MaintenanceIssueKind Kind, string Message);

internal static class Ext4MaintenanceXattr
{
    private static readonly string[] NameIndexPrefixes =
    [
        "",
        "user.",
        "system.posix_acl_access",
        "system.posix_acl_default",
        "trusted.",
        "lustre.",
        "security.",
        "system.",
        "system.richacl",
        "encryption.",
        "gnu.",
    ];

    internal static List<Ext4XattrEntry>? ParseInline(Ext4MaintenanceInode inode, int inodeSize, out List<Ext4XattrProblem> problems)
    {
        problems = [];
        var raw = inode.RawSpan;
        if (inodeSize <= 132 || raw.Length < inodeSize)
        {
            return null;
        }

        var extraIsize = BinaryPrimitives.ReadUInt16LittleEndian(raw[128..]);
        if (extraIsize < 4 || 128 + extraIsize + 4 > inodeSize)
        {
            return null;
        }

        var xattrStart = 128 + extraIsize;
        var magic = BinaryPrimitives.ReadUInt32LittleEndian(raw[xattrStart..]);
        if (magic == 0)
        {
            return null;
        }

        if (magic != Ext4MaintenanceConstants.XattrMagic)
        {
            problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrHeaderInvalid,
                $"Inline extended attribute header magic 0x{magic:X8} is invalid."));
            return null;
        }

        var entries = ParseEntries(raw, xattrStart + 4, xattrStart + 4, inodeSize, out var entryProblems);
        problems.AddRange(entryProblems);
        return entries;
    }

    internal static List<Ext4XattrEntry>? ParseExternal(Ext4MaintenanceVolume volume, byte[] block, bool verifyChecksum, long blockNumber,
        out List<Ext4XattrProblem> problems)
    {
        problems = [];
        if (block.Length < Ext4MaintenanceConstants.XattrBlockHeaderSize)
        {
            problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrHeaderInvalid, "Extended attribute block is truncated."));
            return null;
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(0));
        if (magic != Ext4MaintenanceConstants.XattrMagic)
        {
            problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrHeaderInvalid,
                $"Extended attribute block magic 0x{magic:X8} is invalid."));
            return null;
        }

        var refCount = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(Ext4MaintenanceConstants.XattrBlockRefCountOffset));
        var blocks = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(Ext4MaintenanceConstants.XattrBlockBlocksOffset));
        if (refCount == 0 || blocks != 1)
        {
            problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrHeaderInvalid,
                $"Extended attribute block header has reference count {refCount} and block count {blocks}."));
            return null;
        }

        if (verifyChecksum && volume.Superblock.HasMetadataCsum)
        {
            var stored = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(Ext4MaintenanceConstants.XattrBlockChecksumOffset));
            var computed = Ext4MaintenanceChecksums.XattrBlock(volume.CsumSeed, blockNumber, block);
            if (stored != computed)
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrChecksumMismatch,
                    $"Extended attribute block {blockNumber} checksum does not match its content."));
            }
        }

        var entries = ParseEntries(block, Ext4MaintenanceConstants.XattrBlockHeaderSize, 0, block.Length, out var entryProblems);
        problems.AddRange(entryProblems);
        return entries;
    }

    internal static byte[]? ReadInlineData(Ext4MaintenanceInode inode, int inodeSize)
    {
        if (!inode.HasInlineData)
        {
            return null;
        }

        try
        {
            var entries = ParseInline(inode, inodeSize, out _);
            if (entries is null)
            {
                return null;
            }

            foreach (var entry in entries)
            {
                if (entry.Name == "system.data")
                {
                    var payload = new byte[60 + entry.Value.Length];
                    inode.BlockArea.CopyTo(payload);
                    entry.Value.CopyTo(payload.AsSpan(60));
                    return payload;
                }
            }
        }
        catch (FileSystemCorruptedException)
        {
        }

        return null;
    }

    internal static void UpdateBlockChecksum(Ext4MaintenanceVolume volume, byte[] block, long blockNumber)
    {
        if (!volume.Superblock.HasMetadataCsum)
        {
            return;
        }

        var checksum = Ext4MaintenanceChecksums.XattrBlock(volume.CsumSeed, blockNumber, block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(Ext4MaintenanceConstants.XattrBlockChecksumOffset), checksum);
    }

    internal static string ResolveName(int nameIndex, string shortName)
    {
        if (nameIndex < 0 || nameIndex >= NameIndexPrefixes.Length)
        {
            return $"<{nameIndex}>:{shortName}";
        }

        return nameIndex is 2 or 3 ? NameIndexPrefixes[nameIndex] : NameIndexPrefixes[nameIndex] + shortName;
    }

    private static List<Ext4XattrEntry>? ParseEntries(ReadOnlySpan<byte> container, int firstEntry, int valueBase, int limit,
        out List<Ext4XattrProblem> problems)
    {
        problems = [];
        var entries = new List<Ext4XattrEntry>();
        var position = firstEntry;
        var firstValue = limit;
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (position <= limit - 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(container[position..]) == 0)
            {
                if (position + 4 > firstValue)
                {
                    problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
                        "Extended attribute entries overlap their values."));
                }

                return entries.Count == 0 ? null : entries;
            }

            if (position > limit - Ext4MaintenanceConstants.XattrEntryHeaderSize)
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
                    "Extended attribute entry header is truncated."));
                return entries;
            }

            var nameLength = container[position];
            var nameIndex = container[position + 1];
            var valueOffset = BinaryPrimitives.ReadUInt16LittleEndian(container[(position + 2)..]);
            var valueInode = BinaryPrimitives.ReadUInt32LittleEndian(container[(position + 4)..]);
            var valueSize = BinaryPrimitives.ReadUInt32LittleEndian(container[(position + 8)..]);
            var entryLength = (Ext4MaintenanceConstants.XattrEntryHeaderSize + nameLength + 3) & ~3;
            if (entryLength > limit - position || position + Ext4MaintenanceConstants.XattrEntryHeaderSize + nameLength > limit)
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
                    "Extended attribute entry name is truncated."));
                return entries;
            }

            if (nameIndex >= NameIndexPrefixes.Length)
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
                    $"Extended attribute entry uses unknown namespace index {nameIndex}."));
                position += entryLength;
                continue;
            }

            var shortName = Encoding.UTF8.GetString(container.Slice(position + Ext4MaintenanceConstants.XattrEntryHeaderSize, nameLength));
            var name = ResolveName(nameIndex, shortName);
            if (!names.Add(name))
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrDuplicate,
                    $"Extended attribute '{name}' appears more than once."));
            }

            if (valueSize > Ext4MaintenanceConstants.MaximumXattrValueSize)
            {
                problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrValueOutOfRange,
                    $"Extended attribute '{name}' value size {valueSize} exceeds the supported limit."));
                position += entryLength;
                continue;
            }

            byte[] value = [];
            if (valueInode != 0)
            {
                if ((valueOffset != 0))
                {
                    problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
                        $"Extended attribute '{name}' references an inode with a non-zero value offset."));
                }
            }
            else
            {
                var absolute = valueBase + valueOffset;
                if (valueSize != 0 && (absolute < firstEntry || absolute > limit || valueSize > (uint)(limit - absolute)))
                {
                    problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrValueOutOfRange,
                        $"Extended attribute '{name}' value lies outside its container."));
                    position += entryLength;
                    continue;
                }

                if (valueSize != 0)
                {
                    firstValue = Math.Min(firstValue, absolute);
                    value = container.Slice(absolute, (int)valueSize).ToArray();
                }
            }

            entries.Add(new Ext4XattrEntry(name, shortName, nameIndex, value, valueInode, valueSize));
            position += entryLength;
        }

        problems.Add(new Ext4XattrProblem(Ext4MaintenanceIssueKind.XattrEntryInvalid,
            "Extended attribute list has no terminator."));
        return entries.Count == 0 ? null : entries;
    }
}