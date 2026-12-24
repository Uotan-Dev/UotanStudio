using System.Text.Json;
using System.Text.Json.Nodes;

namespace UotanStudio.Comm.Protocols.SpacemiT;

/// <summary>
/// One entry of a SpacemiT partition table JSON (the <c>partition_*.json</c> files inside
/// flash packages).
/// <para>SpacemiT 分区表 JSON（烧录包内 <c>partition_*.json</c> 文件）中的一个条目。</para>
/// </summary>
/// <param name="Name">Partition name, used as the <c>flash:&lt;name&gt;</c> target. <para>分区名，用作 <c>flash:&lt;name&gt;</c> 的目标。</para></param>
/// <param name="Offset">Byte offset of the partition on storage; -1 when absent. <para>分区在存储上的字节偏移；缺失时为 -1。</para></param>
/// <param name="Size">Partition size in bytes; -1 means "until end of storage". <para>分区大小（字节）；-1 表示“直到存储末尾”。</para></param>
/// <param name="Images">Image file paths to flash, in order; empty when the entry has no image reference. <para>按顺序刷写的镜像文件路径；条目未引用镜像时为空。</para></param>
/// <param name="Compress">Vendor compression hint (e.g. "gzip-5"); a <c>gzip-N</c> hint overrides the per-run gzip level for this partition's chunked transfer. <para>厂商压缩提示（如 "gzip-5"）；<c>gzip-N</c> 提示会覆盖该分区分块传输所用的全局 gzip 级别。</para></param>
/// <param name="Hidden">Whether the partition is marked hidden in the table. <para>分区在表中是否标记为隐藏。</para></param>
/// <param name="VolumeImages">
/// Images for the entry's NAND volumes ("volume_images" JSON object mapping a volume name such as
/// "bootfs" to an image reference); each volume is flashed as the synthesized target
/// <c>&lt;partition name&gt;-&lt;volume name&gt;</c> (e.g. "user-bootfs"), mirroring the device flow
/// that writes a volume with <c>fastboot flash &lt;partition&gt;-&lt;volume&gt; &lt;image&gt;</c>.
/// Empty when the entry declares no volume images.
/// <para>条目各 NAND 卷的镜像（"volume_images" JSON 对象，卷名如 "bootfs" 映射到镜像引用）；每卷按合成目标
/// <c>&lt;分区名&gt;-&lt;卷名&gt;</c>（如 "user-bootfs"）刷写，对应设备端以
/// <c>fastboot flash &lt;分区&gt;-&lt;卷&gt; &lt;镜像&gt;</c> 写卷的流程。条目未声明卷镜像时为空。</para>
/// </param>
public sealed record SpacemiTPartitionEntry(
    string Name,
    long Offset,
    long Size,
    IReadOnlyList<string> Images,
    string? Compress,
    bool Hidden,
    IReadOnlyDictionary<string, string> VolumeImages);

/// <summary>
/// A parsed SpacemiT partition table: a format (GPT or MTD) and an ordered partition list.
/// <para>解析后的 SpacemiT 分区表：format（GPT 或 MTD）与有序分区列表。</para>
/// </summary>
public sealed class SpacemiTPartitionTable
{
    private const int MaxPartitions = 512;
    private const int MaxImagesPerPartition = 64;
    private const int MaxVolumesPerPartition = 64;

    /// <summary>
    /// Gets the table format sent to the device as <c>flash:&lt;format&gt;</c> when writing
    /// the partition table ("gpt" or "mtd").
    /// <para>获取分区表 format；写表时以 <c>flash:&lt;format&gt;</c> 发给设备（"gpt" 或 "mtd"）。</para>
    /// </summary>
    public string Format { get; }

    /// <summary>Gets the ordered partition entries. <para>获取有序的分区条目。</para></summary>
    public IReadOnlyList<SpacemiTPartitionEntry> Partitions { get; }

    /// <summary>
    /// Initializes a parsed partition table.
    /// <para>以解析结果初始化分区表。</para>
    /// </summary>
    public SpacemiTPartitionTable(string format, IReadOnlyList<SpacemiTPartitionEntry> partitions)
    {
        Format = format;
        Partitions = partitions;
    }

    /// <summary>
    /// Loads a partition table from a file in the flash package.
    /// <para>从烧录包中的文件加载分区表。</para>
    /// </summary>
    /// <param name="path">Path to a <c>partition_*.json</c> file. <para><c>partition_*.json</c> 文件路径。</para></param>
    /// <returns>The parsed table. <para>解析后的分区表。</para></returns>
    /// <exception cref="InvalidDataException">The file is not a valid SpacemiT partition table. <para>文件不是有效的 SpacemiT 分区表。</para></exception>
    /// <exception cref="IOException">The file cannot be read. <para>文件无法读取。</para></exception>
    public static SpacemiTPartitionTable Load(string path)
    {
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    /// <summary>
    /// Parses a partition table from untrusted JSON.
    /// <para>从不可信 JSON 解析分区表。</para>
    /// </summary>
    /// <param name="stream">JSON source, read to EOF bounded by the parser. <para>JSON 来源，由解析器有界地读到末尾。</para></param>
    /// <returns>The parsed table. <para>解析后的分区表。</para></returns>
    /// <exception cref="InvalidDataException">The JSON is not a valid SpacemiT partition table. <para>JSON 不是有效的 SpacemiT 分区表。</para></exception>
    public static SpacemiTPartitionTable Parse(Stream stream)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(stream,
                new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    MaxDepth = 16,
                });
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("Malformed partition table JSON.", e);
        }

        if (root is not JsonObject obj)
        {
            throw new InvalidDataException("Partition table root must be an object.");
        }

        var format = TryGetString(obj, "format")?.Trim() ?? string.Empty;
        if (format.Length == 0)
        {
            throw new InvalidDataException("Partition table is missing a usable 'format' value.");
        }

        if (!format.Equals(SpacemiTConstants.PartitionFormatGpt, StringComparison.Ordinal) &&
            !format.Equals(SpacemiTConstants.PartitionFormatMtd, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Partition table 'format' must be '{SpacemiTConstants.PartitionFormatGpt}' or '{SpacemiTConstants.PartitionFormatMtd}', not '{format}'.");
        }

        if (obj["partitions"] is not JsonArray array || array.Count == 0)
        {
            throw new InvalidDataException("Partition table has no 'partitions' array.");
        }

        if (array.Count > MaxPartitions)
        {
            throw new InvalidDataException($"Partition table declares {array.Count} partitions, above the {MaxPartitions} limit.");
        }

        var partitions = new List<SpacemiTPartitionEntry>(array.Count);
        foreach (var item in array)
        {
            if (item is not JsonObject entry)
            {
                throw new InvalidDataException("Partition entries must be objects.");
            }

            var name = TryGetString(entry, "name")?.Trim() ?? string.Empty;
            if (name.Length == 0 || name.Length > 64)
            {
                throw new InvalidDataException("Partition name is missing or too long.");
            }

            var images = ParseImages(entry["image"]);
            var hidden = GetHiddenFlag(entry) ||
                (format.Equals(SpacemiTConstants.PartitionFormatGpt, StringComparison.Ordinal) &&
                 name.StartsWith("bootinfo", StringComparison.Ordinal));
            var partition = new SpacemiTPartitionEntry(
                name,
                TryParseSize(entry["offset"]),
                TryParseSize(entry["size"]),
                images,
                TryGetString(entry, "compress")?.Trim(),
                hidden,
                ParseVolumeImages(entry["volume_images"]));
            partitions.Add(partition);
        }

        return new SpacemiTPartitionTable(format, partitions);
    }

    /// <summary>
    /// Reads a string property without throwing on non-string JSON values; the device parser
    /// silently ignores wrong-typed fields, so a non-string value reads as absent.
    /// <para>读取字符串属性，且在 JSON 值类型不符时不抛异常；设备端解析器会静默忽略类型错误的
    /// 字段，因此类型不符的值按缺失处理。</para>
    /// </summary>
    private static string? TryGetString(JsonObject entry, string key) =>
        entry[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// Reads the <c>hidden</c> flag the way the device parser does: a JSON boolean, or the exact
    /// string <c>"true"</c>; anything else (including other strings) means not hidden. A GPT entry whose
    /// name begins with <c>bootinfo</c> is hidden even without the flag, as the device parser defaults it.
    /// <para>按设备端解析器的方式读取 <c>hidden</c> 标志：JSON 布尔值，或精确的字符串
    /// <c>"true"</c>；其余任何值（包括其它字符串）均表示非隐藏。GPT 条目中名称以 <c>bootinfo</c>
    /// 开头的分区即使没有该标志也按隐藏处理，这是设备端解析器的默认行为。</para>
    /// </summary>
    private static bool GetHiddenFlag(JsonObject entry)
    {
        if (entry["hidden"] is not JsonValue value)
        {
            return false;
        }

        if (value.TryGetValue<bool>(out var flag))
        {
            return flag;
        }

        return value.TryGetValue<string>(out var text) && text.Equals("true", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> ParseImages(JsonNode? node) => node switch
    {
        JsonValue value when value.TryGetValue<string>(out var single) => [single],
        JsonArray array => ParseImageArray(array),
        _ => [],
    };

    /// <summary>
    /// Parses the <c>volume_images</c> object the way the device parser treats optional fields:
    /// a missing or wrong-typed value yields no volumes, string values are trimmed and blank
    /// entries are dropped.
    /// <para>按设备端解析器对可选字段的处理方式解析 <c>volume_images</c> 对象：缺失或类型不符的值
    /// 得到空卷表，字符串值去除首尾空白，空白条目被丢弃。</para>
    /// </summary>
    private static IReadOnlyDictionary<string, string> ParseVolumeImages(JsonNode? node)
    {
        if (node is not JsonObject obj || obj.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        if (obj.Count > MaxVolumesPerPartition)
        {
            throw new InvalidDataException($"Partition volume_images object declares {obj.Count} volumes, above the {MaxVolumesPerPartition} limit.");
        }

        var volumes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (volume, value) in obj)
        {
            var name = volume.Trim();
            if (name.Length == 0 ||
                value is not JsonValue jsonValue ||
                !jsonValue.TryGetValue<string>(out var image) ||
                image.Trim().Length == 0)
            {
                continue;
            }

            volumes[name] = image.Trim();
        }

        return volumes;
    }

    private static IReadOnlyList<string> ParseImageArray(JsonArray array)
    {
        if (array.Count > MaxImagesPerPartition)
        {
            throw new InvalidDataException($"Partition image list declares {array.Count} entries, above the {MaxImagesPerPartition} limit.");
        }

        var images = new List<string>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var image) && image.Trim().Length > 0)
            {
                images.Add(image.Trim());
            }
        }

        return images;
    }

    private static long TryParseSize(JsonNode? node)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var text))
        {
            return -1;
        }

        var parsed = SpacemiTSizeParser.Parse(text);
        return parsed < -1 ? -1 : parsed;
    }
}