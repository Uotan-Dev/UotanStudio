using UotanStudio.Comm.Contracts;

namespace UotanStudio.Comm.Devices.Commands;

/// <summary>
/// One command addressed at a settled device. The device stays owned by Comm; only the result comes back.
/// <para>面向某个已稳定设备的一条指令。设备仍由 Comm 持有，只有结果返回。</para>
/// </summary>
public sealed record DeviceCommandRequest
{
    /// <summary>The settled device to run against. <para>要在其上执行的已稳定设备。</para></summary>
    /// <value>A settled endpoint identity. <para>已稳定的端点身份。</para></value>
    public required DeviceEndpointId Device { get; init; }

    /// <summary>What to run. <para>要执行什么。</para></summary>
    /// <value>One of the declared command kinds. <para>已声明的指令类型之一。</para></value>
    public required DeviceCommandKind Kind { get; init; }

    /// <summary>Command line or property name for <see cref="Kind"/>.
    /// <para>对应 <see cref="Kind"/> 的命令行或属性名。</para></summary>
    /// <value>Non-blank text. <para>非空文本。</para></value>
    public required string Argument { get; init; }

    /// <summary>Per-read wait before the command is considered stuck.
    /// <para>判定命令卡住之前的单次读取等待。</para></summary>
    /// <value>A positive millisecond budget. <para>正数毫秒预算。</para></value>
    public int TimeoutMs { get; init; } = 30000;
}