using System.Buffers.Binary;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Protocols.HisiComDfu;
using UotanStudio.Comm.Protocols.HisiSeboot;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using UotanStudio.Diagnostics;
using UotanStudio.Tests.TestInfrastructure;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class HisiComDfuTests
{
    private static readonly byte[] Ack = [0x06];
    private static readonly byte[] CrcRequest = [0x43];

    private static HisiSebootImage Image(uint length, uint address = 0x00020000, uint eraseSize = 0x00001000,
        string fileName = "image.bin")
        => new()
        {
            FileName = fileName,
            Address = address,
            EraseSize = eraseSize,
            Length = length,
        };

    private static byte[] Pattern(int length, int multiplier)
    {
        var bytes = new byte[length];
        for (var index = 0; index < length; index++)
        {
            bytes[index] = (byte)(index * multiplier);
        }

        return bytes;
    }

    private static ScriptedCommTransport CreateSebootTransport(int loaderLength, int packetSize = 1024,
        Action<int>? onStep = null)
    {
        var ackFrame = HisiSebootFrames.Acknowledge(HisiSebootStartFlag.Current);
        var dataPackets = (loaderLength + packetSize - 1) / packetSize;
        var step = 0;
        return new ScriptedCommTransport
        {
            OnWrite = _ =>
            {
                var current = step++;
                onStep?.Invoke(current);
                if (current == 0)
                {
                    return [CrcRequest];
                }

                if (current <= 1 + dataPackets)
                {
                    return [Ack];
                }

                if (current == 2 + dataPackets)
                {
                    return [CrcRequest];
                }

                if (current == 3 + dataPackets)
                {
                    return [Ack, ackFrame];
                }

                return [];
            },
        };
    }

    private static async Task<DfuDeviceSession> OpenDfuAsync(ScriptedDfuUsb usb, int transferSize,
        CancellationToken cancellationToken)
        => await DfuDeviceSession.OpenAsync(usb, new DfuSessionOptions
        {
            InterfaceNumber = 0,
            TransferSize = transferSize,
            ReadFunctionalDescriptor = false,
            MaximumPollAttempts = 10,
            MaximumPollTimeoutMilliseconds = 10,
            ManifestRetryDelayMilliseconds = 0,
        }, cancellationToken);

    private static DfuTransferRecord[] Downloads(ScriptedDfuUsb usb) => usb.Transfers
        .Where(transfer => transfer.Setup.RequestType == DfuConstants.RequestTypeOut &&
            transfer.Setup.Request == (byte)DfuRequest.Download)
        .ToArray();

    private static DfuTransferRecord[] StatusReads(ScriptedDfuUsb usb) => usb.Transfers
        .Where(transfer => transfer.Setup.RequestType == DfuConstants.RequestTypeIn &&
            transfer.Setup.Request == (byte)DfuRequest.GetStatus)
        .ToArray();

    private static HisiSebootFrame FrameOf(byte[] wire)
    {
        Assert.True(HisiSebootFrameCodec.TryDecode(wire, out var frame, out var consumed));
        Assert.Equal(wire.Length, consumed);
        return frame!;
    }

    private static HisiSebootFrame EmbeddedFrame(byte[] block)
    {
        Assert.True(HisiSebootFrameCodec.TryDecode(block, out var frame, out _));
        return frame!;
    }

    private static byte[] DataOf(DfuTransferRecord record) => record.Data ?? [];

    private static void AssertDownload(DfuTransferRecord record, ushort block, byte[] expected)
    {
        Assert.Equal(DfuConstants.RequestTypeOut, record.Setup.RequestType);
        Assert.Equal((byte)DfuRequest.Download, record.Setup.Request);
        Assert.Equal(block, record.Setup.Value);
        Assert.Equal((ushort)0, record.Setup.Index);
        Assert.Equal((ushort)expected.Length, record.Setup.Length);
        Assert.Equal(expected, DataOf(record));
    }

    private static void AssertFlashFrame(HisiSebootFrame frame, HisiSebootImage image)
    {
        Assert.Equal(HisiSebootFrameType.FlashDownload, frame.Type);
        var payload = frame.Payload.Span;
        Assert.Equal(image.Address, BinaryPrimitives.ReadUInt32LittleEndian(payload));
        Assert.Equal(image.Length, BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]));
        Assert.Equal(image.EraseSize, BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]));
        Assert.Equal((byte)image.Type, payload[12]);
        Assert.Equal(unchecked((byte)~payload[12]), payload[13]);
    }

    [Fact]
    public void ConvertFrameToBlock_ValidFrame_PadsWithZeros()
    {
        var frame = HisiSebootFrames.Reset(HisiSebootStartFlag.Current);

        var block = HisiDfuTransfer.ConvertFrameToBlock(frame, 64);

        Assert.Equal(64, block.Length);
        Assert.Equal(frame, block[..frame.Length]);
        Assert.All(block[frame.Length..], value => Assert.Equal((byte)0, value));
    }

    [Fact]
    public void ConvertFrameToBlock_InvalidFrameOrUndersizedTransfer_Throws()
    {
        var frame = HisiSebootFrames.Reset(HisiSebootStartFlag.Current);
        var corrupted = frame.ToArray();
        corrupted[^1] ^= 0x01;

        Assert.Throws<ArgumentException>(() => HisiDfuTransfer.ConvertFrameToBlock(corrupted, 64));
        Assert.Throws<ArgumentOutOfRangeException>(() => HisiDfuTransfer.ConvertFrameToBlock(frame, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => HisiDfuTransfer.ConvertFrameToBlock(frame, 0));
    }

    [Fact]
    public async Task FlashImageAsync_Confirmed_SendsCommandDataAndCompletionBlocks()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        var image = Image(5000, 0x00040000, 0x00002000, "firmware.bin");
        var bytes = Pattern(5000, 11);
        using var content = new MemoryStream(bytes);

        await session.FlashImageAsync(image, content, confirmed: true, cancellationToken: token);

        var downloads = Downloads(usb);
        Assert.Equal(4, downloads.Length);
        Assert.Equal(4096, DataOf(downloads[0]).Length);
        AssertFlashFrame(EmbeddedFrame(DataOf(downloads[0])), image);
        AssertDownload(downloads[1], 1, bytes[..4096]);
        AssertDownload(downloads[2], 2, bytes[4096..]);
        AssertDownload(downloads[3], 3, []);
        Assert.Equal(4, StatusReads(usb).Length);
        Assert.All(StatusReads(usb), read =>
        {
            Assert.Equal(DfuConstants.RequestTypeIn, read.Setup.RequestType);
            Assert.Equal((byte)DfuRequest.GetStatus, read.Setup.Request);
            Assert.Equal((ushort)DfuConstants.GetStatusLength, read.Setup.Length);
        });
        Assert.False(session.IsFaulted);
        Assert.True(content.CanRead);
        Assert.Equal(5000, content.Position);
    }

    [Fact]
    public async Task FlashImageAsync_BusyThenDownloadIdle_PollsUntilSettled()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb
        {
            DownloadStatuses = (setup, data) => setup.Value == 0
                ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadBusy, 0), new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)]
                : data.Length == 0
                    ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestWaitReset, 0)]
                    : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)],
        };
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        using var content = new MemoryStream(Pattern(100, 3));

        await session.FlashImageAsync(Image(100), content, confirmed: true, cancellationToken: token);

        Assert.Equal(3, Downloads(usb).Length);
        Assert.Equal(4, StatusReads(usb).Length);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_PrematureManifestState_ThrowsBeforeDataBlocks()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb
        {
            DownloadStatuses = (setup, _) => setup.Value == 0
                ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestSync, 0)]
                : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)],
        };
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);

        await Assert.ThrowsAsync<DfuProtocolException>(() => session.FlashImageAsync(
            Image(5000), new MemoryStream(Pattern(5000, 5)), confirmed: true, cancellationToken: token));

        Assert.Single(Downloads(usb));
        Assert.True(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_DeviceErrorStatus_StopsBeforeCompletionAndFaultsSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb
        {
            DownloadStatuses = (setup, data) => setup.Value == 1 && data.Length > 0
                ? [new DfuStatusResponse(DfuStatus.ErrWrite, 0, DfuState.DownloadIdle, 0)]
                : data.Length == 0
                    ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestWaitReset, 0)]
                    : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)],
        };
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        var image = Image(5000);

        var error = await Assert.ThrowsAsync<DfuProtocolException>(() => session.FlashImageAsync(
            image, new MemoryStream(Pattern(5000, 7)), confirmed: true, cancellationToken: token));

        Assert.Equal(DfuStatus.ErrWrite, error.Status);
        Assert.Equal(DfuState.DownloadIdle, error.State);
        Assert.True(session.IsFaulted);
        var downloads = Downloads(usb);
        Assert.Equal(2, downloads.Length);
        Assert.Equal((ushort)0, downloads[0].Setup.Value);
        Assert.Equal((ushort)1, downloads[1].Setup.Value);
        Assert.DoesNotContain(downloads, download => download.Setup.Value == 3);
        var transfersBefore = usb.Transfers.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.FlashImageAsync(
            image, new MemoryStream(Pattern(5000, 7)), confirmed: true, cancellationToken: token));
        Assert.Equal(transfersBefore, usb.Transfers.Count);
    }

    [Fact]
    public async Task FlashImageAsync_StreamShorterThanDeclared_ThrowsWithoutCompletion()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);

        var error = await Assert.ThrowsAsync<EndOfStreamException>(() => session.FlashImageAsync(
            Image(100), new MemoryStream(new byte[50]), confirmed: true, cancellationToken: token));

        Assert.Equal("comm.hisicomdfu.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.True(session.IsFaulted);
        Assert.Single(Downloads(usb));
    }

    [Fact]
    public async Task FlashImageAsync_Unconfirmed_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        var image = Image(100);
        var frame = HisiSebootFrames.FlashDownload(HisiSebootStartFlag.Current, image.Address, image.Length,
            image.EraseSize, image.Type);

        var streamError = await Assert.ThrowsAsync<InvalidOperationException>(() => session.FlashImageAsync(
            image, new MemoryStream(Pattern(100, 3)), confirmed: false, cancellationToken: token));
        var eraseError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.EraseAllAsync(confirmed: false, cancellationToken: token));
        var commandError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            session.SendCommandAsync(HisiSebootFrameType.Reset, ReadOnlyMemory<byte>.Empty, confirmed: false,
                cancellationToken: token));
        var writeError = await Assert.ThrowsAsync<InvalidOperationException>(() => session.WriteImageAsync(
            frame, new MemoryStream(Pattern(100, 3)), 100, confirmed: false, cancellationToken: token));

        Assert.All([streamError, eraseError, commandError, writeError],
            error => Assert.Equal("comm.hisicomdfu.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString()));
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task FlashImageAsync_ImageExceedingBlockSpace_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 1, token);
        var session = new HisiDfuSession(dfu);
        var bytes = new byte[65536];

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.FlashImageAsync(
            Image((uint)bytes.Length), new MemoryStream(bytes), confirmed: true, cancellationToken: token));

        Assert.Empty(usb.Transfers);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task FlashImageAsync_Path_WritesFileAndRemovesTemporaryFile()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), "uotan-hisicomdfu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "firmware.bin");
        var bytes = Pattern(300, 13);
        try
        {
            await File.WriteAllBytesAsync(path, bytes, token);
            using var usb = new ScriptedDfuUsb();
            using var dfu = await OpenDfuAsync(usb, 4096, token);
            var session = new HisiDfuSession(dfu);

            await session.FlashImageAsync(Image((uint)bytes.Length), path, confirmed: true, cancellationToken: token);

            var downloads = Downloads(usb);
            Assert.Equal(3, downloads.Length);
            Assert.Equal(4096, DataOf(downloads[0]).Length);
            AssertDownload(downloads[1], 1, bytes);
            AssertDownload(downloads[2], 2, []);
            Assert.False(session.IsFaulted);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FlashImageAsync_PathShorterThanDeclared_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        var directory = Path.Combine(Path.GetTempPath(), "uotan-hisicomdfu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "firmware.bin");
        try
        {
            await File.WriteAllBytesAsync(path, new byte[10], token);
            using var usb = new ScriptedDfuUsb();
            using var dfu = await OpenDfuAsync(usb, 4096, token);
            var session = new HisiDfuSession(dfu);

            var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.FlashImageAsync(Image(100), path, confirmed: true, cancellationToken: token));

            Assert.Equal("comm.hisicomdfu.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
            Assert.Empty(usb.Transfers);
            Assert.False(session.IsFaulted);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EraseAllAsync_Confirmed_SendsSingleEraseFrameWithoutCompletion()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);

        await session.EraseAllAsync(confirmed: true, cancellationToken: token);

        var download = Assert.Single(Downloads(usb));
        Assert.Equal((ushort)0, download.Setup.Value);
        Assert.Equal(4096, DataOf(download).Length);
        var frame = EmbeddedFrame(DataOf(download));
        Assert.Equal(HisiSebootFrameType.FlashDownload, frame.Type);
        var payload = frame.Payload.Span;
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32LittleEndian(payload[4..]));
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(payload[8..]));
        Assert.Equal((byte)0, payload[12]);
        Assert.Single(StatusReads(usb));
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task SendCommandAsync_CheckHashAndUpload_SendsFramesAsBlockZero()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        var checkHash = HisiSebootFrames.CheckHashRequest(HisiSebootStartFlag.Current, 0x00020000, 0x00001000);
        var upload = HisiSebootFrames.Upload(HisiSebootStartFlag.Current, 0x00020000, 0x00000010);
        Assert.True(HisiSebootFrameCodec.TryDecode(checkHash, out var checkFrame, out _));
        Assert.True(HisiSebootFrameCodec.TryDecode(upload, out var uploadFrame, out _));

        await session.SendCommandAsync(checkFrame!.Type, checkFrame.Payload, confirmed: true, cancellationToken: token);
        await session.SendCommandAsync(uploadFrame!.Type, uploadFrame.Payload, confirmed: true,
            cancellationToken: token);

        var downloads = Downloads(usb);
        Assert.Equal(2, downloads.Length);
        Assert.All(downloads, download =>
        {
            Assert.Equal((ushort)0, download.Setup.Value);
            Assert.Equal(4096, DataOf(download).Length);
        });
        Assert.Equal(checkHash, DataOf(downloads[0])[..checkHash.Length]);
        Assert.Equal(upload, DataOf(downloads[1])[..upload.Length]);
        Assert.Equal(HisiSebootFrameType.CheckHash, EmbeddedFrame(DataOf(downloads[0])).Type);
        Assert.Equal(HisiSebootFrameType.Upload, EmbeddedFrame(DataOf(downloads[1])).Type);
        Assert.Equal(2, StatusReads(usb).Length);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task WriteImageAsync_OtpFrame_SendsOtpCommandAndPayload()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 64, token);
        var session = new HisiDfuSession(dfu);
        var bytes = Pattern(100, 17);
        var frame = HisiSebootFrames.OtpDownload(HisiSebootStartFlag.Current, (uint)bytes.Length);

        await session.WriteImageAsync(frame, new MemoryStream(bytes), bytes.Length, confirmed: true,
            cancellationToken: token);

        var downloads = Downloads(usb);
        Assert.Equal(4, downloads.Length);
        Assert.Equal(64, DataOf(downloads[0]).Length);
        Assert.Equal(HisiSebootFrameType.OtpDownload, EmbeddedFrame(DataOf(downloads[0])).Type);
        AssertDownload(downloads[1], 1, bytes[..64]);
        AssertDownload(downloads[2], 2, bytes[64..]);
        AssertDownload(downloads[3], 3, []);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task WriteImageAsync_NonDownloadFrame_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var session = new HisiDfuSession(dfu);
        var frame = HisiSebootFrames.Reset(HisiSebootStartFlag.Current);

        await Assert.ThrowsAsync<ArgumentException>(() => session.WriteImageAsync(
            frame, new MemoryStream(new byte[4]), 4, confirmed: true, cancellationToken: token));

        Assert.Empty(usb.Transfers);
        Assert.False(session.IsFaulted);
    }

    [Fact]
    public async Task ExecuteAsync_LoaderSwitchDfu_RunsInOrderWithConfirmedWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(1500, 7);
        var loaderImage = Image((uint)loaderBytes.Length, 0x00020000, 0x00001000, "loader.bin");
        var loader = HisiComDfuImage.FromBytes(loaderImage, loaderBytes);
        var dfuBytes = Pattern(5000, 11);
        var dfuImage = Image((uint)dfuBytes.Length, 0x00040000, 0x00002000, "firmware.bin");
        var dfuSource = HisiComDfuImage.FromBytes(dfuImage, dfuBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink, new HisiSebootOptions { PacketSize = 1024 });
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var writesAtConnect = -1;
        var switchAtConnect = false;
        var transfersAtConnect = -1;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            writesAtConnect = sebootLink.Writes.Count;
            switchAtConnect = IsFrameType(sebootLink.Writes[^1], HisiSebootFrameType.SwitchDfu);
            transfersAtConnect = usb.Transfers.Count;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = loader, Images = [dfuSource], DfuTransferSize = 4096 };

        var result = await orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token);

        Assert.Equal(7, sebootLink.Writes.Count);
        AssertFlashFrame(FrameOf(sebootLink.Writes[0]), loaderImage);
        var switchFrame = FrameOf(sebootLink.Writes[^1]);
        Assert.Equal(HisiSebootFrameType.SwitchDfu, switchFrame.Type);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16LittleEndian(switchFrame.Payload.Span));
        Assert.Equal(1, connectorCalls);
        Assert.Equal(7, writesAtConnect);
        Assert.True(switchAtConnect);
        Assert.Equal(0, transfersAtConnect);
        var downloads = Downloads(usb);
        Assert.Equal(4, downloads.Length);
        Assert.Equal(4096, DataOf(downloads[0]).Length);
        AssertFlashFrame(EmbeddedFrame(DataOf(downloads[0])), dfuImage);
        AssertDownload(downloads[1], 1, dfuBytes[..4096]);
        AssertDownload(downloads[2], 2, dfuBytes[4096..]);
        AssertDownload(downloads[3], 3, []);
        Assert.Equal(4, StatusReads(usb).Length);
        Assert.Equal(loaderImage, result.Handoff.Loader);
        Assert.True(result.Handoff.LoaderWritten);
        Assert.True(result.Handoff.SwitchSent);
        Assert.Equal((ushort)0, result.Handoff.SwitchFlag);
        Assert.Equal(1, result.DfuPhase.ImagesWritten);
        Assert.Equal(5000, result.DfuPhase.BytesWritten);
        Assert.True(result.DfuSessionOpened);
        Assert.True(seboot.IsFaulted);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => dfu.GetStatusAsync(token));
    }

    [Fact]
    public async Task ExecuteAsync_TwoDfuImages_ResetsBlockNumbersPerImage()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        var firstBytes = Pattern(5000, 5);
        var first = HisiComDfuImage.FromBytes(Image((uint)firstBytes.Length, 0x00040000), firstBytes);
        var secondBytes = Pattern(300, 9);
        var second = HisiComDfuImage.FromBytes(Image((uint)secondBytes.Length, 0x00050000), secondBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ => Task.FromResult(dfu));
        var plan = new HisiComDfuPlan { Loader = loader, Images = [first, second], DfuTransferSize = 4096 };

        var result = await orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token);

        var downloads = Downloads(usb);
        Assert.Equal([0, 1, 2, 3, 0, 1, 2], downloads.Select(download => (int)download.Setup.Value));
        AssertFlashFrame(EmbeddedFrame(DataOf(downloads[4])), Image((uint)secondBytes.Length, 0x00050000));
        AssertDownload(downloads[5], 1, secondBytes);
        AssertDownload(downloads[6], 2, []);
        Assert.Equal(2, result.DfuPhase.ImagesWritten);
        Assert.Equal(5300, result.DfuPhase.BytesWritten);
        Assert.True(result.DfuSessionOpened);
    }

    [Fact]
    public async Task ExecuteAsync_NoDfuImages_HandsOffWithoutConnector()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            throw new InvalidOperationException("The connector must not be invoked without DFU images.");
        });
        var plan = new HisiComDfuPlan { Loader = loader };

        var result = await orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token);

        Assert.Equal(0, connectorCalls);
        Assert.Equal(6, sebootLink.Writes.Count);
        Assert.True(IsFrameType(sebootLink.Writes[^1], HisiSebootFrameType.SwitchDfu));
        Assert.False(result.DfuSessionOpened);
        Assert.Equal(0, result.DfuPhase.ImagesWritten);
        Assert.Equal(0, result.DfuPhase.BytesWritten);
        Assert.True(result.Handoff.SwitchSent);
    }

    [Fact]
    public async Task ExecuteAsync_DfuImagesWithoutConnector_ThrowsBeforeAnyWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Empty(sebootLink.Writes);
    }

    [Fact]
    public async Task ExecuteAsync_Unconfirmed_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: false, cancellationToken: token));

        Assert.Equal("comm.hisicomdfu.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(sebootLink.Writes);
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_LoaderRejected_DoesNotSendSwitchOrOpenDfu()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = new ScriptedCommTransport
        {
            OnWrite = _ => [HisiSebootFrames.Acknowledge(HisiSebootStartFlag.Current, 0xA5, 0x11)],
        };
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Equal("comm.hiseboot.device_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Single(sebootLink.Writes);
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
        Assert.True(seboot.IsFaulted);
    }

    [Fact]
    public async Task ExecuteAsync_LoaderCancelled_DoesNotSendSwitchOrOpenDfu()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var cts = new CancellationTokenSource();
        using var sebootLink = CreateSebootTransport(bytes.Length, onStep: current =>
        {
            if (current == 0)
            {
                cts.Cancel();
            }
        });
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: cts.Token));

        Assert.Single(sebootLink.Writes);
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_SwitchRejected_DoesNotOpenDfuSession()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(1500, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        sebootLink.RejectWrite = (data, offset, length) =>
            IsFrameType(data.AsSpan(offset, length), HisiSebootFrameType.SwitchDfu);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        var error = await Assert.ThrowsAsync<IOException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Equal("comm.hiseboot.write_failed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Equal(6, sebootLink.Writes.Count);
        Assert.DoesNotContain(sebootLink.Writes, wire => IsFrameType(wire, HisiSebootFrameType.SwitchDfu));
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_SwitchCancelled_DoesNotOpenDfuSession()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var cts = new CancellationTokenSource();
        var switchIndex = 4 + ((bytes.Length + 1023) / 1024);
        using var sebootLink = CreateSebootTransport(bytes.Length, onStep: current =>
        {
            if (current == switchIndex)
            {
                cts.Cancel();
            }
        });
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: cts.Token));

        Assert.Equal(switchIndex + 1, sebootLink.Writes.Count);
        Assert.True(IsFrameType(sebootLink.Writes[^1], HisiSebootFrameType.SwitchDfu));
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_ConnectorCancelled_DoesNotWriteDfuImages()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, ct =>
        {
            connectorCalls++;
            throw new OperationCanceledException(ct);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source], DfuTransferSize = 4096 };

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Equal(1, connectorCalls);
        Assert.Equal(6, sebootLink.Writes.Count);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task WriteDfuImagesAsync_DeviceError_StopsLaterImagesAndKeepsCallerSession()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb
        {
            DownloadStatuses = (setup, data) => setup.Value == 1 && data.Length > 0
                ? [new DfuStatusResponse(DfuStatus.ErrProg, 0, DfuState.DownloadIdle, 0)]
                : data.Length == 0
                    ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestWaitReset, 0)]
                    : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)],
        };
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        using var sebootLink = new ScriptedCommTransport();
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var first = HisiComDfuImage.FromBytes(Image(5000), Pattern(5000, 7));
        var second = HisiComDfuImage.FromBytes(Image(300), Pattern(300, 9));

        var error = await Assert.ThrowsAsync<DfuProtocolException>(() =>
            orchestrator.WriteDfuImagesAsync(dfu, [first, second], confirmed: true, cancellationToken: token));

        Assert.Equal(DfuStatus.ErrProg, error.Status);
        var downloads = Downloads(usb);
        Assert.Equal(2, downloads.Length);
        Assert.Equal((ushort)0, downloads[0].Setup.Value);
        Assert.Equal((ushort)1, downloads[1].Setup.Value);
        Assert.Empty(sebootLink.Writes);
        var status = await dfu.GetStatusAsync(token);
        Assert.Equal(DfuStatus.Ok, status.Status);
    }

    [Fact]
    public async Task WriteDfuImagesAsync_CancelledDuringDataBlock_StopsBeforeCompletion()
    {
        var token = TestContext.Current.CancellationToken;
        using var cts = new CancellationTokenSource();
        using var usb = new ScriptedDfuUsb
        {
            DownloadStatuses = (setup, data) =>
            {
                if (setup.Value == 1)
                {
                    cts.Cancel();
                }

                return data.Length == 0
                    ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestWaitReset, 0)]
                    : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)];
            },
        };
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        using var sebootLink = new ScriptedCommTransport();
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var first = HisiComDfuImage.FromBytes(Image(5000), Pattern(5000, 7));
        var second = HisiComDfuImage.FromBytes(Image(300), Pattern(300, 9));

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            orchestrator.WriteDfuImagesAsync(dfu, [first, second], confirmed: true, cancellationToken: cts.Token));

        var downloads = Downloads(usb);
        Assert.Equal(2, downloads.Length);
        Assert.Equal((ushort)0, downloads[0].Setup.Value);
        Assert.Equal((ushort)1, downloads[1].Setup.Value);
    }

    [Fact]
    public async Task WriteDfuImagesAsync_Unconfirmed_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        using var sebootLink = new ScriptedCommTransport();
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var source = HisiComDfuImage.FromBytes(Image(100), Pattern(100, 3));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.WriteDfuImagesAsync(dfu, [source], confirmed: false, cancellationToken: token));

        Assert.Equal("comm.hisicomdfu.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task WriteLoaderAndSwitchToDfuAsync_Unconfirmed_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        var source = HisiComDfuImage.FromBytes(Image(100), Pattern(100, 3));
        using var sebootLink = new ScriptedCommTransport();
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.WriteLoaderAndSwitchToDfuAsync(source, confirmed: false, cancellationToken: token));

        Assert.Equal("comm.hisicomdfu.unconfirmed", ErrorCodeTag.Resolve(error)?.ToString());
        Assert.Empty(sebootLink.Writes);
    }

    [Fact]
    public async Task WriteLoaderAndSwitchToDfuAsync_Confirmed_SendsLoaderThenSwitchFlag()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(1200, 3);
        var image = Image((uint)bytes.Length, 0x00020000, 0x00001000, "loader.bin");
        var loader = HisiComDfuImage.FromBytes(image, bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);

        var result = await orchestrator.WriteLoaderAndSwitchToDfuAsync(loader, confirmed: true, switchFlag: 1,
            cancellationToken: token);

        var dataPackets = (bytes.Length + 1023) / 1024;
        Assert.Equal(dataPackets + 5, sebootLink.Writes.Count);
        AssertFlashFrame(FrameOf(sebootLink.Writes[0]), image);
        var switchFrame = FrameOf(sebootLink.Writes[^1]);
        Assert.Equal(HisiSebootFrameType.SwitchDfu, switchFrame.Type);
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(switchFrame.Payload.Span));
        Assert.Equal(image, result.Loader);
        Assert.True(result.LoaderWritten);
        Assert.True(result.SwitchSent);
        Assert.Equal((ushort)1, result.SwitchFlag);
    }

    [Fact]
    public async Task WriteDfuImagesAsync_LaterImageOutsideBlockSpace_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 1, token);
        using var sebootLink = new ScriptedCommTransport();
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var first = HisiComDfuImage.FromBytes(Image(64), Pattern(64, 3));
        var oversizedBytes = new byte[65536];
        var second = HisiComDfuImage.FromBytes(Image((uint)oversizedBytes.Length), oversizedBytes);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            orchestrator.WriteDfuImagesAsync(dfu, [first, second], confirmed: true, cancellationToken: token));

        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_DfuImagesWithoutTransferSize_FailsBeforeLoaderOrSwitch()
    {
        var token = TestContext.Current.CancellationToken;
        var bytes = Pattern(100, 3);
        var source = HisiComDfuImage.FromBytes(Image((uint)bytes.Length), bytes);
        using var sebootLink = CreateSebootTransport(bytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = source, Images = [source] };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Contains("DfuTransferSize", error.Message);
        Assert.Empty(sebootLink.Writes);
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_ImageExceedingBlockSpace_FailsBeforeLoaderOrSwitch()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        var largeBytes = new byte[65536];
        var large = HisiComDfuImage.FromBytes(Image((uint)largeBytes.Length, 0x00040000), largeBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 4096, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = loader, Images = [large], DfuTransferSize = 1 };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Empty(sebootLink.Writes);
        Assert.Equal(0, connectorCalls);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task WriteLoaderAndSwitchToDfuAsync_PlanWithImageOutsideBlockSpace_ThrowsWithNoDeviceIo()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        var largeBytes = new byte[65536];
        var large = HisiComDfuImage.FromBytes(Image((uint)largeBytes.Length, 0x00040000), largeBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var plan = new HisiComDfuPlan { Loader = loader, Images = [large], DfuTransferSize = 1 };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            orchestrator.WriteLoaderAndSwitchToDfuAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Empty(sebootLink.Writes);
    }

    [Fact]
    public async Task WriteLoaderAndSwitchToDfuAsync_PlanWithValidImage_WritesLoaderAndSwitchOnly()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        var dfuSource = HisiComDfuImage.FromBytes(Image(100, 0x00040000), Pattern(100, 5));
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        var orchestrator = new HisiComDfuOrchestrator(seboot);
        var plan = new HisiComDfuPlan { Loader = loader, Images = [dfuSource], DfuTransferSize = 4096 };

        var result = await orchestrator.WriteLoaderAndSwitchToDfuAsync(plan, confirmed: true,
            cancellationToken: token);

        Assert.Equal(6, sebootLink.Writes.Count);
        Assert.True(IsFrameType(sebootLink.Writes[^1], HisiSebootFrameType.SwitchDfu));
        Assert.True(result.LoaderWritten);
        Assert.True(result.SwitchSent);
        Assert.Empty(usb.Transfers);
    }

    [Fact]
    public async Task ExecuteAsync_DeclaredTransferSizeAboveOpenedSession_ThrowsBeforeDfuImageWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var loaderBytes = Pattern(100, 3);
        var loader = HisiComDfuImage.FromBytes(Image((uint)loaderBytes.Length), loaderBytes);
        var dfuBytes = Pattern(100, 5);
        var dfuImage = HisiComDfuImage.FromBytes(Image((uint)dfuBytes.Length, 0x00040000), dfuBytes);
        using var sebootLink = CreateSebootTransport(loaderBytes.Length);
        using var seboot = new HisiSebootSession(sebootLink);
        using var usb = new ScriptedDfuUsb();
        using var dfu = await OpenDfuAsync(usb, 64, token);
        var connectorCalls = 0;
        var orchestrator = new HisiComDfuOrchestrator(seboot, _ =>
        {
            connectorCalls++;
            return Task.FromResult(dfu);
        });
        var plan = new HisiComDfuPlan { Loader = loader, Images = [dfuImage], DfuTransferSize = 4096 };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            orchestrator.ExecuteAsync(plan, confirmed: true, cancellationToken: token));

        Assert.Contains("smaller than the plan's declared", error.Message);
        Assert.Equal(1, connectorCalls);
        Assert.Equal(6, sebootLink.Writes.Count);
        Assert.True(IsFrameType(sebootLink.Writes[^1], HisiSebootFrameType.SwitchDfu));
        Assert.Empty(usb.Transfers);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => dfu.GetStatusAsync(token));
    }

    [Fact]
    public void HisiComDfuImage_AddressRangeOverflow_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HisiComDfuImage.FromBytes(Image(0x20, 0xFFFFFFF0), new byte[0x20]));
    }

    [Fact]
    public void HisiComDfuImage_FromBytesLengthMismatch_Throws()
    {
        Assert.Throws<ArgumentException>(() => HisiComDfuImage.FromBytes(Image(4), new byte[3]));
    }

    [Fact]
    public void HisiComDfuImage_FromFileShorterThanDeclared_Throws()
    {
        var directory = Path.Combine(Path.GetTempPath(), "uotan-hisicomdfu-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "short.bin");
        try
        {
            File.WriteAllBytes(path, new byte[3]);

            var error = Assert.Throws<InvalidDataException>(() => HisiComDfuImage.FromFile(Image(4), path));

            Assert.Equal("comm.hisicomdfu.image_invalid", ErrorCodeTag.Resolve(error)?.ToString());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static bool IsFrameType(ReadOnlySpan<byte> wire, HisiSebootFrameType expected)
        => HisiSebootFrameCodec.TryDecode(wire, out var frame, out var consumed) && frame is not null &&
           consumed == wire.Length && frame.Type == expected;

    private sealed record DfuTransferRecord(UsbSetupPacket Setup, byte[]? Data);

    private sealed class ScriptedDfuUsb : IUsbDeviceSession
    {
        private readonly Lock _gate = new();
        private readonly List<DfuTransferRecord> _transfers = [];
        private readonly Queue<DfuStatusResponse> _statuses = new();

        public Func<UsbSetupPacket, byte[], IEnumerable<DfuStatusResponse>>? DownloadStatuses { get; set; }

        public IReadOnlyList<DfuTransferRecord> Transfers
        {
            get
            {
                lock (_gate)
                {
                    return [.. _transfers];
                }
            }
        }

        public int DefaultTimeoutMs => 2000;

        public UsbDeviceInfo DeviceInfo { get; } = new()
        {
            VendorId = 0x12D1,
            ProductId = 0x107E,
            DevicePath = @"\\?\usb#vid_12d1&pid_107e#0#{guid}",
            InterfaceClass = 0xFE,
            InterfaceSubClass = 0x01,
            InterfaceProtocol = 0x02,
            InterfaceMetadataObserved = true,
        };

        public byte EndpointIn => 0;

        public byte EndpointOut => 0;

        public bool ResetReenumeratesDevice => false;

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                var data = buffer is null ? null : buffer.AsSpan(offset, length).ToArray();
                _transfers.Add(new DfuTransferRecord(setupPacket, data));
                if (setupPacket.RequestType == DfuConstants.RequestTypeOut &&
                    setupPacket.Request == (byte)DfuRequest.Download)
                {
                    var statuses = DownloadStatuses?.Invoke(setupPacket, data ?? []) ?? DefaultStatuses(data);
                    foreach (var status in statuses)
                    {
                        _statuses.Enqueue(status);
                    }

                    return Task.FromResult(length);
                }

                if (setupPacket.RequestType == DfuConstants.RequestTypeIn &&
                    setupPacket.Request == (byte)DfuRequest.GetStatus)
                {
                    var status = _statuses.Count > 0
                        ? _statuses.Dequeue()
                        : new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.Idle, 0);
                    status.WriteTo(buffer!.AsSpan(offset, length));
                    return Task.FromResult(DfuConstants.GetStatusLength);
                }

                throw new NotSupportedException(
                    $"Unexpected DFU request 0x{setupPacket.Request:X2} (type 0x{setupPacket.RequestType:X2}).");
            }
        }

        private static IEnumerable<DfuStatusResponse> DefaultStatuses(byte[]? data)
            => data is { Length: > 0 }
                ? [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.DownloadIdle, 0)]
                : [new DfuStatusResponse(DfuStatus.Ok, 0, DfuState.ManifestWaitReset, 0)];

        public void Dispose()
        {
        }

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(Span<byte> buffer, int timeoutMs) => throw new NotSupportedException();

        public UsbReadResult ReadPacket(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long Write(byte[] data, int length) => throw new NotSupportedException();

        public long Write(byte[] data, int length, int timeoutMs) => throw new NotSupportedException();

        public long Write(byte[] data, int offset, int length, int timeoutMs) => throw new NotSupportedException();

        public void WriteZlp(int timeoutMs) => throw new NotSupportedException();

        public int ControlTransfer(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void SetInterfaceAltSetting(byte interfaceNumber, byte altSetting) => throw new NotSupportedException();

        public void SetConfiguration(byte configuration) => throw new NotSupportedException();

        public UsbReadResult ReadInterrupt(byte endpointAddress, byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public long WriteInterrupt(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

        public void Reset()
        {
        }

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SetInterfaceAltSettingAsync(byte interfaceNumber, byte altSetting,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task SetConfigurationAsync(byte configuration, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadInterruptAsync(byte endpointAddress, byte[] buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteInterruptAsync(byte endpointAddress, byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task ResetAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}