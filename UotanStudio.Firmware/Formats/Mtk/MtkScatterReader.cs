using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using UotanStudio.Diagnostics;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace UotanStudio.Firmware.Formats.Mtk;

/// <summary>Reads bounded text scatter metadata, supporting flat and storage-grouped layouts.
/// <para>读取有界文本 scatter 元数据，支持平面布局与按存储分组的布局。</para></summary>
public static class MtkScatterReader
{
    /// <summary>Parses metadata without resolving file paths, choosing a device or authorizing writes.
    /// <para>仅解析元数据，不解析文件路径、不选择设备，也不授权写入。</para></summary>
    /// <param name="source">Caller-owned UTF-8 stream, left open and consumed from its current position.
    /// <para>调用方持有的 UTF-8 流，从当前位置读取且调用后保持打开。</para></param>
    /// <param name="cancellationToken">Cancellation for bounded input reading and YAML events.
    /// <para>用于取消有界的输入读取与 YAML 事件处理。</para></param>
    /// <returns>Metadata retaining disabled entries, literal addresses and unknown scalar fields.
    /// <para>解析结果保留禁用条目、字面地址与未知标量字段。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.
    /// <para><paramref name="source"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested during reading or parsing.
    /// <para>读取或解析期间收到了取消请求。</para></exception>
    /// <exception cref="InvalidDataException">The text exceeds the size limit or violates the scatter structure, key, count or value bounds enforced during parsing.
    /// <para>文本超出大小上限，或违反解析时强制的 scatter 结构、键、数量与取值边界。</para></exception>
    public static MtkScatterDocument Read(Stream source, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        using var text = new StreamReader(source, new UTF8Encoding(false, true), false, 4096, leaveOpen: true);
        using var input = new BoundedReader(text, cancellationToken);
        try
        {
            var parser = new BoundedParser(new Parser(input), cancellationToken);
            parser.Consume<StreamStart>();
            parser.Consume<DocumentStart>();
            parser.Consume<SequenceStart>();
            var info = ReadHeader(parser, "MTK_PLATFORM_CFG");
            var storages = ReadLayouts(parser, info);
            parser.Consume<SequenceEnd>();
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            Span<char> tail = stackalloc char[1024];
            while (input.Read(tail) != 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new MtkScatterDocument(Required(info, "config_version"), Required(info, "platform"),
                Required(info, "project"), info, storages.AsReadOnly());
        }
        catch (YamlException exception)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Invalid scatter YAML.", exception), FirmwareErrorCodes.UnsupportedFormat);
        }
    }

    private static IReadOnlyDictionary<string, string> ReadHeader(IParser parser, string expected)
    {
        parser.Consume<MappingStart>();
        string? general = null;
        IReadOnlyDictionary<string, string>? info = null;
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            switch (parser.Consume<Scalar>().Value)
            {
                case "general" when general is null:
                    general = parser.Consume<Scalar>().Value;
                    break;
                case "info" when info is null:
                    parser.Consume<SequenceStart>();
                    info = ReadFields(parser);
                    parser.Consume<SequenceEnd>();
                    break;
                default:
                    throw Invalid("Unsupported or duplicate scatter header field.");
            }
        }
        if (general != expected || info is null)
        {
            throw Invalid("Invalid scatter header or missing info.");
        }
        return info;
    }

    private static List<MtkScatterStorage> ReadLayouts(IParser parser, IReadOnlyDictionary<string, string> info)
    {
        var storages = new List<MtkScatterStorage>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var totalPartitions = 0;
        do
        {
            if (storages.Count >= 8)
            {
                throw Invalid("Too many scatter storage layouts.");
            }
            parser.Consume<MappingStart>();
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            MtkScatterStorage? storage = null;
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                var key = parser.Consume<Scalar>().Value;
                if (key == "description" && parser.TryConsume<SequenceStart>(out _))
                {
                    if (storage is not null || fields.ContainsKey(key))
                    {
                        throw Invalid("Duplicate scatter description.");
                    }
                    var header = ReadHeader(parser, "MTK_STORAGE_CFG");
                    storage = ReadStorage(parser, header, ref totalPartitions);
                    parser.Consume<SequenceEnd>();
                }
                else
                {
                    AddField(fields, key, parser.Consume<Scalar>().Value);
                }
            }
            if (storage is null && storages.Count == 0)
            {
                storages.Add(ReadStorage(parser, info, ref totalPartitions, new ReadOnlyDictionary<string, string>(fields)));
                break;
            }
            if (storage is null || fields.Count != 1 || Required(fields, "storage_type") != storage.Name
                || !names.Add(storage.Name))
            {
                throw Invalid("Invalid or duplicate scatter storage layout.");
            }
            storages.Add(storage);
        } while (parser.Current is not SequenceEnd);
        return storages;
    }

    private static MtkScatterStorage ReadStorage(IParser parser, IReadOnlyDictionary<string, string> fields,
        ref int totalPartitions, IReadOnlyDictionary<string, string>? first = null)
    {
        var name = Required(fields, "storage");
        var partitions = new List<MtkScatterPartition>();
        var indices = new HashSet<uint>();
        while (first is not null || parser.Current is not SequenceEnd)
        {
            if (++totalPartitions > 4096)
            {
                throw Invalid("Too many scatter partitions.");
            }
            var entry = first ?? ReadFields(parser);
            first = null;
            var index = Required(entry, "partition_index");
            if (!index.StartsWith("SYS", StringComparison.Ordinal)
                || !uint.TryParse(index.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || !indices.Add(number))
            {
                throw Invalid("Invalid or duplicate scatter partition index.");
            }
            partitions.Add(new MtkScatterPartition(index, Required(entry, "partition_name"), Required(entry, "file_name"),
                Boolean(entry, "is_download"), Required(entry, "type"), Number(entry, "linear_start_addr"),
                Number(entry, "physical_start_addr"), Number(entry, "partition_size"), Required(entry, "region"),
                Required(entry, "storage"), Boolean(entry, "boundary_check"), Boolean(entry, "is_reserved"),
                Required(entry, "operation_type"), entry));
        }
        var blockSize = Number(fields, "block_size");
        if (blockSize == 0 || partitions.Count == 0)
        {
            throw Invalid("Scatter requires a positive block-size hint and partition entries.");
        }
        return new MtkScatterStorage(name, Required(fields, "boot_channel"), blockSize, fields, partitions.AsReadOnly());
    }

    private static IReadOnlyDictionary<string, string> ReadFields(IParser parser)
    {
        parser.Consume<MappingStart>();
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!parser.TryConsume<MappingEnd>(out _))
        {
            AddField(fields, parser.Consume<Scalar>().Value, parser.Consume<Scalar>().Value);
        }
        return new ReadOnlyDictionary<string, string>(fields);
    }

    private static void AddField(Dictionary<string, string> fields, string key, string value)
    {
        if (fields.Count >= 64 || key.Length > 128 || !fields.TryAdd(key, value))
        {
            throw Invalid("Invalid, duplicate or excessive scatter field.");
        }
    }

    private static string Required(IReadOnlyDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value : throw Invalid($"Missing scatter field: {key}.");

    private static bool Boolean(IReadOnlyDictionary<string, string> fields, string key) =>
        bool.TryParse(Required(fields, key), out var value) ? value : throw Invalid($"Invalid scatter boolean: {key}.");

    private static ulong Number(IReadOnlyDictionary<string, string> fields, string key)
    {
        var text = Required(fields, key).AsSpan();
        var hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!ulong.TryParse(hex ? text[2..] : text, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None,
                CultureInfo.InvariantCulture, out var value))
        {
            throw Invalid($"Invalid scatter unsigned number: {key}.");
        }
        return value;
    }

    private static InvalidDataException Invalid(string message) => new(message);

    private sealed class BoundedReader(TextReader inner, CancellationToken cancellationToken) : TextReader
    {
        private int _remaining = 1024 * 1024;

        public override int Peek()
        {
            cancellationToken.ThrowIfCancellationRequested();
            return inner.Peek();
        }

        public override int Read()
        {
            Span<char> buffer = stackalloc char[1];
            return Read(buffer) == 0 ? -1 : buffer[0];
        }

        public override int Read(char[] buffer, int index, int count) => Read(buffer.AsSpan(index, count));

        public override int Read(Span<char> buffer)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = inner.Read(buffer[..Math.Min(buffer.Length, _remaining + 1)]);
            cancellationToken.ThrowIfCancellationRequested();
            if (count > _remaining)
            {
                throw Invalid("Scatter text exceeds the 1048576-character limit.");
            }
            _remaining -= count;
            return count;
        }
    }

    private sealed class BoundedParser(IParser inner, CancellationToken cancellationToken) : IParser
    {
        private int _depth;
        private int _events;
        public ParsingEvent? Current => inner.Current;

        public bool MoveNext()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!inner.MoveNext())
            {
                return false;
            }
            if (++_events > 131072 || Current is AnchorAlias
                || Current is NodeEvent node && (!node.Anchor.IsEmpty || !node.Tag.IsEmpty)
                || Current is Scalar scalar && scalar.Value.Length > 4096)
            {
                throw Invalid("Scatter aliases, tags, anchors or excessive YAML events/scalars are unsupported.");
            }
            if (Current is MappingStart or SequenceStart)
            {
                if (++_depth > 10)
                {
                    throw Invalid("Scatter nesting exceeds its supported structure.");
                }
            }
            else if (Current is MappingEnd or SequenceEnd)
            {
                _depth--;
            }
            return true;
        }
    }
}