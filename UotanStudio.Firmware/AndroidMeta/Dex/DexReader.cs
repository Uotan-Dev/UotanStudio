using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using UotanStudio.Diagnostics;
using UotanStudio.Firmware.AndroidMeta.Dex.Models;
using UotanStudio.Firmware.Diagnostics;

namespace UotanStudio.Firmware.AndroidMeta.Dex;

internal static class DexReader
{
    private const uint LittleEndianTag = 0x12345678;
    private const uint NoIndex = 0xFFFFFFFF;
    private const int MaximumPreallocatedEntries = 1 << 20;

    /// <summary>Parses a DEX byte array into the object model.<para>解析 DEX 字节数组为对象模型。</para></summary>
    /// <param name="data">Complete little-endian DEX image of at least 0x70 bytes whose header file-size field equals <c>data.Length</c> and whose declared Adler-32 checksum matches the bytes from offset 12 to the end; versions 035, 037, 038, 039 and 040 are accepted and every table range is bounds-checked because the input is treated as untrusted. <see langword="null"/> is rejected.
    /// <para>至少 0x70 字节的完整小端 DEX 镜像，其头部文件大小字段必须等于 <c>data.Length</c>，且头部声明的 Adler-32 校验和必须与偏移 12 至结尾的字节一致；接受 035、037、038、039、040 版本，且因输入按不可信处理，各表范围均经过边界检查。<see langword="null"/> 会被拒绝。</para></param>
    /// <returns>The model holding the validated header plus the decoded string, type, prototype, field, method and class tables; call-site and method-handle entries are added when the map list declares them.
    /// <para>返回的模型包含已校验的头部以及解码得到的 string、type、proto、field、method 与 class 各表； map list 声明了调用点与方法句柄时一并加入。</para></returns>
    public static DexFile Parse(byte[] data) => Parse(data, options: null);

    /// <summary>Parses a DEX image with explicit strictness controls; the parameterless overload equals the strict defaults.
    /// <para>以显式严格度控制解析 DEX 镜像；无参重载等价于严格默认值。</para></summary>
    /// <param name="data">Complete DEX image. <para>完整 DEX 镜像。</para></param>
    /// <param name="options">Strictness controls; <see langword="null"/> applies the strict defaults.
    /// <para>严格度控制；为 <see langword="null"/> 时应用严格默认值。</para></param>
    /// <returns>The parsed model. <para>解析出的模型。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.
    /// <para><paramref name="data"/> 为 <see langword="null"/>。</para></exception>
    /// <exception cref="DexException">The image fails the checks that the options did not relax.
    /// <para>镜像未通过未被选项放宽的检查。</para></exception>
    public static DexFile Parse(byte[] data, DexParseOptions? options)
    {
        ArgumentNullException.ThrowIfNull(data);
        options ??= DexParseOptions.Default;
        if (data.Length < 0x70) throw new DexException("File too small to be a DEX (header is 0x70 bytes)");

        var magic = data.AsSpan(0, 8);
        if (!IsValidMagic(magic))
        {
            throw new DexException("Invalid DEX magic (expected 'dex\\n0xx\\0')");
        }

        var version = Encoding.ASCII.GetString(data, 4, 3);
        if (version is not ("035" or "037" or "038" or "039" or "040"))
            throw new DexException($"Unsupported DEX version '{version}'; supported versions are 035, 037, 038, 039 and 040.");
        var endianTag = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(40));
        if (endianTag != LittleEndianTag)
        {
            throw new DexException($"Unsupported endian tag 0x{endianTag:X8} (only little-endian DEX is supported)");
        }

        var header = ReadHeader(data);
        if (header.HeaderSize != 0x70)
            throw new DexException("DEX header size does not match the input.");
        if (header.FileSize != data.Length)
        {
            if (!options.StrictFileSize)
            {
                if (header.FileSize > data.Length)
                    throw new DexException($"DEX header declares {header.FileSize} bytes but the image holds only {data.Length}; the missing tail cannot be repaired.");
                data = data[..checked((int)header.FileSize)];
            }
            else
            {
                throw new DexException("DEX header size or file size does not match the input.");
            }
        }
        if (options.VerifyChecksum)
        {
            var checksum = Hash.Adler32.Adler32.Compute(data.AsSpan(12));
            if (checksum != header.Checksum)
            {
                throw new DexException($"DEX Adler-32 checksum 0x{checksum:X8} does not match the declared header checksum 0x{header.Checksum:X8}.");
            }
        }
        ValidateTable(data, header.StringIdsOffset, header.StringIdsSize, 4, "string_ids");
        ValidateTable(data, header.TypeIdsOffset, header.TypeIdsSize, 4, "type_ids");
        ValidateTable(data, header.ProtoIdsOffset, header.ProtoIdsSize, 12, "proto_ids");
        ValidateTable(data, header.FieldIdsOffset, header.FieldIdsSize, 8, "field_ids");
        ValidateTable(data, header.MethodIdsOffset, header.MethodIdsSize, 8, "method_ids");
        ValidateTable(data, header.ClassDefsOffset, header.ClassDefsSize, 32, "class_defs");
        ValidateTable(data, header.DataOffset, header.DataSize, 1, "data");
        var dex = new DexFile(header);

        ReadStringIds(data, dex);
        ReadTypeIds(data, dex);
        ReadProtoIds(data, dex);
        ReadFieldIds(data, dex);
        ReadMethodIds(data, dex);
        ReadModernIds(data, dex);
        ReadClassDefs(data, dex);

        return dex;
    }

    private static void ValidateTable(byte[] data, uint offset, uint count, int width, string name)
    {
        if (offset > data.Length || count > ((ulong)data.Length - offset) / (uint)width
            || (count != 0 && offset < 0x70)) throw new DexException($"Invalid {name} range.");
    }


    private static void ReadModernIds(byte[] data, DexFile dex)
    {
        if (dex.Header.MapOffset == 0) return;
        var map = checked((int)dex.Header.MapOffset);
        EnsureRange(data, map, 4, "map_list");
        var count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(map));
        if (count > (data.Length - map - 4) / 12) throw new DexException("Truncated map_list.");
        var seen = new HashSet<ushort>();
        var hiddenApiOffset = 0;
        for (var i = 0; i < count; i++)
        {
            var item = map + 4 + i * 12;
            var kind = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(item));
            if (!seen.Add(kind)) throw new DexException("Duplicate map_list item.");
            if (kind == 0xF000)
            {
                var sectionOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(item + 8));
                if (sectionOffset > data.Length || sectionOffset < 0x70 || sectionOffset > map)
                {
                    throw new DexException("Invalid hiddenapi_class_data_item section offset.");
                }
                hiddenApiOffset = checked((int)sectionOffset);
                dex.HiddenApiMapSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(item + 4));
                continue;
            }
            if (kind is not (7 or 8)) continue;
            if (string.CompareOrdinal(dex.Header.Version, "038") < 0)
                throw new DexException("Method handles and call sites require DEX 038 or newer.");
            var entries = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(item + 4));
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(item + 8));
            ValidateTable(data, offset, entries, kind == 7 ? 4 : 8, "modern_ids");
            for (var j = 0; j < entries; j++)
            {
                var pos = checked((int)offset + j * (kind == 7 ? 4 : 8));
                if (kind == 8)
                {
                    var handleKind = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
                    var index = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 4));
                    if (handleKind > 8 || index >= (handleKind <= 3 ? dex.Fields.Count : dex.Methods.Count)
                        || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 2)) != 0
                        || BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos + 6)) != 0)
                        throw new DexException("Invalid method_handle_item.");
                    dex.MethodHandles.Add(new MethodHandleDefinition { Kind = handleKind, MemberIndex = index });
                }
                else
                {
                    var p = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos)));
                    EnsureRange(data, p, 1, "call_site_item");
                    var size = Leb128.ReadUleb128(data, ref p);
                    if (size > data.Length - p) throw new DexException("Truncated call-site array.");
                    List<EncodedValue> values = new(checked((int)size));
                    for (var k = 0; k < size; k++) values.Add(ReadEncodedValue(data, ref p, dex));
                    dex.CallSites.Add(values);
                }
            }
        }
        foreach (var site in dex.CallSites)
        {
            if (site.Count < 3 || site[0].Type != EncodedValueType.MethodHandle
                || site[1].Type != EncodedValueType.String || site[2].Type != EncodedValueType.MethodType
                || Convert.ToUInt32(site[0].Value) >= dex.MethodHandles.Count
                || Convert.ToUInt32(site[1].Value) >= dex.Strings.Count
                || Convert.ToUInt32(site[2].Value) >= dex.Protos.Count
                || dex.MethodHandles[site[0].AsIndex()].Kind != 4)
                throw new DexException("Invalid call-site bootstrap arguments.");
        }
        if (hiddenApiOffset != 0)
        {
            dex.HiddenApiClassData = SliceHiddenApiSection(data, hiddenApiOffset, map);
        }
    }

    /// <summary>Captures the raw <c>hiddenapi_class_data_item</c> bytes, whose leading uint declares the section's total size.
    /// <para>捕获 <c>hiddenapi_class_data_item</c> 的原始字节；段开头的 uint 声明段总大小。</para></summary>
    /// <exception cref="DexException">The declared size is smaller than one offsets entry or runs past the map list.
    /// <para>声明的大小小于一个偏移条目，或越出 map 列表。</para></exception>
    private static byte[] SliceHiddenApiSection(byte[] data, int sectionOffset, int mapOffset)
    {
        if (data.Length - sectionOffset < 4) throw new DexException("Truncated hiddenapi_class_data_item header.");
        var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(sectionOffset));
        if (declaredSize < 8 || sectionOffset + declaredSize > mapOffset)
        {
            throw new DexException("Invalid hiddenapi_class_data_item declared size.");
        }
        return data[sectionOffset..(sectionOffset + (int)declaredSize)];
    }

    private static bool IsValidMagic(ReadOnlySpan<byte> magic)
        => magic.Length == 8
           && magic[..4].SequenceEqual("dex\n"u8)
           && char.IsAsciiDigit((char)magic[4])
           && char.IsAsciiDigit((char)magic[5])
           && char.IsAsciiDigit((char)magic[6])
           && magic[7] == 0;

    private static DexHeader ReadHeader(byte[] data)
    {
        var span = data.AsSpan();
        return new DexHeader
        {
            Magic = span[..8].ToArray(),
            Version = Encoding.ASCII.GetString(data, 4, 3),
            Checksum = BinaryPrimitives.ReadUInt32LittleEndian(span[8..]),
            Signature = span[12..32].ToArray(),
            FileSize = BinaryPrimitives.ReadUInt32LittleEndian(span[32..]),
            HeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(span[36..]),
            EndianTag = BinaryPrimitives.ReadUInt32LittleEndian(span[40..]),
            LinkSize = BinaryPrimitives.ReadUInt32LittleEndian(span[44..]),
            LinkOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[48..]),
            MapOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[52..]),
            StringIdsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[56..]),
            StringIdsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[60..]),
            TypeIdsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[64..]),
            TypeIdsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[68..]),
            ProtoIdsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[72..]),
            ProtoIdsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[76..]),
            FieldIdsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[80..]),
            FieldIdsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[84..]),
            MethodIdsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[88..]),
            MethodIdsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[92..]),
            ClassDefsSize = BinaryPrimitives.ReadUInt32LittleEndian(span[96..]),
            ClassDefsOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[100..]),
            DataSize = BinaryPrimitives.ReadUInt32LittleEndian(span[104..]),
            DataOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[108..])
        };
    }

    private static void ReadStringIds(byte[] data, DexFile dex)
    {
        var count = dex.Header.StringIdsSize;
        var offset = (int)dex.Header.StringIdsOffset;
        dex.Strings.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var itemOff = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + i * 4)));
            EnsureRange(data, itemOff, 1, "string_data_item");
            var p = itemOff;
            var utf16Size = Leb128.ReadUleb128(data, ref p);
            var start = p;
            while (p < data.Length && data[p] != 0) p++;
            if (p >= data.Length) throw new DexException($"String data {i} is not NUL-terminated");
            dex.Strings.Add(ReadStringValue(data, start, p - start, utf16Size));
        }
    }

    /// <summary>
    /// Decodes one MUTF-8 string with a single decoding pass, using the <c>utf16_size</c> declared by
    /// <c>string_data_item</c> as the allocation size, and falls back to the length-agnostic decoder whenever
    /// the declared character count and the encoded bytes disagree.
    /// <para>以 <c>string_data_item</c> 声明的 <c>utf16_size</c> 作为分配长度，单遍解码一条 MUTF-8 字符串；
    /// 声明字符数与编码字节不一致时回退到不依赖长度的解码器。</para>
    /// </summary>
    private static string ReadStringValue(byte[] data, int start, int byteCount, uint utf16Size)
    {
        if (byteCount == 0) return string.Empty;
        if (utf16Size == 0 || utf16Size > (uint)byteCount)
        {
            return Mutf8.Decode(data, start, byteCount);
        }

        var buffer = ArrayPool<char>.Shared.Rent((int)utf16Size);
        try
        {
            var written = DecodeMutf8(data.AsSpan(start, byteCount), buffer, out var consumed);
            if (written != utf16Size || consumed != byteCount)
            {
                return Mutf8.Decode(data, start, byteCount);
            }
            return new string(buffer, 0, written);
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Decodes MUTF-8 bytes into a character buffer with the same per-lead-byte behavior as
    /// <see cref="Mutf8.Decode(byte[], int, int)"/>, reporting how many characters were written and how many
    /// bytes were consumed so the caller can detect a declared-length mismatch.
    /// <para>按与 <see cref="Mutf8.Decode(byte[], int, int)"/> 相同的逐首字节规则把 MUTF-8 字节解码到字符缓冲区，
    /// 并报告写入字符数与消费字节数，供调用方判断声明长度是否不一致。</para>
    /// </summary>
    private static int DecodeMutf8(ReadOnlySpan<byte> data, Span<char> output, out int consumed)
    {
        var i = 0;
        var pos = 0;
        while (i < data.Length && pos < output.Length)
        {
            var b0 = data[i++];
            if (b0 < 0x80)
            {
                output[pos++] = (char)b0;
            }
            else if ((b0 & 0xe0) == 0xc0)
            {
                var b1 = i < data.Length ? data[i++] : (byte)0;
                output[pos++] = (char)(((b0 & 0x1f) << 6) | (b1 & 0x3f));
            }
            else if ((b0 & 0xf0) == 0xe0)
            {
                var b1 = i < data.Length ? data[i++] : (byte)0;
                var b2 = i < data.Length ? data[i++] : (byte)0;
                output[pos++] = (char)(((b0 & 0x0f) << 12) | ((b1 & 0x3f) << 6) | (b2 & 0x3f));
            }
            else
            {
                i += 3;
                output[pos++] = '\uFFFD';
            }
        }
        consumed = i;
        return pos;
    }

    /// <summary>
    /// Converts a declared table count into a preallocation size, capped so a damaged header cannot request a
    /// list backing array far larger than the input that carries it.
    /// <para>把声明的表数量转换为预分配容量，并设上限，避免损坏的头部申请远大于其输入体积的列表底层数组。</para>
    /// </summary>
    private static int PreallocatedCapacity(uint count) => (int)Math.Min(count, MaximumPreallocatedEntries);

    private static void ReadTypeIds(byte[] data, DexFile dex)
    {
        var count = dex.Header.TypeIdsSize;
        var offset = (int)dex.Header.TypeIdsOffset;
        dex.Types.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var descriptorIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + i * 4));
            dex.Types.Add(dex.GetString((int)descriptorIdx));
        }
    }

    private static void ReadProtoIds(byte[] data, DexFile dex)
    {
        var count = dex.Header.ProtoIdsSize;
        var offset = (int)dex.Header.ProtoIdsOffset;
        dex.Protos.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var baseOffset = offset + i * 12;
            var shortyIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset));
            var returnTypeIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 4));
            var parametersOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 8));
            var proto = new ProtoDefinition
            {
                ShortyIndex = (int)shortyIdx,
                ReturnTypeIndex = (int)returnTypeIdx
            };
            if (parametersOff != 0)
            {
                proto.ParameterTypeIndices = ReadTypeList(data, (int)parametersOff);
            }
            dex.Protos.Add(proto);
        }
    }

    private static int[] ReadTypeList(byte[] data, int offset)
    {
        EnsureRange(data, offset, 4, "type_list");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        EnsureRange(data, offset + 4, checked((int)size * 2), "type_list entries");
        var result = new int[size];
        var listSpan = data.AsSpan(offset + 4, checked((int)size * 2));
        if (BitConverter.IsLittleEndian)
        {

            var units = MemoryMarshal.Cast<byte, ushort>(listSpan);
            for (var i = 0; i < size; i++) result[i] = units[i];
        }
        else
        {
            for (var i = 0; i < size; i++)
            {
                result[i] = BinaryPrimitives.ReadUInt16LittleEndian(listSpan[(i * 2)..]);
            }
        }
        return result;
    }

    private static void ReadFieldIds(byte[] data, DexFile dex)
    {
        var count = dex.Header.FieldIdsSize;
        var offset = (int)dex.Header.FieldIdsOffset;
        dex.Fields.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var baseOffset = offset + i * 8;
            dex.Fields.Add(new FieldId
            {
                ClassIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset)),
                TypeIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset + 2)),
                NameIndex = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 4)))
            });
        }
    }

    private static void ReadMethodIds(byte[] data, DexFile dex)
    {
        var count = dex.Header.MethodIdsSize;
        var offset = (int)dex.Header.MethodIdsOffset;
        dex.Methods.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var baseOffset = offset + i * 8;
            dex.Methods.Add(new MethodId
            {
                ClassIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset)),
                ProtoIndex = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset + 2)),
                NameIndex = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 4)))
            });
        }
    }

    private static void ReadClassDefs(byte[] data, DexFile dex)
    {
        var count = dex.Header.ClassDefsSize;
        var offset = (int)dex.Header.ClassDefsOffset;
        dex.Classes.EnsureCapacity(PreallocatedCapacity(count));
        for (var i = 0; i < count; i++)
        {
            var baseOffset = offset + i * 32;
            var cls = new ClassDefinition
            {
                TypeIndex = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset))),
                AccessFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 4)),
                SuperclassIndex = ReadIndex(data, baseOffset + 8),
                SourceFileIndex = ReadIndex(data, baseOffset + 16)
            };
            var interfacesOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 12));
            if (interfacesOff != 0) cls.InterfaceTypeIndices = ReadTypeList(data, (int)interfacesOff);

            var classDataOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 24));
            if (classDataOff != 0) ReadClassData(data, (int)classDataOff, cls, dex);

            var annotationsOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 20));
            if (annotationsOff != 0)
            {
                cls.Annotations = ReadAnnotationsDirectory(data, (int)annotationsOff, dex);
            }

            var staticValuesOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 28));
            if (staticValuesOff != 0)
            {
                var p = (int)staticValuesOff;
                var size = Leb128.ReadUleb128(data, ref p);
                if (size > (uint)(data.Length - p))
                {
                    throw ErrorCodeTag.Tag(new InvalidDataException("The static value count exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
                }
                var values = new List<EncodedValue>(PreallocatedCapacity(size));
                for (var j = 0; j < size; j++)
                {
                    values.Add(ReadEncodedValue(data, ref p, dex));
                }
                cls.StaticValues = values;
            }

            dex.Classes.Add(cls);
        }
    }

    private static int ReadIndex(byte[] data, int offset)
    {
        var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        return value == NoIndex ? -1 : checked((int)value);
    }

    private static void ReadClassData(byte[] data, int offset, ClassDefinition cls, DexFile dex)
    {
        var p = offset;
        var staticFieldsSize = Leb128.ReadUleb128(data, ref p);
        var instanceFieldsSize = Leb128.ReadUleb128(data, ref p);
        var directMethodsSize = Leb128.ReadUleb128(data, ref p);
        var virtualMethodsSize = Leb128.ReadUleb128(data, ref p);

        var fieldBudget = (uint)((data.Length - p) / 2);
        var methodBudget = (uint)((data.Length - p) / 3);
        if (staticFieldsSize > fieldBudget || instanceFieldsSize > fieldBudget
            || directMethodsSize > methodBudget || virtualMethodsSize > methodBudget)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The class_data member count exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
        }

        cls.StaticFields.EnsureCapacity(PreallocatedCapacity(staticFieldsSize));
        cls.InstanceFields.EnsureCapacity(PreallocatedCapacity(instanceFieldsSize));
        cls.DirectMethods.EnsureCapacity(PreallocatedCapacity(directMethodsSize));
        cls.VirtualMethods.EnsureCapacity(PreallocatedCapacity(virtualMethodsSize));

        var fieldIdx = 0u;
        for (var i = 0; i < staticFieldsSize; i++)
        {
            fieldIdx += Leb128.ReadUleb128(data, ref p);
            var accessFlags = Leb128.ReadUleb128(data, ref p);
            cls.StaticFields.Add(new EncodedField { FieldIndex = (int)fieldIdx, AccessFlags = accessFlags });
        }
        fieldIdx = 0;
        for (var i = 0; i < instanceFieldsSize; i++)
        {
            fieldIdx += Leb128.ReadUleb128(data, ref p);
            var accessFlags = Leb128.ReadUleb128(data, ref p);
            cls.InstanceFields.Add(new EncodedField { FieldIndex = (int)fieldIdx, AccessFlags = accessFlags });
        }

        var methodIdx = 0u;
        for (var i = 0; i < directMethodsSize; i++)
        {
            methodIdx += Leb128.ReadUleb128(data, ref p);
            var accessFlags = Leb128.ReadUleb128(data, ref p);
            var codeOff = Leb128.ReadUleb128(data, ref p);
            cls.DirectMethods.Add(new EncodedMethod
            {
                MethodIndex = (int)methodIdx,
                AccessFlags = accessFlags,
                Code = codeOff != 0 ? ReadCodeItem(data, (int)codeOff, dex) : null
            });
        }
        methodIdx = 0;
        for (var i = 0; i < virtualMethodsSize; i++)
        {
            methodIdx += Leb128.ReadUleb128(data, ref p);
            var accessFlags = Leb128.ReadUleb128(data, ref p);
            var codeOff = Leb128.ReadUleb128(data, ref p);
            cls.VirtualMethods.Add(new EncodedMethod
            {
                MethodIndex = (int)methodIdx,
                AccessFlags = accessFlags,
                Code = codeOff != 0 ? ReadCodeItem(data, (int)codeOff, dex) : null
            });
        }
    }

    private static CodeItem ReadCodeItem(byte[] data, int offset, DexFile dex)
    {
        var baseOffset = offset;
        var registersSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset));
        var insSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset + 2));
        var outsSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset + 4));
        var triesSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(baseOffset + 6));
        var debugInfoOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 8));
        var insnsSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(baseOffset + 12));

        var insnsStart = baseOffset + 16;
        EnsureRange(data, insnsStart, checked((int)insnsSize * 2), "code_item insns");

        var insnsSpan = data.AsSpan(insnsStart, checked((int)insnsSize * 2));
        ushort[] raw;
        if (BitConverter.IsLittleEndian)
        {

            raw = MemoryMarshal.Cast<byte, ushort>(insnsSpan).ToArray();
        }
        else
        {
            raw = new ushort[insnsSize];
            for (var i = 0; i < insnsSize; i++)
            {
                raw[i] = BinaryPrimitives.ReadUInt16LittleEndian(insnsSpan[(i * 2)..]);
            }
        }

        var code = new CodeItem
        {
            RegistersSize = registersSize,
            InsSize = insSize,
            OutsSize = outsSize,
            RawInsns = raw
        };

        if (triesSize > 0)
        {

            var triesOffset = insnsStart + checked((int)insnsSize * 2) + ((insnsSize & 1) != 0 ? 2 : 0);
            EnsureRange(data, triesOffset, checked(triesSize * 8), "code_item tries");
            ReadTriesAndHandlers(data, triesOffset, triesSize, code);
        }

        if (debugInfoOff != 0)
        {
            var debugStart = checked((int)debugInfoOff);
            EnsureRange(data, debugStart, 1, "debug_info_item");
            code.SetDebugInfoSlice(data, debugStart, ReadDebugInfoLength(data, debugStart));
        }

        return code;
    }

    /// <summary>
    /// Reads the try_item array and encoded_catch_handler_list, mapping handler_off into Handlers indices.
    /// <para>读取 try_item 数组与 encoded_catch_handler_list，建立 handler_off → Handlers 索引映射。</para>
    /// </summary>
    private static void ReadTriesAndHandlers(byte[] data, int triesOffset, int triesSize, CodeItem code)
    {
        var handlersListOffset = triesOffset + triesSize * 8;
        var p = handlersListOffset;
        var handlerCount = Leb128.ReadUleb128(data, ref p);
        if (handlerCount > (uint)((data.Length - p) / 2))
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The catch handler count exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
        }
        var handlerByOffset = new Dictionary<int, int>(PreallocatedCapacity(handlerCount));
        for (var i = 0; i < handlerCount; i++)
        {
            var handlerStart = p;
            handlerByOffset[handlerStart - handlersListOffset] = i;
            var handler = new CatchHandler();
            var size = Leb128.ReadSleb128(data, ref p);
            var typedCount = size < 0 ? -size : size;
            for (var t = 0; t < typedCount; t++)
            {
                var typeIdx = checked((int)Leb128.ReadUleb128(data, ref p));
                var addr = checked((int)Leb128.ReadUleb128(data, ref p));
                handler.Entries.Add(new CatchHandlerEntry { TypeIndex = typeIdx, Address = addr });
            }
            if (size <= 0)
            {
                handler.CatchAllAddress = checked((int)Leb128.ReadUleb128(data, ref p));
            }
            code.Handlers.Add(handler);
        }

        for (var i = 0; i < triesSize; i++)
        {
            var tOff = triesOffset + i * 8;
            var startAddr = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(tOff));
            var insnCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(tOff + 4));
            var handlerOff = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(tOff + 6));
            code.Tries.Add(new TryBlock
            {
                StartAddress = checked((int)startAddr),
                InsnCount = insnCount,
                HandlerIndex = handlerByOffset.TryGetValue(handlerOff, out var idx) ? idx : -1
            });
        }
    }

    /// <summary>
    /// Measures the raw debug_info_item bytes (walking the state machine to END_SEQUENCE) for verbatim rewrite.
    /// <para>测量 debug_info_item 的原始字节长度（按状态机扫描至 END_SEQUENCE），供重建时原样回写。</para>
    /// </summary>
    private static int ReadDebugInfoLength(byte[] data, int offset)
    {
        var start = offset;
        var p = offset;
        _ = Leb128.ReadUleb128(data, ref p);
        var parametersSize = Leb128.ReadUleb128(data, ref p);
        for (var i = 0; i < parametersSize; i++)
        {
            _ = Leb128.ReadUleb128(data, ref p);
        }
        while (true)
        {
            if (p >= data.Length) throw new DexException("debug_info_item is not END_SEQUENCE-terminated");
            var opcode = data[p++];
            switch (opcode)
            {
                case 0x00:
                    return p - start;
                case 0x01: _ = Leb128.ReadUleb128(data, ref p); break;
                case 0x02: _ = Leb128.ReadSleb128(data, ref p); break;
                case 0x03:
                    _ = Leb128.ReadUleb128(data, ref p);
                    _ = Leb128.ReadUleb128(data, ref p);
                    _ = Leb128.ReadUleb128(data, ref p);
                    break;
                case 0x04:
                    _ = Leb128.ReadUleb128(data, ref p);
                    _ = Leb128.ReadUleb128(data, ref p);
                    _ = Leb128.ReadUleb128(data, ref p);
                    _ = Leb128.ReadUleb128(data, ref p);
                    break;
                case 0x05:
                case 0x06:
                    _ = Leb128.ReadUleb128(data, ref p);
                    break;
                case 0x07:
                case 0x08:
                    break;
                case 0x09: _ = Leb128.ReadUleb128(data, ref p); break;
                default: break;
            }
        }
    }

    /// <summary>
    /// Reads the annotations directory (annotations_directory_item).
    /// <para>读取注解目录（annotations_directory_item）。</para>
    /// </summary>
    private static AnnotationsDirectory ReadAnnotationsDirectory(byte[] data, int offset, DexFile dex)
    {
        var dir = new AnnotationsDirectory();
        EnsureRange(data, offset, 16, "annotations_directory_item");
        var classAnnotationsOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        var fieldsSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
        var methodsSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 8));
        var paramsSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 12));

        if (classAnnotationsOff != 0)
        {
            dir.ClassAnnotations = ReadAnnotationSet(data, (int)classAnnotationsOff, dex);
        }

        var p = offset + 16;
        if ((ulong)fieldsSize + methodsSize + paramsSize > (ulong)((data.Length - p) / 8))
        {
            throw new DexException("annotations_directory_item entry count exceeds the remaining input.");
        }
        dir.FieldAnnotations.EnsureCapacity(PreallocatedCapacity(fieldsSize));
        dir.MethodAnnotations.EnsureCapacity(PreallocatedCapacity(methodsSize));
        dir.ParameterAnnotations.EnsureCapacity(PreallocatedCapacity(paramsSize));
        for (var i = 0; i < fieldsSize; i++)
        {
            var fieldIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var annOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            p += 8;
            dir.FieldAnnotations.Add(new FieldAnnotation
            {
                FieldIndex = checked((int)fieldIdx),
                Annotations = ReadAnnotationSet(data, (int)annOff, dex)
            });
        }
        for (var i = 0; i < methodsSize; i++)
        {
            var methodIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var annOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            p += 8;
            dir.MethodAnnotations.Add(new MethodAnnotation
            {
                MethodIndex = checked((int)methodIdx),
                Annotations = ReadAnnotationSet(data, (int)annOff, dex)
            });
        }
        for (var i = 0; i < paramsSize; i++)
        {
            var methodIdx = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
            var refListOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p + 4));
            p += 8;
            dir.ParameterAnnotations.Add(new ParameterAnnotation
            {
                MethodIndex = checked((int)methodIdx),
                Parameters = ReadAnnotationSetRefList(data, (int)refListOff, dex)
            });
        }
        return dir;
    }

    /// <summary>
    /// Reads an annotation set (annotation_set_item): entries are offsets to annotation items.
    /// <para>读取注解集合（annotation_set_item）：各条目为 annotation_item 的偏移。</para>
    /// </summary>
    private static AnnotationSet ReadAnnotationSet(byte[] data, int offset, DexFile dex)
    {
        EnsureRange(data, offset, 4, "annotation_set_item");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        if (size > (uint)((data.Length - offset - 4) / 4))
        {
            throw new DexException("annotation_set_item entry count exceeds the remaining input.");
        }
        var set = new AnnotationSet();
        set.Annotations.EnsureCapacity(PreallocatedCapacity(size));
        for (var i = 0; i < size; i++)
        {
            var itemOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4 + i * 4));
            var p = (int)itemOff;
            EnsureRange(data, p, 1, "annotation_item");
            var visibility = data[p++];
            var item = ReadEncodedAnnotation(data, ref p, dex);
            item.Visibility = visibility;
            set.Annotations.Add(item);
        }
        return set;
    }

    /// <summary>
    /// Reads a parameter annotation ref list (annotation_set_ref_list).
    /// <para>读取参数注解引用列表（annotation_set_ref_list）。</para>
    /// </summary>
    private static AnnotationSetRefList ReadAnnotationSetRefList(byte[] data, int offset, DexFile dex)
    {
        EnsureRange(data, offset, 4, "annotation_set_ref_list");
        var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        if (size > (uint)((data.Length - offset - 4) / 4))
        {
            throw new DexException("annotation_set_ref_list entry count exceeds the remaining input.");
        }
        var list = new AnnotationSetRefList();
        list.Sets.EnsureCapacity(PreallocatedCapacity(size));
        for (var i = 0; i < size; i++)
        {
            var setOff = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4 + i * 4));
            list.Sets.Add(setOff != 0 ? ReadAnnotationSet(data, (int)setOff, dex) : null);
        }
        return list;
    }

    /// <summary>
    /// Reads an encoded annotation (encoded_annotation).
    /// <para>读取编码注解（encoded_annotation）。</para>
    /// </summary>
    private static AnnotationItem ReadEncodedAnnotation(byte[] data, ref int offset, DexFile dex, int depth = 0)
    {
        if (depth > 64)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Encoded annotation nesting exceeds 64."), FirmwareErrorCodes.EntryInvalid);
        }
        var typeIdx = checked((int)Leb128.ReadUleb128(data, ref offset));
        var size = Leb128.ReadUleb128(data, ref offset);
        if (size > (data.Length - offset) / 2)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The annotation element count exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
        }
        var item = new AnnotationItem { TypeIndex = typeIdx };
        for (var i = 0; i < size; i++)
        {
            var nameIdx = checked((int)Leb128.ReadUleb128(data, ref offset));
            var value = ReadEncodedValue(data, ref offset, dex, depth + 1);
            item.Elements.Add(new AnnotationElement { NameIndex = nameIdx, Value = value });
        }
        return item;
    }

    /// <summary>
    /// Reads an encoded value (encoded_value), decoded per the value_arg/value_type rules.
    /// <para>读取编码值（encoded_value），按 value_arg/value_type 规则解码。</para>
    /// </summary>
    private static EncodedValue ReadEncodedValue(byte[] data, ref int offset, DexFile dex, int depth = 0)
    {
        if (depth > 64 || (uint)offset >= (uint)data.Length)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("Encoded value nesting or offset exceeds the input bounds."), FirmwareErrorCodes.EntryInvalid);
        }
        var header = data[offset++];

        var arg = header >> 5;
        var type = (EncodedValueType)(header & 0x1f);
        var maxArg = type switch
        {
            EncodedValueType.Byte or EncodedValueType.Array or EncodedValueType.Annotation or EncodedValueType.Null => 0,
            EncodedValueType.Short or EncodedValueType.Char or EncodedValueType.Boolean => 1,
            EncodedValueType.Long or EncodedValueType.Double => 7,
            _ => 3
        };
        if (arg > maxArg)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("The encoded value_arg exceeds its type's width."), FirmwareErrorCodes.EntryInvalid);
        }

        switch (type)
        {
            case EncodedValueType.Byte:
                return EncodedValue.Byte((byte)ReadUnsignedValue(data, ref offset, 1));
            case EncodedValueType.Short:
                return EncodedValue.Short((short)ReadSignedValue(data, ref offset, arg + 1));
            case EncodedValueType.Char:
                return EncodedValue.Char((char)ReadUnsignedValue(data, ref offset, arg + 1));
            case EncodedValueType.Int:
                return EncodedValue.Int(checked((int)ReadSignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Long:
                return EncodedValue.Long(ReadSignedValue(data, ref offset, arg + 1));
            case EncodedValueType.Float:
                {
                    var bits = unchecked((uint)ReadUnsignedValue(data, ref offset, arg + 1)) << ((3 - arg) * 8);
                    return EncodedValue.Float(BitConverter.Int32BitsToSingle(unchecked((int)bits)));
                }
            case EncodedValueType.Double:
                {
                    var bits = ReadUnsignedValue(data, ref offset, arg + 1) << ((7 - arg) * 8);
                    return EncodedValue.Double(BitConverter.Int64BitsToDouble(unchecked((long)bits)));
                }
            case EncodedValueType.MethodType:
                return new EncodedValue(EncodedValueType.MethodType, checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.MethodHandle:
                return new EncodedValue(EncodedValueType.MethodHandle, checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.String:
                return EncodedValue.String(checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Type:
                return EncodedValue.TypeRef(checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Field:
                return EncodedValue.Field(checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Method:
                return EncodedValue.Method(checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Enum:
                return EncodedValue.Enum(checked((int)ReadUnsignedValue(data, ref offset, arg + 1)));
            case EncodedValueType.Array:
                {
                    var size = Leb128.ReadUleb128(data, ref offset);
                    if (size > data.Length - offset)
                    {
                        throw ErrorCodeTag.Tag(new InvalidDataException("The encoded array count exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
                    }
                    var items = new EncodedValue[size];
                    for (var i = 0; i < size; i++)
                    {
                        items[i] = ReadEncodedValue(data, ref offset, dex, depth + 1);
                    }
                    return EncodedValue.Array(items);
                }
            case EncodedValueType.Annotation:
                return EncodedValue.Annotation(ReadEncodedAnnotation(data, ref offset, dex, depth + 1));
            case EncodedValueType.Null:
                return EncodedValue.Null();
            case EncodedValueType.Boolean:
                return EncodedValue.Boolean(arg != 0);
            default:
                throw new DexException($"Unknown encoded_value type 0x{(byte)type:X2}");
        }
    }

    /// <summary>
    /// Reads an unsigned little-endian integer (up to 8 bytes).
    /// <para>读取无符号小端整数（最多 8 字节）。</para>
    /// </summary>
    private static ulong ReadUnsignedValue(byte[] data, ref int offset, int byteCount)
    {
        if (offset < 0 || byteCount < 1 || byteCount > 8 || offset > data.Length - byteCount)
        {
            throw ErrorCodeTag.Tag(new InvalidDataException("An encoded scalar value exceeds the remaining input."), FirmwareErrorCodes.EntryInvalid);
        }
        ulong value = 0;
        for (var i = 0; i < byteCount; i++)
        {
            value |= (ulong)data[offset + i] << (i * 8);
        }
        offset += byteCount;
        return value;
    }

    /// <summary>
    /// Reads a signed little-endian integer (up to 8 bytes, sign-extended to 64 bits).
    /// <para>读取有符号小端整数（最多 8 字节，符号扩展至 64 位）。</para>
    /// </summary>
    private static long ReadSignedValue(byte[] data, ref int offset, int byteCount)
    {
        var value = ReadUnsignedValue(data, ref offset, byteCount);
        if (byteCount < 8 && byteCount > 0 && (data[offset - 1] & 0x80) != 0)
        {
            value |= ~0UL << (byteCount * 8);
        }
        return unchecked((long)value);
    }

    private static void EnsureRange(byte[] data, int offset, int length, string what)
    {
        if (offset < 0 || length < 0 || offset + length > data.Length)
        {
            throw new DexException($"{what} out of range (offset=0x{offset:X}, length={length}, file={data.Length})");
        }
    }
}

/// <summary>
/// Strictness controls for parsing a DEX image; the defaults verify the checksum and require the
/// declared file size to match the input.
/// <para>解析 DEX 镜像的严格度控制；默认校验校验和并要求声明的文件大小与输入一致。</para>
/// </summary>
public sealed class DexParseOptions
{
    /// <summary>Strict defaults: checksum verified and file-size equality enforced. <para>严格默认：校验校验和并强制文件大小一致。</para></summary>
    public static DexParseOptions Default { get; } = new();

    /// <summary>Verifies the declared Adler-32 checksum against the image bytes. <para>对照镜像字节校验声明的 Adler-32 校验和。</para></summary>
    public bool VerifyChecksum { get; init; } = true;

    /// <summary>Requires the header's declared file size to equal the input length; when relaxed, trailing bytes beyond the declared size are cut away. <para>要求头部声明的文件大小等于输入长度；放宽时超出声明大小的尾部字节被切除。</para></summary>
    public bool StrictFileSize { get; init; } = true;
}