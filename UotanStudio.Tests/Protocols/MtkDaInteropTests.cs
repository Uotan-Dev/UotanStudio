using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Common.Evidence;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Storage;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkDaInteropTests
{
    private const string Start = "<host><version>1.0</version><command>CMD:START</command></host>";
    private const string End = "<host><version>1.0</version><command>CMD:END</command><result>OK</result></host>";
    private const string Nand = "<da_hw_info><version>1.2</version><storage>NAND</storage><nand>"
        + "<page_size>0x800</page_size><spare_size>0x40</spare_size><block_size>0x20000</block_size>"
        + "<total_size>0x8000000</total_size></nand></da_hw_info>";

    [Theory]
    [InlineData("0000")]
    [InlineData("EFEEEEFE")]
    [InlineData("0000000001000000")]
    public async Task AttachRunningXFlashAgentAsync_SupportedStatus_AdvancesToGeometryQuery(string status)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        Frame(transport, Convert.FromHexString(status));
        Frame(transport, [0x34, 0x12]);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.AttachRunningXFlashAgentAsync(MtkXFlashStorageKind.Ufs, cancellationToken: token));

        Assert.Equal(0x1234u, error.Status);
        Assert.Equal(new byte[] { 4, 0, 4, 0 }, transport.Writes[^1]);
    }

    [Theory]
    [InlineData("00")]
    [InlineData("000000")]
    [InlineData("0000000000")]
    [InlineData("000000000000")]
    [InlineData("00000000000000")]
    [InlineData("EFEEEEFE01000000")]
    [InlineData("53594E43")]
    public async Task AttachRunningXFlashAgentAsync_InvalidStatus_FaultsBeforeGeometryQuery(string status)
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        Frame(transport, Convert.FromHexString(status));

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.AttachRunningXFlashAgentAsync(MtkXFlashStorageKind.Ufs, cancellationToken: token));

        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Equal(new byte[] { 9, 0, 1, 0 }, transport.Writes[^1]);
        Assert.Null(session.XFlashStorage);
    }

    [Fact]
    public async Task WriteXFlashStorageAsync_ExtendedMagicCompletion_StopsBeforeOptionalDownloadAction()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        var geometry = new byte[50];
        geometry[0] = 0x30;
        geometry[5] = 2;
        geometry[9] = 2;
        byte[] packets = [0, 2, 0, 0, 0, 2, 0, 0];
        foreach (var reply in new[] { geometry, packets })
        {
            Frame(transport, new byte[4]);
            Frame(transport, new byte[4]);
            Frame(transport, reply);
            Frame(transport, new byte[4]);
        }
        await session.AttachRunningXFlashAgentAsync(MtkXFlashStorageKind.Ufs, cancellationToken: token);
        Frame(transport, new byte[4]);
        Frame(transport, new byte[4]);
        Frame(transport, new byte[4]);
        Frame(transport, [0xEF, 0xEE, 0xEE, 0xFE, 1, 0, 0, 0]);
        var sector = new byte[512];
        sector[511] = 0xA5;
        using var source = new MemoryStream(sector);

        var error = await Assert.ThrowsAsync<MtkProtocolException>(() =>
            session.WriteXFlashStorageAsync(1, 0, 512, source, cancellationToken: token));

        Assert.Equal(0xFEEEEEEFu, error.Status);
        Assert.Equal(sector, transport.Writes[^1]);
        Assert.Equal(MtkSessionState.Faulted, session.State);
    }

    [Theory]
    [InlineData("lu", false)]
    [InlineData("lua", false)]
    [InlineData("lu", true)]
    [InlineData("lua", true)]
    public void Parse_UfsSingleConvention_MapsOnlyReportedRegions(string prefix, bool fourth)
    {
        var storage = MtkXmlStorageInfo.Parse(Ufs(prefix, fourth ? $"<{prefix}3_size>0x1000</{prefix}3_size>" : ""));

        Assert.Equal(fourth ? 4 : 3, storage.Regions.Count);
        Assert.Equal("UFS-LUA2", storage.UserDataRegionName);
        Assert.Equal(0x100000000L, storage.Regions[2].CapacityBytes);
        storage.ValidateRange("UFS-LUA2", 0xFFFFF000, 0x1000);
        var snapshot = MtkStorageCapabilitySnapshot.FromXml(storage);
        Assert.Equal(fourth ? MtkStorageRpmbAccess.Reported : MtkStorageRpmbAccess.None, snapshot.RpmbAccess);
        if (fourth)
        {
            Assert.Throws<NotSupportedException>(() => storage.ValidateRange("UFS-LUA3", 0, 0x1000));
        }
    }

    [Fact]
    public void Parse_UfsMixedOrIncompleteFields_RejectsAmbiguousGeometry()
    {
        Assert.Throws<MtkProtocolException>(() => MtkXmlStorageInfo.Parse(Ufs("lua", "<lu3_size>0</lu3_size>")));
        Assert.Throws<MtkProtocolException>(() => MtkXmlStorageInfo.Parse(Ufs("lu", "<lua0_size>0</lua0_size>")));
        Assert.Throws<MtkProtocolException>(() => MtkXmlStorageInfo.Parse(Ufs("lu", "").Replace("lu1_size", "missing")));
    }

    [Theory]
    [InlineData("0x800<", "0x600<")]
    [InlineData("0x40<", "0x801<")]
    [InlineData("0x20000<", "0x20100<")]
    [InlineData("0x20000<", "0x2000000<")]
    [InlineData("0x8000000<", "0<")]
    [InlineData("0x8000000<", "0x8000800<")]
    [InlineData("0x8000000<", "0x8000000000000000<")]
    public void Parse_InvalidNandGeometry_RejectsBeforePublication(string field, string replacement)
    {
        Assert.Throws<MtkProtocolException>(() => MtkXmlStorageInfo.Parse(Nand.Replace(field, replacement)));
    }

    [Fact]
    public async Task ReadXmlStorageAsync_NandLastPage_ReadsOnlyMainDataAndDeniesModificationBeforeIo()
    {
        var token = TestContext.Current.CancellationToken;
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        Upload(transport, "MEM://0x0:0x10000", Encoding.UTF8.GetBytes(Nand));
        var storage = await session.AttachRunningXmlAgentAsync(cancellationToken: token);

        Assert.Equal(MtkXmlStorageKind.Nand, storage.Kind);
        Assert.Equal("NAND-WHOLE", storage.UserDataRegionName);
        Assert.Equal(2048, storage.BlockSize);
        Assert.Equal(MtkXFlashStorageKind.Nand, MtkFlashAreaMap.FromXml(storage).Kind);
        var snapshot = Assert.IsType<MtkStorageCapabilitySnapshot>(session.StorageCapability);
        var nand = Assert.IsType<MtkNandCapability>(snapshot.Nand);
        Assert.Equal(0x20000, nand.EraseBlockSizeBytes);
        Assert.Equal(0x40, nand.SpareSizeBytes);
        Assert.Equal(0x8000000L, nand.TotalCapacityBytes);
        Assert.Null(nand.AvailableCapacityBytes);
        var region = Assert.Single(snapshot.Regions);
        Assert.Equal(MtkStorageRegionKind.NandMainArea, region.Kind);
        Assert.Equal(FeatureSupport.Supported, region.ReadSupport);
        Assert.Equal(FeatureSupport.Unsupported, region.WriteSupport);
        Assert.Equal(FeatureSupport.Unsupported, region.EraseSupport);

        var writes = transport.Writes.Count;
        using var output = new MemoryStream();
        using var source = new MemoryStream(new byte[2048]);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            session.WriteXmlStorageAsync("NAND-WHOLE", 0, 2048, source, cancellationToken: token));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            session.EraseXmlStorageAsync("NAND-WHOLE", 0, 0x20000, cancellationToken: token));
        Assert.Throws<NotSupportedException>(() => MtkXmlFlashPlan.Prepare(storage,
            [new MtkXmlFlashStep("NAND-WHOLE", MtkFlashStepKind.Erase, 0, 0x20000)], token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadXmlStorageAsync("NAND-WHOLE", 1, 2048, output, cancellationToken: token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadXmlStorageAsync("NAND-WHOLE", 0x8000000, 2048, output, cancellationToken: token));
        Assert.Equal(writes, transport.Writes.Count);
        Assert.Equal(0, source.Position);

        var page = new byte[2048];
        page[0] = 0xAB;
        page[2047] = 0xCD;
        Upload(transport, "NAND-WHOLE", page);
        await session.ReadXmlStorageAsync("NAND-WHOLE", 0x7FFF800, 2048, output, cancellationToken: token);

        Assert.Equal(page, output.ToArray());
        Assert.Contains(transport.Writes, payload => Encoding.UTF8.GetString(payload).Contains(
            "<command>CMD:READ-FLASH</command><arg><partition>NAND-WHOLE</partition>"
            + "<offset>0x7fff800</offset><length>0x800</length><target_file>NAND-WHOLE</target_file></arg>",
            StringComparison.Ordinal));
        Assert.Equal(MtkSessionState.XmlStorageGeometryKnown, session.State);
    }

    private static string Ufs(string prefix, string extra) =>
        "<da_hw_info><version>1.2</version><storage>UFS</storage><ufs><block_size>0x1000</block_size>"
        + $"<{prefix}0_size>0x400000</{prefix}0_size><{prefix}1_size>0x400000</{prefix}1_size>"
        + $"<{prefix}2_size>0x100000000</{prefix}2_size>{extra}</ufs></da_hw_info>";

    private static void Upload(ScriptedCommTransport transport, string target, byte[] bytes)
    {
        Text("OK");
        Text(End);
        Text(Start);
        Text("OK");
        Text("<host><version>1.0</version><command>CMD:UPLOAD-FILE</command><arg>"
            + $"<checksum>CHK_NO</checksum><info>data</info><target_file>{target}</target_file>"
            + "<packet_length>0x1000</packet_length></arg></host>");
        Text($"OK@0x{bytes.Length:x}");
        Text("OK");
        Frame(transport, bytes);
        Text(End);
        Text(Start);

        void Text(string text) => Frame(transport, Encoding.UTF8.GetBytes(text + "\0"));
    }

    private static void Frame(ScriptedCommTransport transport, byte[] payload)
    {
        byte[] header = [0xEF, 0xEE, 0xEE, 0xFE, 1, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), payload.Length);
        transport.Enqueue(header);
        transport.Enqueue(payload);
    }
}