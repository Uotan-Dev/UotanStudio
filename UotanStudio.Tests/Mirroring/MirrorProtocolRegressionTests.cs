using UotanStudio.Mirroring;
using Xunit;

namespace UotanStudio.Tests.Mirroring;

public sealed class MirrorProtocolRegressionTests
{
    private static byte[] Greeting()
    {
        var data = new byte[65];
        "Test device"u8.CopyTo(data.AsSpan(1));
        return data;
    }

    private static MemoryStream VideoStream() => new([
        .. Greeting(), .. "h264"u8,
        0x80, 0, 0, 0, 0, 0, 5, 0, 0, 0, 2, 0xD0,
        0, 0, 0, 0, 0, 0, 0, 7, 0, 0, 0, 1, 0xAB]);

    private static MemoryStream ControlStream() => new([1, 0, 0, 0, 0, 0, 0, 0, 42]);

    [Fact]
    public void Connect_OptionalAudioDisabled_KeepsVideoAndControlUsable()
    {
        using var video = VideoStream();
        using var audio = new MemoryStream([0, 0, 0, 0]);
        using var control = ControlStream();
        var sockets = new Queue<Stream>([video, audio, control]);
        using var client = new ScrcpyClient(_ => sockets.Dequeue(), new ScrcpyServerOptions { Audio = true });

        client.Connect();

        Assert.Empty(sockets);
        Assert.True(client.AudioDisabledByServer);
        Assert.False(audio.CanRead);
        Assert.Null(client.AudioMetadata);
        Assert.Throws<InvalidOperationException>(() => client.ReadAudioFrame(100));
        Assert.Equal(new ScrcpyVideoMetadata(0x68323634, 1280, 720), client.VideoMetadata);
        using var frame = client.ReadFrame(100);
        Assert.NotNull(frame);
        Assert.Equal(7L, frame.Pts);
        Assert.Equal(1, frame.PayloadLength);
        Assert.Equal((byte)0xAB, frame.Data[0]);
        Assert.Equal(new ScrcpyDeviceMessage(1, AckSequence: 42), client.TryReadDeviceMessage());
    }

    [Fact]
    public void Connect_AudioConfigurationError_ClosesAllChannels()
    {
        using var video = VideoStream();
        using var audio = new MemoryStream([0, 0, 0, 1]);
        using var control = ControlStream();
        var sockets = new Queue<Stream>([video, audio, control]);
        using var client = new ScrcpyClient(_ => sockets.Dequeue(), new ScrcpyServerOptions { Audio = true });

        var error = Assert.Throws<InvalidDataException>(() => client.Connect());

        Assert.Contains("audio stream configuration error", error.Message, StringComparison.Ordinal);
        Assert.False(video.CanRead);
        Assert.False(audio.CanRead);
        Assert.False(control.CanRead);
        Assert.False(client.IsControlConnected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Connect_WithoutVideo_ReceivesGreetingOnAudioAndPreservesFirstFrame(bool withControl)
    {
        using var audio = new MemoryStream([.. Greeting(), .. "opus"u8,
            0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 1, 0x67]);
        using var control = ControlStream();
        var options = new ScrcpyServerOptions { Video = false, Audio = true, Control = withControl };
        var opens = 0;
        using var client = new ScrcpyClient(_ =>
        {
            if (++opens == 1)
            {
                return audio;
            }

            Assert.Equal(1L, audio.Position);
            return control;
        }, options);

        client.Connect();

        Assert.Equal(withControl ? 2 : 1, opens);
        Assert.Equal("Test device", client.DeviceName);
        Assert.Null(client.VideoMetadata);
        Assert.Equal(0, client.SessionEpoch);
        Assert.Equal(new ScrcpyAudioMetadata(0x6F707573), client.AudioMetadata);
        Assert.False(client.AudioDisabledByServer);
        using var frame = client.ReadAudioFrame(100);
        Assert.NotNull(frame);
        Assert.Equal(5L, frame.Pts);
        Assert.Equal(1, frame.PayloadLength);
        Assert.Equal((byte)0x67, frame.Data[0]);
        Assert.Equal(withControl, client.IsControlConnected);
        if (withControl)
        {
            Assert.Equal(new ScrcpyDeviceMessage(1, AckSequence: 42), client.TryReadDeviceMessage());
        }
    }

    [Fact]
    public void Connect_ControlOnly_ConsumesGreetingBeforeControlMessage()
    {
        using var control = new MemoryStream([.. Greeting(), 0, 0, 0, 0, 2, .. "ok"u8]);
        var sockets = new Queue<Stream>([control]);
        using var client = new ScrcpyClient(_ => sockets.Dequeue(), new ScrcpyServerOptions { Video = false });

        client.Connect();

        Assert.Equal("Test device", client.DeviceName);
        Assert.Null(client.VideoMetadata);
        Assert.Null(client.AudioMetadata);
        Assert.Equal(new ScrcpyDeviceMessage(0, "ok"), client.TryReadDeviceMessage());
    }

    [Fact]
    public void Connect_NoMetadataOrDummyByte_LeavesFirstAudioPacketUntouched()
    {
        using var audio = new MemoryStream([0, 0, 0, 0, 0, 0, 0, 8, 0, 0, 0, 1, 0x72]);
        using var client = new ScrcpyClient(_ => audio, new ScrcpyServerOptions
        {
            Video = false,
            Audio = true,
            Control = false,
            SendDummyByte = false,
            SendDeviceMeta = false,
            SendStreamMeta = false
        });

        client.Connect();

        Assert.Equal(0L, audio.Position);
        Assert.Null(client.AudioMetadata);
        using var frame = client.ReadAudioFrame(100);
        Assert.NotNull(frame);
        Assert.Equal(8L, frame.Pts);
        Assert.Equal((byte)0x72, frame.Data[0]);
    }

    [Fact]
    public void Connect_AudioDisabledWithoutVideo_RejectsMissingRequiredAudio()
    {
        using var audio = new MemoryStream([.. Greeting(), 0, 0, 0, 0]);
        var options = new ScrcpyServerOptions { Video = false, Audio = true, Control = false };
        using var client = new ScrcpyClient(_ => audio, options);

        var error = Assert.Throws<InvalidDataException>(() => client.Connect());

        Assert.Contains("disabled the audio stream", error.Message, StringComparison.Ordinal);
        Assert.False(audio.CanRead);
    }

    [Fact]
    public void Connect_InvalidFirstAudioDummy_RejectsBeforeOpeningControl()
    {
        using var audio = new MemoryStream([1]);
        var sockets = new Queue<Stream>([audio]);
        var options = new ScrcpyServerOptions { Video = false, Audio = true };
        using var client = new ScrcpyClient(_ => sockets.Dequeue(), options);

        Assert.Throws<InvalidDataException>(() => client.Connect());

        Assert.False(audio.CanRead);
        Assert.False(client.IsControlConnected);
    }

    [Fact]
    public void Connect_NoEnabledChannels_RejectsBeforeLaunchOrOpen()
    {
        var options = new ScrcpyServerOptions { Video = false, Audio = false, Control = false };
        using var client = new ScrcpyClient(_ => throw new InvalidDataException("Unexpected socket"), options);

        Assert.Throws<InvalidOperationException>(() => options.BuildArguments());
        Assert.Throws<InvalidOperationException>(() => client.Connect());
    }
}