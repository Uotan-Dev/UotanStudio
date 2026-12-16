using System.Text;
using UotanStudio.Diagnostics;
using DtTree = UotanStudio.Firmware.Formats.DeviceTree.DeviceTree;

namespace UotanStudio.Firmware.Formats.DeviceTree;

/// <summary>
/// Parses and serializes single-device-tree blobs in the big-endian flattened device tree (FDT/DTB) format.
/// <para>以大端展平设备树（FDT/DTB）格式解析和序列化单设备树数据块。</para>
/// </summary>
public static class DtbFormat
{
    /// <summary>
    /// Parses a device tree from a byte array in DTB format.
    /// <para>从 DTB 格式的字节数组解析设备树。</para>
    /// </summary>
    /// <param name="data">Complete DTB image bytes. <para>完整的 DTB 镜像字节。</para></param>
    /// <returns>The parsed device tree. <para>解析后的设备树。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null. <para><paramref name="data"/> 为 null。</para></exception>
    /// <exception cref="InvalidDataException">The magic, declared sizes or structure block are malformed.
    /// <para>魔数、声明大小或结构块无效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A header offset or size points outside the array.
    /// <para>表头偏移或大小指向数组之外。</para></exception>
    public static DtTree Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Read(data.AsSpan());
    }

    /// <summary>Parses a device tree from a span in DTB format.
    /// <para>从 DTB 格式的字节跨度解析设备树。</para></summary>
    /// <param name="data">Span covering the complete DTB image; trailing bytes beyond total_size are ignored.
    /// <para>覆盖完整 DTB 镜像的跨度；total_size 之后的尾部字节被忽略。</para></param>
    /// <returns>The parsed device tree, including memory reservations and the root node tree.
    /// <para>解析后的设备树，包含内存保留项与根节点树。</para></returns>
    /// <exception cref="InvalidDataException">The FDT magic is wrong, declared sizes exceed the span, or the structure block is malformed.
    /// <para>FDT 魔数错误、声明大小超出跨度，或结构块无效。</para></exception>
    /// <exception cref="ArgumentOutOfRangeException">A header offset or size points outside the span.
    /// <para>表头偏移或大小指向跨度之外。</para></exception>
    /// <example>
    /// <code>
    /// var tree = DtbFormat.Read(File.ReadAllBytes("board.dtb"));
    /// </code>
    /// </example>
    public static DtTree Read(ReadOnlySpan<byte> data)
    {
        var header = FdtHeader.ReadFrom(data);
        if (!header.IsValidMagic)
        {
            throw new InvalidDataException($"Invalid FDT magic: 0x{header.Magic:X8} (expected 0x{FdtConstants.FdtMagic:X8})");
        }
        if (header.TotalSize > data.Length)
        {
            throw new InvalidDataException($"Data size ({data.Length}) is smaller than declared total size ({header.TotalSize})");
        }

        var tree = new DtTree
        {
            BootCpuId = header.BootCpuidPhys,
            Version = header.Version
        };


        if (header.OffsetMemRsvmap > 0 && header.OffsetMemRsvmap < data.Length)
        {
            var cursor = (int)header.OffsetMemRsvmap;
            while (cursor + FdtConstants.MemoryReservationEntrySize <= data.Length)
            {
                var address = ReadU64BE(data, cursor);
                var size = ReadU64BE(data, cursor + 8);
                if (address == 0 && size == 0)
                {
                    break;
                }
                tree.MemoryReservations.Add(new MemoryReservation { Address = address, Size = size });
                cursor += FdtConstants.MemoryReservationEntrySize;
            }
        }

        // dtc derives missing block sizes from total_size: pre-v3 headers carry no size_dt_strings and
        // pre-v17 headers carry no size_dt_struct, while a zero size_dt_struct in any header is treated
        // the same way so truncated/corrupted headers still parse like dtc where possible.
        var stringsSize = header.Version >= 3
            ? (int)header.SizeDtStrings
            : (int)header.TotalSize - (int)header.OffsetDtStrings;
        var structSize = header.SizeDtStruct != 0
            ? (int)header.SizeDtStruct
            : (int)header.TotalSize - (int)header.OffsetDtStruct;

        if (header.OffsetDtStrings > header.TotalSize || stringsSize < 0
            || header.OffsetDtStrings + (uint)stringsSize > header.TotalSize)
        {
            throw new InvalidDataException($"String block ({header.OffsetDtStrings}+{stringsSize}) exceeds declared total size {header.TotalSize}.");
        }
        if (header.OffsetDtStruct > header.TotalSize || structSize < 0
            || header.OffsetDtStruct + (uint)structSize > header.TotalSize)
        {
            throw new InvalidDataException($"Structure block ({header.OffsetDtStruct}+{structSize}) exceeds declared total size {header.TotalSize}.");
        }

        var stringsBlock = data.Slice((int)header.OffsetDtStrings, stringsSize);
        var structBlock = data.Slice((int)header.OffsetDtStruct, structSize);

        ParseStructure(structBlock, stringsBlock, tree);
        return tree;
    }

    /// <summary>
    /// Serializes a device tree to binary DTB format.
    /// <para>将设备树序列化为二进制 DTB 格式。</para>
    /// </summary>
    /// <param name="tree">Device tree model to encode; property values keep their stored byte identity.
    /// <para>要编码的设备树模型；属性值保持其存储的字节原貌。</para></param>
    /// <returns>A big-endian FDT image: header, reservations block, structure block and strings block.
    /// <para>大端 FDT 镜像：表头、保留项区、结构区与字符串区。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="tree"/> is null. <para><paramref name="tree"/> 为 null。</para></exception>
    public static byte[] Write(DtTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);


        var stringOffsets = new Dictionary<string, int>(StringComparer.Ordinal);
        // dtc starts the strings block with the first property name at offset 0; it emits no leading NUL.
        List<byte> stringsBytes = [];

        // dtc's stringtable_insert() reuses an existing NUL-terminated string found at *any* byte offset,
        // including a suffix of an earlier entry (e.g. "eg" inside "reg"), so replicate the byte scan.
        int GetStringOffset(string name)
        {
            if (stringOffsets.TryGetValue(name, out var cached))
            {
                return cached;
            }

            var nameBytes = Encoding.UTF8.GetBytes(name);
            var lastStart = stringsBytes.Count - nameBytes.Length - 1;
            for (var start = 0; start <= lastStart; start++)
            {
                if (stringsBytes[start + nameBytes.Length] != 0)
                {
                    continue;
                }

                var match = true;
                for (var i = 0; i < nameBytes.Length; i++)
                {
                    if (stringsBytes[start + i] != nameBytes[i])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    stringOffsets[name] = start;
                    return start;
                }
            }

            var offset = stringsBytes.Count;
            stringsBytes.AddRange(nameBytes);
            stringsBytes.Add(0);
            stringOffsets[name] = offset;
            return offset;
        }

        var structBytes = new List<byte>();

        void Align(List<byte> buffer, int alignment)
        {
            while (buffer.Count % alignment != 0)
            {
                buffer.Add(0);
            }
        }

        void WriteU32(List<byte> buffer, uint value)
        {
            buffer.Add((byte)(value >> 24));
            buffer.Add((byte)(value >> 16));
            buffer.Add((byte)(value >> 8));
            buffer.Add((byte)value);
        }

        void WriteNode(DeviceTreeNode node)
        {
            WriteU32(structBytes, FdtConstants.FdtBeginNode);
            var nameBytes = Encoding.UTF8.GetBytes(node.Name);
            structBytes.AddRange(nameBytes);
            structBytes.Add(0);
            Align(structBytes, FdtConstants.Alignment);

            foreach (var property in node.Properties)
            {
                if (property.IsNop)
                {
                    WriteU32(structBytes, FdtConstants.FdtNop);
                    continue;
                }
                WriteU32(structBytes, FdtConstants.FdtProp);
                WriteU32(structBytes, (uint)property.Length);
                WriteU32(structBytes, (uint)GetStringOffset(property.Name));
                structBytes.AddRange(property.ValueBytes);
                Align(structBytes, FdtConstants.Alignment);
            }

            foreach (var child in node.Children)
            {
                WriteNode(child);
            }

            WriteU32(structBytes, FdtConstants.FdtEndNode);
        }


        var rsvBytes = new List<byte>();
        foreach (var rsv in tree.MemoryReservations)
        {
            var addrBytes = new byte[8];
            WriteU64BE(addrBytes, 0, rsv.Address);
            rsvBytes.AddRange(addrBytes);
            var sizeBytes = new byte[8];
            WriteU64BE(sizeBytes, 0, rsv.Size);
            rsvBytes.AddRange(sizeBytes);
        }
        rsvBytes.AddRange(new byte[16]);
        Align(rsvBytes, 8);

        WriteNode(tree.Root);
        WriteU32(structBytes, FdtConstants.FdtEnd);
        Align(structBytes, FdtConstants.Alignment);

        var header = new FdtHeader
        {
            Magic = FdtConstants.FdtMagic,
            Version = tree.Version,
            LastCompVersion = FdtConstants.FdtLastCompVersion,
            BootCpuidPhys = tree.BootCpuId,
            OffsetMemRsvmap = FdtConstants.HeaderSize,
            SizeDtStrings = (uint)stringsBytes.Count,
            SizeDtStruct = (uint)structBytes.Count
        };

        header.OffsetDtStruct = header.OffsetMemRsvmap + (uint)rsvBytes.Count;
        header.OffsetDtStrings = header.OffsetDtStruct + (uint)structBytes.Count;
        header.TotalSize = header.OffsetDtStrings + (uint)stringsBytes.Count;

        var result = new byte[header.TotalSize];
        header.ToBytes().CopyTo(result, 0);
        rsvBytes.CopyTo(result, (int)header.OffsetMemRsvmap);
        structBytes.CopyTo(result, (int)header.OffsetDtStruct);
        stringsBytes.CopyTo(result, (int)header.OffsetDtStrings);

        return result;
    }

    private static void ParseStructure(ReadOnlySpan<byte> structBlock, ReadOnlySpan<byte> stringsBlock, DtTree tree)
    {
        var cursor = 0;


        if (cursor + 4 > structBlock.Length)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Empty structure block in DTB."), FirmwareErrorCodes.Truncated);
        }

        var rootToken = FdtHeader.ReadU32BE(structBlock[cursor..]);
        cursor += 4;
        if (rootToken != FdtConstants.FdtBeginNode)
        {
            throw new InvalidDataException($"Expected root FDT_BEGIN_NODE, got 0x{rootToken:X8}");
        }

        var nameStart = cursor;
        var end = structBlock[cursor..].IndexOf((byte)0);
        if (end < 0)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Unterminated root node name in DTB structure block."), FirmwareErrorCodes.Truncated);
        }

        tree.Root.Name = Encoding.UTF8.GetString(structBlock.Slice(nameStart, end));
        cursor = nameStart + end + 1;
        while (cursor % FdtConstants.Alignment != 0)
        {
            cursor++;
        }

        ParseNode(structBlock, stringsBlock, ref cursor, tree.Root);
    }

    private static void ParseNode(ReadOnlySpan<byte> structBlock, ReadOnlySpan<byte> stringsBlock, ref int cursor, DeviceTreeNode parent)
    {
        DeviceTreeNode? current;

        while (cursor + 4 <= structBlock.Length)
        {
            var token = FdtHeader.ReadU32BE(structBlock[cursor..]);
            cursor += 4;

            switch (token)
            {
                case FdtConstants.FdtBeginNode:
                    {
                        var nameStart = cursor;
                        var end = structBlock[cursor..].IndexOf((byte)0);
                        if (end < 0)
                        {
                            throw ErrorCodeTag.Tag(new InvalidDataException("Unterminated node name in DTB structure block."), FirmwareErrorCodes.Truncated);
                        }
                        var name = Encoding.UTF8.GetString(structBlock.Slice(nameStart, end));
                        cursor = nameStart + end + 1;
                        while (cursor % FdtConstants.Alignment != 0)
                        {
                            cursor++;
                        }

                        current = parent.AddChild(name);
                        ParseNode(structBlock, stringsBlock, ref cursor, current);
                        break;
                    }
                case FdtConstants.FdtEndNode:
                    return;
                case FdtConstants.FdtProp:
                    {
                        if (cursor + 8 > structBlock.Length)
                        {
                            throw ErrorCodeTag.Tag(new InvalidDataException("Truncated property header in DTB structure block."), FirmwareErrorCodes.Truncated);
                        }
                        var len = (int)FdtHeader.ReadU32BE(structBlock[cursor..]);
                        var nameOff = (int)FdtHeader.ReadU32BE(structBlock[(cursor + 4)..]);
                        cursor += 8;

                        if (len < 0 || nameOff < 0 || nameOff >= stringsBlock.Length)
                        {
                            throw ErrorCodeTag.Tag(new InvalidDataException($"Property header points outside the strings block (name offset {nameOff}, length {len})."), FirmwareErrorCodes.Truncated);
                        }
                        if (len > structBlock.Length - cursor)
                        {
                            throw ErrorCodeTag.Tag(new InvalidDataException($"Property value ({len} bytes) exceeds the structure block."), FirmwareErrorCodes.Truncated);
                        }

                        var nameEnd = stringsBlock[nameOff..].IndexOf((byte)0);
                        var propName = nameEnd >= 0
                            ? Encoding.UTF8.GetString(stringsBlock.Slice(nameOff, nameEnd))
                            : Encoding.UTF8.GetString(stringsBlock[nameOff..]);

                        var value = structBlock.Slice(cursor, len).ToArray();
                        cursor += len;
                        while (cursor % FdtConstants.Alignment != 0)
                        {
                            cursor++;
                        }

                        parent.AddProperty(propName, value);
                        break;
                    }
                case FdtConstants.FdtNop:
                    break;
                case FdtConstants.FdtEnd:
                    return;
                default:
                    throw new InvalidDataException($"Unknown FDT token: 0x{token:X8}");
            }
        }
    }

    internal static ulong ReadU64BE(ReadOnlySpan<byte> data, int offset)
    {
        return ((ulong)FdtHeader.ReadU32BE(data[offset..]) << 32)
               | FdtHeader.ReadU32BE(data[(offset + 4)..]);
    }

    internal static void WriteU64BE(Span<byte> data, int offset, ulong value)
    {
        FdtHeader.WriteU32BE(data, offset, (uint)(value >> 32));
        FdtHeader.WriteU32BE(data, offset + 4, (uint)value);
    }
}