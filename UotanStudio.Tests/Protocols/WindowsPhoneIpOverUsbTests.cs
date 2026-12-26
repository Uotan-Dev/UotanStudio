using System.Buffers.Binary;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

/// <summary>
/// Classification, receive framing and session checks for the Windows Phone IpOverUsb function. The 55-byte handshake
/// vector is a real Lumia 925 (0x0421:0x0661, MI_01) capture whose CRC is valid over the declared 54 bytes; session
/// tests emulate the phone over an in-memory USB session and never open a transport or contact a device.
/// <para>Windows Phone IpOverUsb 功能的分类、接收成帧与会话校验。55 字节握手向量来自真实 Lumia 925（0x0421:0x0661，MI_01）
/// 捕获，其 CRC 对声明的 54 字节有效；会话测试在内存 USB 会话上模拟手机，不打开传输也不接触设备。</para>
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