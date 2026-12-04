using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Streams;

/// <summary>
/// What a protocol lets a caller stream, declared as data so the stream port never branches on a protocol name.
/// <para>协议允许调用方流式取用的内容，以数据声明，使流端口绝不对协议名分支。</para>
/// </summary>
/// <param name="Kinds">Stream kinds the protocol supports. <para>协议支持的流类型。</para></param>
/// <param name="MaxConcurrent">Upper bound on simultaneously open streams; zero means streams are unsupported.
/// <para>同时开启的流数量上限；零表示不支持流。</para></param>
/// <param name="SupportsPty">Whether a shell stream may request a pseudo-terminal.
/// <para>shell 流是否可以请求伪终端。</para></param>
/// <param name="AllowsCommandsDuringStream">Whether commands may run while a stream is open on the same device.
/// <para>同一设备上有流开启时是否允许执行指令。</para></param>
public sealed record DeviceStreamCapability(
    IReadOnlySet<DeviceStreamKind> Kinds,
    int MaxConcurrent,
    bool SupportsPty,
    bool AllowsCommandsDuringStream)
{
    /// <summary>A protocol with no streaming support. <para>不支持流的协议。</para></summary>
    public static DeviceStreamCapability None { get; } =
        new(new HashSet<DeviceStreamKind>(), 0, false, true);

    private static readonly IReadOnlySet<DeviceStreamKind> HdcKinds = new HashSet<DeviceStreamKind>
    {
        DeviceStreamKind.Shell,
        DeviceStreamKind.Logcat,
    };

    private static readonly IReadOnlySet<DeviceStreamKind> AdbKinds = new HashSet<DeviceStreamKind>
    {
        DeviceStreamKind.Shell,
        DeviceStreamKind.Logcat,
        DeviceStreamKind.FileTransfer,
        DeviceStreamKind.ScrcpyHandoff,
    };

    /// <summary>Resolves the capability of one session kind. <para>解析某个会话类型的能力。</para></summary>
    /// <param name="kind">Session kind to describe. <para>要描述的会话类型。</para></param>
    /// <returns>The capability, or <see cref="None"/> for a kind that cannot stream.
    /// <para>该能力；不能取流的类型返回 <see cref="None"/>。</para></returns>
    public static DeviceStreamCapability For(DeviceSessionKind kind) => kind switch
    {
        DeviceSessionKind.Adb => new DeviceStreamCapability(AdbKinds, 8, true, true),
        DeviceSessionKind.Hdc => new DeviceStreamCapability(HdcKinds, 8, false, true),
        _ => None,
    };
}