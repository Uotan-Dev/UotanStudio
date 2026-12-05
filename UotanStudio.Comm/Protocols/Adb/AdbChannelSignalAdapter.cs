using UotanStudio.Comm.Devices.Streams;

namespace UotanStudio.Comm.Protocols.Adb;

/// <summary>
/// Optional adapter that classifies ADB wire messages and shell v2 frames into channel-level signals. It is additive:
/// the existing <see cref="AdbStream"/> / <c>IAdbDeviceSession</c> facade is unchanged, and callers may use the
/// adapter only when they need channel semantics.
/// <para>将 ADB 线上消息与 shell v2 帧分类为通道级信号的可选适配器。它是增量能力：现有
/// <see cref="AdbStream"/> / <c>IAdbDeviceSession</c> 门面保持不变，调用方仅在需要通道语义时才使用它。</para>
/// </summary>
internal static class AdbChannelSignalAdapter
{
    /// <summary>Classifies an ADB wire message for one channel.
    /// <para>对某条通道上的 ADB 线上消息进行分类。</para></summary>
    /// <param name="channelId">The channel the message belongs to.<para>消息所属通道。</para></param>
    /// <param name="message">The wire message to classify.<para>要分类的线上消息。</para></param>
    /// <returns>The classified signal. <para>分类后的信号。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.
    /// <para><paramref name="message"/> 为 <see langword="null"/>。</para></exception>
    public static ChannelSignal Classify(ulong channelId, AdbMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Command switch
        {
            AdbCommand.Open or AdbCommand.Okay => new ChannelSignal(channelId, ChannelSignalKind.Command,
                ChannelSignalSource.Peer, message.Payload),
            AdbCommand.Wrte => new ChannelSignal(channelId, ChannelSignalKind.Data,
                ChannelSignalSource.Peer, message.Payload),
            AdbCommand.Clse => new ChannelSignal(channelId, ChannelSignalKind.HalfClose,
                ChannelSignalSource.Peer),
            AdbCommand.Fail => new ChannelSignal(channelId, ChannelSignalKind.Exit,
                ChannelSignalSource.Peer, message.Payload, -1),
            _ => new ChannelSignal(channelId, ChannelSignalKind.Signaling,
                ChannelSignalSource.Peer, message.Payload),
        };
    }

    /// <summary>Classifies a parsed shell v2 frame for one channel, extracting the exit status when present.
    /// <para>对某条通道上解析后的 shell v2 帧进行分类；存在退出状态时将其提取出来。</para></summary>
    /// <param name="channelId">The channel the frame belongs to.<para>帧所属通道。</para></param>
    /// <param name="frame">The parsed frame.<para>已解析的帧。</para></param>
    /// <returns>The classified signal. <para>分类后的信号。</para></returns>
    public static ChannelSignal Classify(ulong channelId, ShellFrame frame) => frame.Kind switch
    {
        ShellFrameKind.Stdout or ShellFrameKind.Stderr => new ChannelSignal(channelId, ChannelSignalKind.Data,
            ChannelSignalSource.Peer, frame.Payload),
        ShellFrameKind.Exit => new ChannelSignal(channelId, ChannelSignalKind.Exit,
            ChannelSignalSource.Peer, frame.Payload, ReadExitCode(frame.Payload)),
        ShellFrameKind.CloseStdin => new ChannelSignal(channelId, ChannelSignalKind.HalfClose,
            ChannelSignalSource.Local),
        ShellFrameKind.WindowSizeChange or ShellFrameKind.Stdin => new ChannelSignal(channelId,
            ChannelSignalKind.Signaling, ChannelSignalSource.Peer, frame.Payload),
        _ => new ChannelSignal(channelId, ChannelSignalKind.Signaling, ChannelSignalSource.Peer, frame.Payload),
    };

    /// <summary>Reads the exit status from a shell v2 exit frame payload.
    /// <para>从 shell v2 退出帧负载读取退出状态。</para></summary>
    /// <param name="payload">The exit frame payload.<para>退出帧负载。</para></param>
    /// <returns>The byte-encoded exit status, or <see langword="null"/> for an empty payload.
    /// <para>按字节编码的退出状态；负载为空时为 <see langword="null"/>。</para></returns>
    public static int? ReadExitCode(byte[]? payload) => payload is { Length: > 0 } ? payload[0] : null;
}