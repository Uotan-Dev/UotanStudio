using System.Text;
using UotanStudio.Comm.Protocols.Edl;
using UotanStudio.Comm.Protocols.Edl.FlashBundle;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class EdlFlashManifestTests
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\n<data>\n";
    private const string Footer = "\n</data>\n";
    private const string Placeholder = "<program filename=\"\" physical_partition_number=\"1\" start_sector=\"1035\" num_partition_sectors=\"901\" label=\"xbl_b\"/>";
    private const string ExplicitErase = "<erase physical_partition_number=\"2\" start_sector=\"0\" num_partition_sectors=\"1\"/>";

    [Fact]
    public void Parse_ZeroAddressAndFileAlias_PreservesProgramAndEraseKinds()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("<data>" + Placeholder + ExplicitErase
            + "<program file=\"xbl.elf\" physical_partition_number=\"0\" start_sector=\"0\"/></data>"));

        var entries = RawProgramParser.Parse(stream);

        Assert.Collection(entries,
            entry => Assert.Equal((false, "", 901L), (entry.IsErase, entry.Filename, entry.NumPartitionSectors)),
            entry => Assert.Equal((true, "", "0"), (entry.IsErase, entry.Filename, entry.StartSector)),
            entry => Assert.Equal((false, "xbl.elf", "0"), (entry.IsErase, entry.Filename, entry.StartSector)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlashPackageAsync_EmptyProgramsAndExplicitErase_PreviewMatchesDeviceCommands(bool vendorMode)
    {
        using var directory = new TempDirectory();
        using var transport = CreateTransport();
        using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 4096 });
        var options = Bundle(directory, Placeholder + ExplicitErase
            + "<program filename=\"\" physical_partition_number=\"3\" start_sector=\"2064\" num_partition_sectors=\"0\"/>");
        options.EraseEmptyPrograms = vendorMode;
        var previews = new List<FlashBundleHazard>();
        var orchestrator = new FlashBundleOrchestrator(session)
        {
            ConfirmPackageAsync = (hazards, _) =>
            {
                previews.AddRange(hazards);
                return Task.FromResult(true);
            }
        };

        var result = Assert.Single(await orchestrator.FlashPackageAsync([options], cancellationToken: TestContext.Current.CancellationToken));

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(vendorMode ? 1 : 2, result.ProgramEntriesSkipped);
        Assert.Equal(vendorMode ? 2 : 1, result.EraseEntriesProcessed);
        Assert.Equal(0, result.ProgramEntriesProcessed);
        Assert.Equal(0, result.WipeEntriesProcessed);
        Assert.Equal(vendorMode ? 2 : 1, previews.Count);
        Assert.All(previews, item => Assert.Equal(FlashBundleItemKind.Erase, item.Kind));
        Assert.Equal((2, 0L, 1L), (previews[^1].Geometry!.PhysicalPartitionNumber, previews[^1].Start, previews[^1].Count));
        var expected = new List<string>();
        if (vendorMode)
        {
            Assert.Equal((1, 1035L, 901L), (previews[0].Geometry!.PhysicalPartitionNumber, previews[0].Start, previews[0].Count));
            expected.Add(Header + "<erase SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"901\" physical_partition_number=\"1\" start_sector=\"1035\" />" + Footer);
        }
        expected.Add(Header + "<erase SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"1\" physical_partition_number=\"2\" start_sector=\"0\" />" + Footer);
        Assert.Equal(expected, StorageWrites(transport));
    }

    [Fact]
    public async Task FlashBundleAsync_FileAndDiskPatch_OnlyDiskAddressReachesDevice()
    {
        using var directory = new TempDirectory();
        using var transport = CreateTransport();
        using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 4096 });
        var options = Bundle(directory, Placeholder);
        options.WipeFirstSectors = 3;
        options.PatchPath = directory.Write("patch1.xml", """
            <patches>
              <patch filename="gpt_backup1.bin" start_sector="0" byte_offset="552" physical_partition_number="1" size_in_bytes="8" value="NUM_DISK_SECTORS-6." SECTOR_SIZE_IN_BYTES="4096"/>
              <patch filename="DISK" start_sector="NUM_DISK_SECTORS-5." byte_offset="552" physical_partition_number="1" size_in_bytes="8" value="NUM_DISK_SECTORS-6." SECTOR_SIZE_IN_BYTES="4096"/>
            </patches>
            """);
        var orchestrator = new FlashBundleOrchestrator(session);
        var token = TestContext.Current.CancellationToken;
        var filePatch = PatchParser.Parse(options.PatchPath)[0];
        Assert.Equal(("gpt_backup1.bin", "0", 552L, "NUM_DISK_SECTORS-6."),
            (filePatch.Filename, filePatch.StartSector, filePatch.ByteOffset, filePatch.Value));

        var inspection = await orchestrator.PreflightDeviceAsync(options, token);
        Assert.True(inspection.IsSuccess, string.Join("; ", inspection.Errors));
        Assert.Equal("ranges=1", Assert.Single(inspection.Items).Label);
        Assert.Equal(2, inspection.PatchEntriesSkipped);
        Assert.Equal(1, inspection.ProgramEntriesSkipped);
        Assert.Empty(StorageWrites(transport));

        var result = await orchestrator.FlashBundleAsync(options, null, token);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(1, result.PatchEntriesProcessed);
        Assert.Equal(1, result.PatchEntriesSkipped);
        Assert.Equal(1, result.ProgramEntriesSkipped);
        Assert.Equal(0, result.WipeEntriesProcessed);
        Assert.Equal(Header + "<patch SECTOR_SIZE_IN_BYTES=\"4096\" filename=\"DISK\" physical_partition_number=\"1\" start_sector=\"NUM_DISK_SECTORS-5.\" byte_offset=\"552\" value=\"NUM_DISK_SECTORS-6.\" size_in_bytes=\"8\" />" + Footer,
            Assert.Single(StorageWrites(transport)));
    }

    [Theory]
    [InlineData("<program filename=\"xbl.elf\" physical_partition_number=\"1\"/>", "start_sector")]
    [InlineData("<program filename=\"xbl.elf\" start_sector=\"6\"/>", "physical_partition_number")]
    [InlineData("<program physical_partition_number=\"1\" start_sector=\"6\" num_partition_sectors=\"3\"/>", "filename")]
    [InlineData("<erase physical_partition_number=\"1\" num_partition_sectors=\"3\"/>", "start_sector")]
    [InlineData("<erase physical_partition_number=\"1\" start_sector=\" \" num_partition_sectors=\"3\"/>", "start_sector")]
    [InlineData("<erase physical_partition_number=\"1\" start_sector=\"0\" num_partition_sectors=\"0\"/>", "num_partition_sectors")]
    [InlineData("<erase start_sector=\"1\" num_partition_sectors=\"3\"/>", "physical_partition_number")]
    [InlineData("<patch filename=\"DISK\" physical_partition_number=\"1\" byte_offset=\"0\"/>", "start_sector")]
    [InlineData("<patch filename=\"DISK\" physical_partition_number=\"1\" start_sector=\"0\"/>", "byte_offset")]
    [InlineData("<patch filename=\"DISK\" start_sector=\"0\" byte_offset=\"0\"/>", "physical_partition_number")]
    public async Task FlashBundleAsync_InvalidLaterEntry_RejectsBeforeAnyTraffic(string entry, string field)
    {
        using var directory = new TempDirectory();
        using var transport = new ScriptedCommTransport();
        using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 4096 });
        var patch = entry.StartsWith("<patch", StringComparison.Ordinal);
        var options = Bundle(directory, ExplicitErase + (patch ? "" : entry));
        options.EraseEmptyPrograms = true;
        if (patch)
        {
            options.PatchPath = directory.Write("patch.xml", "<patches>" + entry + "</patches>");
        }

        var result = await new FlashBundleOrchestrator(session).FlashBundleAsync(options, null, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Contains(field, Assert.Single(result.Errors));
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task FlashBundleAsync_VendorMode_DoesNotAuthorizeWipe()
    {
        using var directory = new TempDirectory();
        using var transport = new ScriptedCommTransport();
        using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 4096 });
        var options = Bundle(directory, Placeholder + ExplicitErase + "<wipe physical_partition_number='1' all='true'/>");
        options.EraseEmptyPrograms = true;
        options.AllowEntireStorageWipe = true;
        options.DryRun = true;

        var result = await new FlashBundleOrchestrator(session).FlashBundleAsync(options, null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(2, result.ProgramEntriesSkipped);
        var preview = Assert.Single(result.WipePreviews);
        Assert.Equal("A wipe requires the caller-supplied WIPE confirmation; nothing was written.", preview.RefusalReason);
        Assert.Null(preview.CommandXml);
        Assert.Empty(transport.Writes);
    }

    [Fact]
    public async Task FlashBundleAsync_NandEraseWithoutPartition_AcceptsOfflinePreflight()
    {
        using var directory = new TempDirectory();
        using var transport = new ScriptedCommTransport();
        using var session = new EdlSession(transport, new FirehoseConfiguration { SectorSize = 4096, StorageType = FirehoseStorageType.Nand });
        var options = Bundle(directory, "<erase start_sector=\"0\" num_partition_sectors=\"1\" PAGES_PER_BLOCK=\"64\"/>");
        options.DryRun = true;

        var result = await new FlashBundleOrchestrator(session).FlashBundleAsync(options, null, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        Assert.Equal(1, result.ProgramEntriesSkipped);
        Assert.Empty(transport.Writes);
    }

    [Theory]
    [InlineData("gpt_backup1.bin")]
    [InlineData("disk")]
    public async Task PatchAsync_NonDiskTarget_RejectsBeforeCapabilityQuery(string target)
    {
        using var transport = new ScriptedCommTransport();
        using var firehose = new FirehoseProtocol(transport, new FirehoseConfiguration { SectorSize = 4096 });

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            firehose.PatchAsync(target, 1, 0, 552, "NUM_DISK_SECTORS-6.", 8, TestContext.Current.CancellationToken));

        Assert.Equal("filename", error.ParamName);
        Assert.Empty(transport.Writes);
    }

    private static FlashBundleOptions Bundle(TempDirectory directory, string entries) => new()
    {
        RawProgramPath = directory.Write("rawprogram.xml", "<data>" + entries + "</data>"),
        ImageDirectory = directory.Path,
        SkipUfsProvision = true
    };

    private static ScriptedCommTransport CreateTransport()
    {
        const string ack = "<data><response value=\"ACK\"/></data>";
        const string configure = "<data><response value=\"ACK\" Erase=\"true\" Patch=\"true\"/></data>";
        const string geometry = "<data><log value=\"{&quot;storage_info&quot;:{&quot;block_size&quot;:4096,&quot;total_blocks&quot;:4096}}\"/><response value=\"ACK\"/></data>";
        var transport = new ScriptedCommTransport();
        transport.Enqueue(ack);
        transport.OnWrite = bytes =>
        {
            var xml = Encoding.UTF8.GetString(bytes);
            var reply = xml.Contains("<configure", StringComparison.Ordinal) ? configure
                : xml.Contains("<getstorageinfo", StringComparison.Ordinal) ? geometry : ack;
            return [Encoding.UTF8.GetBytes(reply)];
        };
        return transport;
    }

    private static string[] StorageWrites(ScriptedCommTransport transport) => transport.Writes
        .Select(bytes => Encoding.UTF8.GetString(bytes))
        .Where(xml => !xml.Contains("<configure", StringComparison.Ordinal) && !xml.Contains("<getstorageinfo", StringComparison.Ordinal))
        .ToArray();
}