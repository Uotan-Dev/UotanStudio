namespace UotanStudio.Mirroring;

internal enum OhscrcpyKeyAction
{
    /// <summary>Press the key down. <para>按下按键。</para></summary>
    Down,
    /// <summary>Release the key. <para>释放按键。</para></summary>
    Up,
    /// <summary>Press and release the key in one command. <para>用一条命令完成按下与释放。</para></summary>
    Press,
}

/// <summary>Kind of one action produced by the ADB-to-HDC control translation.
/// <para>投屏 到 HDC 控制翻译产生的一个动作类型。</para>
/// </summary>
public enum OhscrcpyControlActionKind
{
    /// <summary>No action; the message is unsupported. <para>无动作；该消息不受支持。</para></summary>
    None,
    /// <summary>One gesture API call. <para>一次手势 API 调用。</para></summary>
    Gesture,
    /// <summary>One wheel-up axis step. <para>一次向上滚轮轴步进。</para></summary>
    ScrollUp,
    /// <summary>One wheel-down axis step. <para>一次向下滚轮轴步进。</para></summary>
    ScrollDown,
    /// <summary>Press one key down. <para>按下一个键。</para></summary>
    KeyDown,
    /// <summary>Release one key. <para>释放一个键。</para></summary>
    KeyUp,
    /// <summary>Press and release one key. <para>按下并释放一个键。</para></summary>
    KeyPress,
    /// <summary>Inject UTF-8 text. <para>注入 UTF-8 文本。</para></summary>
    Text,
    /// <summary>Ask the device for a new key frame. <para>请求设备产生新的关键帧。</para></summary>
    RequestKeyFrame,
    /// <summary>Press and release two keys together as one chord. <para>把两个键作为一次组合键同时按下并释放。</para></summary>
    KeyChord,
}

/// <summary>One translated control action with its coordinates, key code or text.
/// <para>一个已翻译的控制动作及其坐标、键码或文本。</para>
/// </summary>
/// <param name="Kind">Action kind. <para>动作类型。</para></param>
/// <param name="X">Display X for gestures. <para>手势的显示坐标 X。</para></param>
/// <param name="Y">Display Y for gestures. <para>手势的显示坐标 Y。</para></param>
/// <param name="KeyCode">HDC key code for key actions, or the modifier of a chord.
/// <para>按键动作的 HDC 键码；组合键动作时为修饰键。</para></param>
/// <param name="Text">UTF-8 text for text actions. <para>文本动作的 UTF-8 文本。</para></param>
/// <param name="Gesture">Gesture API name for gesture actions. <para>手势动作的 API 名称。</para></param>
/// <param name="SecondaryKeyCode">Chord partner of <paramref name="KeyCode"/>; zero for other actions.
/// <para><paramref name="KeyCode"/> 的组合键配对键；其它动作为零。</para></param>
public readonly record struct OhscrcpyControlAction(
    OhscrcpyControlActionKind Kind,
    int X = 0,
    int Y = 0,
    int KeyCode = 0,
    string Text = "",
    string Gesture = "",
    int SecondaryKeyCode = 0);

internal interface IOhscrcpyControlChannel : IDisposable
{
    /// <summary>Whether the JSON control socket is connected. <para>JSON 控制 socket 是否已连接。</para></summary>
    bool IsConnected { get; }

    /// <summary>Logical display width reported by the control handshake, or zero when unknown.
    /// <para>控制握手报告的逻辑显示宽度；未知时为零。</para></summary>
    int DisplayWidth { get; }

    /// <summary>Logical display height reported by the control handshake, or zero when unknown.
    /// <para>控制握手报告的逻辑显示高度；未知时为零。</para></summary>
    int DisplayHeight { get; }

    /// <summary>Opens the forwarded socket and completes the display-size handshake.
    /// <para>打开已转发的 socket 并完成显示尺寸握手。</para></summary>
    void Connect();

    /// <summary>Queues one gesture API call with raw display coordinates.
    /// <para>按原始显示坐标排队一次手势 API 调用。</para></summary>
    void SendGesture(string api, int x, int y);

    /// <summary>Queues one wheel step as an axis gesture followed by a stop.
    /// <para>把一次滚轮步进排队为轴手势加停止。</para></summary>
    void SendScroll(bool up, int x, int y);

    /// <summary>Queues one HDC key action through <c>uinput</c>.
    /// <para>经 <c>uinput</c> 排队一次 HDC 按键动作。</para></summary>
    void SendKey(int keyCode, OhscrcpyKeyAction action);

    /// <summary>Queues one two-key chord through <c>uinput</c>: both keys go down and come back up in one command.
    /// <para>经 <c>uinput</c> 排队一次双键组合：两个键在同一条命令中按下并抬起。</para></summary>
    /// <param name="modifierKeyCode">Chord modifier, sent first. <para>组合键的修饰键，最先发送。</para></param>
    /// <param name="keyCode">Chord key released after the modifier. <para>在修饰键之后释放的组合键按键。</para></param>
    void SendKeyChord(int modifierKeyCode, int keyCode);

    /// <summary>Queues one UTF-8 text injection through <c>uinput</c>.
    /// <para>经 <c>uinput</c> 排队一次 UTF-8 文本注入。</para></summary>
    void SendText(string text);

    /// <summary>Writes text to the device clipboard, trying Hypium RPC first and falling back to shell text
    /// injection when no Hypium clipboard API is available.
    /// <para>把文本写入设备剪贴板：优先尝试 Hypium RPC，没有可用的 Hypium 剪贴板 API 时回退到 shell 文本注入。</para></summary>
    /// <param name="text">Clipboard text; its UTF-8 encoding must fit
    /// <see cref="OhscrcpyConstants.MaximumSetClipboardLength"/> bytes.
    /// <para>剪贴板文本；其 UTF-8 编码必须不超过 <see cref="OhscrcpyConstants.MaximumSetClipboardLength"/> 字节。</para></param>
    /// <param name="paste">Whether the device should also paste the text into the focused field.
    /// <para>设备是否同时把文本粘贴到焦点输入框。</para></param>
    /// <returns>The path that handled the request, or <see cref="OhscrcpyClipboardMethod.None"/> when the channel is
    /// unavailable or every path failed.
    /// <para>处理该请求的路径；通道不可用或全部路径失败时为 <see cref="OhscrcpyClipboardMethod.None"/>。</para></returns>
    OhscrcpyClipboardMethod SetClipboard(string text, bool paste);

    /// <summary>Reads the device clipboard through Hypium RPC. There is no shell equivalent for reading, so an
    /// unavailable Hypium API is reported as unsupported rather than answered with invented text.
    /// <para>经 Hypium RPC 读取设备剪贴板。读取没有 shell 对应物，因此 Hypium API 不可用时如实上报不支持，
    /// 不会用编造的文本作答。</para></summary>
    /// <returns>The clipboard text and the path that produced it, or <see langword="null"/> when no Hypium
    /// clipboard read API is available or the read failed.
    /// <para>剪贴板文本及产生它的路径；没有可用的 Hypium 剪贴板读取 API 或读取失败时为 <see langword="null"/>。</para></returns>
    OhscrcpyClipboardReadResult? TryReadClipboard();
}

internal enum OhscrcpyClipboardMethod
{
    /// <summary>No path handled the operation. <para>没有任何路径处理该操作。</para></summary>
    None,
    /// <summary>A Hypium <c>callHypiumApi</c> clipboard API accepted the operation.
    /// <para>某个 Hypium <c>callHypiumApi</c> 剪贴板 API 接受了该操作。</para></summary>
    Hypium,
    /// <summary>Shell text injection handled a write; the system clipboard itself was not modified.
    /// <para>shell 文本注入处理了写入；系统剪贴板本身没有被修改。</para></summary>
    Shell,
}

internal sealed record OhscrcpyClipboardReadResult(string Text, OhscrcpyClipboardMethod Method);

/// <summary>Capture parameters passed to the pushed device library.
/// <para>传给推送设备库的采集参数。</para>
/// </summary>
/// <param name="FrameRate">Encoder frame rate, 1 through 120. <para>编码帧率，1 至 120。</para></param>
/// <param name="BitRate">Target bitrate in bits per second, 1 through 50 Mbps.
/// <para>目标码率（比特/秒），1 至 50 Mbps。</para></param>
/// <param name="KeyFrameIntervalMs">Interval between forced key frames, in milliseconds.
/// <para>强制关键帧之间的间隔（毫秒）。</para></param>
public sealed record OhscrcpyLaunchOptions(
    int FrameRate = OhscrcpyConstants.DefaultFrameRate,
    int BitRate = OhscrcpyConstants.DefaultBitRate,
    int KeyFrameIntervalMs = OhscrcpyConstants.DefaultKeyFrameIntervalMs)
{
    internal void Validate()
    {
        if (FrameRate is < OhscrcpyConstants.MinimumFrameRate or > OhscrcpyConstants.MaximumFrameRate)
        {
            throw new ArgumentOutOfRangeException(nameof(FrameRate));
        }

        if (BitRate is < OhscrcpyConstants.MinimumBitRate or > OhscrcpyConstants.MaximumBitRate)
        {
            throw new ArgumentOutOfRangeException(nameof(BitRate));
        }

        if (KeyFrameIntervalMs is < 100 or > 60_000)
        {
            throw new ArgumentOutOfRangeException(nameof(KeyFrameIntervalMs));
        }
    }
}

internal sealed record UiTestDeviceInfo(Version UiTestVersion, string Architecture, string Model)
{
    internal bool UsesUnixVideoSocket => UiTestVersion > OhscrcpyConstants.UnixSocketMinimumVersion;

    internal string ControlAgentFileName => OhscrcpyServerManager.SelectControlAgent(UiTestVersion, Architecture);

    internal Version ControlAgentVersion => OhscrcpyServerManager.ParseControlAgentVersion(ControlAgentFileName);

    internal bool UsesUnixControlSocket =>
        ControlAgentVersion >= OhscrcpyConstants.UnixControlAgentMinimumVersion;

    internal string VideoEndpoint => UsesUnixVideoSocket
        ? OhscrcpyConstants.UnixVideoEndpoint
        : OhscrcpyConstants.LegacyVideoEndpoint;

    internal string ControlEndpoint => UsesUnixControlSocket
        ? OhscrcpyConstants.UnixControlEndpoint
        : OhscrcpyConstants.LegacyControlEndpoint;
}

internal sealed record ControlDaemonHandle(
    IReadOnlyList<int> OwnedProcessIds,
    bool InstalledAgent,
    string RemoteAgentPath,
    string BackupPath);

internal sealed record VideoDaemonHandle(
    string ExtensionName,
    string RemotePath,
    string RemoteLogPath,
    IReadOnlyList<int> ProcessIds);

internal static partial class OhscrcpyServerManager
{
    private static string? runtimeDirectory;

    internal static string RuntimeDirectory
    {
        get => runtimeDirectory ??= Ohscrcpy.OhscrcpyDeviceAssets.RuntimeDirectory;
        set => runtimeDirectory = value;
    }
}