using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Devices.Streams;
using UotanStudio.Comm.Protocols.Adb;
using UotanStudio.Comm.Protocols.Hdc;
using Xunit;

namespace UotanStudio.Tests.Protocols;

public sealed class DeviceChannelMultiplexingTests
{
    [Fact]
    public void AdbAdapter_WireMessages_ClassifyCommandDataAndHalfClose()
    {
        var open = AdbMessaging.BuildOpen(1, "shell:echo hi");
        var write = AdbMessaging.BuildWrite(1, 2, [1, 2, 3]);
        var close = AdbMessaging.BuildClose(1, 2);

        var openSignal = AdbChannelSignalAdapter.Classify(7, open);
        var writeSignal = AdbChannelSignalAdapter.Classify(7, write);
        var closeSignal = AdbChannelSignalAdapter.Classify(7, close);

        Assert.Equal(7UL, openSignal.ChannelId);
        Assert.Equal(ChannelSignalKind.Command, openSignal.Kind);
        Assert.Equal(ChannelSignalSource.Peer, openSignal.Source);
        Assert.Equal(ChannelSignalKind.Data, writeSignal.Kind);
        Assert.Equal(new byte[] { 1, 2, 3 }, writeSignal.Payload);
        Assert.Equal(ChannelSignalKind.HalfClose, closeSignal.Kind);
        Assert.Null(closeSignal.Payload);
    }

    [Fact]
    public void AdbAdapter_FailMessage_ClassifiesAsExitWithFallbackCode()
    {
        var fail = new AdbMessage(AdbCommand.Fail, 1, 0, "permission denied"u8.ToArray());

        var signal = AdbChannelSignalAdapter.Classify(3, fail);

        Assert.Equal(ChannelSignalKind.Exit, signal.Kind);
        Assert.Equal(-1, signal.ExitCode);
        Assert.Equal("permission denied"u8.ToArray(), signal.Payload);
    }

    [Fact]
    public void AdbAdapter_ShellFrames_ClassifyStdoutStderrAndExitCode()
    {
        var stdout = new ShellFrame(ShellFrameKind.Stdout, "out"u8.ToArray());
        var stderr = new ShellFrame(ShellFrameKind.Stderr, "err"u8.ToArray());
        var exit = new ShellFrame(ShellFrameKind.Exit, [42]);
        var closeStdin = new ShellFrame(ShellFrameKind.CloseStdin, []);
        var resize = new ShellFrame(ShellFrameKind.WindowSizeChange, [80, 24]);

        Assert.Equal(ChannelSignalKind.Data, AdbChannelSignalAdapter.Classify(9, stdout).Kind);
        Assert.Equal("out"u8.ToArray(), AdbChannelSignalAdapter.Classify(9, stdout).Payload);
        Assert.Equal("err"u8.ToArray(), AdbChannelSignalAdapter.Classify(9, stderr).Payload);

        var exitSignal = AdbChannelSignalAdapter.Classify(9, exit);
        Assert.Equal(ChannelSignalKind.Exit, exitSignal.Kind);
        Assert.Equal(42, exitSignal.ExitCode);

        var closeSignal = AdbChannelSignalAdapter.Classify(9, closeStdin);
        Assert.Equal(ChannelSignalKind.HalfClose, closeSignal.Kind);
        Assert.Equal(ChannelSignalSource.Local, closeSignal.Source);
        Assert.Equal(ChannelSignalKind.Signaling, AdbChannelSignalAdapter.Classify(9, resize).Kind);
    }

    [Fact]
    public void AdbAdapter_EmptyExitFrame_ReportsNullExitCode()
    {
        var signal = AdbChannelSignalAdapter.Classify(1, new ShellFrame(ShellFrameKind.Exit, []));

        Assert.Equal(ChannelSignalKind.Exit, signal.Kind);
        Assert.Null(signal.ExitCode);
    }

    [Fact]
    public void HdcAdapter_Messages_ClassifyCommandDataHalfCloseAndSignaling()
    {
        var init = new HdcMessage(HdcCommand.ShellInit, 11, 1, "pwd"u8.ToArray());
        var data = new HdcMessage(HdcCommand.ShellData, 11, 1, "home"u8.ToArray());
        var close = new HdcMessage(HdcCommand.ChannelClose, 11, 1);
        var keepalive = new HdcMessage(HdcCommand.EnableKeepalive, 11, 1);

        Assert.Equal(ChannelSignalKind.Command, HdcChannelSignalAdapter.Classify(11, init).Kind);
        var dataSignal = HdcChannelSignalAdapter.Classify(11, data);
        Assert.Equal(ChannelSignalKind.Data, dataSignal.Kind);
        Assert.Equal("home"u8.ToArray(), dataSignal.Payload);
        Assert.Equal(ChannelSignalKind.HalfClose, HdcChannelSignalAdapter.Classify(11, close).Kind);
        Assert.Equal(ChannelSignalKind.Signaling, HdcChannelSignalAdapter.Classify(11, keepalive).Kind);
        Assert.Equal(11UL, dataSignal.ChannelId);
    }

    [Fact]
    public void HdcAdapter_ExitCode_ParsesPayloadAndFallsBackWhenAbsent()
    {
        Assert.Equal(137, HdcChannelSignalAdapter.ReadExitCode(
            new HdcMessage(HdcCommand.ChannelClose, 1, 1, "137"u8.ToArray())));
        Assert.Null(HdcChannelSignalAdapter.ReadExitCode(
            new HdcMessage(HdcCommand.ChannelClose, 1, 1)));
        Assert.Null(HdcChannelSignalAdapter.ReadExitCode(
            new HdcMessage(HdcCommand.ChannelClose, 1, 1, "not-a-number"u8.ToArray())));
    }

    [Fact]
    public void FlowWindow_Reservations_RespectCeilingAndReleaseFreesCapacity()
    {
        var window = new DeviceChannelFlowWindow(10);

        Assert.True(window.TryReserve(6));
        Assert.Equal(6, window.OutstandingBytes);
        Assert.False(window.TryReserve(5));
        Assert.Equal(6, window.OutstandingBytes);
        Assert.True(window.TryReserve(4));
        Assert.False(window.TryReserve(1));

        window.Release(4);
        Assert.True(window.TryReserve(4));
        window.Reset();
        Assert.Equal(0, window.OutstandingBytes);
        Assert.True(window.TryReserve(10));
    }

    [Fact]
    public void FakeChannel_HalfClose_IsIdempotentAndPreservesReads()
    {
        var channel = new FakeDeviceChannel(5, 64);
        channel.Enqueue(new ChannelSignal(5, ChannelSignalKind.Data, ChannelSignalSource.Peer, "tail"u8.ToArray()));

        Assert.False(channel.IsHalfClosed);
        Assert.True(channel.RequestHalfClose());
        Assert.True(channel.IsHalfClosed);
        Assert.False(channel.RequestHalfClose());
        Assert.True(channel.TryReadSignal(0, TestContext.Current.CancellationToken, out var signal));
        Assert.Equal(ChannelSignalKind.Data, signal.Kind);
        Assert.Equal("tail"u8.ToArray(), signal.Payload);
        Assert.False(channel.TryReadSignal(0, TestContext.Current.CancellationToken, out _));
    }

    [Fact]
    public void FakeChannel_ExitSignalAndFlowWindow_PassThrough()
    {
        var channel = new FakeDeviceChannel(8, 4);
        Assert.True(channel.Window.TryReserve(4));
        Assert.False(channel.Window.TryReserve(1));
        channel.Enqueue(new ChannelSignal(8, ChannelSignalKind.Exit, ChannelSignalSource.Peer, null, 23));
        channel.Window.Reset();

        Assert.True(channel.TryReadSignal(0, TestContext.Current.CancellationToken, out var signal));
        Assert.Equal(ChannelSignalKind.Exit, signal.Kind);
        Assert.Equal(23, signal.ExitCode);
        Assert.Equal(0, channel.Window.OutstandingBytes);
        Assert.Equal(8UL, channel.ChannelId);
        Assert.Equal(4, channel.FlowWindowBytes);
    }

    private sealed class FakeDeviceChannel(ulong channelId, int flowWindowBytes) : IDeviceChannel
    {
        private readonly Queue<ChannelSignal> _signals = new();

        public ulong ChannelId { get; } = channelId;

        public DeviceEndpointId Device { get; } = new("adb", "usb", "serial-1");

        public int FlowWindowBytes { get; } = flowWindowBytes;

        public bool IsHalfClosed { get; private set; }

        public DeviceChannelFlowWindow Window { get; } = new(flowWindowBytes);

        public bool RequestHalfClose()
        {
            if (IsHalfClosed)
            {
                return false;
            }

            IsHalfClosed = true;
            return true;
        }

        public void Enqueue(ChannelSignal signal) => _signals.Enqueue(signal);

        public bool TryReadSignal(int timeoutMs, CancellationToken cancellationToken, out ChannelSignal signal)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return _signals.TryDequeue(out signal);
        }
    }
}