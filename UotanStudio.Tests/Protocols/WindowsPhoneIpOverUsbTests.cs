using System.Buffers.Binary;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Tests Windows Phone IpOverUsb classification, receive framing and in-memory USB sessions. The 55-byte handshake vector covers 54 declared bytes with its CRC.
/// <para>通过内存 USB 会话验证 Windows Phone IpOverUsb 功能分类、接收成帧和会话处理。55 字节握手向量的 CRC 覆盖声明的 54 字节。</para>
/// </summary>
public sealed class WindowsPhoneIpOverUsbTests
{
    private const uint PhoneStreamId = 0x00000001;
    private const ushort SirepPort = 29817;
    private const byte CoreConTransportByte = 0x42;
    private static readonly byte[] RealHandshakeCapture = Convert.FromHexString(
        "360000001AFF90BF002D00000007000000001100000074C2CF9900000000000000000100000004000000FFFF000010000000803E000000");
    private static readonly byte[] Socks4AcceptReply = [0x00, 0x5A, 0x00, 0x00, 0x7F, 0x00, 0x00, 0x01];
    private static readonly byte[] Socks4RefuseReply = [0x00, 0x5B, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00];
    private static readonly Guid PhonePartnerGuid = new("00000011-c274-99cf-0000-000000000000");

    [Theory]
    [InlineData(0x0421, 0x0661)]
    [InlineData(0x0421, 0x06FC)]
    [InlineData(0x045E, 0x0A00)]
    public void Classify_VerifiedLumiaPairOnMi01_ReturnsIpOverUsb(ushort vendorId, ushort productId)
    {
        var device = CreateDevice(vendorId, productId, "mi_01");

        Assert.Equal("ipoverusb", UsbProtocolClassifier.Classify(device));
        Assert.Equal("ipoverusb", UsbProtocolClassifier.ClassifyPath(device.DevicePath));
        Assert.Equal("ipoverusb", UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 1));
    }

    [Theory]
    [InlineData(0x0421, 0x0661)]
    [InlineData(0x0421, 0x06FC)]
    [InlineData(0x045E, 0x0A00)]
    public void Classify_VerifiedPairOnNewCombiOrOldCombi_KeepsWindowsPhoneAndNeverClassifiesUnspecifiedInterface(
        ushort vendorId, ushort productId)
    {
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(CreateDevice(vendorId, productId, "mi_03")));
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 3));
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(CreateDevice(vendorId, productId, "mi_02")));
        Assert.Equal("windowsphone", UsbProtocolClassifier.ClassifyPath(CreateDevice(vendorId, productId, "mi_02").DevicePath));
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 2));
        Assert.Null(UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, null));
    }

    [Theory]
    [InlineData(0x0421, 0x0660)]
    [InlineData(0x0421, 0x0713)]
    [InlineData(0x045E, 0x0A01)]
    public void Classify_OlderCommonNewCombiPairOnMi01_IsNotClaimedAsIpOverUsb(ushort vendorId, ushort productId)
    {
        var device = CreateDevice(vendorId, productId, "mi_01");

        Assert.Null(UsbProtocolClassifier.Classify(device));
        Assert.Null(UsbProtocolClassifier.ClassifyPath(device.DevicePath));
        Assert.Null(UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 1));
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(CreateDevice(vendorId, productId, "mi_04")));
    }

    [Fact]
    public void Classify_WithoutMiInPath_FallsBackToObservedMi01Interface()
    {
        var device = CreateDevice(0x0421, 0x0661, "mi_03");
        device.DevicePath = @"\\?\usb#vid_0421&pid_0661#7&1&0#{guid}";
        device.DeviceInstanceId = null;
        device.Interfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 1,
                Class = 0xff,
                SubClass = 0xff,
                Protocol = 0xff,
                Endpoints = [],
            },
        ];

        Assert.Equal("ipoverusb", UsbProtocolClassifier.Classify(device));
    }

    [Theory]
    [InlineData(0x0421, 0x0661)]
    [InlineData(0x0421, 0x06FC)]
    [InlineData(0x045E, 0x0A00)]
    public void Classify_OldCombiMi02OfCurrentPair_ReturnsWindowsPhone(ushort vendorId, ushort productId)
    {
        var device = CreateDevice(vendorId, productId, "mi_02");

        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(device));
        Assert.Equal("windowsphone", UsbProtocolClassifier.ClassifyPath(device.DevicePath));
        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 2));
        Assert.Equal("ipoverusb", UsbProtocolClassifier.Classify(CreateDevice(vendorId, productId, "mi_01")));
    }

    [Fact]
    public void Classify_WithoutMiInPath_FallsBackToObservedOldCombiInterface()
    {
        var device = CreateDevice(0x0421, 0x0661, "mi_03");
        device.DevicePath = @"\\?\usb#vid_0421&pid_0661#7&1&0#{guid}";
        device.DeviceInstanceId = null;
        device.Interfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 2,
                Class = 0xff,
                SubClass = 0xff,
                Protocol = 0xff,
                Endpoints = [],
            },
        ];

        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(device));
    }

    [Theory]
    [InlineData(0x0421, 0x0660)]
    [InlineData(0x0421, 0x0713)]
    [InlineData(0x045E, 0x0A01)]
    public void Classify_OldCombiMi02OfOlderPair_IsNotClaimed(ushort vendorId, ushort productId)
    {
        var device = CreateDevice(vendorId, productId, "mi_02");

        Assert.Null(UsbProtocolClassifier.Classify(device));
        Assert.Null(UsbProtocolClassifier.ClassifyPath(device.DevicePath));
        Assert.Null(UsbProtocolClassifier.Classify(vendorId, productId, 0xff, 0xff, 0xff, 2));
    }

    [Fact]
    public async Task SirepClient_ConnectAsync_AcceptsPhoneReplyOperationTag()
    {
        var ct = TestContext.Current.CancellationToken;
        var reply = SirepProtocol.BuildPacket("Rspn", "Ger0", 1, [0x50, 0x6E, 0x6C, 0x6B]);
        var stream = new ScriptedDuplexStream(reply);
        var client = new SirepClient(stream, timeoutMs: 2000);

        await client.ConnectAsync("wpdeploy", ct);

        Assert.Equal(
            SirepProtocol.BuildPacket("Rqst", "Eci0", 1, SirepProtocol.BuildEciBody("wpdeploy")),
            stream.Written);
    }

    [Fact]
    public async Task SirepClient_ConnectAsync_WrongTransactionId_IsRejected()
    {
        var reply = SirepProtocol.BuildPacket("Rspn", "Ger0", 9, [0x50, 0x6E, 0x6C, 0x6B]);
        var client = new SirepClient(new ScriptedDuplexStream(reply), timeoutMs: 2000);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            client.ConnectAsync("wpdeploy", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void IpOverUsbTransfer_StrictUnpack_RejectsRealDevicePaddedHandshakeCapture()
    {
        Assert.Equal(55, RealHandshakeCapture.Length);
        Assert.Equal(54u, BinaryPrimitives.ReadUInt32LittleEndian(RealHandshakeCapture));
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackTransfer(RealHandshakeCapture));
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackReceivedTransfer_DecodesRealDeviceHandshakeCapture()
    {
        var frame = IpOverUsbTransfer.UnpackReceivedTransfer(RealHandshakeCapture);

        Assert.Equal((byte)0, frame.Sequence);
        var command = Assert.Single(frame.Commands);
        Assert.Equal(IpOverUsbConstants.CmdHandshake, command.Command);
        Assert.Equal(IpOverUsbConstants.HandshakeTagRequest, command.Tag);
        Assert.Equal(36, command.Payload.Length);
        var handshake = IpOverUsbHandshake.Parse(command.Payload);
        Assert.Equal(PhonePartnerGuid, handshake.PartnerGuid);
        Assert.Equal(1u, handshake.Version);
        Assert.Equal(4u, handshake.PartnerTransferBuffers);
        Assert.Equal(65535u, handshake.PartnerTransferBufferSize);
        Assert.Equal(16u, handshake.ConnectionBuffers);
        Assert.Equal(16000u, handshake.ConnectionBufferSize);
        Assert.Equal(16000, handshake.ComputeConnectionBufferSize());
        Assert.Equal((byte)0, RealHandshakeCapture[54]);
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackReceivedTransfer_Padded512DeclarationAcceptsWithAndWithoutPad()
    {
        var payload = new byte[494];
        for (var index = 0; index < payload.Length; index++)
        {
            payload[index] = (byte)(index % 251);
        }

        var padded = IpOverUsbTransfer.PackTransfer(7, [new IpOverUsbCommand(2, 0x80000001, payload)]);
        Assert.Equal(513, padded.Length);
        Assert.Equal(512u, BinaryPrimitives.ReadUInt32LittleEndian(padded));

        var withoutPad = IpOverUsbTransfer.UnpackReceivedTransfer(padded.AsSpan(0, 512));
        var withPad = IpOverUsbTransfer.UnpackReceivedTransfer(padded);
        var withExtraPadding = IpOverUsbTransfer.UnpackReceivedTransfer([.. padded, 0x00, 0x00]);
        Assert.Equal((byte)7, withoutPad.Sequence);
        Assert.Equal(payload, Assert.Single(withoutPad.Commands).Payload);
        Assert.Equal(payload, Assert.Single(withPad.Commands).Payload);
        Assert.Equal(payload, Assert.Single(withExtraPadding.Commands).Payload);
    }

    [Fact]
    public void IpOverUsbTransfer_UnpackReceivedTransfer_BadCrcTruncationOrLength_ThrowsInvalidDataException()
    {
        var corrupted = RealHandshakeCapture.ToArray();
        corrupted[20] ^= 0x01;
        var crcFailure = Assert.Throws<InvalidDataException>(() =>
            IpOverUsbTransfer.UnpackReceivedTransfer(corrupted));
        Assert.Contains("CRC", crcFailure.Message, StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() =>
            IpOverUsbTransfer.UnpackReceivedTransfer(RealHandshakeCapture.AsSpan(0, 53)));
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackReceivedTransfer(new byte[8]));

        var tooSmall = RealHandshakeCapture.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(tooSmall, 8);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackReceivedTransfer(tooSmall));

        var tooLarge = RealHandshakeCapture.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(tooLarge, (uint)IpOverUsbConstants.MaxTransferLength + 1);
        Assert.Throws<InvalidDataException>(() => IpOverUsbTransfer.UnpackReceivedTransfer(tooLarge));
    }

    [Fact]
    public async Task IpOverUsbSession_Start_AcceptsRealDevicePaddedHandshakeAndStoresPartnerGuid()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new PhoneUsbFake();
        fake.Enqueue(RealHandshakeCapture);
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 2000);

        await session.StartAsync(ct);

        Assert.Equal(PhonePartnerGuid, session.PartnerGuid);
        Assert.Equal(16000, session.ConnectionBufferSize);
        var sent = fake.Frames
            .Where(frame => frame.Sequence == 0)
            .SelectMany(frame => frame.Commands)
            .ToArray();
        var reply = sent.Single(command => command.Command == IpOverUsbConstants.CmdHandshake
            && command.Tag == IpOverUsbConstants.HandshakeTagReply);
        var handshake = IpOverUsbHandshake.Parse(reply.Payload);
        Assert.Equal(1u, handshake.Version);
        Assert.Equal(4u, handshake.PartnerTransferBuffers);
        Assert.Equal(65535u, handshake.PartnerTransferBufferSize);
        Assert.Equal(16u, handshake.ConnectionBuffers);
        Assert.Equal(16000u, handshake.ConnectionBufferSize);
        var request = Assert.Single(sent, command => command.Command == IpOverUsbConstants.CmdHandshake
            && command.Tag == IpOverUsbConstants.HandshakeTagRequest);
        Assert.Equal(IpOverUsbHandshake.PayloadSize, request.Payload.Length);
    }

    [Fact]
    public async Task ReadInfo_WithSirepAndCoreConAnswering_ReportsBothProbesAndSystemInfo()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder();
        using var fake = new PhoneUsbFake(responder.Handle);
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.Equal(PhonePartnerGuid, info.PartnerGuid);
        Assert.Equal(16000, info.ConnectionBufferSize);
        Assert.True(info.SirepConnected);
        Assert.False(string.IsNullOrWhiteSpace(info.SirepStatus));
        Assert.True(responder.SirepRequestSeen);
        Assert.True(info.CoreConAvailable);
        Assert.Equal(10u, info.OsMajor);
        Assert.Equal(0u, info.OsMinor);
        Assert.Equal(15137u, info.OsBuild);
        Assert.Equal(0x1234u, info.CpuArchitecture);
        Assert.False(string.IsNullOrWhiteSpace(info.CoreConStatus));
        Assert.True(responder.CoreConSystemInfoRequested);
    }

    [Fact]
    public async Task ReadInfo_SirepRefused_LeavesCoreConAvailableAndDoesNotFailRead()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder(sirepAccepted: false);
        using var fake = new PhoneUsbFake(responder.Handle);
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.Equal(PhonePartnerGuid, info.PartnerGuid);
        Assert.Equal(16000, info.ConnectionBufferSize);
        Assert.False(info.SirepConnected);
        Assert.Contains("Sirep", info.SirepStatus, StringComparison.Ordinal);
        Assert.False(responder.SirepRequestSeen);
        Assert.True(info.CoreConAvailable);
        Assert.Equal(10u, info.OsMajor);
        Assert.Equal(15137u, info.OsBuild);
    }

    [Fact]
    public async Task ReadInfo_CoreConHandshakeMismatch_LeavesSirepConnectedAndDoesNotFailRead()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder(coreConClientByte: 0x02);
        using var fake = new PhoneUsbFake(responder.Handle);
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.True(info.SirepConnected);
        Assert.True(responder.SirepRequestSeen);
        Assert.False(info.CoreConAvailable);
        Assert.Contains("CoreCon", info.CoreConStatus, StringComparison.Ordinal);
        Assert.Equal(0u, info.OsMajor);
        Assert.Equal(0u, info.OsBuild);
        Assert.False(responder.CoreConSystemInfoRequested);
    }

    [Fact]
    public async Task ReadInfo_CoreConRefused_KeepsSirepConnectedAndRecordsDiagnostic()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder(coreConAccepted: false);
        using var fake = new PhoneUsbFake(responder.Handle);
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.True(info.SirepConnected);
        Assert.False(info.CoreConAvailable);
        Assert.Contains("CoreCon", info.CoreConStatus, StringComparison.Ordinal);
        Assert.False(responder.CoreConSystemInfoRequested);
    }

    [Fact]
    public async Task OpenAsync_WithoutPhoneHandshake_DisposesTunnelAndPropagatesTimeout()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new PhoneUsbFake(blockingRead: true);

        var failure = await Assert.ThrowsAsync<TimeoutException>(() =>
            IpOverUsbDeviceSession.OpenAsync(fake, commandTimeoutMs: 100, probeTimeoutMs: 100,
                cancellationToken: ct));

        Assert.Contains("handshake", failure.Message, StringComparison.OrdinalIgnoreCase);
        await fake.ReadCancelled.WaitAsync(TimeSpan.FromSeconds(2), ct);
        Assert.False(fake.IsDisposed);
    }

    [Fact]
    public async Task IpOverUsbSession_Start_PhoneSilent_SendsTheRequestFirstAndRepeatsItUntilTheWindowEnds()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new PhoneUsbFake(blockingRead: true);
        await using var session = new IpOverUsbSession(fake, commandTimeoutMs: 200);

        var failure = await Assert.ThrowsAsync<TimeoutException>(() => session.StartAsync(ct));

        Assert.Contains("handshake", failure.Message, StringComparison.OrdinalIgnoreCase);
        var requests = fake.Frames
            .Where(frame => frame.Sequence == 0)
            .SelectMany(frame => frame.Commands)
            .Where(command => command.Command == IpOverUsbConstants.CmdHandshake
                && command.Tag == IpOverUsbConstants.HandshakeTagRequest)
            .ToArray();
        Assert.Equal(4, requests.Length);
        Assert.All(requests, request => Assert.Equal(IpOverUsbHandshake.PayloadSize, request.Payload.Length));
        await fake.ReadCancelled.WaitAsync(TimeSpan.FromSeconds(2), ct);
    }

    [Fact]
    public async Task ReadInfo_SirepReplyHeldUntilCoreConFinished_ProbesOverlapAndBothConnect()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder();
        var coreConFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fake = new PhoneUsbFake((frame, device) => HoldSirepUntilCoreConFinished(frame, device, responder, coreConFinished));
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.True(info.SirepConnected);
        Assert.True(responder.SirepRequestSeen);
        Assert.True(info.CoreConAvailable);
        Assert.Equal(15137u, info.OsBuild);
    }

    [Fact]
    public async Task ReadInfo_SirepAcceptsWithoutAnswering_ReportsTheReplyWindowAndKeepsCoreCon()
    {
        var ct = TestContext.Current.CancellationToken;
        var responder = new PhoneResponder();
        using var fake = new PhoneUsbFake((frame, device) => frame.Commands.Any(command =>
                command.Payload.Length >= 4 && command.Payload.AsSpan(0, 4).SequenceEqual("Srp0"u8))
            || responder.Handle(frame, device));
        fake.Enqueue(RealHandshakeCapture);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(fake, commandTimeoutMs: 2000, probeTimeoutMs: 600, ct);

        var info = await session.ReadInfoAsync(ct);

        Assert.False(info.SirepConnected);
        Assert.Contains("600 ms while waiting for the Eci0 reply", info.SirepStatus, StringComparison.Ordinal);
        Assert.True(info.CoreConAvailable);
        Assert.Equal(15137u, info.OsBuild);
    }

    [Fact]
    public async Task Factory_CreateAsync_ReturnsIpOverUsbSessionForObservedEndpoint()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new PhoneUsbFake();
        fake.Enqueue(RealHandshakeCapture);
        var factory = new IpOverUsbDeviceSessionFactory(new IpOverUsbBringUpPolicy());
        var endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = "exact-key",
            Protocol = "ipoverusb",
        };

        var created = await factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), ct);
        var session = Assert.IsType<IpOverUsbDeviceSession>(created);
        await session.DisposeAsync();

        Assert.Equal(DeviceSessionKind.IpOverUsb, factory.Kind);
        Assert.NotNull(factory.BringUpPolicy);
    }

    [Fact]
    public async Task Factory_EndpointWithoutIpOverUsbProtocol_IsRejectedBeforeAnySessionOpens()
    {
        using var fake = new PhoneUsbFake();
        var factory = new IpOverUsbDeviceSessionFactory();
        var endpoint = new DeviceEndpoint
        {
            Source = "usb",
            Transport = "Native",
            Address = "exact-key",
            Protocol = "windowsphone",
        };

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            factory.CreateAsync(endpoint, new OwnedDeviceTransport<IUsbDeviceSession>(fake), CancellationToken.None));

        Assert.Equal(0, fake.WriteCount);
    }

    private const string SharedFile = @"%FOLDERID_SharedData%\a";

    [Fact]
    public async Task ReceiveFileAsync_FragmentedPacketsAtLimit_ValidatesRequestsAndCommitsOnlyPayload()
    {
        var ct = TestContext.Current.CancellationToken;
        var first = new byte[2048];
        first[0] = 0x55;
        first[^1] = 0x99;
        using var phone = new FilePhone(2050, [FilePacket(2, 2048, first), FilePacket(2, 2, [0x12, 0x34]), FilePacket(3)]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        var count = await session.ReceiveFileAsync(SharedFile, phone.Destination, 2050, ct);

        Assert.Equal(2050L, count);
        byte[] expected = [.. first, 0x12, 0x34];
        Assert.Equal(expected, await File.ReadAllBytesAsync(phone.Destination, ct));
        Assert.Single(Directory.GetFiles(phone.DirectoryPath));
        Assert.Collection(phone.Requests,
            start => Assert.Equal(Convert.FromHexString(
                "FF56534404000000000000000000000000000000000000003C000000000000000000000030000000" +
                "250046004F004C00440045005200490044005F00530068006100720065006400440061007400610025005C0061000000"), start),
            read => Assert.Equal(Convert.FromHexString(
                "FF56534404000000000000000000000000000000000000000C000000010000000000000000000000"), read));
    }

    [Theory]
    [InlineData(@"%FOLDERID_APPID_ISOROOT%\{01234567-89ab-cdef-0123-456789abcdef}\%LOCL%\文件.log")]
    [InlineData(@"%FOLDERID_APPID_INSTALL%\{01234567-89ab-cdef-0123-456789abcdef}\a")]
    [InlineData(@"\Data\Users\DefaultAppAccount\APPDATA\a")]
    public async Task ReceiveFileAsync_AllowedEmptyFileWithZeroLimit_CommitsEmptyFile(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var phone = new FilePhone(0, [FilePacket(3)]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        Assert.Equal(0L, await session.ReceiveFileAsync(path, phone.Destination, 0, ct));
        Assert.Equal(0L, new FileInfo(phone.Destination).Length);
        Assert.Equal(path + "\0", System.Text.Encoding.Unicode.GetString(phone.Requests[0].AsSpan(40)));
    }

    [Theory]
    [InlineData(@"%FOLDERID_SharedData%Other\a")]
    [InlineData(@"%FOLDERID_SharedData%\..\a")]
    [InlineData(@"%FOLDERID_SharedData%\a/../b")]
    [InlineData(@"%FOLDERID_SharedData%\a:b")]
    [InlineData(@"%FOLDERID_APPID_INSTALL%\not-a-guid\a")]
    [InlineData(@"%FOLDERID_APPID_ISOROOT%\{01234567-89ab-cdef-0123-456789abcdef}\%UNKNOWN%\a")]
    [InlineData(@"\Data\Users\DefaultAppAccount\APPDATA\\a")]
    [InlineData(SharedFile + "\0b")]
    public async Task ReceiveFileAsync_DisallowedPath_DoesNotOpenStream(string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var phone = new FilePhone(0, []);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAsync<ArgumentException>(() => session.ReceiveFileAsync(path, phone.Destination, 0, ct));

        Assert.DoesNotContain(phone.Usb.Frames.SelectMany(frame => frame.Commands), command => command.Command == IpOverUsbConstants.CmdData);
        await phone.AssertUnchangedAsync(ct);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 2049)]
    [InlineData(2, 2)]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(99, 0)]
    public async Task ReceiveFileAsync_InvalidStateOrLengthAfterData_PreservesDestination(int state, int length)
    {
        var ct = TestContext.Current.CancellationToken;
        using var phone = new FilePhone(2, [FilePacket(2, 1, [7]), FilePacket(state, length)]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 2, ct));

        await phone.AssertUnchangedAsync(ct);
    }

    [Fact]
    public async Task ReceiveFileAsync_SizeExceedsLimit_StopsBeforeReadRequest()
    {
        var ct = TestContext.Current.CancellationToken;
        using var phone = new FilePhone(uint.MaxValue, []);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 1024, ct));

        Assert.Single(phone.Requests);
        await phone.AssertUnchangedAsync(ct);
    }

    [Fact]
    public async Task ReceiveFileAsync_DeviceFailure_PropagatesHResultWithoutCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        var error = FilePacket(4);
        BinaryPrimitives.WriteUInt32LittleEndian(error.AsSpan(16), 0x80070005);
        using var phone = new FilePhone(1, [error]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        var failure = await Assert.ThrowsAsync<CoreConException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 1, ct));

        Assert.Equal(unchecked((int)0x80070005), failure.HResult);
        await phone.AssertUnchangedAsync(ct);
    }

    [Fact]
    public async Task ReceiveFileAsync_TruncatedEndPacket_DiscardsTemporaryFile()
    {
        var ct = TestContext.Current.CancellationToken;
        using var phone = new FilePhone(1, [FilePacket(2, 1, [7]), FilePacket(3)[..^1]]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAsync<EndOfStreamException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 1, ct));

        await phone.AssertUnchangedAsync(ct);
    }

    [Fact]
    public async Task ReceiveFileAsync_CancelDuringRead_PreservesDestinationAndClosesStream()
    {
        var ct = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var phone = new FilePhone(1, [], stop.Cancel);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 1, stop.Token));

        Assert.Equal(2, phone.Requests.Count);
        Assert.Contains(phone.Usb.Frames.SelectMany(frame => frame.Commands), command => command.Command == IpOverUsbConstants.CmdCloseStream);
        await phone.AssertUnchangedAsync(ct);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(24)]
    public async Task ReceiveFileAsync_InvalidEndHeader_DoesNotCommit(int offset)
    {
        var ct = TestContext.Current.CancellationToken;
        var packet = FilePacket(3);
        packet[offset] ^= 1;
        using var phone = new FilePhone(0, [packet]);
        await using var session = await IpOverUsbDeviceSession.OpenAsync(phone.Usb, ct);

        await Assert.ThrowsAsync<InvalidDataException>(() => session.ReceiveFileAsync(SharedFile, phone.Destination, 0, ct));

        await phone.AssertUnchangedAsync(ct);
    }

    [Fact]
    public async Task ReadAsync_SeventeenthUndrainedBuffer_FaultsBoundedStreamWithoutGrantingCredits()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fake = new PhoneUsbFake();
        await using var tunnel = new IpOverUsbSession(fake);
        await using var stream = new IpOverUsbStream(tunnel, 1, boundedReceive: true);
        for (var i = 0; i < 17; i++)
        {
            Assert.False(stream.Feed([1]));
        }

        var failure = await Assert.ThrowsAsync<IOException>(() => stream.ReadAsync(new byte[1], ct).AsTask());

        Assert.IsType<InvalidDataException>(failure.InnerException);
        Assert.Empty(fake.Frames);
    }

    private static byte[] FilePacket(int state, int length = 0, byte[]? data = null)
    {
        var packet = new byte[0x838];
        Convert.FromHexString("FF56534404000000000000000000000000000000000000001C080000").CopyTo(packet, 0);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(28), state);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(52), length);
        data?.CopyTo(packet, 56);
        return packet;
    }

    private sealed class FilePhone : IDisposable
    {
        private readonly PhoneResponder _responder = new();
        private readonly uint _size;
        private readonly byte[][] _packets;
        private readonly Action? _onRead;

        public FilePhone(uint size, byte[][] packets, Action? onRead = null)
        {
            _size = size;
            _packets = packets;
            _onRead = onRead;
            Usb = new PhoneUsbFake(Handle);
            Usb.Enqueue(RealHandshakeCapture);
            File.WriteAllBytes(Destination, new byte[] { 0xAC });
        }

        public PhoneUsbFake Usb { get; }
        public List<byte[]> Requests { get; } = [];
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory().FullName;
        public string Destination => Path.Combine(DirectoryPath, "saved.bin");

        public async Task AssertUnchangedAsync(CancellationToken cancellationToken)
        {
            Assert.Single(Directory.GetFiles(DirectoryPath));
            Assert.Equal(new byte[] { 0xAC }, await File.ReadAllBytesAsync(Destination, cancellationToken));
        }

        private bool Handle(IpOverUsbTransferFrame frame, PhoneUsbFake device)
        {
            foreach (var command in frame.Commands)
            {
                if (command.Command != IpOverUsbConstants.CmdData || command.Payload.Length < 40)
                {
                    continue;
                }

                Requests.Add(command.Payload);
                var id = command.Tag ^ IpOverUsbConstants.StreamIdFlipMask;
                if (Requests.Count == 1)
                {
                    var reply = new byte[56];
                    Convert.FromHexString("FF565344040000000000000000000000000000000000000038000000").CopyTo(reply, 0);
                    BinaryPrimitives.WriteUInt32LittleEndian(reply.AsSpan(36), _size);
                    device.Enqueue(IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(IpOverUsbConstants.CmdData, id, reply)]));
                    return true;
                }

                if (_onRead is not null)
                {
                    _onRead();
                    return true;
                }

                foreach (var packet in _packets)
                {
                    device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                    [
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, id, packet[..13]),
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, id, packet[13..]),
                    ]));
                }

                device.Enqueue(IpOverUsbTransfer.PackTransfer(0, [new IpOverUsbCommand(IpOverUsbConstants.CmdWriterShutdown, id, [])]));
                return true;
            }

            return _responder.Handle(frame, device);
        }

        public void Dispose()
        {
            Usb.Dispose();
            Directory.Delete(DirectoryPath, recursive: true);
        }
    }

    private static bool HoldSirepUntilCoreConFinished(IpOverUsbTransferFrame frame, PhoneUsbFake device,
        PhoneResponder responder, TaskCompletionSource coreConFinished)
    {
        foreach (var command in frame.Commands)
        {
            if (command.Command == IpOverUsbConstants.CmdData && command.Payload.Length == 9
                && command.Payload[0] == 0x04 && command.Payload[1] == 0x01
                && BinaryPrimitives.ReadUInt16BigEndian(command.Payload.AsSpan(2)) == SirepPort)
            {
                var phoneStreamId = command.Tag ^ IpOverUsbConstants.StreamIdFlipMask;
                _ = coreConFinished.Task.ContinueWith(
                    _ => device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                    [
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, phoneStreamId, Socks4AcceptReply),
                    ])),
                    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
                return true;
            }
        }

        var acknowledge = responder.Handle(frame, device);
        if (responder.CoreConSystemInfoRequested)
        {
            coreConFinished.TrySetResult();
        }

        return acknowledge;
    }

    private static UsbDeviceInfo CreateDevice(ushort vendorId, ushort productId, string interfaceSegment)
        => new()
        {
            VendorId = vendorId,
            ProductId = productId,
            DevicePath =
                $@"\\?\usb#vid_{vendorId:x4}&pid_{productId:x4}&{interfaceSegment}#7&1&0&{interfaceSegment}#{{guid}}",
            InterfaceClass = 0xff,
            InterfaceSubClass = 0xff,
            InterfaceProtocol = 0xff,
            InterfaceMetadataObserved = true,
            Interfaces = [],
        };

    private static byte[] BuildSystemInfoBody()
    {
        var body = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(body, 10);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(4), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(8), 15137);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(12), 0x1234);
        return body;
    }

    private sealed class ScriptedDuplexStream(byte[] response) : Stream
    {
        private readonly Lock _gate = new();
        private readonly List<byte> _written = [];
        private int _offset;

        public byte[] Written
        {
            get
            {
                lock (_gate)
                {
                    return [.. _written];
                }
            }
        }

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = response.Length - _offset;
            if (remaining <= 0)
            {
                return ValueTask.FromResult(0);
            }

            var count = Math.Min(remaining, buffer.Length);
            response.AsSpan(_offset, count).CopyTo(buffer.Span);
            _offset += count;
            return ValueTask.FromResult(count);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                _written.AddRange(buffer.ToArray());
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed class PhoneResponder(byte coreConClientByte = 0x01, bool sirepAccepted = true,
        bool coreConAccepted = true)
    {
        public uint SirepTransactionId { get; private set; }

        public bool SirepRequestSeen { get; private set; }

        public bool CoreConSystemInfoRequested { get; private set; }

        public bool Handle(IpOverUsbTransferFrame frame, PhoneUsbFake device)
        {
            if (frame.Sequence == 0)
            {
                return false;
            }

            foreach (var command in frame.Commands)
            {
                if (command.Command == IpOverUsbConstants.CmdData)
                {
                    HandleData(command, device);
                }
            }

            return true;
        }

        private void HandleData(IpOverUsbCommand command, PhoneUsbFake device)
        {
            var phoneStreamId = command.Tag ^ IpOverUsbConstants.StreamIdFlipMask;
            var payload = command.Payload;
            if (payload.Length == 9 && payload[0] == 0x04 && payload[1] == 0x01)
            {
                var port = (ushort)((payload[2] << 8) | payload[3]);
                var accepted = port == SirepPort && sirepAccepted
                    || port == CoreConProtocol.DefaultPort && coreConAccepted;
                var reply = accepted && port == CoreConProtocol.DefaultPort
                    ? [.. Socks4AcceptReply, CoreConTransportByte]
                    : accepted
                        ? Socks4AcceptReply
                        : port == SirepPort || port == CoreConProtocol.DefaultPort
                            ? Socks4RefuseReply
                            : [];
                if (reply.Length > 0)
                {
                    device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                    [
                        new IpOverUsbCommand(IpOverUsbConstants.CmdData, phoneStreamId, reply),
                    ]));
                }

                return;
            }

            if (payload.Length >= 20 && payload.AsSpan(0, 4).SequenceEqual("Srp0"u8))
            {
                SirepTransactionId = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(16));
                SirepRequestSeen = true;
                var response = SirepProtocol.BuildPacket("Rspn", "Eci0", SirepTransactionId, new byte[32]);
                device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                [
                    new IpOverUsbCommand(IpOverUsbConstants.CmdData, phoneStreamId, response),
                ]));
                return;
            }

            if (payload.Length == 28
                && BinaryPrimitives.ReadUInt32LittleEndian(payload) == CoreConProtocol.Magic)
            {
                CoreConSystemInfoRequested = true;
                var response = CoreConProtocol.BuildMessage(CoreConProtocol.GetSystemInfoCommand,
                    BuildSystemInfoBody());
                device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                [
                    new IpOverUsbCommand(IpOverUsbConstants.CmdData, phoneStreamId, response),
                ]));
                return;
            }

            if (payload.Length == 5)
            {
                device.Enqueue(IpOverUsbTransfer.PackTransfer(0,
                [
                    new IpOverUsbCommand(IpOverUsbConstants.CmdData, phoneStreamId,
                        [coreConClientByte]),
                ]));
            }
        }
    }

    private sealed class PhoneUsbFake : IUsbDeviceSession
    {
        private readonly Lock _gate = new();
        private readonly Queue<byte[]> _inbound = new();
        private readonly SemaphoreSlim _available = new(0);
        private readonly Func<IpOverUsbTransferFrame, PhoneUsbFake, bool> _handler;
        private readonly TaskCompletionSource _readCancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _blockingRead;
        private List<IpOverUsbTransferFrame> _frames = [];
        private int _writeCount;
        private int _disposed;

        public PhoneUsbFake(Func<IpOverUsbTransferFrame, PhoneUsbFake, bool>? handler = null,
            bool blockingRead = false)
        {
            _handler = handler ?? (static (_, _) => true);
            _blockingRead = blockingRead;
        }

        public int WriteCount => Volatile.Read(ref _writeCount);

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public Task ReadCancelled => _readCancelled.Task;

        public IReadOnlyList<IpOverUsbTransferFrame> Frames
        {
            get
            {
                lock (_gate)
                {
                    return [.. _frames];
                }
            }
        }

        public int DefaultTimeoutMs => 2000;

        public UsbDeviceInfo DeviceInfo { get; } = new()
        {
            VendorId = 0x0421,
            ProductId = 0x0661,
            DevicePath = @"\\?\usb#vid_0421&pid_0661&mi_01#7&1&0&mi_01#{guid}",
            InterfaceClass = 0xff,
            InterfaceSubClass = 0xff,
            InterfaceProtocol = 0xff,
            InterfaceMetadataObserved = true,
        };

        public byte EndpointIn => 0x84;

        public byte EndpointOut => 0x05;

        public bool ResetReenumeratesDevice => false;

        public void Enqueue(byte[] raw)
        {
            lock (_gate)
            {
                _inbound.Enqueue(raw);
            }

            _available.Release();
        }

        public async Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
        {
            _ = length;
            if (_blockingRead)
            {
                try
                {
                    await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _readCancelled.TrySetResult();
                    throw;
                }
            }
            else
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(timeoutMs);
                try
                {
                    await _available.WaitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    _readCancelled.TrySetResult();
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return [];
                }
            }

            lock (_gate)
            {
                return _inbound.Dequeue();
            }
        }

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs, CancellationToken cancellationToken = default)
        {
            _ = timeoutMs;
            cancellationToken.ThrowIfCancellationRequested();
            var frame = IpOverUsbTransfer.UnpackTransfer(data.AsSpan(0, length));
            Interlocked.Increment(ref _writeCount);
            lock (_gate)
            {
                _frames.Add(frame);
            }

            var acknowledge = _handler(frame, this);
            if (frame.Sequence != 0 && acknowledge)
            {
                Enqueue(IpOverUsbTransfer.PackTransfer(0,
                    [new IpOverUsbCommand(IpOverUsbConstants.CmdAck, frame.Sequence, [])]));
            }

            return Task.FromResult((long)length);
        }

        public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

        public byte[] Read(int length) => throw new NotSupportedException();

        public byte[] Read(int length, int timeoutMs) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length) => throw new NotSupportedException();

        public int ReadInto(byte[] buffer, int offset, int length, int timeoutMs)
            => throw new NotSupportedException();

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

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task WriteZlpAsync(int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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