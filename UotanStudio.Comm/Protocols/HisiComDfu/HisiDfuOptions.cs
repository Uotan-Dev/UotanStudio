using UotanStudio.Comm.Protocols.HisiSeboot;

namespace UotanStudio.Comm.Protocols.HisiComDfu;

/// <summary>
/// Tuning options for carrying HiSilicon SEBOOT frames and images over a USB DFU session.
/// <para>在 USB DFU 会话上承载海思 SEBOOT 帧与镜像的调优选项。</para>
/// </summary>
public sealed record HisiDfuOptions
{
    /// <summary>
    /// Gets the start marker written into every SEBOOT frame built by this layer.
    /// <para>获取本层构建的每个 SEBOOT 帧写入的起始标记。</para>
    /// </summary>
    public HisiSebootStartFlag StartFlag { get; init; } = HisiSebootStartFlag.Current;

    /// <summary>
    /// Gets the largest image accepted by one DFU image write, in bytes; must be positive.
    /// <para>获取单次 DFU 镜像写入接受的最大镜像字节数；必须为正数。</para>
    /// </summary>
    public int MaxImageBytes { get; init; } = 64 * 1024 * 1024;
}