using System.Text;

namespace UotanStudio.Firmware.Formats.Gpt;

internal sealed record GptImageRegion(string Name, long ByteOffset, long ByteLength, bool IsGptTable);

internal sealed class GptDiskLayout
{
    internal const string PrimaryGptImageName = "gpt_main.img";

    internal const string BackupGptImageName = "gpt_backup.img";

    private readonly Dictionary<string, GptImageRegion> _regionsByName;

    internal GptDiskLayout(int blockSize, ulong blockCount, ulong firstUsableLba, ulong lastUsableLba,
        uint partitionEntryCount, uint partitionEntrySize, ulong primaryEntryArrayLba, ulong backupEntryArrayLba,
        IReadOnlyList<GptPartition> partitions)
    {
        BlockSize = blockSize;
        BlockCount = blockCount;
        FirstUsableLba = firstUsableLba;
        LastUsableLba = lastUsableLba;
        PartitionEntryCount = partitionEntryCount;
        PartitionEntrySize = partitionEntrySize;
        PrimaryEntryArrayLba = primaryEntryArrayLba;
        BackupEntryArrayLba = backupEntryArrayLba;
        Partitions = partitions;

        var arrayBytes = (ulong)partitionEntryCount * partitionEntrySize;
        var arrayBlocks = (arrayBytes + (ulong)blockSize - 1) / (ulong)blockSize;
        var primaryBlocks = checked(primaryEntryArrayLba + arrayBlocks);
        if (primaryBlocks > blockCount || backupEntryArrayLba >= blockCount
            || backupEntryArrayLba + arrayBlocks > blockCount - 1)
        {
            throw new InvalidDataException("The GPT table regions do not fit inside the disk image.");
        }

        var regions = new List<GptImageRegion>(partitions.Count + 2);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        names.Add(PrimaryGptImageName);
        names.Add(BackupGptImageName);
        regions.Add(new GptImageRegion(PrimaryGptImageName, 0,
            checked((long)(primaryBlocks * (ulong)blockSize)), true));
        foreach (var partition in partitions.OrderBy(partition => partition.ByteOffset).ThenBy(partition => partition.Index))
        {
            var candidate = PartitionImageName(partition);
            var stem = Path.GetFileNameWithoutExtension(candidate);
            var extension = Path.GetExtension(candidate);
            var unique = candidate;
            for (var suffix = 2; !names.Add(unique); suffix++)
            {
                unique = $"{stem}_{suffix}{extension}";
            }

            regions.Add(new GptImageRegion(unique, partition.ByteOffset, partition.ByteLength, false));
        }

        regions.Add(new GptImageRegion(BackupGptImageName,
            checked((long)(backupEntryArrayLba * (ulong)blockSize)),
            checked((long)((blockCount - backupEntryArrayLba) * (ulong)blockSize)), true));
        Regions = regions;
        _regionsByName = regions.ToDictionary(region => region.Name, StringComparer.OrdinalIgnoreCase);
    }

    internal int BlockSize { get; }

    internal ulong BlockCount { get; }

    internal ulong FirstUsableLba { get; }

    internal ulong LastUsableLba { get; }

    internal uint PartitionEntryCount { get; }

    internal uint PartitionEntrySize { get; }

    internal ulong PrimaryEntryArrayLba { get; }

    internal ulong BackupEntryArrayLba { get; }

    internal IReadOnlyList<GptPartition> Partitions { get; }

    internal IReadOnlyList<GptImageRegion> Regions { get; }

    /// <summary>Looks up a region by its image file name, ignoring case. <para>按镜像文件名（忽略大小写）查找区域。</para></summary>
    internal bool TryGetRegion(string name, out GptImageRegion region) => _regionsByName.TryGetValue(name, out region!);

    /// <summary>Builds the carving plan from a fully validated primary/backup GPT table.
    /// <para>从完整校验的 GPT 主备表构建切分计划。</para></summary>
    internal static GptDiskLayout FromTable(GptTable table) => new(table.BlockSize, table.BlockCount,
        table.FirstUsableLba, table.LastUsableLba, table.PartitionEntryCount, table.PartitionEntrySize,
        table.PrimaryEntryArrayLba, table.BackupEntryArrayLba, table.Partitions);

    /// <summary>Makes a safe, non-empty <c>.img</c> file name from a partition name, falling back to its slot index.
    /// <para>由分区名生成安全非空的 <c>.img</c> 文件名，空名回退到槽位编号。</para></summary>
    private static string PartitionImageName(GptPartition partition)
    {
        var source = partition.Name;
        var builder = new StringBuilder(source.Length + 8);
        foreach (var character in source)
        {
            builder.Append(character < 32 || character is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
                ? '_'
                : character);
        }

        var text = builder.ToString().Trim().TrimEnd('.', ' ');
        if (text.Length == 0 || text is "." or "..")
        {
            text = $"partition_{partition.Index}";
        }

        if (text.Length > 96)
        {
            text = text[..96];
        }

        return text + ".img";
    }
}