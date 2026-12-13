namespace UotanStudio.Messages;

/// <summary>
/// Reports the burning status one Amlogic endpoint answered, so every device surface decorates the same row with the
/// same facts instead of opening the exclusive burning pipe on its own. The USB tree consumes it read-only; it never
/// starts a device transaction of its own.
/// <para>报告某个 Amlogic 端点应答的烧录状态，使各设备界面用同一批事实装饰同一行，而不是各自打开独占烧录管道。
/// USB 树只读消费该消息，绝不自行发起设备事务。</para>
/// </summary>
public sealed class AmlogicStatusMessage
{
    /// <summary>Serial of the endpoint that answered; empty when discovery published no descriptor serial.
    /// <para>作出应答的端点序列号；发现阶段没有描述符序列号时为空。</para></summary>
    public required string Serial { get; init; }

    /// <summary>Hexadecimal <c>VID:PID</c> of the endpoint, used to match a tree node that carries no serial.
    /// <para>端点的十六进制 <c>VID:PID</c>，用于匹配没有序列号的树节点。</para></summary>
    public required string UsbIds { get; init; }

    /// <summary>The burning stage the identify answer named, in its display spelling.
    /// <para>身份应答所指的烧录阶段，使用显示拼写。</para></summary>
    public required string Stage { get; init; }

    /// <summary>The version tuple as <c>major-minor-stageMajor-stageMinor</c>.
    /// <para>格式为 <c>major-minor-stageMajor-stageMinor</c> 的版本元组。</para></summary>
    public required string VersionText { get; init; }

    /// <summary>The USB identity shape (<c>WorldCup</c> or <c>ADNL</c>).
    /// <para>USB 身份形态（<c>WorldCup</c> 或 <c>ADNL</c>）。</para></summary>
    public required string UsbMode { get; init; }

    /// <summary>Chip id read at the boot-ROM stage, or null when the stage does not expose one.
    /// <para>boot ROM 阶段读取的芯片 ID；阶段不提供该信息时为 null。</para></summary>
    public string? ChipId { get; init; }

    /// <summary>One-line status text joined for display. <para>用于显示的单行状态文本。</para></summary>
    public string Describe()
    {
        var text = $"{UsbMode} · {Stage} · {VersionText}";
        return string.IsNullOrEmpty(ChipId) ? text : $"{text} · {ChipId}";
    }
}