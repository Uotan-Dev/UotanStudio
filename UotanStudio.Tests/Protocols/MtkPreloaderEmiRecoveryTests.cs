using System.Buffers.Binary;
using System.Text;
using UotanStudio.Comm.Protocols.Mtk;
using UotanStudio.Comm.Protocols.Mtk.Discovery;
using UotanStudio.Comm.Protocols.Mtk.Profile;
using UotanStudio.Firmware.Formats.Mtk;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class MtkPreloaderEmiRecoveryTests
{
    private const uint LoadAddress = 0x0020_0000;
    private const int BlockBytes = 0x10000;
    private const int EmiBlockLength = 52;
    private static readonly byte[] MmmMagic = [0x4D, 0x4D, 0x4D, 0x01, 0x38, 0x00, 0x00, 0x00];

    [Fact]
    public void ParseImageHeader_HeaderAtNonZeroOffset_ReturnsOffsetAndDeclaredLength()
    {
        var block = new byte[BlockBytes];
        const int headerOffset = 0x40;
        MmmMagic.CopyTo(block, headerOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(headerOffset + 0x20), 0x200);

        var (offset, length) = MtkBootRomPreloader.ParseImageHeader(block);

        Assert.Equal(headerOffset, offset);
        Assert.Equal(0x200, length);
    }

    [Theory]
    [InlineData(0x100)]
    [InlineData(16 * 1024 * 1024)]
    public void ParseImageHeader_SupportedLengthBoundary_IsAccepted(int declaredLength)
    {
        var block = new byte[BlockBytes];
        MmmMagic.CopyTo(block, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0x20), (uint)declaredLength);

        var (_, length) = MtkBootRomPreloader.ParseImageHeader(block);

        Assert.Equal(declaredLength, length);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(0xFFL)]
    [InlineData(16L * 1024 * 1024 + 1)]
    [InlineData(0xFFFFFFFFL)]
    public void ParseImageHeader_ImplausibleLength_Rejects(long declaredLength)
    {
        var block = new byte[BlockBytes];
        MmmMagic.CopyTo(block, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0x20), (uint)declaredLength);

        var error = Assert.Throws<InvalidDataException>(() => MtkBootRomPreloader.ParseImageHeader(block));

        Assert.Contains("image length", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseImageHeader_MissingMmmMagic_Rejects()
    {
        var block = new byte[BlockBytes];

        var error = Assert.Throws<InvalidDataException>(() => MtkBootRomPreloader.ParseImageHeader(block));

        Assert.Contains("MMM", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ParseImageHeader_MmmMagicAtBlockTail_RejectsTruncatedHeader()
    {
        var block = new byte[BlockBytes];
        MmmMagic.CopyTo(block, block.Length - MmmMagic.Length);

        var error = Assert.Throws<InvalidDataException>(() => MtkBootRomPreloader.ParseImageHeader(block));

        Assert.Contains("length field", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExtractEmi_ValidPreloader_RetainsBootloaderInfoBlock()
    {
        var block = BuildEmiBlock();
        var image = BuildPreloaderImage(0x200, block);
        const int expectedBlockOffset = 0x200 - 4 - EmiBlockLength;

        var emi = MtkBootRomPreloader.ExtractEmi(image, TestContext.Current.CancellationToken);

        Assert.Equal(MtkEmiPayloadLayout.BootloaderInfo, emi.Layout);
        Assert.Equal(12, emi.Version);
        Assert.Equal(expectedBlockOffset, emi.SourceOffset);
        Assert.Equal(EmiBlockLength, emi.Length);
        Assert.Equal(0, emi.TrailerPaddingBytes);
        using var payload = emi.OpenRead();
        using var copy = new MemoryStream();
        payload.CopyTo(copy);
        Assert.Equal(block, copy.ToArray());
    }

    [Fact]
    public void ReadPreloader_BinaryParametersLayout_ReturnsPayloadAfterMtkBinHeader()
    {
        var block = BuildEmiBlock();
        var image = BuildPreloaderImage(0x200, block);
        using var stream = new MemoryStream(image, writable: false);

        var emi = MtkEmiReader.ReadPreloader(stream, 0, MtkEmiPayloadLayout.BinaryParameters,
            TestContext.Current.CancellationToken);

        Assert.Equal(MtkEmiPayloadLayout.BinaryParameters, emi.Layout);
        Assert.Equal(12, emi.Version);
        Assert.Equal(16, emi.Length);
        Assert.Equal((0x200 - 4 - EmiBlockLength) + 36, emi.SourceOffset);
        using var payload = emi.OpenRead();
        using var copy = new MemoryStream();
        payload.CopyTo(copy);
        Assert.Equal(block.AsSpan(36, 16).ToArray(), copy.ToArray());
    }

    [Fact]
    public void ExtractEmi_PreloaderWithoutEmiBlock_Rejects()
    {
        var image = BuildPreloaderImage(0x200, new byte[EmiBlockLength]);

        var error = Assert.Throws<InvalidDataException>(() =>
            MtkBootRomPreloader.ExtractEmi(image, TestContext.Current.CancellationToken));

        Assert.Contains("EMI", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_BootRomMmmImage_ReadsContinuationBlocksAndExtractsEmi()
    {
        var token = TestContext.Current.CancellationToken;
        const int headerOffset = 0x40;
        const int imageLength = 0x10200;
        var preloader = BuildPreloaderImage(imageLength);
        var memory = new byte[headerOffset + imageLength];
        preloader.CopyTo(memory, headerOffset);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var result = await MtkBootRomPreloader.ReadAsync(session, token);

        Assert.Equal(preloader, result.Preloader);
        Assert.Equal(MtkEmiPayloadLayout.BootloaderInfo, result.Emi.Layout);
        Assert.Equal(12, result.Emi.Version);
        Assert.Equal(17, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task ReadAsync_MissingMmmHeader_RejectsAfterFirstBlockOnly()
    {
        var token = TestContext.Current.CancellationToken;
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            MtkBootRomPreloader.ReadAsync(session, token));

        Assert.Contains("MMM", error.Message, StringComparison.Ordinal);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task ReadAsync_ImplausibleMmmLength_RejectsBeforeContinuationRead()
    {
        var token = TestContext.Current.CancellationToken;
        var memory = new byte[BlockBytes];
        MmmMagic.CopyTo(memory, 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x60), 0x80);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            MtkBootRomPreloader.ReadAsync(session, token));

        Assert.Contains("0x80", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_BootRomXflashWithoutExplicitEmi_RecoversPreloaderEmi()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        var preloader = BuildPreloaderImage(0x200);
        var memory = new byte[BlockBytes];
        preloader.CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.XFlash, startup, token);

        Assert.Null(startup.EmiParameters);
        Assert.NotNull(resolved.EmiParameters);
        Assert.Equal(MtkEmiPayloadLayout.BootloaderInfo, resolved.EmiParameters.Layout);
        Assert.Equal(12, resolved.EmiParameters.Version);
        Assert.Equal(16, script.Read32Exchanges);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_ExplicitEmi_DoesNotReadPreloader()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var emi = MtkBootRomPreloader.ExtractEmi(BuildPreloaderImage(0x200), token);
        var startup = (await CreateStartupAsync(temp, token)) with { EmiParameters = emi };
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);
        var writes = script.Transport.Writes.Count;

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.XFlash, startup, token);

        Assert.Same(emi, resolved.EmiParameters);
        Assert.Equal(0, script.Read32Exchanges);
        Assert.Equal(writes, script.Transport.Writes.Count);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_PreloaderTarget_DoesNotReadPreloader()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.Preloader, token);
        var writes = script.Transport.Writes.Count;

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.XFlash, startup, token);

        Assert.Null(resolved.EmiParameters);
        Assert.Equal(0, script.Read32Exchanges);
        Assert.Equal(writes, script.Transport.Writes.Count);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_BootRomLegacyWithoutPreloaderHeader_LeavesStartupUnchanged()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.Legacy, startup, token);

        Assert.Null(resolved.EmiParameters);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task MatchAsync_BootRomXflashWithoutEmi_RecoversEmiBeforeDaUploadRequest()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        var preloader = BuildPreloaderImage(0x200);
        var memory = new byte[BlockBytes];
        preloader.CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory, throwOnDaUpload: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        await Assert.ThrowsAsync<DaUploadReachedException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        var firstRead = script.Transport.Writes.FindIndex(write => write.Length == 1 && write[0] == 0xD1);
        var daUpload = script.Transport.Writes.FindIndex(write => write.Length == 1 && write[0] == 0xD7);
        Assert.True(firstRead >= 0);
        Assert.True(daUpload > firstRead);
        Assert.Equal(16, script.Read32Exchanges);
    }

    [Fact]
    public async Task MatchAsync_BootRomXflashWithExplicitEmi_ReachesDaUploadWithoutPreloaderReads()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var emi = MtkBootRomPreloader.ExtractEmi(BuildPreloaderImage(0x200), token);
        var startup = (await CreateStartupAsync(temp, token)) with { EmiParameters = emi };
        using var script = new BootRomMemoryScript(new byte[BlockBytes], throwOnDaUpload: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        await Assert.ThrowsAsync<DaUploadReachedException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        Assert.Equal(0, script.Read32Exchanges);
        Assert.Contains(script.Transport.Writes, write => write.Length == 1 && write[0] == 0xD7);
    }

    [Fact]
    public async Task MatchAsync_PreloaderXflashWithoutEmi_DoesNotReadPreloaderAndReachesDaUpload()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        using var script = new BootRomMemoryScript(new byte[BlockBytes], throwOnDaUpload: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.Preloader, token);

        await Assert.ThrowsAsync<DaUploadReachedException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        Assert.Equal(0, script.Read32Exchanges);
        Assert.Contains(script.Transport.Writes, write => write.Length == 1 && write[0] == 0xD7);
    }

    [Fact]
    public async Task MatchAsync_BootRomXflashWithoutMmmHeader_AbortsBeforeDaUpload()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        using var script = new BootRomMemoryScript(new byte[BlockBytes], throwOnDaUpload: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        Assert.Contains("MMM", error.Message, StringComparison.Ordinal);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.DoesNotContain(script.Transport.Writes, write => write.Length == 1 && write[0] == 0xD7);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task MatchAsync_BootRomXflashWithImplausibleLength_AbortsBeforeDaUpload()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        var memory = new byte[BlockBytes];
        MmmMagic.CopyTo(memory, 0x40);
        BinaryPrimitives.WriteUInt32LittleEndian(memory.AsSpan(0x60), 0x80);
        using var script = new BootRomMemoryScript(memory, throwOnDaUpload: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        Assert.Contains("image length", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.DoesNotContain(script.Transport.Writes, write => write.Length == 1 && write[0] == 0xD7);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }


    [Fact]
    public async Task MatchAsync_BootRomWithDefaultWatchdog_DisablesWatchdogBeforePreloaderRead()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        const ushort hardwareCode = 0x6752;
        var startup = await CreateStartupAsync(temp, token, hardwareCode, defaultWatchdog: true);
        var preloader = BuildPreloaderImage(0x200);
        var memory = new byte[BlockBytes];
        preloader.CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory, throwOnDaUpload: true, hardwareCode: hardwareCode);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        await Assert.ThrowsAsync<DaUploadReachedException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        var firstWatchdogWrite = script.Transport.Writes.FindIndex(write => write.Length == 1 && write[0] == 0xD4);
        var firstRead = script.Transport.Writes.FindIndex(write => write.Length == 1 && write[0] == 0xD1);
        Assert.True(firstWatchdogWrite >= 0);
        Assert.True(firstRead > firstWatchdogWrite);
        Assert.Equal(16, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task MatchAsync_BootRomWithUnmatchedDaProfile_DoesNotReadPreloader()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token, hardwareCode: 0x1234);
        var memory = new byte[BlockBytes];
        BuildPreloaderImage(0x200).CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MtkBootstrap.MatchAsync(session, MtkDaProtocol.XFlash, startup, token));

        Assert.Contains("did not resolve", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Disposed, session.State);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_BootRomLegacyWithUsableEmi_RecoversEmi()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        var preloader = BuildPreloaderImage(0x200);
        var memory = new byte[BlockBytes];
        preloader.CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.Legacy, startup, token);

        Assert.Null(startup.EmiParameters);
        Assert.NotNull(resolved.EmiParameters);
        Assert.Equal(MtkEmiPayloadLayout.BootloaderInfo, resolved.EmiParameters.Layout);
        Assert.Equal(12, resolved.EmiParameters.Version);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_BootRomLegacyWithUnsupportedEmiVersion_LeavesStartupUnchanged()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        var preloader = BuildPreloaderImage(0x200, BuildEmiBlock("22"));
        var memory = new byte[BlockBytes];
        preloader.CopyTo(memory, 0x40);
        using var script = new BootRomMemoryScript(memory);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        var resolved = await MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.Legacy, startup, token);

        Assert.Same(startup, resolved);
        Assert.Null(resolved.EmiParameters);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task ResolveBootRomEmiAsync_BootRomLegacyReadRefused_PropagatesProtocolFailure()
    {
        var token = TestContext.Current.CancellationToken;
        using var temp = new TempDirectory();
        var startup = await CreateStartupAsync(temp, token);
        using var script = new BootRomMemoryScript(new byte[BlockBytes], rejectRead32: true);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);

        await Assert.ThrowsAsync<MtkProtocolException>(() =>
            MtkBootstrap.ResolveBootRomEmiAsync(session, MtkDaProtocol.Legacy, startup, token));

        Assert.Equal(MtkSessionState.Faulted, session.State);
        Assert.Equal(0, script.Read32Exchanges);
    }

    [Fact]
    public async Task ReadAsync_NonBootRomClassification_RejectsWithoutReading()
    {
        var token = TestContext.Current.CancellationToken;
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.Preloader, token);
        var writes = script.Transport.Writes.Count;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            MtkBootRomPreloader.ReadAsync(session, token));

        Assert.Contains("Boot ROM", error.Message, StringComparison.Ordinal);
        Assert.Equal(writes, script.Transport.Writes.Count);
        Assert.Equal(0, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    [Fact]
    public async Task ReadBootRomMemoryAsync_UnalignedAddress_RejectsWithoutWriting()
    {
        var token = TestContext.Current.CancellationToken;
        using var script = new BootRomMemoryScript(new byte[BlockBytes]);
        using var session = await OpenSessionAsync(script, MtkUsbMode.BootRom, token);
        var writes = script.Transport.Writes.Count;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            session.ReadBootRomMemoryAsync(LoadAddress | 1, 4, token));

        Assert.Equal(writes, script.Transport.Writes.Count);
        Assert.Equal(0, script.Read32Exchanges);
        Assert.Equal(MtkSessionState.Bootloader, session.State);
    }

    private static async Task<MtkAutoStartup> CreateStartupAsync(TempDirectory temp, CancellationToken token,
        ushort hardwareCode = 0x6765, bool defaultWatchdog = false)
    {
        var path = temp.WriteBytes("da.bin", BuildMinimalDaContainer(hardwareCode));
        var profile = await MtkLoaderProfile.FromFileAsync(path, token);
        var startup = new MtkAutoStartup
        {
            Profile = profile,
            StorageKind = MtkXFlashStorageKind.Emmc
        };
        return defaultWatchdog ? startup : startup with { DisablePreloaderWatchdog = false };
    }

    private static async Task<MtkSession> OpenSessionAsync(BootRomMemoryScript script, MtkUsbMode mode,
        CancellationToken token)
    {
        var session = new MtkSession(script.Transport);
        session.NoteModeDiscovery(new MtkModeClassification(mode, "test mode classification"));
        await session.InitializeAsync(token);
        return session;
    }

    private static byte[] BuildEmiBlock(string version = "12")
    {
        var block = new byte[EmiBlockLength];
        Encoding.ASCII.GetBytes($"MTK_BLOADER_INFO_v{version}").CopyTo(block, 0);
        Encoding.ASCII.GetBytes("MTK_BIN").CopyTo(block, 24);
        for (var index = 0; index < 16; index++)
        {
            block[36 + index] = (byte)(0xA0 + index);
        }

        return block;
    }

    private static byte[] BuildPreloaderImage(int imageLength, byte[]? emiBlock = null)
    {
        var image = new byte[imageLength];
        MmmMagic.CopyTo(image, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x20), (uint)imageLength);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(0x2C), 0);
        var block = emiBlock ?? BuildEmiBlock();
        var blockOffset = imageLength - 4 - block.Length;
        Assert.True(blockOffset >= 56);
        block.CopyTo(image, blockOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(imageLength - 4), (uint)block.Length);
        return image;
    }

    private static byte[] BuildMinimalDaContainer(ushort hardwareCode = 0x6765)
    {
        const int headerBytes = 108;
        const int modernStride = 220;
        const int modernFixed = 20;
        const int regionCount = 3;
        const int regionBytes = 20;
        const int region0Offset = headerBytes + modernStride;
        const int region0Length = 16;
        const int region1Offset = region0Offset + region0Length;
        const int region1Length = 0x200;
        const int region2Offset = region1Offset + region1Length;
        const int region2Length = 0x200;
        var container = new byte[region2Offset + region2Length];
        Encoding.ASCII.GetBytes("MTK_DOWNLOAD_AGENT").CopyTo(container, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(100), 0x22668899);
        BinaryPrimitives.WriteUInt32LittleEndian(container.AsSpan(104), 1);
        var record = container.AsSpan(headerBytes, modernStride);
        BinaryPrimitives.WriteUInt16LittleEndian(record, 0xDADA);
        BinaryPrimitives.WriteUInt16LittleEndian(record[2..], hardwareCode);
        BinaryPrimitives.WriteUInt16LittleEndian(record[4..], 0x0001);
        BinaryPrimitives.WriteUInt16LittleEndian(record[6..], 0x0002);
        BinaryPrimitives.WriteUInt16LittleEndian(record[8..], 0x0003);
        BinaryPrimitives.WriteUInt16LittleEndian(record[12..], 0x0200);
        BinaryPrimitives.WriteUInt16LittleEndian(record[16..], 0);
        BinaryPrimitives.WriteUInt16LittleEndian(record[18..], regionCount);
        WriteRegion(record[modernFixed..], region0Offset, region0Length, 0, 0);
        WriteRegion(record[(modernFixed + regionBytes)..], region1Offset, region1Length, 0x00100000, 0);
        WriteRegion(record[(modernFixed + (2 * regionBytes))..], region2Offset, region2Length, 0x00200000, 0);
        return container;
    }

    private static void WriteRegion(Span<byte> region, uint offset, uint length, uint address, uint signature)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(region, offset);
        BinaryPrimitives.WriteUInt32LittleEndian(region[4..], length);
        BinaryPrimitives.WriteUInt32LittleEndian(region[8..], address);
        BinaryPrimitives.WriteUInt32LittleEndian(region[12..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(region[16..], signature);
    }

    private sealed class DaUploadReachedException : Exception
    {
    }

    private sealed class BootRomMemoryScript : IDisposable
    {
        private readonly byte[] _memory;
        private readonly bool _throwOnDaUpload;
        private readonly ushort _hardwareCode;
        private readonly bool _rejectRead32;
        private int _readStep;
        private uint _readAddress;
        private int _readWords;
        private int _writeStep;
        private int _writeWords;
        private int _writeValueIndex;

        public BootRomMemoryScript(byte[] memory, bool throwOnDaUpload = false, ushort hardwareCode = 0x6765,
            bool rejectRead32 = false)
        {
            _memory = memory;
            _throwOnDaUpload = throwOnDaUpload;
            _hardwareCode = hardwareCode;
            _rejectRead32 = rejectRead32;
            Transport = new ScriptedCommTransport { OnWrite = HandleWrite };
        }

        public ScriptedCommTransport Transport { get; }

        public int Read32Exchanges { get; private set; }

        public void Dispose() => Transport.Dispose();

        private IEnumerable<byte[]> HandleWrite(byte[] write)
        {
            if (_writeStep == 1)
            {
                _writeStep = 2;
                return [write];
            }

            if (_writeStep == 2)
            {
                _writeWords = checked((int)BinaryPrimitives.ReadUInt32BigEndian(write));
                _writeValueIndex = 0;
                _writeStep = 3;
                return [write, [0, 0]];
            }

            if (_writeStep == 3)
            {
                _writeValueIndex++;
                if (_writeValueIndex >= _writeWords)
                {
                    _writeStep = 0;
                    return [write, [0, 0]];
                }

                return [write];
            }

            if (_readStep == 1)
            {
                _readAddress = BinaryPrimitives.ReadUInt32BigEndian(write);
                _readStep = 2;
                return [write];
            }

            if (_readStep == 2)
            {
                _readWords = checked((int)BinaryPrimitives.ReadUInt32BigEndian(write));
                _readStep = 0;
                return [write, [0, 0], BuildReadPayload(), [0, 0]];
            }

            switch (write[0])
            {
                case 0xA0:
                    return [[0x5F]];
                case 0x0A:
                    return [[0xF5]];
                case 0x50:
                    return [[0xAF]];
                case 0x05:
                    return [[0xFA]];
                case 0xFD:
                    return [[0xFD, (byte)(_hardwareCode >> 8), (byte)_hardwareCode, 0x00, 0x00]];
                case 0xFC:
                    return [[0xFC, 0x00, 0x01, 0x00, 0x02, 0x00, 0x03, 0x00, 0x00]];
                case 0xD8:
                    return [[0xD8, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]];
                case 0xFE:
                    return [[0x01]];
                case 0xFF:
                    return [[0x02]];
                case 0xD1:
                    if (_rejectRead32)
                    {
                        return [[0x00]];
                    }

                    Read32Exchanges++;
                    _readStep = 1;
                    return [[0xD1]];
                case 0xD4:
                    _writeStep = 1;
                    return [[0xD4]];
                case 0xD7 when _throwOnDaUpload:
                    throw new DaUploadReachedException();
                default:
                    throw new InvalidOperationException($"Unexpected MTK command 0x{write[0]:X2}.");
            }
        }

        private byte[] BuildReadPayload()
        {
            var payload = new byte[checked(_readWords * 4)];
            var relative = (long)_readAddress - LoadAddress;
            for (var word = 0; word < _readWords; word++)
            {
                for (var index = 0; index < 4; index++)
                {
                    var memoryIndex = relative + (word * 4L) + index;
                    var value = memoryIndex >= 0 && memoryIndex < _memory.Length ? _memory[memoryIndex] : (byte)0;
                    payload[(word * 4) + 3 - index] = value;
                }
            }

            return payload;
        }
    }
}