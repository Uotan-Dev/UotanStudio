namespace UotanStudio.Comm.Protocols.Sunxi;

/// <summary>
/// Erase and partition scope of one Sunxi flash run.
/// <para>一次全志烧录运行的擦除与分区范围。</para>
/// </summary>
public enum SunxiFlashMode
{
    /// <summary>Write only named targets, without an erase request, an MBR write or automatic boot updates.
    /// <para>只写入点名的目标，不发送擦除请求、不写 MBR，也不自动更新引导镜像。</para></summary>
    Partition,

    /// <summary>Preserve the MBR and skip user storage partitions while still updating matching boot images.
    /// <para>保留 MBR，跳过用户存储分区，仍更新与设备匹配的引导镜像。</para></summary>
    KeepData,

    /// <summary>Erase the selected partitions before writing. <para>写入前擦除所选分区。</para></summary>
    PartitionErase,

    /// <summary>Erase the whole storage before writing. <para>写入前擦除整片存储。</para></summary>
    FullErase
}

/// <summary>
/// Options for a Sunxi flash run. Writing any byte to device storage is a destructive operation, so every run
/// must carry the exact confirmation phrase before execution.
/// <para>一次全志烧录运行的选项。向设备存储写入任何字节都是破坏性操作，因此每次运行都必须先携带精确的确认短语。</para>
/// </summary>
public sealed class SunxiFlashOptions
{
    /// <summary>
    /// Confirmation phrase every flash run must present in <see cref="FlashConfirmation"/>; execution fails
    /// before any wire I/O otherwise.
    /// <para>每次烧录运行必须在 <see cref="FlashConfirmation"/> 中提供的确认短语；否则在任何线上 I/O 之前即失败。</para>
    /// </summary>
    public const string RequiredConfirmation = "FLASH";

    /// <summary>Gets or sets the confirmation phrase; must equal <see cref="RequiredConfirmation"/>. <para>获取或设置确认短语；必须等于 <see cref="RequiredConfirmation"/>。</para></summary>
    public string FlashConfirmation { get; set; } = string.Empty;

    /// <summary>Gets or sets the erase and partition scope of the run. <para>获取或设置本次运行的擦除与分区范围。</para></summary>
    public SunxiFlashMode Mode { get; set; } = SunxiFlashMode.FullErase;

    /// <summary>Gets or sets the nonempty list of target names for <see cref="SunxiFlashMode.Partition"/>.
    /// Names match <see cref="SunxiFlashStep.Name"/> case-insensitively. A boot image requires its own file name
    /// and must match the device. The MBR cannot be selected. Other modes ignore this list.
    /// <para>获取或设置 <see cref="SunxiFlashMode.Partition"/> 模式的非空目标列表。按
    /// <see cref="SunxiFlashStep.Name"/> 忽略大小写匹配；引导镜像必须单独指定文件名且与设备匹配。
    /// MBR 不可选，其他模式忽略此列表。</para></summary>
    public IReadOnlyList<string> Partitions { get; set; } = [];

    /// <summary>Gets or sets whether to compare service-reported partition checksums when available.
    /// Erase and MBR status must be confirmed regardless of this option. Unconfirmed boot writes raise warnings.
    /// <para>获取或设置是否在服务提供可比较的分区校验值时进行比对。无论此选项如何，擦除与 MBR 写入都必须
    /// 得到确认。未获确认的引导镜像写入按警告上报。</para></summary>
    public bool VerifyAfter { get; set; } = true;

    /// <summary>Gets or sets the mode the service switches to after the last transfer; it is sent as the
    /// follow-up mode of the tool-mode command while the tool itself stays in the normal mode.
    /// <para>获取或设置最后一次传输之后服务切换到的模式；它作为工具模式命令的后续模式发送，工具本身保持正常模式。</para></summary>
    public SunxiToolMode CompletionMode { get; set; } = SunxiToolMode.Reboot;

    /// <summary>Erase flag for the selected mode, or no request for an explicit target list.
    /// <para>所选模式对应的擦除标志；显式指定目标时不发送擦除请求。</para></summary>
    internal static SunxiEraseFlag? GetEraseFlag(SunxiFlashMode mode) => mode switch
    {
        SunxiFlashMode.FullErase => SunxiEraseFlag.Full,
        SunxiFlashMode.PartitionErase => SunxiEraseFlag.PartitionErase,
        SunxiFlashMode.KeepData => SunxiEraseFlag.KeepData,
        _ => null
    };

    /// <summary>
    /// Validates the options before any device I/O; a rejected run never touches the wire.
    /// <para>在任何设备 I/O 之前校验选项；被拒绝的运行绝不触线。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">Confirmation, mode, target list or completion mode is invalid.
    /// <para>确认短语、模式、目标列表或完成模式无效。</para></exception>
    internal void Validate()
    {
        if (!string.Equals(FlashConfirmation, RequiredConfirmation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Sunxi flash requires FlashConfirmation to be exactly '{RequiredConfirmation}'.");
        }

        if (!Enum.IsDefined(Mode))
        {
            throw new InvalidOperationException($"Mode {Mode} is not a defined flash mode.");
        }

        if (Mode == SunxiFlashMode.Partition
            && (Partitions is not { Count: > 0 } || Partitions.Any(string.IsNullOrWhiteSpace)))
        {
            throw new InvalidOperationException("Partition mode requires an explicit list of named targets.");
        }

        if (!Enum.IsDefined(CompletionMode))
        {
            throw new InvalidOperationException($"CompletionMode {CompletionMode} is not a defined tool mode.");
        }
    }
}