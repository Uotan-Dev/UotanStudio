using System.Buffers.Binary;
using System.Text;
using UotanStudio.Firmware.Formats.Gpt;
using UotanStudio.Firmware.Formats.PartitionTable;
using UotanStudio.Hash.Crc32Ieee;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public class MtkPartitionTableParserTests
{
    private const long Capacity = 0x200000000L;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryParse_DiskV1Copy_PreservesEntriesAndSequence(bool backup)
    {
        var block = BuildDiskV1(backup);

        var parsed = MtkDiskPmtReader.TryParse(block, Capacity, out var table);

        Assert.True(parsed);
        Assert.NotNull(table);
        Assert.Equal(MtkPmtLayout.DiskV1, table.Layout);
        Assert.Equal(backup ? MtkPmtCopy.Backup : MtkPmtCopy.Primary, table.Copy);
        Assert.Equal(7, table.Sequence);
        Assert.Equal(2, table.Count);
        Assert.Equal("boot", table.Entries[0].Name);
        Assert.Equal(0x100000, table.Entries[0].Offset);
        Assert.Equal(0x200000, table.Entries[0].Size);
        Assert.Equal(3UL, table.Entries[0].Flags);
        Assert.Equal("system", table.Entries[1].Name);
        Assert.Equal(0x300000, table.Entries[1].Offset);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TryParse_DiskV3LittleEndianOrAsciiMagic_PreservesEntries(bool asciiMagic)
    {
        var block = BuildDiskV3(asciiMagic);

        var parsed = MtkDiskPmtReader.TryParse(block, Capacity, out var table);

        Assert.True(parsed);
        Assert.NotNull(table);
        Assert.Equal(MtkPmtLayout.DiskV3, table.Layout);
        Assert.Equal(MtkPmtCopy.Backup, table.Copy);
        Assert.Equal("preloader", table.Entries[0].Name);
        Assert.Equal(0x80000, table.Entries[0].Offset);
        Assert.Equal(0x40000, table.Entries[0].Size);
    }

    [Theory]
    [InlineData("short-block")]
    [InlineData("bad-version")]
    [InlineData("bad-trailer")]
    [InlineData("overlap")]
    [InlineData("out-of-range")]
    [InlineData("duplicate-name")]
    [InlineData("control-name")]
    [InlineData("invalid-utf8")]
    [InlineData("empty")]
    public void TryParse_MalformedDiskPmt_Rejects(string mutation)
    {
        var block = MutateDiskV1(mutation);

        Assert.False(MtkDiskPmtReader.TryParse(block, Capacity, out var table));
        Assert.Null(table);
    }

    [Theory]
    [InlineData(0x4C)]
    [InlineData(0x58)]
    [InlineData(0x60)]
    public void TryParseDaResponse_KnownStrides_PreservesEntries(int stride)
    {
        var payload = BuildDaPmt(stride);

        var parsed = MtkDiskPmtReader.TryParseDaResponse(payload, Capacity, out var table);

        Assert.True(parsed);
        Assert.NotNull(table);
        Assert.Equal(MtkPmtLayout.LegacyDa, table.Layout);
        Assert.Equal(3, table.Count);
        Assert.Equal("boot", table.Entries[0].Name);
        Assert.Equal(stride == 0x58 ? 4 : 0x1480000, table.Entries[0].Offset);
        Assert.Equal(0xA00000, table.Entries[0].Size);
        Assert.Equal("userdata", table.Entries[2].Name);
    }

    [Fact]
    public void TryParseDaResponse_OverlappingEntries_Rejects()
    {
        var payload = BuildDaPmt(0x4C);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x4C + 0x4C + 0x44), 0x1480100);

        Assert.False(MtkDiskPmtReader.TryParseDaResponse(payload, Capacity, out var table));
        Assert.Null(table);
    }

    [Fact]
    public void TryParse_XmlPartitionTableWithHexAndDecimalRanges_PreservesEntries()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <data>
              <pt><name>boot</name><start>0x0000000000800000</start><size>0x200000</size></pt>
              <pt><name>system</name><start>10485760</start><size>0x800000</size></pt>
            </data>
            """;

        var parsed = MtkXmlPartitionTable.TryParse(xml, Capacity, out var table);

        Assert.True(parsed);
        Assert.NotNull(table);
        Assert.Equal(2, table.Count);
        Assert.Equal("boot", table[0].Name);
        Assert.Equal(0x800000, table[0].Start);
        Assert.Equal(0x200000, table[0].Size);
        Assert.Equal("system", table[1].Name);
        Assert.Equal(0xA00000, table[1].Start);
    }

    [Fact]
    public void TryParse_XmlRootIsPtNode_PreservesSingleEntry()
    {
        const string xml = "<pt><name>boot</name><start>0x1000</start><size>0x2000</size></pt>";

        Assert.True(MtkXmlPartitionTable.TryParse(xml, out var table));
        Assert.NotNull(table);
        Assert.Equal("boot", Assert.Single(table).Name);
    }

    [Theory]
    [InlineData("dtd")]
    [InlineData("missing-size")]
    [InlineData("duplicate-name")]
    [InlineData("overlap")]
    [InlineData("out-of-range")]
    [InlineData("zero-size")]
    [InlineData("control-name")]
    [InlineData("bad-hex")]
    [InlineData("unknown-child")]
    public void TryParse_MalformedXmlPartitionTable_Rejects(string mutation)
    {
        var xml = MutateXml(mutation);

        Assert.False(MtkXmlPartitionTable.TryParse(xml, Capacity, out var table));
        Assert.Null(table);
    }

    [Fact]
    public async Task ReadBackupCopyAsync_PrimaryHeaderZeroed_RecoversFromBackupWithStrictChecks()
    {
        const int blockSize = 512;
        const ulong blockCount = 4096;
        var image = BuildCompactGpt(blockSize, blockCount);
        var primaryHeaderOffset = blockSize;
        Array.Clear(image, primaryHeaderOffset, blockSize);

        await Assert.ThrowsAsync<InvalidDataException>(() => GptReader.ReadAsync(
            (offset, destination, _) =>
            {
                image.AsSpan((int)offset, destination.Length).CopyTo(destination.Span);
                return ValueTask.CompletedTask;
            }, blockSize, blockCount, TestContext.Current.CancellationToken));

        var recovered = await GptReader.ReadBackupCopyAsync(
            (offset, destination, _) =>
            {
                image.AsSpan((int)offset, destination.Length).CopyTo(destination.Span);
                return ValueTask.CompletedTask;
            }, blockSize, blockCount, TestContext.Current.CancellationToken);

        var partition = Assert.Single(recovered.Partitions);
        Assert.Equal("boot", partition.Name);
        Assert.Equal(34L * blockSize, partition.ByteOffset);
    }

    [Fact]
    public async Task ReadAsync_EmptyDiskGuid_AcceptsTheValidTable()
    {
        const int blockSize = 512;
        const ulong blockCount = 4096;
        var image = BuildCompactGpt(blockSize, blockCount);
        foreach (var headerLba in new ulong[] { 1, blockCount - 1 })
        {
            var header = image.AsSpan((int)(headerLba * (uint)blockSize), blockSize);
            header.Slice(56, 16).Clear();
            header[16..20].Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(header[16..], Crc32Ieee.Compute(header[..92]));
        }

        var table = await GptReader.ReadAsync(
            (offset, destination, _) =>
            {
                image.AsSpan((int)offset, destination.Length).CopyTo(destination.Span);
                return ValueTask.CompletedTask;
            }, blockSize, blockCount, TestContext.Current.CancellationToken);

        Assert.Equal(Guid.Empty, table.DiskId);
        var partition = Assert.Single(table.Partitions);
        Assert.Equal("boot", partition.Name);
        Assert.Equal(34L * blockSize, partition.ByteOffset);
    }

    [Fact]
    public async Task ReadBackupCopyAsync_CorruptBackupHeader_Rejects()
    {
        const int blockSize = 512;
        const ulong blockCount = 4096;
        var image = BuildCompactGpt(blockSize, blockCount);
        image[(int)(blockCount - 1) * blockSize] = 0;

        await Assert.ThrowsAsync<InvalidDataException>(() => GptReader.ReadBackupCopyAsync(
            (offset, destination, _) =>
            {
                image.AsSpan((int)offset, destination.Length).CopyTo(destination.Span);
                return ValueTask.CompletedTask;
            }, blockSize, blockCount, TestContext.Current.CancellationToken));
    }

    private static byte[] BuildDiskV1(bool backup)
    {
        var block = new byte[MtkDiskPmtReader.BlockBytes];
        var magic = backup ? 0x4D505431u : 0x50547631u;
        BinaryPrimitives.WriteUInt32LittleEndian(block, magic);
        "1.0\0"u8.CopyTo(block.AsSpan(4));
        block[0xFF8] = 7;
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0xFFC), magic);
        WriteV1Entry(block, 0, "boot", 0x100000, 0x200000, 3);
        WriteV1Entry(block, 1, "system", 0x300000, 0x800000, 0);
        return block;
    }

    private static void WriteV1Entry(byte[] block, int index, string name, long offset, long size, ulong flags)
    {
        var entry = block.AsSpan(8 + (index * 88), 88);
        Encoding.UTF8.GetBytes(name).CopyTo(entry);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[64..], (ulong)size);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[72..], (ulong)offset);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[80..], flags);
    }

    private static byte[] BuildDiskV3(bool asciiMagic)
    {
        var block = new byte[MtkDiskPmtReader.BlockBytes];
        if (asciiMagic)
        {
            "MPT3"u8.CopyTo(block);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(block, 0x33744D50u);
        }

        var entry = block.AsSpan(8, 96);
        Encoding.UTF8.GetBytes("preloader").CopyTo(entry);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[64..], 0x40000);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[72..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[80..], 0x80000);
        BinaryPrimitives.WriteUInt64LittleEndian(entry[88..], 0x11);
        return block;
    }

    private static byte[] MutateDiskV1(string mutation)
    {
        var block = BuildDiskV1(false);
        switch (mutation)
        {
            case "short-block":
                return block[..4095];
            case "bad-version":
                block[4] = 0;
                break;
            case "bad-trailer":
                block[0xFFC] = 0;
                break;
            case "overlap":
                BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(8 + 88 + 72), 0x200000);
                break;
            case "out-of-range":
                BinaryPrimitives.WriteUInt64LittleEndian(block.AsSpan(8 + 88 + 64), (ulong)Capacity);
                break;
            case "duplicate-name":
                block.AsSpan(8 + 88, 64).Clear();
                Encoding.UTF8.GetBytes("boot").CopyTo(block.AsSpan(8 + 88));
                break;
            case "control-name":
                block[8 + 88] = 0x01;
                break;
            case "invalid-utf8":
                block[8] = 0xFF;
                break;
            case "empty":
                Array.Clear(block);
                break;
        }

        return block;
    }

    private static byte[] BuildDaPmt(int stride)
    {
        var wide = stride == 0x60;
        var mid = stride == 0x58;
        var payload = new byte[stride * 3];
        WriteDaEntry(payload, 0, stride, wide ? 8 : 4, wide || mid ? 8 : 4, "boot", mid ? 4 : 0x1480000, 0xA00000, 1);
        WriteDaEntry(payload, 1, stride, wide ? 8 : 4, wide || mid ? 8 : 4, "system", 0x36880000, 0xF000000, 2);
        WriteDaEntry(payload, 2, stride, wide ? 8 : 4, wide || mid ? 8 : 4, "userdata", 0x45880000, 0x18C780000, 3);
        if (wide)
        {
            payload[0x48] = 0xFF;
        }

        return payload;
    }

    private static void WriteDaEntry(byte[] payload, int index, int stride, int offsetWidth, int sizeWidth,
        string name, long offset, long size, ulong flags)
    {
        var entry = payload.AsSpan(index * stride, stride);
        Encoding.UTF8.GetBytes(name).CopyTo(entry);
        if (sizeWidth == 8)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(entry[0x40..], (ulong)size);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(entry[0x40..], (uint)size);
        }

        var offsetPosition = stride switch
        {
            0x4C => 0x44,
            0x58 => 0x48,
            _ => 0x50
        };
        if (offsetWidth == 8)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(entry[offsetPosition..], (ulong)offset);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(entry[offsetPosition..], (uint)offset);
        }

        var flagsPosition = stride switch
        {
            0x4C => 0x48,
            0x58 => 0x50,
            _ => 0x48
        };
        if (stride == 0x4C)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(entry[flagsPosition..], (uint)flags);
        }
        else
        {
            BinaryPrimitives.WriteUInt64LittleEndian(entry[flagsPosition..], flags);
        }
    }

    private static string MutateXml(string mutation)
    {
        const string header = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";
        const string valid = "<data><pt><name>boot</name><start>0x1000</start><size>0x2000</size></pt>" +
            "<pt><name>system</name><start>0x100000</start><size>0x200000</size></pt></data>";
        return mutation switch
        {
            "dtd" => header + "<!DOCTYPE data [<!ENTITY x \"boot\">]>" +
                "<data><pt><name>&x;</name><start>0x1000</start><size>0x2000</size></pt></data>",
            "missing-size" => "<data><pt><name>boot</name><start>0x1000</start></pt></data>",
            "duplicate-name" => "<data><pt><name>boot</name><start>0x1000</start><size>0x2000</size></pt>" +
                "<pt><name>boot</name><start>0x100000</start><size>0x2000</size></pt></data>",
            "overlap" => "<data><pt><name>boot</name><start>0x1000</start><size>0x2000</size></pt>" +
                "<pt><name>system</name><start>0x2000</start><size>0x2000</size></pt></data>",
            "out-of-range" => "<data><pt><name>boot</name><start>0x1000</start><size>0x200000000</size></pt></data>",
            "zero-size" => "<data><pt><name>boot</name><start>0x1000</start><size>0x0</size></pt></data>",
            "control-name" => "<data><pt><name>bo&#x1;ot</name><start>0x1000</start><size>0x2000</size></pt></data>",
            "bad-hex" => "<data><pt><name>boot</name><start>0xZZ</start><size>0x2000</size></pt></data>",
            "unknown-child" => "<data><pt><name>boot</name><start>0x1000</start><size>0x2000</size><extra>1</extra></pt></data>",
            _ => valid
        };
    }

    private static byte[] BuildCompactGpt(int blockSize, ulong blockCount)
    {
        const uint entryCount = 128;
        const uint entrySize = 128;
        const uint arrayBlocks = 32;
        var image = new byte[(int)(blockCount * (uint)blockSize)];
        var primaryArrayLba = 2UL;
        var backupHeaderLba = blockCount - 1;
        var backupArrayLba = backupHeaderLba - arrayBlocks;
        var firstUsable = 34UL;
        var lastUsable = backupArrayLba - 1;
        var diskId = Guid.Parse("11223344-5566-7788-99AA-BBCCDDEEFF00");

        var entries = new byte[entryCount * entrySize];
        Guid.Parse("0FC63DAF-8483-4772-8E79-3D69D8477DE4").TryWriteBytes(entries);
        Guid.Parse("AABBCCDD-EEFF-0011-2233-445566778899").TryWriteBytes(entries.AsSpan(16));
        BinaryPrimitives.WriteUInt64LittleEndian(entries.AsSpan(32), firstUsable);
        BinaryPrimitives.WriteUInt64LittleEndian(entries.AsSpan(40), firstUsable + 63);
        Encoding.Unicode.GetBytes("boot").CopyTo(entries.AsSpan(56));
        var arrayCrc = Crc32Ieee.Compute(entries);

        entries.CopyTo(image, (int)(primaryArrayLba * (uint)blockSize));
        entries.CopyTo(image, (int)(backupArrayLba * (uint)blockSize));
        WriteHeader(image.AsSpan((int)blockSize, blockSize), 1, backupHeaderLba, firstUsable,
            lastUsable, primaryArrayLba, diskId, arrayCrc);
        WriteHeader(image.AsSpan((int)(backupHeaderLba * (uint)blockSize), blockSize),
            backupHeaderLba, 1, firstUsable, lastUsable, backupArrayLba, diskId, arrayCrc);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(0x1FE), 0xAA55);
        return image;
    }

    private static void WriteHeader(Span<byte> header, ulong current,
        ulong alternate, ulong firstUsable, ulong lastUsable, ulong arrayLba, Guid diskId, uint arrayCrc)
    {
        header.Clear();
        "EFI PART"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 0x10000);
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], 92);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], current);
        BinaryPrimitives.WriteUInt64LittleEndian(header[32..], alternate);
        BinaryPrimitives.WriteUInt64LittleEndian(header[40..], firstUsable);
        BinaryPrimitives.WriteUInt64LittleEndian(header[48..], lastUsable);
        diskId.TryWriteBytes(header[56..]);
        BinaryPrimitives.WriteUInt64LittleEndian(header[72..], arrayLba);
        BinaryPrimitives.WriteUInt32LittleEndian(header[80..], 128);
        BinaryPrimitives.WriteUInt32LittleEndian(header[84..], 128);
        BinaryPrimitives.WriteUInt32LittleEndian(header[88..], arrayCrc);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], Crc32Ieee.Compute(header[..92]));
    }
}