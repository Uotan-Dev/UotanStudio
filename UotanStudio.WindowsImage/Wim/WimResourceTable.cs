using System.Buffers.Binary;
using UotanStudio.Hash.Digests;

namespace UotanStudio.WindowsImage.Wim;

/// <summary>Describes one WIM resource table entry. <para>描述一个 WIM 资源表条目。</para></summary>
public sealed record WimResourceInfo
{
    /// <summary>Gets the resource flags. <para>获取资源标志。</para></summary>
    public required byte Flags { get; init; }
    /// <summary>Gets the file offset of the resource. <para>获取资源文件偏移。</para></summary>
    public required long Offset { get; init; }
    /// <summary>Gets the uncompressed resource size. <para>获取未压缩资源大小。</para></summary>
    public required long Size { get; init; }
    /// <summary>Gets the size of the resource as stored in the WIM stream. <para>获取资源在 WIM 流中实际占用的大小。</para></summary>
    public required long StoredSize { get; init; }
    /// <summary>Gets the owning WIM part number. <para>获取所属 WIM 分片编号。</para></summary>
    public required ushort PartNumber { get; init; }
    /// <summary>Gets the reference count. <para>获取引用计数。</para></summary>
    public required uint ReferenceCount { get; init; }
    /// <summary>Gets the SHA-1 resource identifier. <para>获取 SHA-1 资源标识。</para></summary>
    public required byte[] Hash { get; init; }

    /// <summary>Gets whether the resource is compressed. <para>获取资源是否压缩。</para></summary>
    public bool IsCompressed => (Flags & 0x04) != 0;
    /// <summary>Gets whether the resource is metadata. <para>获取资源是否为元数据。</para></summary>
    public bool IsMetadata => (Flags & 0x02) != 0;
    /// <summary>Gets whether the resource entry belongs to a solid run. <para>获取资源条目是否属于 solid run。</para></summary>
    public bool IsSolid => (Flags & 0x10) != 0;
}

/// <summary>Describes the bounded WIM header resource locations. <para>描述有界 WIM 头资源位置。</para></summary>
public sealed record WimHeaderInfo
{
    /// <summary>Gets the header size. <para>获取头部大小。</para></summary>
    public required uint HeaderSize { get; init; }
    /// <summary>Gets the WIM version. <para>获取 WIM 版本。</para></summary>
    public required uint Version { get; init; }
    /// <summary>Gets the WIM flags. <para>获取 WIM 标志。</para></summary>
    public required uint Flags { get; init; }
    /// <summary>Gets the chunk compression size. <para>获取块压缩大小。</para></summary>
    public required uint CompressionSize { get; init; }
    /// <summary>Gets the image count. <para>获取映像数量。</para></summary>
    public required uint ImageCount { get; init; }
    /// <summary>Gets the boot image index. <para>获取启动映像索引。</para></summary>
    public required uint BootIndex { get; init; }
    /// <summary>Gets the offset table resource. <para>获取偏移表资源。</para></summary>
    public required WimResourceInfo OffsetTable { get; init; }
    /// <summary>Gets the XML manifest resource. <para>获取 XML 清单资源。</para></summary>
    public required WimResourceInfo XmlData { get; init; }
    /// <summary>Gets the optional WIM integrity table resource. <para>获取可选的 WIM 完整性表资源。</para></summary>
    public required WimResourceInfo IntegrityTable { get; init; }
}

internal static class WimResourceReader
{
    internal const int HeaderSize = 208;
    internal const int ResourceHeaderSize = 24;
    internal const int ResourceTableEntrySize = 50;
    internal const int MaximumResourceEntries = 1_000_000;

    internal static WimHeaderInfo ReadHeader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek || stream.Length < HeaderSize) { throw new InvalidDataException("The WIM stream is not seekable or is shorter than its header."); }
        stream.Position = 0;
        var header = new byte[HeaderSize];
        stream.ReadExactly(header);
        if (!header.AsSpan(0, 5).SequenceEqual("MSWIM"u8)) { throw new InvalidDataException("The WIM signature is invalid."); }
        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));
        if (headerSize < HeaderSize || headerSize > 4096) { throw new InvalidDataException("The WIM header size is outside the supported range."); }
        return new WimHeaderInfo
        {
            HeaderSize = headerSize,
            Version = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4)),
            Flags = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16, 4)),
            CompressionSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(20, 4)),
            ImageCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(44, 4)),
            BootIndex = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(120, 4)),
            OffsetTable = ReadResourceHeader(header.AsSpan(48, ResourceHeaderSize), stream.Length),
            XmlData = ReadResourceHeader(header.AsSpan(72, ResourceHeaderSize), stream.Length),
            IntegrityTable = ReadResourceHeader(header.AsSpan(124, ResourceHeaderSize), stream.Length),
        };
    }

    internal static IReadOnlyList<WimResourceInfo> ReadResourceTable(Stream stream, WimResourceInfo table)
    {
        if (!table.IsMetadata || table.Offset < 0 || table.Size < 0 || table.Size % ResourceTableEntrySize != 0 || table.Size > int.MaxValue)
        {
            throw new InvalidDataException("The WIM resource table header is invalid.");
        }
        var count = table.Size / ResourceTableEntrySize;
        if (count > MaximumResourceEntries) { throw new InvalidDataException("The WIM resource table has too many entries."); }
        stream.Position = table.Offset;
        var output = new List<WimResourceInfo>((int)count);
        var entry = new byte[ResourceTableEntrySize];
        for (var i = 0L; i < count; i++)
        {
            stream.ReadExactly(entry);
            output.Add(new WimResourceInfo
            {
                Flags = entry[7],
                Offset = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(entry.AsSpan(8, 8))),
                Size = checked((long)BinaryPrimitives.ReadUInt64LittleEndian(entry.AsSpan(16, 8))),
                PartNumber = BinaryPrimitives.ReadUInt16LittleEndian(entry.AsSpan(24, 2)),
                ReferenceCount = BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(26, 4)),
                StoredSize = checked((long)(BinaryPrimitives.ReadUInt64LittleEndian(entry) & 0x00FF_FFFF_FFFF_FFFF)),
                Hash = entry.AsSpan(30, 20).ToArray(),
            });
        }
        return output;
    }

    private static WimResourceInfo ReadResourceHeader(ReadOnlySpan<byte> data, long fileLength)
    {
        var offset = BinaryPrimitives.ReadUInt64LittleEndian(data[8..16]);
        var size = BinaryPrimitives.ReadUInt64LittleEndian(data[16..24]);
        if (offset > (ulong)fileLength || size > (ulong)fileLength - offset) { throw new InvalidDataException("A WIM resource exceeds the file bounds."); }
        return new WimResourceInfo
        {
            Flags = data[7],
            Offset = checked((long)offset),
            Size = checked((long)size),
            StoredSize = checked((long)size),
            PartNumber = 0,
            ReferenceCount = 0,
            Hash = Sha1.ComputeHash(data),
        };
    }
}