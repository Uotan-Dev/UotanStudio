using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Services.Flash;
using UotanStudio.Tests.Protocols;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Views;

public sealed class MtkIoTNorPlanTests
{
    private static MtkScatterPartition Part => new("SYS0", "code", "code.bin", true, "NORMAL_ROM",
        512, 512, 1024, "NOR", "HW_STORAGE_NOR", true, false, "UPDATE", new Dictionary<string, string>());

    private static MtkScatterPackageResolution Package(TempDirectory temp, params MtkScatterPartition[] parts)
    {
        var layout = new MtkScatterStorage("NOR", "MSDC_0", 512, new Dictionary<string, string>(), parts);
        return MtkScatterPackage.Resolve(Path.Combine(temp.Path, "scatter.txt"),
            new MtkScatterDocument("V1", "MT2523", "test", new Dictionary<string, string>(), [layout]));
    }

    [Fact]
    public void Prepare_WrongChipOverlapsAndUnalignedImages_RejectsBeforeTransfer()
    {
        using var temp = new TempDirectory();
        var part = Part;
        temp.WriteBytes(part.FileName, new byte[513]);
        var package = Package(temp, part);
        Assert.Throws<InvalidDataException>(() => MtkIoTNorPlan.Prepare(package, 0x2523, [part], null));
        Assert.Throws<InvalidDataException>(() => MtkIoTNorPlan.Prepare(package, 0x2625, [part], temp.Path));
        Assert.Throws<InvalidDataException>(() => MtkIoTNorPlan.Prepare(package with { Platform = "MT2503" },
            0x6261, [part], temp.Path));
        var overlap = part with { Index = "SYS1", Name = "reserved", IsReserved = true, PhysicalStartAddress = 1024 };
        Assert.Throws<InvalidDataException>(() => MtkIoTNorPlan.Prepare(Package(temp, part, overlap), 0x2523, [part], temp.Path));
        var conflicting = part with { LinearStartAddress = 0 };
        Assert.Empty(Package(temp, conflicting).Rows);
        var sparse = new byte[512];
        Convert.FromHexString("3AFF26ED").CopyTo(sparse, 0);
        temp.WriteBytes(part.FileName, sparse);
        Assert.Throws<InvalidDataException>(() => MtkIoTNorPlan.Prepare(Package(temp, part), 0x2523, [part], null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteStepAsync_WriteRequiresConfirmationAndChecksReadback(bool corrupt)
    {
        using var temp = new TempDirectory();
        var part = Part;
        var image = new byte[512];
        image[1] = 7;
        temp.WriteBytes(part.FileName, image);
        using var plan = MtkIoTNorPlan.Prepare(Package(temp, part), 0x2523, [part], null);
        var step = Assert.Single(plan.Steps);
        Assert.Equal(512, step.Offset);
        Assert.Equal(512, step.Length);
        Assert.Throws<InvalidDataException>(() => plan.ValidateCapacity(1535));
        plan.ValidateCapacity(1536);
        var token = TestContext.Current.CancellationToken;
        var port = new MtkIoTBootTests.BootTransport();
        using var session = await StartAsync(port, token);
        var progress = new Progress<long>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MtkIoTNorPlan.ExecuteStepAsync(session, step, false, true, progress, token));
        Assert.Empty(port.Script.Writes);
        var reply = (byte[])image.Clone();
        if (corrupt)
        {
            reply[1] = 8;
        }
        port.Script.Enqueue([0x5A, 0x69, 0x5A, .. reply, 0, reply[1]]);
        var execute = MtkIoTNorPlan.ExecuteStepAsync(session, step, true, true, progress, token);
        if (corrupt)
        {
            await Assert.ThrowsAsync<IOException>(() => execute);
        }
        else
        {
            await execute;
        }
        Assert.Equal(image, port.Script.Writes[2]);
        Assert.Equal(0xD6, port.Script.Writes[4][0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteStepAsync_ReadbackPublishesOnlyCompleteVerifiedData(bool corrupt)
    {
        using var temp = new TempDirectory();
        var part = Part with { FileName = "NONE", IsDownload = false };
        var package = Package(temp, part);
        Assert.Empty(package.Rows);
        using var plan = MtkIoTNorPlan.Prepare(package, 0x2523, [part], temp.Path);
        var step = Assert.Single(plan.Steps);
        var token = TestContext.Current.CancellationToken;
        var port = new MtkIoTBootTests.BootTransport();
        using var session = await StartAsync(port, token);
        var data = new byte[1024];
        data[0] = 9;
        port.Script.Enqueue([0x5A, .. data, 0, (byte)(corrupt ? 8 : 9)]);
        var execute = MtkIoTNorPlan.ExecuteStepAsync(session, step, false, false, new Progress<long>(), token);
        if (corrupt)
        {
            await Assert.ThrowsAsync<MtkProtocolException>(() => execute);
            Assert.Empty(Directory.GetFiles(temp.Path));
            return;
        }
        await execute;
        Assert.Equal(data, await File.ReadAllBytesAsync(step.Path, token));
        Assert.Throws<IOException>(() => MtkIoTNorPlan.Prepare(package, 0x2523, [part], temp.Path));
        Assert.Single(Directory.GetFiles(temp.Path));
    }

    private static async Task<MtkSession> StartAsync(MtkIoTBootTests.BootTransport transport, CancellationToken token)
    {
        transport.Script.Enqueue(MtkIoTBootTests.BootReplies(0x2523, 0x400000));
        var session = new MtkSession(transport);
        await session.InitializeAsync(token);
        await session.InitializeLegacyIoTAsync(MtkIoTBootTests.Stages(0x2523), true, token);
        transport.Script.Writes.Clear();
        return session;
    }
}