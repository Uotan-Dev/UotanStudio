namespace UotanStudio.Comm.Protocols.Amlogic;

/// <summary>Sequence increments for successive v2 media chunks. Retries reuse the same sequence number.
/// <para>v2 媒体分块之间的序号增量。重试沿用同一序号。</para></summary>
public enum AmlogicMediaSequencePolicy
{
    /// <summary>Advance the sequence by 16 for each chunk (default). <para>每块序号增加 16（默认）。</para></summary>
    Step16 = 16,

    /// <summary>Use the zero-based chunk index, as in pyamlboot. <para>与 pyamlboot 一样采用从零开始的分块索引。</para></summary>
    Step1 = 1
}

/// <summary>
/// Scope and confirmation of one Amlogic flash run.
/// <para>一次 Amlogic 烧录运行的范围与确认。</para>
/// </summary>
/// <remarks>
/// Writing storage is destructive: <see cref="FlashConfirmation"/> must carry the exact phrase
/// <see cref="RequiredConfirmation"/>, or the run fails before any device I/O. A plan that was armed through
/// <see cref="AmlogicFlashPlan.ConfirmWrites"/> passes the same gate.
/// <para>写入存储是破坏性操作：<see cref="FlashConfirmation"/> 必须携带精确短语 <see cref="RequiredConfirmation"/>，
/// 否则运行在任何设备 I/O 之前失败。经 <see cref="AmlogicFlashPlan.ConfirmWrites"/> 置为可写的计划通过同一道门。</para>
/// </remarks>
public sealed class AmlogicFlashOptions
{
    /// <summary>
    /// Confirmation phrase every storage-writing run must present in <see cref="FlashConfirmation"/>; execution
    /// fails before any wire I/O otherwise.
    /// <para>每次写入存储的运行必须在 <see cref="FlashConfirmation"/> 中提供的确认短语；否则在任何线上 I/O 之前即失败。</para>
    /// </summary>
    public const string RequiredConfirmation = "FLASH";

    /// <summary>Gets or sets the confirmation phrase; must equal <see cref="RequiredConfirmation"/> for a run that
    /// writes storage. <para>获取或设置确认短语；写入存储的运行必须等于 <see cref="RequiredConfirmation"/>。</para></summary>
    public string FlashConfirmation { get; set; } = string.Empty;

    /// <summary>Gets or sets what the run touches. <para>获取或设置本次运行触及的范围。</para></summary>
    public AmlogicFlashMode Mode { get; set; } = AmlogicFlashMode.Partition;

    /// <summary>
    /// Gets or sets whether <c>disk_initial</c> erases the storage before the partitions are written. The erase
    /// argument is what makes the run destructive even for an image that would otherwise overwrite in place.
    /// <para>获取或设置 <c>disk_initial</c> 是否在写分区前擦除存储。正是该擦除参数使本次运行具有破坏性，即使镜像本可原地覆盖。</para>
    /// </summary>
    public bool EraseStorage { get; set; }

    /// <summary>Gets or sets the storage partition names a <see cref="AmlogicFlashMode.Partition"/> run writes; an
    /// empty list writes every partition the plan carries.
    /// <para>获取或设置 <see cref="AmlogicFlashMode.Partition"/> 运行写入的存储分区名；空列表写入计划携带的全部分区。</para></summary>
    public IReadOnlyList<string> Partitions { get; set; } = [];

    /// <summary>Gets or sets whether the run verifies each written partition against its SHA-1 record.
    /// <para>获取或设置本次运行是否按 SHA-1 记录校验每个已写分区。</para></summary>
    public bool VerifyAfter { get; set; } = true;

    /// <summary>Gets the media sequence policy for this run. Each partition starts at zero; the default step is 16.
    /// <para>获取本次烧录的媒体序号策略。每个分区从零开始，默认步长为 16。</para></summary>
    public AmlogicMediaSequencePolicy MediaSequencePolicy { get; init; } = AmlogicMediaSequencePolicy.Step16;

    /// <summary>Gets or sets how the device leaves the burning stage after the run; <see langword="null"/> leaves
    /// the device in its current stage. <para>获取或设置运行结束后设备离开烧录阶段的方式；<see langword="null"/> 表示保持当前阶段。</para></summary>
    public AmlogicRebootMode? CompletionAction { get; set; } = AmlogicRebootMode.Reboot;

    /// <summary>Gets or sets the boot entry a <see cref="AmlogicFlashMode.BootImage"/> run loads; <see langword="null"/>
    /// selects the only boot entry the plan carries. <para>获取或设置 <see cref="AmlogicFlashMode.BootImage"/> 运行载入的引导条目；
    /// <see langword="null"/> 表示选取计划唯一的引导条目。</para></summary>
    public string? BootImageEntry { get; set; }

    /// <summary>Gets or sets the device memory address the boot entry is loaded to; a boot-image run requires it,
    /// because the load address is a platform fact that differs per SoC. <para>获取或设置引导条目载入的设备内存地址；引导镜像运行必须提供它，
    /// 因为载入地址是随 SoC 变化的平台事实。</para></summary>
    public uint? BootImageLoadAddress { get; set; }

    /// <summary>Gets or sets the address the loaded boot entry is started at; <see langword="null"/> only loads it.
    /// <para>获取或设置已载入引导条目的启动地址；<see langword="null"/> 表示仅载入。</para></summary>
    public uint? BootImageRunAddress { get; set; }

    /// <summary>
    /// Validates the options before any device I/O; a rejected run never touches the wire.
    /// <para>在任何设备 I/O 之前校验选项；被拒绝的运行绝不触线。</para>
    /// </summary>
    /// <exception cref="InvalidOperationException">The confirmation phrase is missing or wrong, or a selection is invalid.
    /// <para>确认短语缺失或错误，或选择的选项无效。</para></exception>
    internal void Validate()
    {
        if (!string.Equals(FlashConfirmation, RequiredConfirmation, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Amlogic flash requires FlashConfirmation to be exactly '{RequiredConfirmation}'.");
        }

        if (!Enum.IsDefined(Mode))
        {
            throw new InvalidOperationException($"Mode {Mode} is not a defined Amlogic flash mode.");
        }

        if (!Enum.IsDefined(MediaSequencePolicy))
        {
            throw new InvalidOperationException($"MediaSequencePolicy {MediaSequencePolicy} is not a defined media sequence policy.");
        }

        if (CompletionAction is { } action && !Enum.IsDefined(action))
        {
            throw new InvalidOperationException($"CompletionAction {action} is not a defined reboot mode.");
        }

        if (Partitions.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException("The partition scope carries a blank name.");
        }
    }
}