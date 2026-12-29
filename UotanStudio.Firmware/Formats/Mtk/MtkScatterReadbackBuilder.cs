using System.Collections.ObjectModel;
using System.Globalization;

namespace UotanStudio.Firmware.Formats.Mtk;

/// <summary>A user-area partition geometry captured from a device GPT readback.
/// <para>从设备 GPT 回读得到的用户区分区几何信息。</para></summary>
/// <param name="Name">The GPT partition name used to match the scatter template.
/// <para>用于匹配 scatter 模板的 GPT 分区名。</para></param>
/// <param name="ByteOffset">The partition's absolute byte offset within the user area.
/// <para>分区在用户区内的绝对字节偏移。</para></param>
/// <param name="ByteLength">The positive partition byte length; zero is rejected by the builder.
/// <para>正的分区字节长度；构建器拒绝零长度。</para></param>
public sealed record MtkScatterReadbackPartition(string Name, ulong ByteOffset, ulong ByteLength);

/// <summary>A non-fatal finding produced while building a scatter document.
/// <para>构建 scatter 文档时产生的非致命发现。</para></summary>
/// <param name="PartitionName">The template partition the finding applies to.
/// <para>该发现对应的模板分区。</para></param>
/// <param name="Message">A diagnostic English message explaining the policy adjustment.
/// <para>说明策略调整的英文诊断消息。</para></param>
public sealed record MtkScatterBuildWarning(string PartitionName, string Message);

/// <summary>The generated scatter document and its non-fatal warnings.
/// <para>生成的 scatter 文档及其非致命警告。</para></summary>
/// <param name="Document">The rebuilt metadata document with template policy and device geometry.
/// <para>带模板策略与设备几何信息的重建元数据文档。</para></param>
/// <param name="Warnings">Policy adjustments in template partition order.
/// <para>按模板分区顺序排列的策略调整警告。</para></param>
public sealed record MtkScatterBuildResult(MtkScatterDocument Document, IReadOnlyList<MtkScatterBuildWarning> Warnings);

/// <summary>Rebuilds a scatter document from one single-layout template and device readback information, keeping the template's type, operation and download policy instead of inferring image types from names.
/// <para>基于单个存储布局的模板与设备回读信息重建 scatter 文档，沿用模板的类型、操作与下载策略，不从分区名推断镜像类型。</para></summary>
public static class MtkScatterReadbackBuilder
{
    private const string NoneFileName = "NONE";
    private const string MissingImageMessage = "No image file was supplied for this download-enabled partition; download disabled.";
    private const string AbsentPartitionMessage = "The template partition is absent from the device partitions; download disabled.";

    private static readonly HashSet<string> CanonicalPartitionFields = new(StringComparer.Ordinal)
    {
        "partition_index",
        "partition_name",
        "file_name",
        "is_download",
        "type",
        "linear_start_addr",
        "physical_start_addr",
        "partition_size",
        "region",
        "storage",
        "boundary_check",
        "is_reserved",
        "operation_type"
    };

    /// <summary>Builds a scatter document by applying device partition geometry to a single-layout template while preserving the template's download policy.
    /// <para>把设备分区几何信息应用到单布局模板上，同时保留模板的下载策略。</para></summary>
    /// <param name="template">The parsed template scatter; it must contain exactly one storage layout.
    /// <para>已解析的模板 scatter；必须恰含一个存储布局。</para></param>
    /// <param name="devicePartitions">Unique device partitions with positive lengths; names match template partitions case-insensitively.
    /// <para>名称唯一且长度为正的设备分区；名称按大小写不敏感方式匹配模板分区。</para></param>
    /// <param name="imageFileNames">Available image file names keyed by partition name case-insensitively; empty or NONE values count as missing.
    /// <para>按分区名（大小写不敏感）索引的可用镜像文件名；空值或 NONE 视为缺失。</para></param>
    /// <returns>The rebuilt document and a warning for each policy adjustment.
    /// <para>重建后的文档，以及每项策略调整对应的警告。</para></returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.
    /// <para>某个必需参数为 <see langword="null"/>。</para></exception>
    /// <exception cref="InvalidDataException">The template is unusable, a device partition is malformed, the device set contains a partition missing from the template, or the template storage has no partitions.
    /// <para>模板不可用、设备分区不合法、设备分区集含模板缺少的分区，或模板存储没有分区。</para></exception>
    /// <exception cref="NotSupportedException">The template has more than one storage layout.
    /// <para>模板包含多个存储布局。</para></exception>
    public static MtkScatterBuildResult Build(MtkScatterDocument template,
        IReadOnlyList<MtkScatterReadbackPartition> devicePartitions,
        IReadOnlyDictionary<string, string> imageFileNames)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(devicePartitions);
        ArgumentNullException.ThrowIfNull(imageFileNames);
        if (template.PlatformFields is null)
        {
            throw new InvalidDataException("The scatter template has no platform fields.");
        }
        if (template.Storages is null || template.Storages.Count == 0)
        {
            throw new InvalidDataException("The scatter template has no storage layout.");
        }
        if (template.Storages.Count > 1)
        {
            throw new NotSupportedException("The scatter template has more than one storage layout; the readback builder supports exactly one.");
        }
        var storage = template.Storages[0];
        if (storage is null || storage.Fields is null)
        {
            throw new InvalidDataException("The scatter template contains no usable storage layout.");
        }
        if (storage.Partitions is null)
        {
            throw new InvalidDataException("The scatter template storage has no partition entries.");
        }
        var devices = new Dictionary<string, MtkScatterReadbackPartition>(StringComparer.OrdinalIgnoreCase);
        foreach (var partition in devicePartitions)
        {
            if (partition is null)
            {
                throw new InvalidDataException("The device partition list contains a null entry.");
            }
            if (string.IsNullOrWhiteSpace(partition.Name))
            {
                throw new InvalidDataException("A device partition has an empty name.");
            }
            if (partition.ByteLength == 0)
            {
                throw new InvalidDataException($"The device partition '{partition.Name}' has a zero length.");
            }
            if (!devices.TryAdd(partition.Name, partition))
            {
                throw new InvalidDataException($"The device partition list contains duplicate name '{partition.Name}'.");
            }
        }
        var images = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in imageFileNames)
        {
            if (!string.IsNullOrEmpty(pair.Key))
            {
                images[pair.Key] = pair.Value;
            }
        }
        var templateNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var partition in storage.Partitions)
        {
            if (partition is null)
            {
                throw new InvalidDataException("The scatter template contains a null partition entry.");
            }
            if (string.IsNullOrWhiteSpace(partition.Name))
            {
                throw new InvalidDataException("The scatter template contains a partition without a name.");
            }
            if (partition.Fields is null)
            {
                throw new InvalidDataException($"The scatter template partition '{partition.Name}' has no fields.");
            }
            templateNames.Add(partition.Name);
        }
        var unknown = new List<string>();
        foreach (var name in devices.Keys)
        {
            if (!templateNames.Contains(name))
            {
                unknown.Add(name);
            }
        }
        if (unknown.Count > 0)
        {
            unknown.Sort(StringComparer.Ordinal);
            throw new InvalidDataException($"The device partition set contains partitions absent from the scatter template: {string.Join(", ", unknown)}.");
        }
        var flat = FieldsEqual(template.PlatformFields, storage.Fields);
        IReadOnlyDictionary<string, string> headerFields;
        IReadOnlyDictionary<string, string> storageFields;
        if (flat)
        {
            var shared = CloneFields(template.PlatformFields);
            headerFields = shared;
            storageFields = shared;
        }
        else
        {
            headerFields = CloneFields(template.PlatformFields);
            storageFields = CloneFields(storage.Fields);
        }
        var partitions = new List<MtkScatterPartition>(storage.Partitions.Count);
        var warnings = new List<MtkScatterBuildWarning>();
        foreach (var entry in storage.Partitions)
        {
            var linearAddress = entry.LinearStartAddress;
            var physicalAddress = entry.PhysicalStartAddress;
            var size = entry.Size;
            var specialMarker = IsSpecialMarker(linearAddress) || IsSpecialMarker(physicalAddress);
            var templateOnly = false;
            if (!specialMarker)
            {
                if (devices.TryGetValue(entry.Name, out var device))
                {
                    linearAddress = device.ByteOffset;
                    physicalAddress = device.ByteOffset;
                    size = device.ByteLength;
                }
                else
                {
                    templateOnly = true;
                }
            }
            var isDownload = entry.IsDownload;
            var fileName = NoneFileName;
            if (!isDownload)
            {
                isDownload = false;
                fileName = NoneFileName;
            }
            else if (IsGptTableName(entry.Name))
            {
                isDownload = false;
                fileName = NoneFileName;
            }
            else if (templateOnly && IsUserRegion(entry.Region))
            {
                isDownload = false;
                fileName = NoneFileName;
                warnings.Add(new MtkScatterBuildWarning(entry.Name, AbsentPartitionMessage));
            }
            else if (images.TryGetValue(entry.Name, out var supplied) && IsUsableImageName(supplied))
            {
                fileName = supplied;
            }
            else
            {
                isDownload = false;
                fileName = NoneFileName;
                warnings.Add(new MtkScatterBuildWarning(entry.Name, MissingImageMessage));
            }
            var fields = BuildPartitionFields(entry, fileName, isDownload, linearAddress, physicalAddress, size);
            partitions.Add(new MtkScatterPartition(entry.Index, entry.Name, fileName, isDownload, entry.Type,
                linearAddress, physicalAddress, size, entry.Region, entry.Storage, entry.BoundaryCheck,
                entry.IsReserved, entry.OperationType, fields));
        }
        var builtStorage = new MtkScatterStorage(storage.Name, storage.BootChannel, storage.BlockSize, storageFields,
            partitions.AsReadOnly());
        var document = new MtkScatterDocument(template.ConfigVersion, template.Platform, template.Project, headerFields,
            [builtStorage]);
        return new MtkScatterBuildResult(document, warnings.AsReadOnly());
    }

    private static IReadOnlyDictionary<string, string> BuildPartitionFields(MtkScatterPartition entry, string fileName,
        bool isDownload, ulong linearAddress, ulong physicalAddress, ulong size)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["partition_index"] = entry.Index,
            ["partition_name"] = entry.Name,
            ["file_name"] = fileName,
            ["is_download"] = FormatBoolean(isDownload),
            ["type"] = entry.Type,
            ["linear_start_addr"] = FormatHex(linearAddress),
            ["physical_start_addr"] = FormatHex(physicalAddress),
            ["partition_size"] = FormatHex(size),
            ["region"] = entry.Region,
            ["storage"] = entry.Storage,
            ["boundary_check"] = FormatBoolean(entry.BoundaryCheck),
            ["is_reserved"] = FormatBoolean(entry.IsReserved),
            ["operation_type"] = entry.OperationType
        };
        foreach (var pair in entry.Fields)
        {
            if (!CanonicalPartitionFields.Contains(pair.Key))
            {
                fields[pair.Key] = pair.Value;
            }
        }
        return new ReadOnlyDictionary<string, string>(fields);
    }

    private static IReadOnlyDictionary<string, string> CloneFields(IReadOnlyDictionary<string, string> source)
    {
        var copy = new Dictionary<string, string>(source.Count, StringComparer.Ordinal);
        foreach (var pair in source)
        {
            copy.Add(pair.Key, pair.Value);
        }
        return new ReadOnlyDictionary<string, string>(copy);
    }

    private static bool FieldsEqual(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }
        if (left.Count != right.Count)
        {
            return false;
        }
        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value) || !string.Equals(value, pair.Value, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsSpecialMarker(ulong address)
        => (address & 0xFFFF0000UL) == 0xFFFF0000UL || (address & 0xFFFF000000000000UL) == 0xFFFF000000000000UL;

    private static bool IsGptTableName(string? name)
        => string.Equals(name, "pgpt", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "sgpt", StringComparison.OrdinalIgnoreCase);

    private static bool IsUserRegion(string? region)
        => string.Equals(region, "EMMC_USER", StringComparison.OrdinalIgnoreCase)
            || string.Equals(region, "UFS_LU2", StringComparison.OrdinalIgnoreCase)
            || string.Equals(region, "SDMMC_USER", StringComparison.OrdinalIgnoreCase);

    private static bool IsUsableImageName(string? fileName)
        => !string.IsNullOrWhiteSpace(fileName)
            && !string.Equals(fileName, NoneFileName, StringComparison.OrdinalIgnoreCase);

    private static string FormatHex(ulong value) => "0x" + value.ToString("X", CultureInfo.InvariantCulture);

    private static string FormatBoolean(bool value) => value ? "true" : "false";
}