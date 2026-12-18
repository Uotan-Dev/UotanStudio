using System.Text;

namespace UotanStudio.Firmware.Formats.Gpt;

/// <summary>One carveable image produced from a GPT whole-disk layout.</summary>
/// <param name="Name">Output image file name, unique within the layout. <para>输出镜像文件名，在布局内唯一。</para></param>
/// <param name="ByteOffset">Absolute byte offset in the disk image. <para>在整盘镜像中的绝对字节偏移。</para></param>
/// <param name="ByteLength">Exact byte length of the region. <para>该区域的精确字节长度。</para></param>
/// <param name="IsGptTable">Whether the region is the primary or backup GPT table image. <para>该区域是否为主 GPT 或备份 GPT 表镜像。</para></param>
internal sealed record GptImageRegion(string Name, long ByteOffset, long ByteLength, bool IsGptTable);

/// <summary>
/// Partition and GPT-table carving plan for one whole-disk GPT image, built either from a validated primary header
/// prefix or from a fully validated <see cref="GptTable"/>. Regions are ordered by byte offset: the primary GPT image
/// first (protective MBR, primary header and entry array), then every partition as its own <c>.img</c>, then the
/// backup GPT image (backup entry array and backup header).
/// <para>一个整盘 GPT 镜像的分区与 GPT 表切分计划，可由已校验的主头前缀或完整校验的 <see cref="GptTable"/> 构建。
/// 区域按字节偏移排列：先是主 GPT 镜像（保护性 MBR、主头部与条目数组），随后每个分区各为独立 <c>.img</c>，
/// 最后是备份 GPT 镜像（备份条目数组与备份头部）。</para>
/// </summary>
internal sealed class GptDiskLayout
{
    /// <summary>File name of the primary GPT table image. <para>主 GPT 表镜像的文件名。</para></summary>
    internal const string PrimaryGptImageName = "gpt_main.img";

    /// <summary>File name of the backup GPT table image. <para>备份 GPT 表镜像的文件名。</para></summary>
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

    /// <summary>Logical block size in bytes. <para>逻辑块大小（字节）。</para></summary>
    internal int BlockSize { get; }

    /// <summary>Total logical block count of the disk image. <para>整盘镜像的总逻辑块数。</para></summary>
    internal ulong BlockCount { get; }

    /// <summary>First usable LBA declared by the primary header. <para>主头部声明的首个可用 LBA。</para></summary>
    internal ulong FirstUsableLba { get; }

    /// <summary>Last usable LBA declared by the primary header. <para>主头部声明的最后可用 LBA。</para></summary>
    internal ulong LastUsableLba { get; }

    /// <summary>Number of slots in the partition entry array. <para>分区条目数组的槽位数。</para></summary>
    internal uint PartitionEntryCount { get; }

    /// <summary>Size of one partition entry in bytes. <para>单个分区条目的字节大小。</para></summary>
    internal uint PartitionEntrySize { get; }

    /// <summary>LBA of the primary partition entry array. <para>主分区条目数组的 LBA。</para></summary>
    internal ulong PrimaryEntryArrayLba { get; }

    /// <summary>LBA of the backup partition entry array. <para>备份分区条目数组的 LBA。</para></summary>
    internal ulong BackupEntryArrayLba { get; }

    /// <summary>Validated non-empty partitions in entry-table order. <para>按条目表顺序排列的已校验非空分区。</para></summary>
    internal IReadOnlyList<GptPartition> Partitions { get; }

    /// <summary>Carveable images ordered by byte offset. <para>按字节偏移排列的可切分镜像。</para></summary>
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