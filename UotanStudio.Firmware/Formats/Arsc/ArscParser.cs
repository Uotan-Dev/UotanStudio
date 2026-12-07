using System.Buffers.Binary;
using System.Text;

namespace UotanStudio.Firmware.Formats.Arsc;

/// <summary>
/// Decodes Android binary resource tables (ARSC) into the <see cref="ResourceTable"/> model.
/// <para>将 Android 二进制资源表（ARSC）解码为 <see cref="ResourceTable"/> 模型。</para>
/// </summary>
/// <remarks>
/// Every chunk header, entry offset and count read from the input is treated as untrusted and re-checked against
/// the span of its owning chunk before any bytes are touched.
/// <para>从输入中读取的每个块头、条目偏移和计数都被视为不可信数据，只有在确认未超出其所属块的范围后才会访问对应字节。</para>
/// </remarks>
public static class ArscParser
{
    /// <summary>Reads the stream to its end under a 256 MiB cap and parses the collected bytes as a resource table.
    /// <para>在 256 MiB 上限内把流读到末尾，并将读到的字节按资源表解析。</para></summary>
    /// <param name="stream">Readable stream positioned at the first byte of the table. It is consumed to the end and left open; the parser never writes to it.
    /// <para>定位在资源表首字节处的可读流。会被读到末尾并保持打开；解析器不会向其写入数据。</para></param>
    /// <returns>The parsed resource table.<para>解析后的资源表。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.
    /// <para><paramref name="stream"/> 为 null。</para></exception>
    /// <exception cref="InvalidDataException">The remaining stream content exceeds the 256 MiB limit.
    /// <para>流中剩余内容超过 256 MiB 上限。</para></exception>
    /// <exception cref="EndOfStreamException">The stream ends before its declared length has been read.
    /// <para>流在读完其声明长度前提前结束。</para></exception>
    /// <exception cref="ArscException">The bytes are not a well-formed resource table.
    /// <para>这些字节不是结构合法的资源表。</para></exception>
    public static ResourceTable Parse(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Parse(Shared.AndroidMeta.AndroidMetadataReader.Read(stream));
    }

    /// <summary>Parses an Android resource table.<para>解析 Android 资源表。</para></summary>
    /// <param name="data">Complete little-endian table bytes, at least 12 bytes long. The header must carry resource-table magic 2, a header size between 12 and the declared total size, and a total size that does not exceed the buffer.
    /// <para>完整的小端序资源表字节，长度不少于 12 字节。头部必须包含资源表魔数 2、介于 12 与声明总大小之间的头部大小， 且声明的总大小不得超过缓冲区。</para></param>
    /// <returns>The table with its global string pool, packages and entry values; chunks whose type is not a pool (0x0001) or a package (0x0200) are kept verbatim so a later write can reproduce them.
    /// <para>包含全局字符串池、包与条目值的资源表；类型既非字符串池（0x0001）也非包（0x0200）的块会原样保留， 以便后续写出时能够还原。</para></returns>
    /// <example>
    /// <code>
    /// ResourceTable table = ArscParser.Parse(File.ReadAllBytes("resources.arsc"));
    /// string description = table.Describe();
    /// </code>
    /// </example>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.
    /// <para><paramref name="data"/> 为 null。</para></exception>
    /// <exception cref="ArscException">A magic, header size, chunk size, entry offset, sparse index or package count is invalid.
    /// <para>魔数、头部大小、块大小、条目偏移、稀疏索引或包数量中存在无效值。</para></exception>
    /// <exception cref="OverflowException">A declared size exceeds the range addressable by <see cref="int"/>.
    /// <para>某个声明的大小超出 <see cref="int"/> 可表示的范围。</para></exception>
    public static ResourceTable Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Require(data, 0, 12, data.Length);
        if (U16(data, 0) != 2) throw new ArscException("Invalid resource table magic.");
        var end = checked((int)U32(data, 4));
        Require(data, 0, end, data.Length);
        var header = U16(data, 2);
        if (header < 12 || header > end) throw new ArscException("Invalid resource table header.");
        var table = new ResourceTable();
        var configCache = new ConfigCache();
        for (var pos = (int)header; pos < end;)
        {
            var size = ChunkSize(data, pos, end);
            switch (U16(data, pos))
            {
                case 1: table.GlobalPool.Parse(data, pos, size); break;
                case 0x200: table.Packages.Add(ParsePackage(data, pos, size, configCache)); break;
                default: table.ExtraChunks.Add(data.AsSpan(pos, size).ToArray()); break;
            }
            pos += size;
        }
        if (table.Packages.Count != U32(data, 8)) throw new ArscException("Package count mismatch.");
        return table;
    }

    /// <summary>Checks the resource table magic. <para>检查资源表魔数。</para></summary>
    /// <param name="data">
    /// Candidate bytes. A null reference or a buffer shorter than 12 bytes is never recognized.
    /// <para>待检测的字节。空引用或长度不足 12 字节的缓冲区一律视为不匹配。</para>
    /// </param>
    /// <returns>True when the first little-endian <see cref="ushort"/> of <paramref name="data"/> equals 2.
    /// <para>当 <paramref name="data"/> 的首个小端 <see cref="ushort"/> 等于 2 时返回 true。</para></returns>
    public static bool IsArsc(byte[] data) => data is { Length: >= 12 } && U16(data, 0) == 2;

    private static ResPackage ParsePackage(byte[] data, int offset, int size, ConfigCache configCache)
    {
        var header = U16(data, offset + 2);
        if (header < 284) throw new ArscException("Truncated package header.");
        var pkg = new ResPackage
        {
            Id = checked((byte)U32(data, offset + 8)),
            Name = Encoding.Unicode.GetString(data, offset + 12, 256).Split('\0')[0],
            TypeIdOffset = header >= 288 ? U32(data, offset + 284) : 0
        };
        var typeStrings = U32(data, offset + 268);
        var keyStrings = U32(data, offset + 276);
        var end = offset + size;
        for (var pos = offset + header; pos < end;)
        {
            var subSize = ChunkSize(data, pos, end);
            switch (U16(data, pos))
            {
                case 1 when pos - offset == typeStrings: pkg.TypeStrings.Parse(data, pos, subSize); break;
                case 1 when pos - offset == keyStrings: pkg.KeyStrings.Parse(data, pos, subSize); break;
                case 0x202:
                    Require(data, pos, 16, pos + subSize);
                    var count = checked((int)U32(data, pos + 12));
                    if (count > (subSize - 16) / 4) throw new ArscException("Truncated type specification.");
                    var flags = new uint[count];
                    for (var i = 0; i < count; i++) flags[i] = U32(data, pos + 16 + i * 4);
                    pkg.TypeSpecFlags[data[pos + 8]] = flags;
                    break;
                case 0x201: ParseType(data, pos, subSize, pkg, configCache); break;
                default: pkg.ExtraChunks.Add(data.AsSpan(pos, subSize).ToArray()); break;
            }
            pos += subSize;
        }
        foreach (var type in pkg.Types)
        {
            if (pkg.TypeSpecFlags.TryGetValue(type.Id, out var spec) && type.EntryCount > spec.Length)
                throw new ArscException("Resource entry index exceeds its type specification.");
        }
        return pkg;
    }

    private static void ParseType(byte[] data, int offset, int size, ResPackage pkg, ConfigCache configCache)
    {
        Require(data, offset, 24, offset + size);
        var header = U16(data, offset + 2);
        var encoding = data[offset + 9];
        var count = checked((int)U32(data, offset + 12));
        var entriesStart = checked((int)U32(data, offset + 16));
        var configSize = checked((int)U32(data, offset + 20));
        var width = encoding == 2 ? 2 : 4;
        if (encoding > 2 || header < 24 || configSize < 4 || configSize > header - 20
            || entriesStart < header || entriesStart > size || count > (entriesStart - header) / width)
            throw new ArscException("Invalid type configuration or offsets.");
        var type = new ResType
        {
            Id = data[offset + 8],
            TypeNameIndex = Math.Max(0, data[offset + 8] - 1)
        };
        var config = configCache.GetOrAdd(data.AsSpan(offset + 20, configSize));
        type.SetConfig(config.Bytes, config.Description);
        var previousIndex = -1;
        for (var i = 0; i < count; i++)
        {
            var index = i;
            uint relative;
            var position = offset + header + i * width;
            if (encoding == 1)
            {
                index = U16(data, position);
                if (index <= previousIndex) throw new ArscException("Sparse entry indices are not increasing.");
                previousIndex = index;
                relative = (uint)U16(data, position + 2) * 4;
            }
            else if (encoding == 2)
            {
                var shortOffset = U16(data, position);
                relative = shortOffset == ushort.MaxValue ? uint.MaxValue : (uint)shortOffset * 4;
            }
            else relative = U32(data, position);
            if (index > ushort.MaxValue) throw new ArscException("Resource entry index exceeds 16 bits.");
            if (relative == uint.MaxValue)
            {
                type.SetEntry(index, null);
                continue;
            }
            if (relative > (uint)(size - entriesStart)) throw new ArscException("Entry is outside its type chunk.");
            type.SetEntry(index, ParseEntry(data, offset + entriesStart + (int)relative, offset + size));
        }
        pkg.Types.Add(type);
    }

    private static ResEntry ParseEntry(byte[] data, int pos, int end)
    {
        Require(data, pos, 8, end);
        var size = U16(data, pos);
        var flags = U16(data, pos + 2);
        if ((flags & 8) != 0)
        {
            if ((flags & 1) != 0) throw new ArscException("Compact entries cannot be complex.");
            return new ResEntry
            {
                KeyIndex = size,
                Flags = (ushort)(flags & 6),
                Value = new ResValue { Type = (ResValueType)(flags >> 8), Data = U32(data, pos + 4) }
            };
        }
        if (size < 8) throw new ArscException("Invalid resource entry size.");
        Require(data, pos, size, end);
        var entry = new ResEntry { KeyIndex = checked((int)U32(data, pos + 4)), Flags = flags };
        if ((flags & 1) == 0)
        {
            entry.Value = (flags & 4) != 0
                ? ParseWeakValue(data, pos + size, end)
                : ParseValue(data, pos + size, end);
            return entry;
        }
        if (size < 16) throw new ArscException("Invalid complex resource entry size.");
        var count = U32(data, pos + 12);
        if (count > (uint)((end - pos - size) / 12)) throw new ArscException("Truncated resource map.");
        var value = new ResValue { IsComplex = true, Parent = U32(data, pos + 8) };
        for (var i = 0; i < count; i++)
        {
            var mapPos = pos + size + i * 12;
            value.Maps.Add(new ResMap { Name = U32(data, mapPos), Value = ParseValue(data, mapPos + 4, end) });
        }
        entry.Value = value;
        return entry;
    }

    private static ResValue ParseValue(byte[] data, int pos, int end)
    {
        Require(data, pos, 8, end);
        var size = U16(data, pos);
        if (size != 8)
        {
            throw new ArscException("Invalid typed resource value size.");
        }

        return new ResValue { Type = (ResValueType)data[pos + 3], Data = U32(data, pos + 4) };
    }

    /// <summary>
    /// Parses the value of a weak resource entry. AOSP writes <c>FLAG_WEAK</c> entries (value <c>0x0004</c>) for
    /// resources that only carry an entry name, and truncates the trailing <see cref="ResValue"/> to its first
    /// <c>u32</c> — the value header is absent, so the remaining bytes are the raw data word. Real production APKs
    /// (for example the CoolApk release in the corpus) contain whole types in this shape.
    /// <para>解析 weak 资源条目的值。AOSP 对只携带条目名的资源写 <c>FLAG_WEAK</c>（值 <c>0x0004</c>），并把尾部
    /// <see cref="ResValue"/> 截断为前 4 字节 —— 值头不存在，剩余字节就是原始数据字。真实生产 APK
    /// （例如语料中的 CoolApk 发行包）整类条目都是这种形态。</para>
    /// </summary>
    /// <param name="data">Resource table bytes. <para>资源表字节。</para></param>
    /// <param name="pos">Offset of the truncated value. <para>截断值的偏移。</para></param>
    /// <param name="end">End of the enclosing chunk. <para>所属块末尾。</para></param>
    /// <returns>The value carrying the raw data word. <para>携带原始数据字的值。</para></returns>
    private static ResValue ParseWeakValue(byte[] data, int pos, int end)
    {
        Require(data, pos, 4, end);
        return new ResValue { Type = ResValueType.Null, Data = U32(data, pos) };
    }

    private sealed class ConfigCache
    {
        private readonly Dictionary<byte[], ConfigEntry> _entries = new(ByteArrayComparer.Instance);

        internal ConfigEntry GetOrAdd(ReadOnlySpan<byte> bytes)
        {
            var candidate = bytes.ToArray();
            if (_entries.TryGetValue(candidate, out var existing))
            {
                return existing;
            }
            var entry = new ConfigEntry(candidate, ResConfig.Describe(candidate));
            _entries.Add(candidate, entry);
            return entry;
        }
    }

    private sealed record ConfigEntry(byte[] Bytes, string Description);

    private sealed class ByteArrayComparer : IEqualityComparer<byte[]>
    {
        internal static ByteArrayComparer Instance { get; } = new();

        public bool Equals(byte[]? x, byte[]? y) =>
            ReferenceEquals(x, y) || (x is not null && y is not null && x.AsSpan().SequenceEqual(y));

        public int GetHashCode(byte[] obj)
        {
            var hash = new HashCode();
            hash.AddBytes(obj);
            return hash.ToHashCode();
        }
    }

    private static int ChunkSize(byte[] data, int pos, int end)
    {
        Require(data, pos, 8, end);
        var size = checked((int)U32(data, pos + 4));
        var header = U16(data, pos + 2);
        if (header < 8 || size < header) throw new ArscException("Invalid resource chunk header.");
        Require(data, pos, size, end);
        return size;
    }

    private static void Require(byte[] data, int pos, int length, int end)
    {
        if (pos < 0 || length < 0 || end > data.Length || pos > end || length > end - pos)
            throw new ArscException("Truncated resource table.");
    }

    private static ushort U16(byte[] data, int pos) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pos));
    private static uint U32(byte[] data, int pos) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos));
}

/// <summary>
/// Raised when a resource table fails structural validation: a wrong magic, a header or chunk size that reaches
/// past its owning span, an entry offset outside its type chunk, non-increasing sparse indices, or a package
/// count that disagrees with the table header.
/// <para>当资源表未通过结构校验时抛出：魔数错误、头部或块大小超出其所属范围、条目偏移越出其类型块、
/// 稀疏索引未递增，或包数量与资源表头部不一致。</para>
/// </summary>
internal sealed class ArscException : Exception
{
    /// <summary>Initializes a resource table exception. <para>初始化资源表异常。</para></summary>
    /// <param name="message">
    /// Text naming the structure that failed validation; it is stored as <see cref="Exception.Message"/>.
    /// <para>指明校验失败结构的文本；将作为 <see cref="Exception.Message"/> 保存。</para>
    /// </param>
    public ArscException(string message) : base(message) { }
}