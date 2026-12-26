using System.Runtime.InteropServices;
using System.Text.Json;
using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.WindowsPhone;
using UotanStudio.Comm.Transports.Usb.Backend;
using UotanStudio.Comm.Transports.Usb.Core;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class WindowsPhoneCareSuiteTests
{
    [Theory]
    [InlineData(82, true, 1)]
    [InlineData(0, true, 1)]
    [InlineData(0, false, 2)]
    public async Task ReadInfoAsync_FirstWriteUncertain_ProbesBeforeRetrying(int firstWrite, bool replied, int expectedWrites)
    {
        var token = TestContext.Current.CancellationToken;
        var backend = new Phone(firstWrite, replied);
        using var usb = new UsbDeviceSession("test", UsbApiKind.Native, backend);
        using var session = await WindowsPhoneDeviceSession.OpenAsync(usb, token);

        var info = await session.ReadInfoAsync(token);

        Assert.Equal("carrier", info.OperatorName);
        Assert.Equal("Lumia", info.ManufacturerModelName);
        Assert.Equal(expectedWrites, backend.OperatorWrites);
        Assert.Equal(82, backend.FirstLength);
        Assert.Equal(expectedWrites, backend.Ids[expectedWrites]);
        Assert.Equal(backend.Ids.Count, backend.Ids.Distinct().Count());
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(7, 1)]
    public async Task ReadInfoAsync_UnconfirmedOrPartialWrite_StopsWithoutAdvancing(int written, int attempts)
    {
        var token = TestContext.Current.CancellationToken;
        var backend = new Phone(written, false, persistent: true);
        using var usb = new UsbDeviceSession("test", UsbApiKind.Native, backend);
        using var session = await WindowsPhoneDeviceSession.OpenAsync(usb, token);

        var error = await Assert.ThrowsAsync<IOException>(() => session.ReadInfoAsync(token));

        Assert.Contains("ReadOperatorName", error.Message);
        Assert.Equal(attempts, backend.OperatorWrites);
        Assert.Equal(attempts, backend.Ids.Count);
    }

    [Fact]
    public async Task ReadInfoAsync_LateReplyAfterRetry_IgnoresOldId()
    {
        var token = TestContext.Current.CancellationToken;
        var backend = new Phone(0, false) { LateReply = true };
        using var usb = new UsbDeviceSession("test", UsbApiKind.Native, backend);
        using var session = await WindowsPhoneDeviceSession.OpenAsync(usb, token);

        var info = await session.ReadInfoAsync(token);

        Assert.Equal("carrier", info.OperatorName);
        Assert.Equal("Lumia", info.ManufacturerModelName);
        Assert.Equal(2, backend.OperatorWrites);
    }

    [Fact]
    public async Task ReadInfoAsync_CancelDuringProbe_DoesNotRetry()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var backend = new Phone(0, false) { OnTimeout = cancel.Cancel };
        using var usb = new UsbDeviceSession("test", UsbApiKind.Native, backend);
        using var session = await WindowsPhoneDeviceSession.OpenAsync(usb, cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ReadInfoAsync(cancel.Token));

        Assert.Single(backend.Ids);
    }

    private sealed class Phone(int firstWrite, bool replied, bool persistent = false) : UsbDevice
    {
        private readonly Queue<byte[]> _responses = new();
        public bool LateReply { get; init; }
        public Action? OnTimeout { get; init; }
        public int FirstLength { get; private set; }
        public int OperatorWrites { get; private set; }
        public List<int> Ids { get; } = [];
        protected override string BackendName => "test";
        protected override bool IsOpen => true;
        public override byte EndpointIn => 0x88;
        public override byte EndpointOut => 0x09;

        protected override UsbChunkResult WriteChunk(IntPtr buffer, int length, int timeoutMs)
        {
            var bytes = new byte[length];
            Marshal.Copy(buffer, bytes, 0, length);
            using var request = JsonDocument.Parse(bytes);
            var id = request.RootElement.GetProperty("id").GetInt32();
            var method = request.RootElement.GetProperty("method").GetString();
            Ids.Add(id);
            if (Ids.Count == 1)
            {
                FirstLength = length;
            }

            if (method == "ReadOperatorName")
            {
                OperatorWrites++;
                if (persistent || OperatorWrites == 1 && !replied)
                {
                    return firstWrite == 0 ? UsbChunkResult.Timeout(121) : UsbChunkResult.Success(firstWrite);
                }
            }

            if (LateReply && Ids.Count == 2)
            {
                _responses.Enqueue("""{"id":0,"result":{"OperatorName":"stale"}}"""u8.ToArray());
            }

            _responses.Enqueue(JsonSerializer.SerializeToUtf8Bytes(new
            {
                id,
                result = new { OperatorName = "carrier", ManufacturerModelName = "Lumia" }
            }));
            return UsbChunkResult.Success(Ids.Count == 1 ? firstWrite : length);
        }

        protected override UsbChunkResult ReadChunk(IntPtr buffer, int length, int timeoutMs)
        {
            if (!_responses.TryDequeue(out var response))
            {
                OnTimeout?.Invoke();
                return UsbChunkResult.Timeout(121);
            }

            Marshal.Copy(response, 0, buffer, response.Length);
            return UsbChunkResult.Success(response.Length);
        }

        public override int CreateHandle() => 0;
        public override int GetSerialNumber() => 0;
        public override void Reset() => throw new NotSupportedException();
        public override byte[] Read(int length) => throw new NotSupportedException();
        public override long Write(byte[] data, int length) => throw new NotSupportedException();
        public override void Dispose() { }
    }
}