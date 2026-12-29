using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.BringUp;
using UotanStudio.Comm.Devices.Services;
using UotanStudio.Comm.Devices.Services.DriverArbitration;
using UotanStudio.Comm.Transports.Serial;
using UotanStudio.Comm.Transports.Usb.Backend.Linux;
using Xunit;

namespace UotanStudio.Tests.Devices;

public sealed class DownloadTransportTests
{
    private static readonly UsbEndpointDetails Usb = new(UsbApiKind.Native, "device", 0x0E8D, 0x2000, 10, 0, 0);
    private static readonly DownloadDriverEvidence Bound = new()
    {
        InstanceIdentity = "device-a",
        Decision = DownloadDriverRoute.Serial,
        EvidenceLevel = DownloadDriverEvidenceLevel.PortResolved,
        CandidatePorts = ["COM7"],
        PortName = "COM7"
    };

    private static readonly DownloadDriverEvidence Waiting = Bound with
    {
        Decision = DownloadDriverRoute.FailClosed,
        EvidenceLevel = DownloadDriverEvidenceLevel.BindingObserved,
        CandidatePorts = [],
        PortName = null
    };

    [Theory]
    [InlineData("ttyACM0", "ttyACM0", "/dev/ttyACM0")]
    [InlineData("/dev/ttyUSB2", "ttyUSB2", "/dev/ttyUSB2")]
    [InlineData("ttyACM0", "ttyACM1", null)]
    [InlineData("/dev/../ttyACM0", "ttyACM0", null)]
    [InlineData("/dev/sda", "sda", null)]
    [InlineData("ttyUSB/../../sda", "ttyUSB/../../sda", null)]
    public void ParseDeviceName_RequiresExactTtyLeaf(string name, string tty, string? expected)
        => Assert.Equal(expected, LinuxDriverBindingProbe.ParseDeviceName(name, tty));

    [Fact]
    public async Task ResolveAsync_LateBindingThenBusy_RechecksOwnershipAndReleasesFailedTransport()
    {
        var arbiter = new Script(Waiting, Bound, Bound, Bound);
        var attempts = new List<SerialTransport>();
        var result = await DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, port =>
            {
                attempts.Add(port);
                if (attempts.Count == 1)
                {
                    throw new IOException("busy");
                }
            });
        using var lease = result.Serial;
        Assert.Equal(DownloadDriverRoute.Serial, result.Evidence.Decision);
        Assert.Equal(4, arbiter.Calls);
        Assert.Equal(2, attempts.Count);
        Assert.Throws<ObjectDisposedException>(() => attempts[0].GetStream());
        Assert.Same(attempts[1], lease);
        Assert.Equal("COM7", lease!.PortName);
        Assert.Equal(115200, lease.BaudRate);
    }

    [Fact]
    public async Task ResolveAsync_AmbiguousPorts_NeverOpensOrGuesses()
    {
        var arbiter = new Script(Waiting with
        {
            EvidenceLevel = DownloadDriverEvidenceLevel.Ambiguous,
            CandidatePorts = ["COM7", "COM8"]
        });
        var result = await DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, _ => throw new InvalidOperationException("Unexpected open"));
        Assert.Equal(DownloadDriverRoute.FailClosed, result.Evidence.Decision);
        Assert.Null(result.Serial);
        Assert.Equal(1, arbiter.Calls);
    }

    [Fact]
    public async Task ResolveAsync_PortStillBusy_NeverFallsBackToUsb()
    {
        var arbiter = new Script(Bound, Bound, Bound, Bound);
        var attempts = new List<SerialTransport>();
        var error = await Assert.ThrowsAsync<SerialPortUnavailableException>(() =>
            DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200, TestContext.Current.CancellationToken, port =>
            {
                attempts.Add(port);
                throw new InvalidOperationException("busy", new UnauthorizedAccessException());
            }));
        Assert.IsType<UnauthorizedAccessException>(error.InnerException);
        Assert.Contains("COM7", error.Message);
        Assert.Equal(4, attempts.Count);
        Assert.All(attempts, port => Assert.Throws<ObjectDisposedException>(() => port.GetStream()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolveAsync_PortReassignedBeforeRetryOrDuringOpen_DropsStaleHandle(bool busy)
    {
        var arbiter = new Script(Bound, Bound with { InstanceIdentity = "device-b" });
        var attempts = new List<SerialTransport>();
        await Assert.ThrowsAsync<IOException>(() => DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, port =>
            {
                attempts.Add(port);
                if (busy)
                {
                    throw new IOException("busy");
                }
            }));
        Assert.Throws<ObjectDisposedException>(() => Assert.Single(attempts).GetStream());
    }

    [Fact]
    public async Task ResolveAsync_BindingLostWhileWaiting_DoesNotBecomeNative()
    {
        var arbiter = new Script(Waiting, Waiting with { Decision = DownloadDriverRoute.Usb });
        await Assert.ThrowsAsync<IOException>(() => DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, _ => throw new InvalidOperationException("Unexpected open")));
        Assert.Equal(2, arbiter.Calls);
    }

    [Fact]
    public async Task TryOpenAsync_CancelDuringBackoff_NoSecondAttempt()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var calls = 0;
        var operation = DownloadSerialPortLease.TryOpenAsync("COM7", cancellation.Token, connect: _ =>
        {
            calls++;
            throw new IOException("busy");
        });
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task TryOpenAsync_CancelAfterOpen_ReleasesTransport()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        SerialTransport? opened = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DownloadSerialPortLease.TryOpenAsync("COM7",
            cancellation.Token, connect: port =>
            {
                opened = port;
                cancellation.Cancel();
            }));
        Assert.NotNull(opened);
        Assert.Throws<ObjectDisposedException>(() => opened.GetStream());
    }

    [Fact]
    public async Task ResolveAsync_InvalidLinePolicy_FailsBeforeConnect()
    {
        var arbiter = new Script(Bound);
        await Assert.ThrowsAsync<NotSupportedException>(() => DownloadSerialPortLease.ResolveAsync(arbiter, "hisi",
            Usb, 9600, TestContext.Current.CancellationToken, _ => throw new InvalidOperationException("Unexpected open")));
        Assert.Equal(1, arbiter.Calls);
    }

    [Fact]
    public async Task BringUpAsync_UsbOnlyPolicy_RejectsExplicitSerialBeforeOpen()
    {
        using var controller = DeviceControllerFactory.CreateForDirectSerial();
        await Assert.ThrowsAsync<NotSupportedException>(() => controller.BringUpAsync(new DeviceBringUpSignal
        {
            Kind = DeviceArrivalKind.SerialPort,
            Address = "not-a-port",
            ProtocolToken = "sunxi"
        }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResolveAsync_NativeRetrySeesDifferentDevice_RejectsBeforeOpeningPort()
    {
        var arbiter = new Script(Bound);
        await Assert.ThrowsAsync<IOException>(() => DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, _ => throw new InvalidOperationException("Unexpected open"),
            expectedInstance: "device-b"));
        Assert.Equal(1, arbiter.Calls);
    }

    [Fact]
    public async Task ResolveAsync_PortNumberChangesDuringOpen_RefusesReassignedPort()
    {
        var arbiter = new Script(Bound, Bound with { PortName = "COM8", CandidatePorts = ["COM8"] });
        SerialTransport? opened = null;
        await Assert.ThrowsAsync<IOException>(() => DownloadSerialPortLease.ResolveAsync(arbiter, "mtk", Usb, 115200,
            TestContext.Current.CancellationToken, port => opened = port));
        Assert.NotNull(opened);
        Assert.Throws<ObjectDisposedException>(() => opened.GetStream());
    }

    private sealed class Script(params DownloadDriverEvidence[] sequence) : IDownloadDriverArbiter
    {
        internal int Calls { get; private set; }

        public DownloadDriverEvidence Arbitrate(string? protocol, UsbEndpointDetails usb, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return sequence[Calls++];
        }
    }
}