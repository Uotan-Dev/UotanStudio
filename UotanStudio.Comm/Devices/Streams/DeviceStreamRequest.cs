using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// One request to hold a stream on a settled device. Several streams may be open on the same device at once; the
/// port arbitrates them so they never race on the shared session.
/// <para>在某个已稳定设备上持有一条流的请求。同一设备可同时开启多条流；端口对它们进行仲裁，使其绝不在共享会话上
/// 相互竞争。</para>
/// </summary>
public sealed record DeviceStreamRequest
{
    /// <summary>The settled device to stream from. <para>要从中取流的已稳定设备。</para></summary>
    /// <value>A settled endpoint identity. <para>已稳定的端点身份。</para></value>
    public required DeviceEndpointId Device { get; init; }

    /// <summary>Which channel to open. <para>要打开哪条通道。</para></summary>
    /// <value>One of the declared stream kinds. <para>已声明的流类型之一。</para></value>
    public required DeviceStreamKind Kind { get; init; }

    /// <summary>Service argument for <see cref="Kind"/>, such as a shell command line.
    /// <para>对应 <see cref="Kind"/> 的服务参数，例如 shell 命令行。</para></summary>
    /// <value>Free-form service text, or <see langword="null"/> for the kind's default channel.
    /// <para>自由文本服务参数；使用该类型默认通道时为 <see langword="null"/>。</para></value>
    public string? Argument { get; init; }
}