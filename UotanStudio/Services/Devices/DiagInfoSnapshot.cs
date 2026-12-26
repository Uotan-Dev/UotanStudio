namespace UotanStudio.Services.Devices;

/// <summary>
/// Read-only information observed on a selected DIAG endpoint. A capability is <see langword="null"/> when its
/// probe reached no conclusion; an identity value is empty when the device did not provide it.
/// <para>选中 DIAG 端点后观察到的只读信息。探测没有得出结论时能力为 <see langword="null"/>；设备未提供某项身份值时
/// 其为空串。</para>
/// </summary>
/// <param name="NvReadable">Whether a numbered NV item could be read; <see langword="null"/> when the device did not
/// answer in time. <para>是否能读取编号 NV 条目；设备未按时应答时为 <see langword="null"/>。</para></param>
/// <param name="Efs2Accessible">Whether the EFS2 root directory could be listed; <see langword="null"/> when the
/// device did not answer in time. <para>是否能列出 EFS2 根目录；设备未按时应答时为 <see langword="null"/>。</para></param>
internal sealed record DiagInfoSnapshot(bool? NvReadable, bool? Efs2Accessible)
{
    /// <summary>Chip platform named by the baseband version directory. <para>基带版本目录所命名的芯片平台。</para></summary>
    internal string ChipPlatform { get; init; } = string.Empty;

    /// <summary>Baseband build string the device reports. <para>设备上报的基带构建字符串。</para></summary>
    internal string ModemVersion { get; init; } = string.Empty;

    /// <summary>Baseband build stamp. <para>基带构建时间戳。</para></summary>
    internal string BuildId { get; init; } = string.Empty;

    /// <summary>IMEI read from the numbered NV item. <para>从编号 NV 条目读出的 IMEI。</para></summary>
    internal string Imei { get; init; } = string.Empty;

    /// <summary>MEID read from the numbered NV item. <para>从编号 NV 条目读出的 MEID。</para></summary>
    internal string Meid { get; init; } = string.Empty;
}