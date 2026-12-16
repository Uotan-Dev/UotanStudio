using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using DtTree = UotanStudio.Firmware.Formats.DeviceTree.DeviceTree;

namespace UotanStudio.Firmware.Formats.DeviceTree;

/// <summary>
/// Serializes a device tree to DTS text following the device tree compiler formatting rules.
/// <para>按设备树编译器的输出规则将设备树序列化为 DTS 文本。</para>
/// </summary>
internal sealed class DtsWriter
{
    private readonly StringBuilder _sb = new();
    private readonly DtsWriteOptions _options;
    private readonly Dictionary<string, int> _nodeStartLines = new(StringComparer.Ordinal);
    private int _indent;
    private int _currentLine;

    public DtsWriter(DtsWriteOptions? options = null)
    {
        _options = options ?? new DtsWriteOptions();
    }

    public IReadOnlyDictionary<string, int> NodeStartLines => _nodeStartLines;

    internal IReadOnlyDictionary<(string NodePath, string PropertyName, int Offset), string>? PropertyReferences { get; set; }

    public string Write(DtTree tree)
    {
        _sb.Clear();
        _indent = 0;
        _currentLine = 1;
        _nodeStartLines.Clear();

        AppendLine("/dts-v1/;");
        AppendLine(string.Empty);

        foreach (var reservation in tree.MemoryReservations)
        {
            _sb.Append("/memreserve/\t0x");
            _sb.Append(reservation.Address.ToString("x16", CultureInfo.InvariantCulture));
            _sb.Append(" 0x");
            _sb.Append(reservation.Size.ToString("x16", CultureInfo.InvariantCulture));
            AppendLine(";");
        }

        WriteNode(tree.Root);
        return _sb.ToString();
    }

    private void WriteNode(DeviceTreeNode node)
    {
        WriteIndent();
        _sb.Append(node.Name.Length == 0 ? "/" : node.Name);
        var nodePath = GetCleanPath(node);
        _nodeStartLines[nodePath] = _currentLine;
        AppendLine(" {");

        _indent++;

        if (_options.SortProperties)
        {
            foreach (var property in node.Properties.OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                WriteProperty(property, nodePath);
            }
        }
        else
        {
            foreach (var property in node.Properties)
            {
                WriteProperty(property, nodePath);
            }
        }

        foreach (var child in node.Children)
        {
            AppendLine(string.Empty);
            WriteNode(child);
        }

        _indent--;
        WriteIndent();
        AppendLine("};");
    }

    private void WriteProperty(DeviceTreeProperty property, string nodePath)
    {
        WriteIndent();
        _sb.Append(property.Name);
        if (property.Length == 0)
        {
            AppendLine(";");
            return;
        }

        _sb.Append(" = ");
        var value = property.Value;
        switch (GuessValueKind(value))
        {
            case ValueKind.String:
                WriteStringValue(value);
                break;
            case ValueKind.Cell:
                WriteCellValue(property, value, nodePath);
                break;
            default:
                WriteByteValue(value);
                break;
        }

        AppendLine(";");
    }

    /// <summary>
    /// Chooses the textual form the same way <c>dtc</c> guesses an unmarked value type.
    /// <para>按 <c>dtc</c> 猜测无类型标记值的方式选择文本形式。</para>
    /// </summary>
    private static ValueKind GuessValueKind(ReadOnlySpan<byte> value)
    {
        var nulCount = 0;
        foreach (var b in value)
        {
            if (b == 0)
            {
                nulCount++;
                continue;
            }

            if (!IsStringByte(b))
            {
                return value.Length % 4 == 0 ? ValueKind.Cell : ValueKind.Bytes;
            }
        }

        if (value[value.Length - 1] == 0 && nulCount <= value.Length - nulCount)
        {
            return ValueKind.String;
        }

        return value.Length % 4 == 0 ? ValueKind.Cell : ValueKind.Bytes;
    }

    private static bool IsStringByte(byte value)
    {
        return value == 0
            || (value >= 0x20 && value <= 0x7E)
            || value is 0x07 or 0x08 or 0x09 or 0x0A or 0x0B or 0x0C or 0x0D;
    }

    private void WriteStringValue(ReadOnlySpan<byte> value)
    {
        var nulCount = 0;
        foreach (var b in value)
        {
            if (b == 0)
            {
                nulCount++;
            }
        }

        if (nulCount <= 1)
        {
            WriteQuotedString(value[..^1]);
            return;
        }

        var start = 0;
        var first = true;
        while (start < value.Length)
        {
            var terminator = value[start..].IndexOf((byte)0);
            var length = terminator < 0 ? value.Length - start : terminator;
            if (!first)
            {
                _sb.Append(", ");
            }

            WriteQuotedString(value.Slice(start, length));
            start += length + 1;
            first = false;
        }
    }

    private void WriteQuotedString(ReadOnlySpan<byte> value)
    {
        _sb.Append('"');
        foreach (var b in value)
        {
            switch (b)
            {
                case 0x07:
                    _sb.Append("\\a");
                    break;
                case 0x08:
                    _sb.Append("\\b");
                    break;
                case 0x09:
                    _sb.Append("\\t");
                    break;
                case 0x0A:
                    _sb.Append("\\n");
                    break;
                case 0x0B:
                    _sb.Append("\\v");
                    break;
                case 0x0C:
                    _sb.Append("\\f");
                    break;
                case 0x0D:
                    _sb.Append("\\r");
                    break;
                case 0x5C:
                    _sb.Append("\\\\");
                    break;
                case 0x22:
                    _sb.Append("\\\"");
                    break;
                case 0x00:
                    _sb.Append("\\0");
                    break;
                default:
                    if (b >= 0x20 && b <= 0x7E)
                    {
                        _sb.Append((char)b);
                    }
                    else
                    {
                        _sb.Append("\\x");
                        _sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                    }

                    break;
            }
        }

        _sb.Append('"');
    }

    private void WriteCellValue(DeviceTreeProperty property, ReadOnlySpan<byte> value, string nodePath)
    {
        _sb.Append('<');
        for (var offset = 0; offset < value.Length; offset += 4)
        {
            if (offset > 0)
            {
                _sb.Append(' ');
            }

            if (PropertyReferences is not null
                && PropertyReferences.TryGetValue((nodePath, property.Name, offset), out var referencePath))
            {
                _sb.Append("&{").Append(referencePath).Append('}');
                continue;
            }

            var cell = BinaryPrimitives.ReadUInt32BigEndian(value[offset..]);
            if (_options.UseHexForCells)
            {
                _sb.Append("0x");
                _sb.Append(cell.ToString("x", CultureInfo.InvariantCulture).PadLeft(2, '0'));
            }
            else
            {
                _sb.Append(cell.ToString(CultureInfo.InvariantCulture));
            }
        }

        _sb.Append('>');
    }

    private void WriteByteValue(ReadOnlySpan<byte> value)
    {
        _sb.Append('[');
        for (var offset = 0; offset < value.Length; offset++)
        {
            if (offset > 0)
            {
                _sb.Append(' ');
            }

            _sb.Append(value[offset].ToString("x2", CultureInfo.InvariantCulture));
        }

        _sb.Append(']');
    }

    private void WriteIndent()
    {
        if (_options.IndentSize == 0)
        {
            _sb.Append(new string('\t', _indent));
        }
        else
        {
            _sb.Append(new string(' ', _indent * _options.IndentSize));
        }
    }

    private void AppendLine(string text)
    {
        _sb.Append(text);
        _sb.Append('\n');
        _currentLine++;
    }

    private static string GetCleanPath(DeviceTreeNode? node)
    {
        var parts = new List<string>();
        var current = node;
        while (current is not null)
        {
            if (current.Name.Length > 0)
            {
                parts.Add(current.Name);
            }

            current = current.Parent;
        }

        parts.Reverse();
        return "/" + string.Join("/", parts);
    }

    /// <summary>Textual form chosen for one property value.</summary>
    private enum ValueKind
    {
        String,
        Cell,
        Bytes
    }
}