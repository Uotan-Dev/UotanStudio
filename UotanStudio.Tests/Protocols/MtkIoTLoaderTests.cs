using System.Buffers.Binary;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Services.Devices;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkIoTLoaderTests
{
    private static readonly MtkDeviceInfo Target = new(0x6261, 1, 2, 3, 0);

    [Fact]
    public async Task MatchLegacyIoTEntry_6261_UsesEntryIndexAndPreservesSignedStages()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var profile = await LoadAsync(temp, Container(0x6261));

        var index = MtkBootstrap.MatchLegacyIoTEntry(profile, Target, MtkDaIdentityMatch.Exact);
        var stages = await MtkBootstrap.ReadLegacyIoTStagesAsync(profile, index, token);

        Assert.Equal(0, index);
        Assert.Collection(stages,
            stage => CheckStage(stage, 2, 16, 4),
            stage => CheckStage(stage, 3, 32, 4),
            stage => CheckStage(stage, 4, 0x1D4, 0));
    }

    [Theory]
    [InlineData(0x2523)]
    [InlineData(0x2625)]
    [InlineData(0x7682)]
    [InlineData(0x7686)]
    [InlineData(0x5932)]
    public async Task MatchLegacyIoTEntry_EnvironmentLayout_SkipsDualAgentAndSelectsDatabase(ushort code)
    {
        using var temp = new TempDirectory();
        var bytes = Container(code, entries: 2);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108 + 20 + 3 * 20 + 4), 8);
        var profile = await LoadAsync(temp, bytes);

        var index = MtkBootstrap.MatchLegacyIoTEntry(profile, Target with { HardwareCode = code }, MtkDaIdentityMatch.Exact);
        var stages = await MtkBootstrap.ReadLegacyIoTStagesAsync(profile, index, TestContext.Current.CancellationToken);

        Assert.Equal(1, index);
        Assert.Collection(stages,
            stage => CheckStage(stage, 0, 13, 0),
            stage => CheckStage(stage, 2, 16, 4),
            stage => CheckStage(stage, 4, 72, 0),
            stage => CheckStage(stage, 5, 36, 0));
    }

    [Fact]
    public async Task MatchLegacyIoTEntry_AmbiguousOrIncompatibleIdentity_DoesNotGuess()
    {
        using var temp = new TempDirectory();
        var duplicate = await LoadAsync(temp, Container(0x6261, entries: 2));
        var single = await LoadAsync(temp, Container(0x6261));
        var newer = Target with { SoftwareVersion = 4 };

        Assert.Throws<InvalidOperationException>(() => MtkBootstrap.MatchLegacyIoTEntry(duplicate, Target, MtkDaIdentityMatch.Exact));
        Assert.Throws<InvalidOperationException>(() => MtkBootstrap.MatchLegacyIoTEntry(single, newer, MtkDaIdentityMatch.Exact));
        Assert.Equal(0, MtkBootstrap.MatchLegacyIoTEntry(single, newer, MtkDaIdentityMatch.MinimumRevisions));
        Assert.Throws<InvalidOperationException>(() => MtkBootstrap.MatchLegacyIoTEntry(single,
            Target with { HardwareSubCode = 2 }, MtkDaIdentityMatch.MinimumRevisions));
        Assert.Throws<NotSupportedException>(() => MtkBootstrap.MatchLegacyIoTEntry(single,
            Target with { HardwareCode = 0x6765 }, MtkDaIdentityMatch.Exact));
    }

    [Theory]
    [InlineData(0x6261, 3, 0)]
    [InlineData(0x6261, 4, 0x1D3)]
    [InlineData(0x2625, 0, 0)]
    [InlineData(0x2625, 4, 71)]
    [InlineData(0x2625, 5, 18)]
    public async Task MatchLegacyIoTEntry_InvalidRequiredRegion_RejectsLayout(ushort code, int region, uint length)
    {
        using var temp = new TempDirectory();
        var bytes = Container(code);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108 + 20 + region * 20 + 4), length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108 + 20 + region * 20 + 16), 0);
        var profile = await LoadAsync(temp, bytes);

        Assert.Throws<InvalidOperationException>(() => MtkBootstrap.MatchLegacyIoTEntry(profile,
            Target with { HardwareCode = code }, MtkDaIdentityMatch.Exact));
    }

    [Fact]
    public async Task MatchLegacyIoTEntry_OverlappingAgentBytes_RejectsBothStages()
    {
        using var temp = new TempDirectory();
        var bytes = Container(0x6261);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(108 + 20 + 3 * 20), 108 + 220 + 2 * 512 + 8);
        var profile = await LoadAsync(temp, bytes);

        Assert.Throws<InvalidOperationException>(() => MtkBootstrap.MatchLegacyIoTEntry(profile, Target, MtkDaIdentityMatch.Exact));
    }

    [Fact]
    public async Task MatchLegacyIoTAsync_PreCancelled_DoesNotStartHandshake()
    {
        using var temp = new TempDirectory();
        var startup = Startup(await LoadAsync(temp, Container(0x6261)));
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MtkBootstrap.MatchLegacyIoTAsync(session, startup, true, source.Token));

        Assert.Empty(transport.Writes);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task MatchLegacyIoTAsync_UnconfirmedOrWrongEntryPoint_SendsNothing()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var startup = Startup(await LoadAsync(temp, Container(0x6261)));
        var transport = new ScriptedCommTransport();
        using var session = new MtkSession(transport);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => MtkBootstrap.MatchLegacyIoTAsync(session, startup, false, token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MtkBootstrap.MatchAsync(session, MtkDaProtocol.LegacyIoT, startup, token));
        Assert.Equal(MtkSessionState.Created, session.State);
        Assert.Empty(transport.Writes);

        using var other = new ScriptedCommTransport();
        var options = new MtkBootstrapOptions
        {
            LoaderPath = startup.Profile.FilePath,
            EntryIndex = 0,
            StageOneRegionIndex = 2,
            StageTwoRegionIndex = 3,
            StageTwoContent = MtkDaRegionContent.Complete,
            StorageKind = MtkXFlashStorageKind.Nor
        };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => MtkBootstrap.InitializeAsync(other, MtkDaProtocol.LegacyIoT, options, token));
        Assert.Empty(other.Writes);
    }

    [Fact]
    public async Task MatchLegacyIoTAsync_ChangedLoader_RejectsBeforeUploadAndDisposesSession()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = Container(0x6261);
        var startup = Startup(await LoadAsync(temp, bytes));
        bytes[108 + 220 + 2 * 512] ^= 1;
        temp.WriteBytes("da.bin", bytes);
        var transport = IdentityTransport(0);
        using var session = new MtkSession(transport);
        await session.AdoptCommandModeAsync(token);
        var count = transport.Writes.Count;

        await Assert.ThrowsAsync<InvalidDataException>(() => MtkBootstrap.MatchLegacyIoTAsync(session, startup, true, token));

        Assert.Equal(count, transport.Writes.Count);
        Assert.Equal(MtkSessionState.Disposed, session.State);
        Assert.Equal(1, transport.DisposeCount);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(16)]
    public async Task MatchLegacyIoTAsync_MissingRequiredAuthorization_StopsBeforeUpload(byte configuration)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var startup = Startup(await LoadAsync(temp, Container(0x6261)));
        var transport = IdentityTransport(configuration);
        using var session = new MtkSession(transport);
        await session.AdoptCommandModeAsync(token);
        var count = transport.Writes.Count;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => MtkBootstrap.MatchLegacyIoTAsync(session, startup, true, token));

        Assert.Equal(count, transport.Writes.Count);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task MatchLegacyIoTAsync_SecondResourceFails_DisposesFirstBeforeAnyUpload()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var provider = new FailingProvider();
        var startup = Startup(await LoadAsync(temp, Container(0x6261))) with { BootResourceProvider = provider };
        var transport = IdentityTransport(0x14);
        using var session = new MtkSession(transport);
        await session.AdoptCommandModeAsync(token);
        var count = transport.Writes.Count;

        await Assert.ThrowsAsync<IOException>(() => MtkBootstrap.MatchLegacyIoTAsync(session, startup, true, token));

        Assert.Equal(new[] { MtkBootResourceKind.Authentication, MtkBootResourceKind.RootCertificate }, provider.Requests);
        Assert.False(provider.First.CanRead);
        Assert.Equal(count, transport.Writes.Count);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task MatchLegacyIoTAsync_ThenRead_ReusesTheConfirmedAgentUntilRemoval()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var bytes = Container(0x6261);
        var record = bytes.AsSpan(108, 220);
        record[4..10].Clear();
        var stages = MtkIoTBootTests.Stages(0x6261);
        for (var i = 0; i < 2; i++)
        {
            var region = record[(20 + (i + 2) * 20)..];
            var stage = stages[i];
            BinaryPrimitives.WriteUInt32LittleEndian(region[4..], (uint)stage.Data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(region[8..], stage.LoadAddress);
            BinaryPrimitives.WriteUInt32LittleEndian(region[16..], stage.SignatureLength);
            stage.Data.Span.CopyTo(bytes.AsSpan((int)BinaryPrimitives.ReadUInt32LittleEndian(region)));
        }
        var startup = Startup(await LoadAsync(temp, bytes));
        var port = new MtkIoTBootTests.BootTransport();
        port.Script.Enqueue(MtkIoTBootTests.BootReplies(0x6261, 0x400000));
        var endpoint = new DeviceEndpoint { Source = "test", Transport = "USB", Address = "iot", Protocol = "mtk" };
        var device = new DetectedDevice
        {
            Key = endpoint.Address,
            Serial = "iot",
            Endpoint = endpoint,
            Protocol = DeviceProtocolKind.Mtk,
            Transport = DeviceTransportKind.Usb
        };
        var session = new MtkSession(port);
        var opens = 0;
        using var cache = new MtkConnectionCache((_, _) =>
        {
            opens++;
            return Task.FromResult(new DeviceLease(endpoint, Stream.Null, session, () => { }));
        }, () => { });

        var started = await cache.RunAsync(device, s => MtkBootstrap.MatchLegacyIoTAsync(s, startup, true, token), token);
        Assert.Equal(startup.Profile.Sha256Hex, started.LegacyIoTLoaderSha256);
        Assert.Equal(0x400000, started.LegacyIoTStorage!.CapacityBytes);
        port.Script.Writes.Clear();
        port.Script.Enqueue([0x5A, 0x37, 0, 0x37]);
        using var destination = new MemoryStream();
        await cache.RunAsync(device, async s =>
        {
            await s.ReadLegacyIoTNorAsync(0, 1, destination, cancellationToken: token);
            return true;
        }, token);

        Assert.Equal(1, opens);
        Assert.Equal(0x37, Assert.Single(destination.ToArray()));
        Assert.Equal(0xD6, port.Script.Writes[0][0]);
        Assert.Equal(2, port.Script.Writes.Count);
        cache.RetainDevices(new HashSet<string>());
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    private sealed class FailingProvider : IMtkBootResourceProvider
    {
        public MemoryStream First { get; } = new(new byte[4]);
        public List<MtkBootResourceKind> Requests { get; } = [];

        public Task<MtkBootResource> OpenAsync(MtkDeviceInfo device, MtkBootResourceKind kind, CancellationToken cancellationToken)
        {
            Requests.Add(kind);
            return Requests.Count == 1
                ? Task.FromResult(new MtkBootResource(First, 4))
                : throw new IOException("Missing second resource.");
        }
    }

    private static ScriptedCommTransport IdentityTransport(byte configuration) => new()
    {
        OnWrite = bytes => bytes[0] switch
        {
            0xFD => [[0xFD, 0x62, 0x61, 0, 0]],
            0xFC => [[0xFC, 0, 1, 0, 2, 0, 3, 0, 0]],
            0xD8 => [[0xD8, 0, 0, 0, configuration, 0, 0]],
            0xFE => [[1]],
            0xFF => [[2]],
            _ => throw new InvalidOperationException("Unexpected command after identity query.")
        }
    };

    private static MtkAutoStartup Startup(MtkLoaderProfile profile) => new()
    {
        Profile = profile,
        StorageKind = MtkXFlashStorageKind.Nor,
        DisablePreloaderWatchdog = false
    };

    private static Task<MtkLoaderProfile> LoadAsync(TempDirectory temp, byte[] bytes) =>
        MtkLoaderProfile.FromFileAsync(temp.WriteBytes("da.bin", bytes), TestContext.Current.CancellationToken);

    private static void CheckStage(MtkIoTStage stage, int region, int length, uint signature)
    {
        Assert.Equal((uint)(0x1000 + region * 512), stage.LoadAddress);
        Assert.Equal(signature, stage.SignatureLength);
        Assert.Equal(Enumerable.Repeat((byte)(region + 1), length).ToArray(), stage.Data.ToArray());
    }

    internal static byte[] Container(ushort code, int entries = 1)
    {
        var payload = 108 + 220 * entries;
        var bytes = new byte[payload + 6 * 512];
        "MTK_DOWNLOAD_AGENT"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(100), 0x22668899);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(104), (uint)entries);
        int[] lengths = code == 0x6261 ? [0, 0, 16, 32, 0x1D4, 36] : [13, 0, 16, 0, 72, 36];
        for (var i = 0; i < entries; i++)
        {
            var record = bytes.AsSpan(108 + i * 220, 220);
            BinaryPrimitives.WriteUInt16LittleEndian(record, 0xDADA);
            BinaryPrimitives.WriteUInt16LittleEndian(record[2..], code);
            BinaryPrimitives.WriteUInt16LittleEndian(record[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(record[6..], 2);
            BinaryPrimitives.WriteUInt16LittleEndian(record[8..], 3);
            BinaryPrimitives.WriteUInt16LittleEndian(record[16..], 2);
            BinaryPrimitives.WriteUInt16LittleEndian(record[18..], 6);
            for (var j = 0; j < lengths.Length; j++)
            {
                var region = record[(20 + j * 20)..];
                var offset = payload + j * 512;
                BinaryPrimitives.WriteUInt32LittleEndian(region, (uint)offset);
                BinaryPrimitives.WriteUInt32LittleEndian(region[4..], (uint)lengths[j]);
                BinaryPrimitives.WriteUInt32LittleEndian(region[8..], (uint)(0x1000 + j * 512));
                if (j == 2 || (code == 0x6261 && j == 3))
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(region[16..], 4);
                }
                bytes.AsSpan(offset, lengths[j]).Fill((byte)(j + 1));
            }
        }
        return bytes;
    }
}