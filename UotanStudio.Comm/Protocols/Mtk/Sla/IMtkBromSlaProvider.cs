namespace UotanStudio.Comm.Protocols.Mtk.Sla;

/// <summary>
/// Supplies ordered candidate keys for the Boot ROM SLA challenge issued when a <c>0xD7</c> DA
/// upload request is answered with <c>0x1D0D</c>.
/// <para>为 <c>0xD7</c> DA 上传请求收到 <c>0x1D0D</c> 时发出的 Boot ROM SLA 挑战提供有序候选密钥。</para>
/// </summary>
public interface IMtkBromSlaProvider
{
    /// <summary>
    /// Gets the candidate keys in trial order; a device may accept any one of them.
    /// <para>按尝试顺序获取候选密钥；设备可能接受其中任意一把。</para>
    /// </summary>
    IReadOnlyList<MtkBromSlaKey> Keys { get; }
}