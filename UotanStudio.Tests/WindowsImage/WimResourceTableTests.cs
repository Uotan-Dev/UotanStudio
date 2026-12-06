using System.Buffers.Binary;
using UotanStudio.WindowsImage.Wim;
using Xunit;

namespace UotanStudio.Tests.WindowsImage;

public sealed class WimResourceTableTests
{
    [Fact]
    public void ReadHeaderAndResourceTable_Uses64BitOffsetsAndEntryFields()
    {
        var bytes = new byte[208 + 50];
        bytes[0] = (byte)'M'; bytes[1] = (byte)'S'; bytes[2] = (byte)'W'; bytes[3] = (byte)'I'; bytes[4] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 208);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), 0x00010D00);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x00040082);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 32768);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(56), 208);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(64), 50);
        bytes[55] = 2;
        var entry = bytes.AsSpan(208);
        entry[7] = 0x06;
        BinaryPrimitives.WriteUInt64LittleEndian(entry[8..], 0x1_0000_0000);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[16..], 0x2000);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[24..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[26..], 3);
        for (var i = 0; i < 20; i++) { entry[30 + i] = (byte)i; }

        using var stream = new MemoryStream(bytes, writable: false);
        var header = WimResourceReader.ReadHeader(stream);
        var table = WimResourceReader.ReadResourceTable(stream, header.OffsetTable);

        Assert.Equal(0x00010D00u, header.Version);
        Assert.Equal(32768u, header.CompressionSize);
        Assert.Single(table);
        Assert.Equal(0x06, table[0].Flags);
        Assert.Equal(0x1_0000_0000, table[0].Offset);
        Assert.Equal(0x2000, table[0].Size);
        Assert.Equal((ushort)1, table[0].PartNumber);
        Assert.Equal((uint)3, table[0].ReferenceCount);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => (byte)i), table[0].Hash);
    }
}

