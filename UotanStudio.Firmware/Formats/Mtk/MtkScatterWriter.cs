using System.Globalization;
using System.Text;

namespace UotanStudio.Firmware.Formats.Mtk;

/// <summary>Writes scatter metadata as flat or storage-grouped YAML that <see cref="MtkScatterReader"/> accepts.
/// <para>把 scatter 元数据写成 <see cref="MtkScatterReader"/> 接受的扁平或按存储分组的 YAML。</para></summary>
public static class MtkScatterWriter
{
    private const int MaximumTextLength = 1024 * 1024;
    private const int MaximumFieldCount = 64;
    private const int MaximumKeyLength = 128;
    private const int MaximumValueLength = 4096;
    private const int MaximumPartitionCount = 4096;
    private const int MaximumStorageCount = 8;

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

    private static readonly string[] ConfigFieldNames = ["config_version", "platform", "project"];
    private static readonly string[] FlatHeaderFieldNames = ["config_version", "platform", "project", "storage", "boot_channel", "block_size"];
    private static readonly string[] StorageFieldNames = ["storage", "boot_channel", "block_size"];

    /// <summary>Writes the document as UTF-8 YAML without a byte order mark and leaves the destination stream open.
    /// <para>把文档写成不带字节顺序标记的 UTF-8 YAML，并保持目标流打开。</para></summary>
    /// <param name="document">The metadata document to serialize; its typed fields are authoritative.
    /// <para>要序列化的元数据文档；以类型化字段为准。</para></param>
    /// <param name="destination">A writable stream; the writer writes from its current position and does not close it.
    /// <para>可写流；写入器从当前位置写入且不会关闭它。</para></param>
    /// <param name="cancellationToken">Cancellation checked while building the document and before writing.
    /// <para>构建文档期间及写入之前检查的取消令牌。</para></param>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> or <paramref name="destination"/> is <see langword="null"/>.
    /// <para><paramref name="document"/> 或 <paramref name="destination"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is not writable.
    /// <para><paramref name="destination"/> 不可写。</para></exception>
    /// <exception cref="InvalidDataException">The document exceeds the reader's structural limits, misses a required value, or contains an invalid index.
    /// <para>文档超出读取器的结构上限、缺少必需值或含无效索引。</para></exception>
    /// <exception cref="OperationCanceledException">The caller cancelled before the document was written.
    /// <para>调用方在文档写入之前取消了操作。</para></exception>
    public static void Write(MtkScatterDocument document, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
        {
            throw new ArgumentException("The scatter destination stream is not writable.", nameof(destination));
        }
        cancellationToken.ThrowIfCancellationRequested();
        var text = Build(document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = new UTF8Encoding(false).GetBytes(text);
        destination.Write(bytes, 0, bytes.Length);
        destination.Flush();
    }

    private static string Build(MtkScatterDocument document, CancellationToken cancellationToken)
    {
        if (document.Storages is null || document.Storages.Count is 0 or > MaximumStorageCount)
        {
            throw new InvalidDataException($"A scatter document must contain between 1 and {MaximumStorageCount} storage layouts.");
        }
        for (var index = 0; index < document.Storages.Count; index++)
        {
            if (document.Storages[index] is null)
            {
                throw new InvalidDataException("The scatter document contains a null storage layout.");
            }
        }
        if (document.PlatformFields is null)
        {
            throw new InvalidDataException("The scatter document has no platform fields.");
        }
        ValidateRequiredText(document.ConfigVersion, "config_version");
        ValidateRequiredText(document.Platform, "platform");
        ValidateRequiredText(document.Project, "project");
        var single = document.Storages.Count == 1 ? document.Storages[0] : null;
        var flat = single is not null && single.Fields is not null && FieldsEqual(document.PlatformFields, single.Fields);
        var builder = new StringBuilder();
        AppendHeader(builder, document, flat ? single : null);
        cancellationToken.ThrowIfCancellationRequested();
        var partitionTotal = 0;
        if (flat)
        {
            ValidateStorage(single!);
            AppendPartitions(builder, 0, single!, ref partitionTotal, cancellationToken);
        }
        else
        {
            AppendStorages(builder, document, ref partitionTotal, cancellationToken);
        }
        if (builder.Length > MaximumTextLength)
        {
            throw new InvalidDataException($"The scatter text exceeds the reader's {MaximumTextLength}-character limit.");
        }
        return builder.ToString();
    }

    private static void AppendHeader(StringBuilder builder, MtkScatterDocument document, MtkScatterStorage? flatStorage)
    {
        var fields = new List<(string Key, string Value)>(6 + document.PlatformFields.Count)
        {
            ("config_version", document.ConfigVersion),
            ("platform", document.Platform),
            ("project", document.Project)
        };
        var typedNames = ConfigFieldNames;
        if (flatStorage is not null)
        {
            ValidateRequiredText(flatStorage.Name, "storage");
            ValidateRequiredText(flatStorage.BootChannel, "boot_channel");
            if (flatStorage.BlockSize == 0)
            {
                throw new InvalidDataException("The scatter storage block_size must be positive.");
            }
            fields.Add(("storage", flatStorage.Name));
            fields.Add(("boot_channel", flatStorage.BootChannel));
            fields.Add(("block_size", FormatHex(flatStorage.BlockSize)));
            typedNames = FlatHeaderFieldNames;
        }
        foreach (var pair in document.PlatformFields)
        {
            if (!Contains(typedNames, pair.Key))
            {
                fields.Add((pair.Key, pair.Value));
            }
        }
        ValidateFields(fields, "platform header");
        builder.Append("- general: MTK_PLATFORM_CFG\n");
        builder.Append("  info:\n");
        AppendMappingSequenceItem(builder, 4, fields);
    }

    private static void AppendStorages(StringBuilder builder, MtkScatterDocument document, ref int partitionTotal,
        CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var storage in document.Storages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateStorage(storage);
            if (!names.Add(storage.Name))
            {
                throw new InvalidDataException($"The scatter document contains duplicate storage name '{storage.Name}'.");
            }
            var fields = new List<(string Key, string Value)>(3 + storage.Fields.Count)
            {
                ("storage", storage.Name),
                ("boot_channel", storage.BootChannel),
                ("block_size", FormatHex(storage.BlockSize))
            };
            foreach (var pair in storage.Fields)
            {
                if (!Contains(StorageFieldNames, pair.Key))
                {
                    fields.Add((pair.Key, pair.Value));
                }
            }
            ValidateFields(fields, $"storage '{storage.Name}'");
            builder.Append("- storage_type: ");
            AppendScalar(builder, storage.Name);
            builder.Append('\n');
            builder.Append("  description:\n");
            builder.Append("    - general: MTK_STORAGE_CFG\n");
            builder.Append("      info:\n");
            AppendMappingSequenceItem(builder, 8, fields);
            AppendPartitions(builder, 4, storage, ref partitionTotal, cancellationToken);
        }
    }

    private static void ValidateStorage(MtkScatterStorage storage)
    {
        if (storage is null)
        {
            throw new InvalidDataException("The scatter document contains a null storage layout.");
        }
        ValidateRequiredText(storage.Name, "storage");
        ValidateRequiredText(storage.BootChannel, "boot_channel");
        if (storage.BlockSize == 0)
        {
            throw new InvalidDataException("The scatter storage block_size must be positive.");
        }
        if (storage.Fields is null)
        {
            throw new InvalidDataException("The scatter storage has no fields.");
        }
        if (storage.Partitions is null || storage.Partitions.Count == 0)
        {
            throw new InvalidDataException("The scatter storage has no partition entries.");
        }
    }

    private static void AppendPartitions(StringBuilder builder, int indent, MtkScatterStorage storage,
        ref int partitionTotal, CancellationToken cancellationToken)
    {
        var indices = new HashSet<uint>();
        foreach (var partition in storage.Partitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (partitionTotal >= MaximumPartitionCount)
            {
                throw new InvalidDataException($"The scatter document contains more than {MaximumPartitionCount} partition entries.");
            }
            partitionTotal++;
            AppendPartition(builder, indent, partition, indices);
        }
    }

    private static void AppendPartition(StringBuilder builder, int indent, MtkScatterPartition partition, HashSet<uint> indices)
    {
        if (partition is null)
        {
            throw new InvalidDataException("The scatter document contains a null partition entry.");
        }
        ValidatePartitionIndex(partition.Index, indices);
        ValidateRequiredText(partition.Name, "partition_name");
        ValidateRequiredText(partition.FileName, "file_name");
        ValidateRequiredText(partition.Type, "type");
        ValidateRequiredText(partition.Region, "region");
        ValidateRequiredText(partition.Storage, "storage");
        ValidateRequiredText(partition.OperationType, "operation_type");
        if (partition.Fields is null)
        {
            throw new InvalidDataException($"The scatter partition '{partition.Name}' has no fields.");
        }
        var fields = new List<(string Key, string Value)>(16)
        {
            ("partition_index", partition.Index),
            ("partition_name", partition.Name),
            ("file_name", partition.FileName),
            ("is_download", FormatBoolean(partition.IsDownload)),
            ("type", partition.Type),
            ("linear_start_addr", FormatHex(partition.LinearStartAddress)),
            ("physical_start_addr", FormatHex(partition.PhysicalStartAddress)),
            ("partition_size", FormatHex(partition.Size)),
            ("region", partition.Region),
            ("storage", partition.Storage),
            ("boundary_check", FormatBoolean(partition.BoundaryCheck)),
            ("is_reserved", FormatBoolean(partition.IsReserved)),
            ("operation_type", partition.OperationType)
        };
        foreach (var pair in partition.Fields)
        {
            if (!CanonicalPartitionFields.Contains(pair.Key))
            {
                fields.Add((pair.Key, pair.Value));
            }
        }
        ValidateFields(fields, $"partition '{partition.Name}'");
        AppendMappingSequenceItem(builder, indent, fields);
    }

    private static void ValidatePartitionIndex(string? index, HashSet<uint> indices)
    {
        if (string.IsNullOrWhiteSpace(index) || !index.StartsWith("SYS", StringComparison.Ordinal)
            || !uint.TryParse(index.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || !indices.Add(number))
        {
            throw new InvalidDataException("The scatter document contains an invalid or duplicate partition index.");
        }
    }

    private static void ValidateRequiredText(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidDataException($"The scatter field '{fieldName}' is required.");
        }
        if (value.Length > MaximumValueLength)
        {
            throw new InvalidDataException($"The scatter field '{fieldName}' exceeds {MaximumValueLength} characters.");
        }
    }

    private static void ValidateFields(IReadOnlyList<(string Key, string Value)> fields, string owner)
    {
        if (fields.Count > MaximumFieldCount)
        {
            throw new InvalidDataException($"The scatter {owner} exceeds {MaximumFieldCount} fields.");
        }
        foreach (var (key, value) in fields)
        {
            if (key.Length > MaximumKeyLength)
            {
                throw new InvalidDataException($"The scatter {owner} has a field key longer than {MaximumKeyLength} characters.");
            }
            if (value.Length > MaximumValueLength)
            {
                throw new InvalidDataException($"The scatter {owner} field '{key}' exceeds {MaximumValueLength} characters.");
            }
        }
    }

    private static void AppendMappingSequenceItem(StringBuilder builder, int indent, IReadOnlyList<(string Key, string Value)> fields)
    {
        for (var index = 0; index < fields.Count; index++)
        {
            var (key, value) = fields[index];
            builder.Append(' ', index == 0 ? indent : indent + 2);
            if (index == 0)
            {
                builder.Append("- ");
            }
            AppendScalar(builder, key);
            builder.Append(": ");
            AppendScalar(builder, value);
            builder.Append('\n');
        }
    }

    private static void AppendScalar(StringBuilder builder, string value)
    {
        if (IsPlainScalar(value))
        {
            builder.Append(value);
            return;
        }
        builder.Append('"');
        foreach (var character in value)
        {
            switch (character)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\u0085': builder.Append("\\u0085"); break;
                case '\u2028': builder.Append("\\u2028"); break;
                case '\u2029': builder.Append("\\u2029"); break;
                default:
                    if (character < ' ' || character == '\u007F')
                    {
                        builder.Append("\\x").Append(((int)character).ToString("X2", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }
                    break;
            }
        }
        builder.Append('"');
    }

    private static bool IsPlainScalar(string value)
    {
        if (value.Length == 0 || value is "~" or "null" or "Null" or "NULL")
        {
            return false;
        }
        var first = value[0];
        if (!(char.IsAsciiLetterOrDigit(first) || first is '_' or '.'))
        {
            return false;
        }
        foreach (var character in value)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-' or '+' or '/'))
            {
                return false;
            }
        }
        return !(value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("no", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase)
            || value.Equals("off", StringComparison.OrdinalIgnoreCase)
            || value.Equals("y", StringComparison.OrdinalIgnoreCase)
            || value.Equals("n", StringComparison.OrdinalIgnoreCase));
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

    private static bool Contains(string[] names, string key)
    {
        foreach (var name in names)
        {
            if (string.Equals(name, key, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatHex(ulong value) => "0x" + value.ToString("X", CultureInfo.InvariantCulture);

    private static string FormatBoolean(bool value) => value ? "true" : "false";
}