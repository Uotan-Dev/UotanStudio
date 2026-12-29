using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Protocols.Dfu;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class DfuDeviceSessionTests
{
    [Fact]
    public async Task GetStatus_SixByteReply_ParsesFieldsAndRecordsLastStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.ErrVerify, 0x123456, DfuState.DownloadIdle, 7))
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var status = await session.GetStatusAsync(ct);

        Assert.Equal(DfuStatus.ErrVerify, status.Status);
        Assert.Equal(0x123456, status.PollTimeoutMilliseconds);
        Assert.Equal(DfuState.DownloadIdle, status.State);
        Assert.Equal(7, status.StringIndex);
        Assert.Equal(status, session.LastStatus);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(DfuConstants.RequestTypeIn, request.Setup.RequestType);
        Assert.Equal((byte)DfuRequest.GetStatus, request.Setup.Request);
        Assert.Equal(0, request.Setup.Value);
        Assert.Equal(1, request.Setup.Index);
        Assert.Equal(6, request.Setup.Length);
    }

    [Fact]
    public async Task GetStatus_ShortReply_ThrowsDfuProtocolException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus ? (5, new byte[5]) : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var exception = await Assert.ThrowsAsync<DfuProtocolException>(() => session.GetStatusAsync(ct));

        Assert.Contains("5", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.Status);
    }

    [Fact]
    public async Task GetState_OneByteReply_ReturnsStateFromClassInRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetState
            ? (1, new byte[] { (byte)DfuState.Manifest })
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var state = await session.GetStateAsync(ct);

        Assert.Equal(DfuState.Manifest, state);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(DfuConstants.RequestTypeIn, request.Setup.RequestType);
        Assert.Equal((byte)DfuRequest.GetState, request.Setup.Request);
        Assert.Equal(1, request.Setup.Length);
    }

    [Fact]
    public async Task Download_BlockPayload_SendsClassOutRequestWithInterfaceIndex()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(interfaceNumber: 2), ct);
        byte[] payload = [0x10, 0x20, 0x30];

        var transferred = await session.DownloadAsync(3, payload, ct);

        Assert.Equal(3, transferred);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(DfuConstants.RequestTypeOut, request.Setup.RequestType);
        Assert.Equal((byte)DfuRequest.Download, request.Setup.Request);
        Assert.Equal(3, request.Setup.Value);
        Assert.Equal(2, request.Setup.Index);
        Assert.Equal(3, request.Setup.Length);
        Assert.Equal(payload, request.Data);
    }

    [Fact]
    public async Task Download_PayloadLargerThanTransferSize_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.DownloadAsync(0, new byte[9], ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task Download_EmptyPayload_SendsZeroLengthCompletionRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var transferred = await session.DownloadAsync(5, ReadOnlyMemory<byte>.Empty, ct);

        Assert.Equal(0, transferred);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(5, request.Setup.Value);
        Assert.Equal(0, request.Setup.Length);
        Assert.Empty(request.Data);
    }

    [Fact]
    public async Task Upload_ShortReply_ReturnsOnlyReceivedBytes()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.Upload
            ? (3, new byte[] { 1, 2, 3 })
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8, interfaceNumber: 4), ct);

        var received = await session.UploadAsync(6, 8, ct);

        Assert.Equal(new byte[] { 1, 2, 3 }, received);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(DfuConstants.RequestTypeIn, request.Setup.RequestType);
        Assert.Equal((byte)DfuRequest.Upload, request.Setup.Request);
        Assert.Equal(6, request.Setup.Value);
        Assert.Equal(4, request.Setup.Index);
        Assert.Equal(8, request.Setup.Length);
    }

    [Fact]
    public async Task ClearStatusAbortDetach_SendExpectedOutRequests()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await session.ClearStatusAsync(ct);
        await session.AbortAsync(ct);
        await session.DetachAsync(1234, ct);

        Assert.Equal(3, fake.Transfers.Count);
        Assert.Equal((byte)DfuRequest.ClearStatus, fake.Transfers[0].Setup.Request);
        Assert.Equal((byte)DfuRequest.Abort, fake.Transfers[1].Setup.Request);
        Assert.Equal((byte)DfuRequest.Detach, fake.Transfers[2].Setup.Request);
        Assert.Equal(1234, fake.Transfers[2].Setup.Value);
        Assert.All(fake.Transfers, t => Assert.Equal(DfuConstants.RequestTypeOut, t.Setup.RequestType));
        Assert.All(fake.Transfers, t => Assert.Equal(0, t.Setup.Length));
    }

    [Fact]
    public async Task WriteFirmware_WrongConfirmation_IsRefusedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.WriteFirmwareAsync(new byte[] { 1, 2, 3 }, "flash", null, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => session.WriteFirmwareAsync(new byte[] { 1, 2, 3 }, string.Empty, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task WriteFirmware_BlockSpaceOverflow_IsRejectedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 1), ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => session.WriteFirmwareAsync(new byte[65536], "FLASH", null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task WriteFirmware_ManyChunks_SendsAscendingBlocksThenZeroLengthCompletion()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var statuses = new Queue<DfuState>([DfuState.DownloadIdle, DfuState.DownloadIdle, DfuState.DownloadIdle,
            DfuState.ManifestSync, DfuState.Idle]);
        fake.Handler = (setup, data) =>
        {
            if (setup.Request == (byte)DfuRequest.GetStatus)
            {
                return (6, StatusReply(DfuStatus.Ok, 0, statuses.Dequeue()));
            }

            return null;
        };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);
        var payload = Enumerable.Range(0, 20).Select(i => (byte)i).ToArray();
        var progress = new RecordingProgress();

        var final = await session.WriteFirmwareAsync(payload, "FLASH", progress, ct);

        Assert.Equal(DfuState.Idle, final.State);
        var downloads = DownloadTransfers(fake);
        Assert.Equal(4, downloads.Length);
        Assert.Equal(new ushort[] { 0, 1, 2, 3 }, downloads.Select(t => t.Setup.Value).ToArray());
        Assert.Equal(payload[..8], downloads[0].Data);
        Assert.Equal(payload[8..16], downloads[1].Data);
        Assert.Equal(payload[16..20], downloads[2].Data);
        Assert.Empty(downloads[3].Data);
        Assert.Equal(0, downloads[3].Setup.Length);
        Assert.All(downloads, t => Assert.Equal(1, t.Setup.Index));
        Assert.Equal(5, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.GetStatus));
        Assert.Equal(new long[] { 8, 16, 20 }, progress.Values.ToArray());
        Assert.Empty(statuses);
    }

    [Fact]
    public async Task WriteFirmware_StatusError_ThrowsWithStatusAndStopsBeforeCompletionPacket()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.ErrVerify, 0, DfuState.Error))
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);

        var exception = await Assert.ThrowsAsync<DfuProtocolException>(
            () => session.WriteFirmwareAsync(new byte[] { 1, 2, 3 }, "FLASH", null, ct));

        Assert.Equal(DfuStatus.ErrVerify, exception.Status);
        Assert.Equal(DfuState.Error, exception.State);
        Assert.Single(DownloadTransfers(fake));
        Assert.Single(fake.Transfers, t => t.Setup.Request == (byte)DfuRequest.GetStatus);
    }

    [Fact]
    public async Task WriteFirmware_StatusPollLimit_ThrowsTimeoutAfterConfiguredAttempts()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.Ok, 0, DfuState.DownloadBusy))
            : null;
        var options = Options(transferSize: 8);
        options.MaximumPollAttempts = 3;
        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        await Assert.ThrowsAsync<TimeoutException>(() => session.WriteFirmwareAsync(new byte[] { 1, 2, 3 }, "FLASH", null, ct));

        Assert.Equal(3, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.GetStatus));
        Assert.Single(DownloadTransfers(fake));
    }

    [Fact]
    public async Task WaitForDownloadSettled_ErrorStateWithOkStatus_ThrowsProtocolException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.Ok, 0, DfuState.Error))
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var exception = await Assert.ThrowsAsync<DfuProtocolException>(
            () => session.WaitForDownloadSettledAsync(ct));

        Assert.Equal(DfuStatus.Ok, exception.Status);
        Assert.Equal(DfuState.Error, exception.State);
    }

    [Fact]
    public async Task WaitForManifest_ManifestWaitReset_IsReturnedAsTerminalState()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.Ok, 0, DfuState.ManifestWaitReset))
            : null;
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var status = await session.WaitForManifestAsync(ct);

        Assert.Equal(DfuState.ManifestWaitReset, status.State);
        Assert.Single(fake.Transfers);
    }

    [Fact]
    public async Task WaitForManifest_PollBudgetExhausted_ThrowsTimeoutAfterConfiguredAttempts()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == (byte)DfuRequest.GetStatus
            ? (6, StatusReply(DfuStatus.Ok, 0, DfuState.ManifestSync))
            : null;
        var options = Options();
        options.MaximumPollAttempts = 3;
        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        await Assert.ThrowsAsync<TimeoutException>(() => session.WaitForManifestAsync(ct));

        Assert.Equal(3, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.GetStatus));
        Assert.Equal(3, fake.Transfers.Count);
    }

    [Fact]
    public async Task ReadFirmware_MultipleBlocks_UploadsAscendingBlocksAndReturnsToIdle()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var source = Enumerable.Range(10, 20).Select(i => (byte)i).ToArray();
        var aborted = false;
        fake.Handler = (setup, data) =>
        {
            if (setup.Request == (byte)DfuRequest.Upload)
            {
                var offset = setup.Value * 8;
                var count = Math.Min(8, source.Length - offset);
                return (count, source.AsSpan(offset, count).ToArray());
            }

            if (setup.Request == (byte)DfuRequest.Abort)
            {
                aborted = true;
                return null;
            }

            if (setup.Request == (byte)DfuRequest.GetStatus)
            {
                return (6, StatusReply(DfuStatus.Ok, 0, aborted ? DfuState.Idle : DfuState.UploadIdle));
            }

            return null;
        };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);
        var progress = new RecordingProgress();

        var result = await session.ReadFirmwareAsync(20, progress, ct);

        Assert.Equal(source, result);
        var uploads = fake.Transfers.Where(t => t.Setup.Request == (byte)DfuRequest.Upload).ToArray();
        Assert.Equal(new ushort[] { 0, 1, 2 }, uploads.Select(t => t.Setup.Value).ToArray());
        Assert.Equal(new ushort[] { 8, 8, 4 }, uploads.Select(t => t.Setup.Length).ToArray());
        Assert.Equal(1, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
        Assert.Equal(new long[] { 8, 16, 20 }, progress.Values.ToArray());
    }

    [Fact]
    public async Task ReadFirmware_ShortBlock_StopsAndReturnsPartialPayload()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var source = Enumerable.Range(40, 12).Select(i => (byte)i).ToArray();
        var aborted = false;
        fake.Handler = (setup, data) =>
        {
            if (setup.Request == (byte)DfuRequest.Upload)
            {
                var offset = setup.Value * 8;
                var count = Math.Min(8, source.Length - offset);
                return (count, source.AsSpan(offset, count).ToArray());
            }

            if (setup.Request == (byte)DfuRequest.Abort)
            {
                aborted = true;
                return null;
            }

            if (setup.Request == (byte)DfuRequest.GetStatus)
            {
                return (6, StatusReply(DfuStatus.Ok, 0, aborted ? DfuState.Idle : DfuState.UploadIdle));
            }

            return null;
        };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);

        var result = await session.ReadFirmwareAsync(20, null, ct);

        Assert.Equal(source, result);
        var uploads = fake.Transfers.Where(t => t.Setup.Request == (byte)DfuRequest.Upload).ToArray();
        Assert.Equal(new ushort[] { 0, 1 }, uploads.Select(t => t.Setup.Value).ToArray());
    }

    [Fact]
    public async Task ReadFirmware_ZeroLength_SkipsDeviceIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var result = await session.ReadFirmwareAsync(0, null, ct);

        Assert.Empty(result);
        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task ReadFirmware_AboveMaximumTransferLength_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var options = Options();
        options.MaximumTransferLength = 10;
        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadFirmwareAsync(11, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task RequestTimeout_SlowDevice_ThrowsTimeoutException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var options = Options();
        options.RequestTimeoutMilliseconds = 60;
        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);
        fake.BlockingHandler = async (setup, data, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        };

        await Assert.ThrowsAsync<TimeoutException>(() => session.GetStatusAsync(ct));

        Assert.Single(fake.Transfers);
    }

    [Fact]
    public async Task Cancellation_PreCancelledToken_DoesNotTouchDevice()
    {
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), TestContext.Current.CancellationToken);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.GetStatusAsync(cancelled.Token));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task Cancellation_DuringPendingRequest_PropagatesOperationCanceled()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);
        fake.BlockingHandler = async (setup, data, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        };
        using var cancelled = new CancellationTokenSource();
        cancelled.CancelAfter(40);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.GetStatusAsync(cancelled.Token));

        Assert.Single(fake.Transfers);
    }

    [Fact]
    public async Task Open_ValidFunctionalDescriptor_FeedsTransferSizeAndDfuSeFlag()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        byte[] descriptor = [9, 0x21, 0x0F, 0x00, 0x00, 0x00, 0x02, 0x1A, 0x01];
        fake.Handler = (setup, data) => setup.Request == DfuConstants.StandardGetDescriptorRequest
            ? (descriptor.Length, descriptor)
            : null;
        var options = new DfuSessionOptions { InterfaceNumber = 3 };

        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        Assert.Equal(0x0200, session.TransferSize);
        Assert.True(session.IsDfuSe);
        Assert.NotNull(session.FunctionalDescriptor);
        var request = Assert.Single(fake.Transfers);
        Assert.Equal(DfuConstants.StandardDeviceInRequestType, request.Setup.RequestType);
        Assert.Equal(DfuConstants.StandardGetDescriptorRequest, request.Setup.Request);
        Assert.Equal(0x2100, request.Setup.Value);
        Assert.Equal(3, request.Setup.Index);
        Assert.Equal(9, request.Setup.Length);
    }

    [Fact]
    public async Task Open_MissingFunctionalDescriptor_FallsBackToDefaultTransferSize()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var options = new DfuSessionOptions { InterfaceNumber = 1 };

        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        Assert.Equal(DfuConstants.DefaultTransferSize, session.TransferSize);
        Assert.Null(session.FunctionalDescriptor);
        Assert.False(session.IsDfuSe);
    }

    [Fact]
    public async Task Open_MalformedFunctionalDescriptor_ThrowsDfuProtocolException()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.Handler = (setup, data) => setup.Request == DfuConstants.StandardGetDescriptorRequest
            ? (9, new byte[] { 9, 0x22, 0x01, 0, 0, 0, 0, 0, 0 })
            : null;
        var options = new DfuSessionOptions { InterfaceNumber = 1 };

        await Assert.ThrowsAsync<DfuProtocolException>(() => DfuDeviceSession.OpenAsync(fake, options, ct));
    }

    [Fact]
    public async Task Open_InvalidOptions_AreRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var options = new DfuSessionOptions { InterfaceNumber = 1, RequestTimeoutMilliseconds = 0 };

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => DfuDeviceSession.OpenAsync(fake, options, ct));
        Assert.Empty(fake.Transfers);

        options = new DfuSessionOptions { InterfaceNumber = 1, TransferSize = 0 };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => DfuDeviceSession.OpenAsync(fake, options, ct));
        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task SetAddress_SpecialCommand_SendsFramePollsBusyThenIdleAndAborts()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await session.SetAddressAsync(0x08001234, ct);

        var downloads = DownloadTransfers(fake);
        var download = Assert.Single(downloads);
        Assert.Equal(0, download.Setup.Value);
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08001234), download.Data);
        Assert.Equal(1, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
        Assert.Equal(3, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.GetStatus));
        Assert.Equal(DfuState.Idle, session.LastStatus?.State);
    }

    [Fact]
    public async Task ErasePage_WrongConfirmation_IsRefusedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ErasePageAsync(0x08000200, "FLASH", ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ErasePageAsync(0x08000200, string.Empty, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task ErasePage_SpecialCommand_SendsEraseFrameWithLittleEndianAddress()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await session.ErasePageAsync(0x08000200, "ERASE", ct);

        var download = Assert.Single(DownloadTransfers(fake));
        Assert.Equal(0, download.Setup.Value);
        Assert.Equal(new byte[] { 0x41, 0x00, 0x02, 0x00, 0x08 }, download.Data);
        Assert.Equal(1, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
    }

    [Fact]
    public async Task MassErase_WrongConfirmation_IsRefusedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.MassEraseAsync("erase", ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.MassEraseAsync(string.Empty, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task MassErase_Confirmed_SendsSingleByteEraseFrame()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await session.MassEraseAsync("ERASE", ct);

        var download = Assert.Single(DownloadTransfers(fake));
        Assert.Equal(0, download.Setup.Value);
        Assert.Equal(new byte[] { 0x41 }, download.Data);
        Assert.Equal(1, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
    }

    [Fact]
    public async Task ReadUnprotect_WrongConfirmation_IsRefusedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.ReadUnprotectAsync("ERASE", ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task ReadUnprotect_Confirmed_Sends0x92AndDoesNotAbort()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await session.ReadUnprotectAsync("UNPROTECT", ct);

        var download = Assert.Single(DownloadTransfers(fake));
        Assert.Equal(0, download.Setup.Value);
        Assert.Equal(new byte[] { 0x92 }, download.Data);
        Assert.Equal(0, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
        Assert.Equal(1, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.GetStatus));
    }

    [Fact]
    public async Task WriteDfuSe_WrongConfirmation_IsRefusedBeforeAnyIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.WriteDfuSeAsync(0x08000000,
            new byte[] { 1, 2 }, "ERASE", new DfuSeDownloadOptions { ErasePages = false }, null, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.WriteDfuSeAsync(0x08000000,
            new byte[] { 1, 2 }, string.Empty, new DfuSeDownloadOptions { ErasePages = false }, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task WriteDfuSe_StraddlingPages_ErasesEachTouchedPageOnceAndSetsAddressPerChunk()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);
        var payload = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        var progress = new RecordingProgress();

        var settled = await session.WriteDfuSeAsync(0x080000F8, payload, "FLASH",
            new DfuSeDownloadOptions { PageSize = 0x100, ErasePages = true }, progress, ct);

        Assert.Equal(DfuState.DownloadIdle, settled.State);
        var downloads = DownloadTransfers(fake);
        Assert.Equal(8, downloads.Length);
        Assert.Equal(new ushort[] { 0, 0, 2, 0, 0, 2, 0, 2 }, downloads.Select(t => t.Setup.Value).ToArray());
        Assert.Equal(DfuSeCommandFrames.ErasePage(0x08000000), downloads[0].Data);
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x080000F8), downloads[1].Data);
        Assert.Equal(payload[..8], downloads[2].Data);
        Assert.Equal(DfuSeCommandFrames.ErasePage(0x08000100), downloads[3].Data);
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08000100), downloads[4].Data);
        Assert.Equal(payload[8..16], downloads[5].Data);
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08000108), downloads[6].Data);
        Assert.Equal(payload[16..20], downloads[7].Data);
        Assert.Equal(new long[] { 8, 16, 20 }, progress.Values.ToArray());
    }

    [Fact]
    public async Task WriteDfuSe_EraseDisabled_SkipsEraseCommands()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);
        var payload = Enumerable.Range(1, 12).Select(i => (byte)i).ToArray();

        var settled = await session.WriteDfuSeAsync(0x08000000, payload, "FLASH",
            new DfuSeDownloadOptions { ErasePages = false }, null, ct);

        Assert.Equal(DfuState.DownloadIdle, settled.State);
        var downloads = DownloadTransfers(fake);
        Assert.Equal(4, downloads.Length);
        Assert.Equal(new ushort[] { 0, 2, 0, 2 }, downloads.Select(t => t.Setup.Value).ToArray());
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08000000), downloads[0].Data);
        Assert.Equal(payload[..8], downloads[1].Data);
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08000008), downloads[2].Data);
        Assert.Equal(payload[8..12], downloads[3].Data);
        Assert.DoesNotContain(downloads, t => t.Data.Length > 0 && t.Data[0] == 0x41);
    }

    [Fact]
    public async Task WriteDfuSe_InvalidPageSize_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.WriteDfuSeAsync(0x08000000,
            new byte[] { 1, 2 }, "FLASH", new DfuSeDownloadOptions { PageSize = 0x180, ErasePages = true }, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task WriteDfuSe_RangeOverflow_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.WriteDfuSeAsync(uint.MaxValue,
            new byte[] { 1, 2 }, "FLASH", new DfuSeDownloadOptions { ErasePages = false }, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task ReadDfuSe_SetsAddressAndUploadsFromBlockTwo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        var source = Enumerable.Range(100, 20).Select(i => (byte)i).ToArray();
        fake.Handler = (setup, data) =>
        {
            if (setup.Request == (byte)DfuRequest.Upload)
            {
                var offset = (setup.Value - 2) * 8;
                var count = Math.Min(8, source.Length - offset);
                return (count, source.AsSpan(offset, count).ToArray());
            }

            return null;
        };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(transferSize: 8), ct);

        var result = await session.ReadDfuSeAsync(0x08000000, 20, null, ct);

        Assert.Equal(source, result);
        var setAddress = DownloadTransfers(fake).Single();
        Assert.Equal(DfuSeCommandFrames.SetAddress(0x08000000), setAddress.Data);
        var uploads = fake.Transfers.Where(t => t.Setup.Request == (byte)DfuRequest.Upload).ToArray();
        Assert.Equal(new ushort[] { 2, 3, 4 }, uploads.Select(t => t.Setup.Value).ToArray());
        Assert.Equal(new ushort[] { 8, 8, 4 }, uploads.Select(t => t.Setup.Length).ToArray());
        Assert.Equal(2, fake.Transfers.Count(t => t.Setup.Request == (byte)DfuRequest.Abort));
        Assert.Equal(DfuState.Idle, session.LastStatus?.State);
    }

    [Fact]
    public async Task ReadDfuSe_AboveMaximumTransferLength_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        var options = Options();
        options.MaximumTransferLength = 10;
        await using var session = await DfuDeviceSession.OpenAsync(fake, options, ct);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => session.ReadDfuSeAsync(0x08000000, 11, null, ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task ReadDfuSe_ZeroLength_DoesNotTouchDevice()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var result = await session.ReadDfuSeAsync(0x08000000, 0, null, ct);

        Assert.Empty(result);
        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task LeaveDfuSe_ZeroLengthBlockTwo_EntersManifestAndReturnsTerminalStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake { SimulateDfuSeStates = true };
        await using var session = await DfuDeviceSession.OpenAsync(fake, Options(), ct);

        var status = await session.LeaveDfuSeAsync(ct);

        var download = Assert.Single(DownloadTransfers(fake));
        Assert.Equal(2, download.Setup.Value);
        Assert.Empty(download.Data);
        Assert.Equal(DfuState.Manifest, status.State);
    }

    [Fact]
    public async Task Factory_ObservedDfuEndpoint_ReturnsSessionWithResolvedInterface()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.DeviceInfo = new UsbDeviceInfo
        {
            VendorId = 0x0483,
            ProductId = 0xDF11,
            DeviceKey = "dfu-test",
            InterfaceClass = 0xFE,
            InterfaceSubClass = 0x01,
            InterfaceProtocol = 0x01,
            InterfaceMetadataObserved = true,
            Interfaces = [new UsbInterfaceInfo { InterfaceNumber = 2, Class = 0xFE, SubClass = 0x01, Protocol = 0x01 }]
        };
        var factory = new DfuDeviceSessionFactory(new DfuBringUpPolicy());
        var endpoint = new DeviceEndpoint { Source = "usb", Transport = "Native", Address = "exact-key", Protocol = "dfu" };

        var created = await factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), ct);

        var session = Assert.IsType<DfuDeviceSession>(created);
        Assert.Equal(DeviceSessionKind.Dfu, factory.Kind);
        var policy = Assert.IsType<DfuBringUpPolicy>(factory.BringUpPolicy);
        Assert.Equal("dfu", policy.ProtocolToken);
        Assert.False(policy.SupportsSerialTransport);
        Assert.Equal(DeviceSessionKind.Dfu, policy.SessionKind);
        Assert.Equal(2, session.InterfaceNumber);
        Assert.Equal(DfuConstants.DefaultTransferSize, session.TransferSize);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task Factory_OptionsOverload_ForwardsExplicitOptionsAfterInterfaceValidation()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.DeviceInfo = new UsbDeviceInfo
        {
            VendorId = 0x0483,
            ProductId = 0xDF11,
            DeviceKey = "dfu-test",
            InterfaceClass = 0xFE,
            InterfaceSubClass = 0x01,
            InterfaceProtocol = 0x01,
            InterfaceMetadataObserved = true,
            Interfaces = [new UsbInterfaceInfo { InterfaceNumber = 2, Class = 0xFE, SubClass = 0x01, Protocol = 0x01 }]
        };
        var factory = new DfuDeviceSessionFactory();
        var endpoint = new DeviceEndpoint { Source = "usb", Transport = "Native", Address = "exact-key", Protocol = "dfu" };
        var options = new DfuSessionOptions
        {
            InterfaceNumber = 5,
            ReadFunctionalDescriptor = false,
            TransferSize = 64
        };

        var created = await factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), options, ct);

        var session = Assert.IsType<DfuDeviceSession>(created);
        Assert.Equal(5, session.InterfaceNumber);
        Assert.Equal(64, session.TransferSize);
        await session.DisposeAsync();
        Assert.Null(factory.BringUpPolicy);
    }

    [Fact]
    public async Task Factory_EndpointWithoutDfuProtocol_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        var factory = new DfuDeviceSessionFactory(new DfuBringUpPolicy());
        var endpoint = new DeviceEndpoint { Source = "usb", Transport = "Native", Address = "exact-key", Protocol = "fastboot" };

        await Assert.ThrowsAsync<NotSupportedException>(
            () => factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), ct));

        Assert.Empty(fake.Transfers);
    }

    [Fact]
    public async Task Factory_NonDfuInterfaceClass_IsRejectedBeforeIo()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new DfuUsbFake();
        fake.DeviceInfo = new UsbDeviceInfo
        {
            VendorId = 0x0483,
            ProductId = 0xDF11,
            DeviceKey = "dfu-test",
            InterfaceClass = 0xFE,
            InterfaceSubClass = 0x02,
            InterfaceProtocol = 0x01,
            InterfaceMetadataObserved = true,
            Interfaces = [new UsbInterfaceInfo { InterfaceNumber = 0, Class = 0xFE, SubClass = 0x02, Protocol = 0x01 }]
        };
        var factory = new DfuDeviceSessionFactory(new DfuBringUpPolicy());
        var endpoint = new DeviceEndpoint { Source = "usb", Transport = "Native", Address = "exact-key", Protocol = "dfu" };

        await Assert.ThrowsAsync<NotSupportedException>(
            () => factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), ct));

        Assert.Empty(fake.Transfers);
    }

    private static DfuSessionOptions Options(int transferSize = 8, byte interfaceNumber = 1) => new()
    {
        ReadFunctionalDescriptor = false,
        TransferSize = transferSize,
        InterfaceNumber = interfaceNumber,
        ManifestRetryDelayMilliseconds = 0
    };

    private static RecordedTransfer[] DownloadTransfers(DfuUsbFake fake)
        => fake.Transfers.Where(t => t.Setup.Request == (byte)DfuRequest.Download).ToArray();

    private static byte[] StatusReply(DfuStatus status, int pollTimeout, DfuState state, byte stringIndex = 0)
        => new[]
        {
            (byte)status,
            (byte)(pollTimeout & 0xFF),
            (byte)((pollTimeout >> 8) & 0xFF),
            (byte)((pollTimeout >> 16) & 0xFF),
            (byte)state,
            stringIndex
        };


    private sealed class RecordingProgress : IProgress<long>
    {
        public List<long> Values { get; } = [];

        public void Report(long value) => Values.Add(value);
    }

    private sealed record RecordedTransfer(UsbSetupPacket Setup, byte[] Data);

    private sealed class DfuUsbFake : IUsbDeviceSession
    {
        private readonly Lock _gate = new();
        private readonly List<RecordedTransfer> _transfers = [];
        private DfuState _deviceState = DfuState.Idle;
        private int _disposed;

        public bool SimulateDfuSeStates { get; init; }

        public Func<UsbSetupPacket, byte[], (int Transferred, byte[]? Response)?>? Handler { get; set; }

        public Func<UsbSetupPacket, byte[], CancellationToken, Task<int>>? BlockingHandler { get; set; }

        public IReadOnlyList<RecordedTransfer> Transfers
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

        public UsbDeviceInfo DeviceInfo { get; set; } = new()
        {
            VendorId = 0x0483,
            ProductId = 0xDF11,
            DeviceKey = "dfu-test",
            InterfaceClass = 0xFE,
            InterfaceSubClass = 0x01,
            InterfaceProtocol = 0x01,
            InterfaceMetadataObserved = false
        };

        public byte EndpointIn => 0x81;

        public byte EndpointOut => 0x01;

        public bool ResetReenumeratesDevice => false;

        public async Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = buffer is null ? [] : buffer.AsSpan(offset, length).ToArray();
            lock (_gate)
            {
                _transfers.Add(new RecordedTransfer(setupPacket, data));
            }

            if (BlockingHandler is not null)
            {
                return await BlockingHandler(setupPacket, data, cancellationToken).ConfigureAwait(false);
            }

            if (SimulateDfuSeStates && setupPacket.RequestType == DfuConstants.RequestTypeIn
                && setupPacket.Request == (byte)DfuRequest.Upload)
            {
                _deviceState = DfuState.UploadIdle;
            }

            var outcome = Handler?.Invoke(setupPacket, data) ?? DefaultTransfer(setupPacket, data);
            if (outcome is { Response: { } response } && buffer is not null)
            {
                var count = Math.Min(response.Length, length);
                response.AsSpan(0, count).CopyTo(buffer.AsSpan(offset));
            }

            return outcome.Transferred;
        }

        private (int Transferred, byte[]? Response) DefaultTransfer(UsbSetupPacket setup, byte[] data)
        {
            var request = (DfuRequest)setup.Request;
            if ((setup.RequestType & 0x80) != 0)
            {
                switch (request)
                {
                    case DfuRequest.GetStatus:
                        var state = _deviceState;
                        if (SimulateDfuSeStates && state == DfuState.DownloadBusy)
                        {
                            _deviceState = DfuState.DownloadIdle;
                        }

                        return (6, StatusReply(DfuStatus.Ok, 0, state));
                    case DfuRequest.GetState:
                        return (1, new byte[] { (byte)_deviceState });
                    default:
                        return (0, null);
                }
            }

            if (!SimulateDfuSeStates)
            {
                return (data.Length, null);
            }

            switch (request)
            {
                case DfuRequest.Download:
                    if (setup.Value == 0 && data.Length is 1 or 5)
                    {
                        _deviceState = DfuState.DownloadBusy;
                    }
                    else
                    {
                        _deviceState = data.Length == 0 ? DfuState.Manifest : DfuState.DownloadIdle;
                    }

                    return (data.Length, null);
                case DfuRequest.Abort:
                    _deviceState = DfuState.Idle;
                    return (0, null);
                default:
                    return (data.Length, null);
            }
        }

        public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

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

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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