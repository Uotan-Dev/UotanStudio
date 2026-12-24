using System.Text;
using System.Text.Json;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Knowledge.Ports;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Abstractions;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class WindowsPhoneNcsTests
{
    [Fact]
    public void BuildRequest_NoSubscription_ProducesCanonicalJsonRpcObject()
    {
        var bytes = NokiaCareSuiteProtocol.BuildRequest(0, "ReadOperatorName");

        var text = Encoding.ASCII.GetString(bytes);
        Assert.Equal("""{"jsonrpc":"2.0","id":0,"method":"ReadOperatorName","params":{"MessageVersion":0}}""", text);
        Assert.DoesNotContain((byte)'\n', bytes);
        Assert.All(bytes, value => Assert.InRange(value, (byte)0x20, (byte)0x7E));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void BuildRequest_ReadSerialNumber_PlacesSubscriptionBeforeMessageVersion(int subscriptionId)
    {
        var bytes = NokiaCareSuiteProtocol.BuildRequest(7, "ReadSerialNumber", subscriptionId);

        var expected = """{"jsonrpc":"2.0","id":7,"method":"ReadSerialNumber","params":{"SubscriptionId":"""
            + subscriptionId + ""","MessageVersion":0}}""";
        Assert.Equal(expected, Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public void BuildRequest_MethodWithQuotesAndControlCharacters_EscapesIntoAsciiJson()
    {
        var bytes = NokiaCareSuiteProtocol.BuildRequest(3, "Read\"Name\\Line\n");

        var text = Encoding.ASCII.GetString(bytes);
        Assert.Equal(
            """{"jsonrpc":"2.0","id":3,"method":"Read\u0022Name\\Line\n","params":{"MessageVersion":0}}""", text);
        using var document = JsonDocument.Parse(bytes);
        Assert.Equal("Read\"Name\\Line\n", document.RootElement.GetProperty("method").GetString());
    }

    [Theory]
    [InlineData(-1)]
    public void BuildRequest_NegativeId_IsRejected(int id)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NokiaCareSuiteProtocol.BuildRequest(id, "ReadProductCode"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildRequest_BlankMethod_IsRejected(string method)
    {
        Assert.Throws<ArgumentException>(() => NokiaCareSuiteProtocol.BuildRequest(0, method));
    }

    [Fact]
    public void ParseResponse_OutOfOrderResult_ReadsStringBooleanAndByteArray()
    {
        var payload = Encoding.UTF8.GetBytes(
            """{"result":{"Flag":"false","Name":"RM-910","Mac":[164,129,238,100,201,76],"Done":true},"jsonrpc":"2.0","id":0}""");

        using var response = NokiaCareSuiteProtocol.ParseResponse(payload);

        Assert.True(response.TryGetString("Name", out var name));
        Assert.Equal("RM-910", name);
        Assert.True(response.TryGetBytes("Mac", out var mac));
        Assert.Equal(new byte[] { 164, 129, 238, 100, 201, 76 }, mac);
        Assert.True(response.TryGetBoolean("Done", out var done));
        Assert.True(done);
        Assert.True(response.TryGetBoolean("Flag", out var flag));
        Assert.False(flag);
        Assert.False(response.TryGetString("Missing", out var missingString));
        Assert.Equal(string.Empty, missingString);
        Assert.False(response.TryGetBoolean("Missing", out _));
        Assert.False(response.TryGetBytes("Missing", out _));
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("False", false)]
    [InlineData(" TRUE ", true)]
    public void ParseResponse_BooleanString_AcceptsCaseInsensitiveText(string text, bool expected)
    {
        var payload = Encoding.UTF8.GetBytes(
            "{\"jsonrpc\":\"2.0\",\"id\":0,\"result\":{\"ProductionDone\":\"" + text + "\"}}");

        using var response = NokiaCareSuiteProtocol.ParseResponse(payload);

        Assert.True(response.TryGetBoolean("ProductionDone", out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("""{"result":{"Value":[256]}}""")]
    [InlineData("""{"result":{"Value":[-1]}}""")]
    [InlineData("""{"result":{"Value":["1"]}}""")]
    [InlineData("""{"result":{"Value":[1,2.5]}}""")]
    [InlineData("""{"result":{"Value":"1"}}""")]
    public void ParseResponse_NonByteArray_IsNotReadAsBytes(string json)
    {
        using var response = NokiaCareSuiteProtocol.ParseResponse(Encoding.UTF8.GetBytes(json));

        Assert.False(response.TryGetBytes("Value", out _));
    }

    [Fact]
    public void ParseResponse_NonBooleanNumber_IsNotReadAsBoolean()
    {
        using var response = NokiaCareSuiteProtocol.ParseResponse(
            Encoding.UTF8.GetBytes("""{"result":{"Value":1}}"""));

        Assert.False(response.TryGetBoolean("Value", out _));
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("")]
    public void ParseResponse_NonBooleanString_IsNotReadAsBoolean(string value)
    {
        var json = "{\"result\":{\"Value\":\"" + value + "\"}}";

        using var response = NokiaCareSuiteProtocol.ParseResponse(Encoding.UTF8.GetBytes(json));

        Assert.False(response.TryGetBoolean("Value", out _));
    }

    [Theory]
    [InlineData("""{"error":{"code":-2147024809,"message":"Invalid parameter SubscriptionId."},"id":6,"jsonrpc":"2.0"}""")]
    [InlineData("""{"id":6,"jsonrpc":"2.0","error":{"code":-2147024809,"message":"Invalid parameter SubscriptionId."}}""")]
    [InlineData("""{"error":{"code":-2147024809,"message":"Invalid parameter SubscriptionId."},"result":{"SerialNumber":"1"},"id":6}""")]
    [InlineData("""{"error":null,"result":{"SerialNumber":"1"},"id":6}""")]
    public void ParseResponse_ErrorMember_IsRejectedRegardlessOfOrderOrResult(string json)
    {
        var exception = Assert.Throws<NokiaCareSuiteProtocolException>(() =>
            NokiaCareSuiteProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));

        if (json.Contains("Invalid parameter", StringComparison.Ordinal))
        {
            Assert.Contains("-2147024809", exception.Message);
            Assert.Contains("Invalid parameter SubscriptionId.", exception.Message);
        }
    }

    [Theory]
    [InlineData("""{"id":1,"jsonrpc":"2.0"}""")]
    [InlineData("""{"id":1,"jsonrpc":"2.0","result":null}""")]
    [InlineData("""{"id":1,"jsonrpc":"2.0","result":[]}""")]
    [InlineData("""{"id":1,"jsonrpc":"2.0","result":"text"}""")]
    public void ParseResponse_MissingOrNonObjectResult_IsRejected(string json)
    {
        Assert.Throws<NokiaCareSuiteProtocolException>(() =>
            NokiaCareSuiteProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{\"result\":")]
    [InlineData("[]")]
    public void ParseResponse_MalformedOrEmptyPayload_IsRejected(string json)
    {
        Assert.Throws<NokiaCareSuiteProtocolException>(() =>
            NokiaCareSuiteProtocol.ParseResponse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void ParseResponse_TrailingNulPadding_IsAccepted()
    {
        var payload = Encoding.UTF8.GetBytes("""{"id":0,"jsonrpc":"2.0","result":{"ProductCode":"059S6S1"}}""")
            .Concat(new byte[] { 0, 0, 0 })
            .ToArray();

        using var response = NokiaCareSuiteProtocol.ParseResponse(payload);

        Assert.True(response.TryGetString("ProductCode", out var productCode));
        Assert.Equal("059S6S1", productCode);
    }

    [Theory]
    [InlineData("{", true)]
    [InlineData("{\"result\":", true)]
    [InlineData("{\"result\":{\"Name\":\"x", true)]
    [InlineData("{\"result\":{}}", false)]
    [InlineData("[]", false)]
    [InlineData("not-json", false)]
    public void IsIncompleteResponse_DistinguishesTruncatedFromCompleteOrInvalid(string json, bool expected)
    {
        Assert.Equal(expected, NokiaCareSuiteProtocol.IsIncompleteResponse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public async Task ReadInfo_MapsEveryReadOnlyMethodToItsField()
    {
        using var usb = new ScriptedUsbSession();
        foreach (var response in CreateResponses())
        {
            usb.EnqueueResponse(response);
        }

        var session = await WindowsPhoneDeviceSession.OpenAsync(usb, TestContext.Current.CancellationToken);
        var info = await session.ReadInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal("UNI-CN", info.OperatorName);
        Assert.Equal("RM-910_apac_prc_200", info.ManufacturerModelName);
        Assert.Equal("059S6S1", info.ProductCode);
        Assert.Equal("3051.50009.1451.1005", info.SoftwareVersion);
        Assert.Equal("0645", info.HardwareVersion);
        Assert.Equal("355939052303559", info.SerialNumber);
        Assert.Equal(string.Empty, info.SecondarySerialNumber);
        Assert.Equal(new byte[] { 49, 7, 188, 224, 236, 146, 112, 84, 92, 125, 17, 85, 235, 136, 66, 19, 155, 235, 8, 33 },
            info.PublicId);
        Assert.Equal(new byte[] { 164, 129, 238, 100, 201, 76 }, info.BluetoothAddress);
        Assert.Equal(4, info.WlanMacAddresses.Count);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, info.WlanMacAddresses[0]);
        Assert.Equal(new byte[] { 11, 12, 13, 14, 15, 16 }, info.WlanMacAddresses[1]);
        Assert.Equal(new byte[] { 21, 22, 23, 24, 25, 26 }, info.WlanMacAddresses[2]);
        Assert.Equal(new byte[] { 31, 32, 33, 34, 35, 36 }, info.WlanMacAddresses[3]);
        Assert.True(info.ProductionDone);
        Assert.Equal("Restricted", info.SecurityMode);
        Assert.False(info.SimLockActive);
        Assert.Equal("Unsecure", info.BootPolicy);
        Assert.Equal("SecureProduction", info.Db);
        Assert.Equal("SecureProduction", info.Dbx);
        Assert.Equal("SecureProduction", info.Kek);
        Assert.Equal("SecureProduction", info.Pk);
        Assert.Equal(14, usb.Requests.Count);
        for (var index = 0; index < usb.Requests.Count; index++)
        {
            using var request = JsonDocument.Parse(usb.Requests[index]);
            Assert.Equal(index, request.RootElement.GetProperty("id").GetInt32());
            Assert.Equal("2.0", request.RootElement.GetProperty("jsonrpc").GetString());
        }

        using var serial = JsonDocument.Parse(usb.Requests[6]);
        Assert.Equal("ReadSerialNumber", serial.RootElement.GetProperty("method").GetString());
        Assert.Equal(1,
            serial.RootElement.GetProperty("params").GetProperty("SubscriptionId").GetInt32());
        using var operatorName = JsonDocument.Parse(usb.Requests[0]);
        Assert.Equal("ReadOperatorName", operatorName.RootElement.GetProperty("method").GetString());
        Assert.Equal(0,
            operatorName.RootElement.GetProperty("params").GetProperty("MessageVersion").GetInt32());
    }

    [Fact]
    public async Task ReadInfo_SplitResponsesAcrossBulkReads_AreAssembled()
    {
        using var usb = new ScriptedUsbSession();
        foreach (var response in CreateResponses())
        {
            usb.EnqueueResponse(response, split: true);
        }

        var session = await WindowsPhoneDeviceSession.OpenAsync(usb, TestContext.Current.CancellationToken);
        var info = await session.ReadInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal("UNI-CN", info.OperatorName);
        Assert.Equal("059S6S1", info.ProductCode);
        Assert.Equal("355939052303559", info.SerialNumber);
        Assert.Equal(14, usb.Requests.Count);
    }

    [Fact]
    public async Task ReadInfo_PerMethodFailures_LeaveOnlyAffectedFieldsEmpty()
    {
        var responses = CreateResponses();
        responses[4] = """{"id":4,"jsonrpc":"2.0","result":{}}""";
        responses[7] = """{"error":{"code":-2147024809,"message":"ReadPublicId refused."},"id":7,"jsonrpc":"2.0"}""";
        responses[9] = """{"id":9,"jsonrpc":"2.0","result":{"WlanMacAddress1":[1,2,3,4,5,6,7],"WlanMacAddress2":[11,12,13,14,15,16],"WlanMacAddress3":"bad"}}""";
        responses[10] = """{"id":10,"jsonrpc":"2.0","result":{"ProductionDone":"maybe"}}""";
        responses[11] = """{"error":{"code":-2147024809,"message":"GetSecurityMode refused."},"id":11,"jsonrpc":"2.0"}""";
        using var usb = new ScriptedUsbSession();
        foreach (var response in responses)
        {
            usb.EnqueueResponse(response);
        }

        var session = await WindowsPhoneDeviceSession.OpenAsync(usb, TestContext.Current.CancellationToken);
        var info = await session.ReadInfoAsync(TestContext.Current.CancellationToken);

        Assert.Equal(string.Empty, info.HardwareVersion);
        Assert.Null(info.PublicId);
        Assert.Single(info.WlanMacAddresses);
        Assert.Equal(new byte[] { 11, 12, 13, 14, 15, 16 }, info.WlanMacAddresses[0]);
        Assert.Null(info.ProductionDone);
        Assert.Equal(string.Empty, info.SecurityMode);
        Assert.Equal(string.Empty, info.SecondarySerialNumber);
        Assert.Equal("355939052303559", info.SerialNumber);
        Assert.Equal(new byte[] { 164, 129, 238, 100, 201, 76 }, info.BluetoothAddress);
        Assert.False(info.SimLockActive);
        Assert.Equal("Unsecure", info.BootPolicy);
        Assert.Equal(14, usb.Requests.Count);
    }

    [Fact]
    public async Task ReadInfo_RequestWriteRejected_PropagatesIoFailure()
    {
        using var usb = new ScriptedUsbSession { WriteLimit = 3 };
        var session = await WindowsPhoneDeviceSession.OpenAsync(usb, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<IOException>(() =>
            session.ReadInfoAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(0x0421, 0x0661, "mi_03", "windowsphone")]
    [InlineData(0x0421, 0x0661, "mi_01", null)]
    [InlineData(0x0421, 0x0661, "mi_02", null)]
    [InlineData(0x0421, 0x0661, "mi_04", null)]
    [InlineData(0x0421, 0x06FC, "mi_03", "windowsphone")]
    [InlineData(0x045E, 0x0A00, "mi_03", "windowsphone")]
    [InlineData(0x0421, 0x0660, "mi_04", "windowsphone")]
    [InlineData(0x0421, 0x0660, "mi_03", null)]
    [InlineData(0x0421, 0x0713, "mi_04", "windowsphone")]
    [InlineData(0x045E, 0x0A01, "mi_04", "windowsphone")]
    public void Classify_LumiaNormalModePair_MatchesOnlyItsNewCombiInterface(ushort vendorId, ushort productId,
        string interfaceSegment, string? expected)
    {
        var device = CreateLumiaDevice(vendorId, productId, interfaceSegment);

        Assert.Equal(expected, UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_WinUsbMetadataOnlyMi03WithZeroInterfaceNumber_StillClassifiesAsWindowsPhone()
    {
        var device = CreateLumiaDevice(0x0421, 0x0661, "mi_03");
        device.Interfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 0,
                Class = 0xff,
                SubClass = 0xff,
                Protocol = 0xff,
                Endpoints = [],
            },
        ];
        device.EnumeratedInterfaces = device.Interfaces;

        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_Mi01PathWithEnumeratedMi03_DoesNotClassifyAsWindowsPhone()
    {
        var device = CreateLumiaDevice(0x0421, 0x0661, "mi_01");
        device.EnumeratedInterfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 3,
                Class = 0xff,
                SubClass = 0xff,
                Protocol = 0xff,
                Endpoints = [],
            },
        ];

        Assert.Null(UsbProtocolClassifier.Classify(device));
    }

    [Fact]
    public void Classify_PathWithoutMiNumber_UsesMatchingObservedInterfaceNumber()
    {
        var device = CreateLumiaDevice(0x0421, 0x0661, "mi_03");
        device.DevicePath = @"\\?\usb#vid_0421&pid_0661#7&1&0#{guid}";
        device.Interfaces =
        [
            new UsbInterfaceInfo
            {
                InterfaceNumber = 3,
                Class = 0xff,
                SubClass = 0xff,
                Protocol = 0xff,
                Endpoints = [],
            },
        ];

        Assert.Equal("windowsphone", UsbProtocolClassifier.Classify(device));
    }

    [Theory]
    [InlineData(0x0421, 0x0661, "mi_03", "windowsphone")]
    [InlineData(0x0421, 0x0661, "mi_01", null)]
    [InlineData(0x0421, 0x0660, "mi_04", "windowsphone")]
    public void ClassifyPath_LumiaNormalModePair_MatchesOnlyItsNewCombiInterface(ushort vendorId, ushort productId,
        string interfaceSegment, string? expected)
    {
        var path = $@"\\?\usb#vid_{vendorId:x4}&pid_{productId:x4}&{interfaceSegment}#7&1&0&{interfaceSegment}#{{guid}}";

        Assert.Equal(expected, UsbProtocolClassifier.ClassifyPath(path));
    }

    [Theory]
    [InlineData(3, "windowsphone")]
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(null, null)]
    public void Classify_WithExplicitInterfaceNumber_ClaimsOnlyNewCombi(int? interfaceNumber, string? expected)
    {
        Assert.Equal(expected, UsbProtocolClassifier.Classify(0x0421, 0x0661, 0xff, 0xff, 0xff,
            (byte?)interfaceNumber));
    }

    [Fact]
    public void Classify_WithoutInterfaceNumber_DoesNotClaimWindowsPhoneFromTripleAlone()
    {
        Assert.Null(UsbProtocolClassifier.Classify(0x0421, 0x0661, 0xff, 0xff, 0xff));
        Assert.Null(UsbProtocolClassifier.Classify(0x0421, 0x0661, null, null, null));
    }

    private static UsbDeviceInfo CreateLumiaDevice(ushort vendorId, ushort productId, string interfaceSegment)
        => new()
        {
            VendorId = vendorId,
            ProductId = productId,
            DevicePath = $@"\\?\usb#vid_{vendorId:x4}&pid_{productId:x4}&{interfaceSegment}#7&1&0&{interfaceSegment}#{{guid}}",
            InterfaceClass = 0xff,
            InterfaceSubClass = 0xff,
            InterfaceProtocol = 0xff,
            InterfaceMetadataObserved = true,
            Interfaces = [],
        };

    private static string[] CreateResponses() =>
    [
        """{"id":0,"jsonrpc":"2.0","result":{"OperatorName":"UNI-CN"}}""",
        """{"id":1,"jsonrpc":"2.0","result":{"ManufacturerModelName":"RM-910_apac_prc_200"}}""",
        """{"id":2,"jsonrpc":"2.0","result":{"ProductCode":"059S6S1"}}""",
        """{"id":3,"jsonrpc":"2.0","result":{"SwVersion":"3051.50009.1451.1005"}}""",
        """{"id":4,"jsonrpc":"2.0","result":{"HWVersion":"0645"}}""",
        """{"id":5,"jsonrpc":"2.0","result":{"SerialNumber":"355939052303559"}}""",
        """{"error":{"code":-2147024809,"message":"Invalid parameter SubscriptionId."},"id":6,"jsonrpc":"2.0"}""",
        """{"id":7,"jsonrpc":"2.0","result":{"PublicId":[49,7,188,224,236,146,112,84,92,125,17,85,235,136,66,19,155,235,8,33]}}""",
        """{"id":8,"jsonrpc":"2.0","result":{"BtId":[164,129,238,100,201,76]}}""",
        """{"id":9,"jsonrpc":"2.0","result":{"WlanMacAddress1":[1,2,3,4,5,6],"WlanMacAddress2":[11,12,13,14,15,16],"WlanMacAddress3":[21,22,23,24,25,26],"WlanMacAddress4":[31,32,33,34,35,36]}}""",
        """{"id":10,"jsonrpc":"2.0","result":{"ProductionDone":true}}""",
        """{"id":11,"jsonrpc":"2.0","result":{"SecMode":"Restricted"}}""",
        """{"id":12,"jsonrpc":"2.0","result":{"SimLockActive":false}}""",
        """{"id":13,"jsonrpc":"2.0","result":{"BootPolicy":"Unsecure","Db":"SecureProduction","Dbx":"SecureProduction","Kek":"SecureProduction","Pk":"SecureProduction"}}""",
    ];

    private sealed class ScriptedUsbSession : IUsbDeviceSession
    {
        private readonly Queue<byte[]> _reads = new();

        public List<byte[]> Requests { get; } = [];

        public int WriteLimit { get; init; } = int.MaxValue;

        public int DefaultTimeoutMs => 5000;

        public bool ResetReenumeratesDevice => false;

        public UsbDeviceInfo DeviceInfo { get; } = new()
        {
            VendorId = 0x0421,
            ProductId = 0x0661,
            DevicePath = @"\\?\usb#vid_0421&pid_0661&mi_03#7&1&0&mi_03#{guid}",
            InterfaceClass = 0xff,
            InterfaceSubClass = 0xff,
            InterfaceProtocol = 0xff,
            InterfaceMetadataObserved = true,
        };

        public byte EndpointIn => 0x88;

        public byte EndpointOut => 0x09;

        public void EnqueueResponse(string json, bool split = false)
        {
            var bytes = Encoding.ASCII.GetBytes(json);
            if (!split)
            {
                _reads.Enqueue(bytes);
                return;
            }

            var middle = Math.Max(1, bytes.Length / 2);
            _reads.Enqueue(bytes[..middle]);
            _reads.Enqueue(bytes[middle..]);
        }

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            Requests.Add(data.AsSpan(offset, length).ToArray());
            var written = Math.Min(length, WriteLimit);
            return Task.FromResult<long>(written);
        }

        public Task<long> WriteAsync(byte[] data, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
            => WriteAsync(data, 0, length, timeoutMs, cancellationToken);

        public Task<long> WriteAsync(byte[] data, int offset, int length, int timeoutMs, IProgress<long>? progress,
            CancellationToken cancellationToken = default)
            => WriteAsync(data, offset, length, timeoutMs, cancellationToken);

        public Task<int> ReadIntoAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default)
        {
            if (_reads.Count == 0)
            {
                return Task.FromResult(0);
            }

            var chunk = _reads.Dequeue();
            var count = Math.Min(length, chunk.Length);
            Array.Copy(chunk, 0, buffer, offset, count);
            return Task.FromResult(count);
        }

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

        public void Reset() => throw new NotSupportedException();

        public Task<byte[]> ReadAsync(int length, int timeoutMs, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<UsbReadResult> ReadPacketAsync(byte[] buffer, int offset, int length, int timeoutMs,
            IProgress<long>? progress, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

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

        public Task ResetAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<int> ControlTransferAsync(UsbSetupPacket setupPacket, byte[]? buffer, int offset, int length,
            int timeoutMs, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}