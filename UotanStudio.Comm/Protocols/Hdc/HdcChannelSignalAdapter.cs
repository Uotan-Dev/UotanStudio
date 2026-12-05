using System.Text;
using UotanStudio.Comm.Devices.Streams;

namespace UotanStudio.Comm.Protocols.Hdc;

/// <summary>
/// Optional adapter that classifies HDC task-channel messages into channel-level signals. It is additive: the
/// existing <see cref="HdcStream"/> / <see cref="IHdcTaskChannel"/> facade is unchanged, and callers may use the
/// adapter only when they need channel semantics. Native command bytes are never flattened into a byte stream.
/// <para>将 HDC 任务通道消息分类为通道级信号的可选适配器。它是增量能力：现有
/// <see cref="HdcStream"/> / <see cref="IHdcTaskChannel"/> 门面保持不变，调用方仅在需要通道语义时才使用它。
/// 原生命令字节不会被摊平为裸字节流。</para>
/// </summary>
internal static class HdcChannelSignalAdapter
{
    /// <summary>Classifies an HDC message for one channel.
    /// <para>对某条通道上的 HDC 消息进行分类。</para></summary>
    /// <param name="channelId">The channel the message belongs to.<para>消息所属通道。</para></param>
    /// <param name="message">The message to classify.<para>要分类的消息。</para></param>
    /// <returns>The classified signal. <para>分类后的信号。</para></returns>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <see langword="null"/>.
    /// <para><paramref name="message"/> 为 <see langword="null"/>。</para></exception>
    public static ChannelSignal Classify(ulong channelId, HdcMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return message.Command switch
        {
            HdcCommand.ShellInit or HdcCommand.ServiceStart or HdcCommand.WakeupSlaveTask =>
                new ChannelSignal(channelId, ChannelSignalKind.Command, ChannelSignalSource.Peer, message.Payload),
            HdcCommand.ShellData or HdcCommand.UnityExecute or HdcCommand.UnityExecuteEx or
                HdcCommand.ForwardData or HdcCommand.UnityHilog =>
                new ChannelSignal(channelId, ChannelSignalKind.Data, ChannelSignalSource.Peer, message.Payload),
            HdcCommand.ChannelClose => new ChannelSignal(channelId, ChannelSignalKind.HalfClose,
                ChannelSignalSource.Peer),
            _ => new ChannelSignal(channelId, ChannelSignalKind.Signaling,
                ChannelSignalSource.Peer, message.Payload),
        };
    }

    /// <summary>
    /// Reads an exit status from a channel-close payload. HDC shell channels carry no explicit process exit code, so
    /// a plain close reports <see langword="null"/> and the caller keeps its existing <c>-1</c> fallback.
    /// <para>从通道关闭负载读取退出状态。HDC shell 通道不携带显式进程退出码，因此普通关闭返回
    /// <see langword="null"/>，调用方沿用现有的 <c>-1</c> 回退值。</para>
    /// </summary>
    /// <param name="message">The exit-bearing message, if any.<para>可能携带退出状态的消息。</para></param>
    /// <returns>The parsed exit status, or <see langword="null"/> when the channel exposes none.
    /// <para>解析出的退出状态；通道不提供时返回 <see langword="null"/>。</para></returns>
    public static int? ReadExitCode(HdcMessage? message)
    {
        if (message?.Payload is not { Length: > 0 } payload)
        {
            return null;
        }

        var text = Encoding.UTF8.GetString(payload);
        if (int.TryParse(text, out var exitCode))
        {
            return exitCode;
        }

        return null;
    }
}