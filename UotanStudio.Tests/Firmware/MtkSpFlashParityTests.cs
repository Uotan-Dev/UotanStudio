using System.Buffers.Binary;
using UotanStudio.Firmware.Formats.BootImage.Parser;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Firmware.Formats.MtkBootRom;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Firmware;

public sealed class MtkSpFlashParityTests
{
    [Fact]
    public async Task ReadMetadataAsync_V6XmlScatter_ReportsChipAndDownloadEnabledImages()
    {
        using var dir = new TempDirectory();
        var path = dir.Write("scatter.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <root>
              <general>
                <platform>MT6768</platform>
                <skip_pt_operate>false</skip_pt_operate>
              </general>
              <storage_type name="EMMC">
                <partition_index name="SYS0">
                  <partition_name>boot_a</partition_name>
                  <is_download>true</is_download>
                  <physical_start_addr>0x0</physical_start_addr>
                  <file_name>boot_a.img</file_name>
                  <operation_type>UPDATE</operation_type>
                </partition_index>
                <partition_index name="SYS1">
                  <partition_name>userdata</partition_name>
                  <is_download>false</is_download>
                  <physical_start_addr>0x100000</physical_start_addr>
                  <file_name>NONE</file_name>
                  <operation_type>UPDATE</operation_type>
                </partition_index>
                <partition_index name="SYS2">
                  <partition_name>preloader</partition_name>
                  <is_download>true</is_download>
                  <physical_start_addr>0x200000</physical_start_addr>
                  <file_name>preloader.bin</file_name>
                  <operation_type>UPDATE</operation_type>
                </partition_index>
              </storage_type>
            </root>
            """);
        var handler = new MtkFormatHandler();

        Assert.True(handler.CanHandle(path));
        var result = await handler.ReadMetadataAsync(path, TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Summary);
        Assert.Equal("ScatterXml", result.Metadata["Kind"]);
        Assert.Equal("MT6768", result.Metadata["Chip"]);
        Assert.Equal(["boot_a.img", "preloader.bin"], result.Entries);
    }

    [Fact]
    public async Task ReadMetadataAsync_V6XmlScatterMissingRequiredField_FailsWithoutThrowing()
    {
        using var dir = new TempDirectory();
        var path = dir.Write("missing.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <scatter>
              <general>
                <platform>MT6768</platform>
              </general>
              <storage_type name="EMMC">
                <partition_index name="SYS0">
                  <partition_name>boot_a</partition_name>
                  <is_download>true</is_download>
                  <file_name>boot_a.img</file_name>
                </partition_index>
              </storage_type>
            </scatter>
            """);

        var result = await new MtkFormatHandler().ReadMetadataAsync(path, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
    }

    [Fact]
    public void TryParse_BromLayoutHeaderWithNonZeroNamePadding_IsRejected()
    {
        var prefix = LayoutHeader();
        Assert.True(MtkBromLayoutHeader.TryParse(prefix, out _));
        prefix[5] = (byte)'X';

        Assert.False(MtkBromLayoutHeader.TryParse(prefix, out var header));
        Assert.Same(MtkBromLayoutHeader.None, header);
    }

    [Fact]
    public async Task ListUsableLoaderEntries_RawZeroWithFileInfoRegion_SelectsRegionOneAndTwo()
    {
        using var dir = new TempDirectory();
        var path = dir.WriteBytes("loader.bin", LegacyDaWithFileInfoRegion());

        var entries = await MtkScatterPackage.ListUsableLoaderEntriesAsync(path, TestContext.Current.CancellationToken);

        var entry = Assert.Single(entries);
        Assert.Equal(1, entry.StageOneRegion);
        Assert.Equal(2, entry.StageTwoRegion);
    }

    [Fact]
    public void MtkBootParser_WrappingSectionOffset_LeavesSectionEmpty()
    {
        var data = new byte[10240];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0x58881688);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(40), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(44), 0xFFFFFF00);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(68), 2048);
        data[2048] = 0xAA;
        using var parser = new MtkBootParser();

        parser.Parse(data);

        Assert.Empty(parser.Kernel);
    }

    [Fact]
    public void MtkBootParser_OversizedSectionLength_LeavesSectionEmpty()
    {
        var data = new byte[10240];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0x58881688);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(40), 0xFFFFF000);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(44), 0x800);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(68), 2048);
        using var byteParser = new MtkBootParser();
        using var stream = new MemoryStream(data);
        using var streamParser = new MtkBootParser();

        byteParser.Parse(data);
        streamParser.Parse(stream);

        Assert.Empty(byteParser.Kernel);
        Assert.Empty(streamParser.Kernel);
    }

    private static byte[] LayoutHeader()
    {
        var prefix = new byte[512];
        prefix.AsSpan().Fill(0xFF);
        MtkBromLayoutHeader.Name.CopyTo(prefix.AsSpan(0));
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(12), 0x800);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(16), 0x20800);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(20), MtkBromLayoutHeader.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(24), 0x0001_0005);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(28), 0x800);
        BinaryPrimitives.WriteUInt32LittleEndian(prefix.AsSpan(32), 0x20800);
        return prefix;
    }

    private static byte[] LegacyDaWithFileInfoRegion()
    {
        var bytes = new byte[2048];
        "MTK_DOWNLOAD_AGENT"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), 0x22668899);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), 1);
        const int record = 108;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record), 0xDADA);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 2), 0x0673);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 4), 0x8A00);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 6), 0xCA00);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 8), 4096);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 12), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(record + 14), 3);
        const int regions = record + 16;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions), 512);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 4), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 8), 0x50000000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 20), 544);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 24), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 28), 0x00200000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 40), 608);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 44), 64);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 48), 0x40000000);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 52), 48);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(regions + 56), 16);
        return bytes;
    }
}