using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Operations;
using UotanStudio.Comm.Devices.Services;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class SunxiPartitionPreflightTests
{
    [Fact]
    public async Task ReadSunxiPartitionsAsync_LaterPartitionOverflows_RejectsBeforeDeviceLookup()
    {
        var opener = new RejectingOpener();
        await using var controller = new DeviceController([], opener, []);
        SunxiPartitionReadRequest[] requests =
        [
            new("first", 0, 512, Path.Combine(Path.GetTempPath(), "first.img")),
            new("overflow", uint.MaxValue, 1024, Path.Combine(Path.GetTempPath(), "overflow.img"))
        ];

        await Assert.ThrowsAsync<OverflowException>(() => controller.ReadSunxiPartitionsAsync(
            "offline", requests, null, TestContext.Current.CancellationToken));

        Assert.False(opener.Opened);
    }

    private sealed class RejectingOpener : IDeviceTransportOpener
    {
        public bool Opened { get; private set; }

        public Task<IAsyncDisposable> OpenAsync(DeviceEndpoint endpoint, CancellationToken cancellationToken)
        {
            Opened = true;
            throw new InvalidOperationException("Unexpected device access.");
        }
    }
}