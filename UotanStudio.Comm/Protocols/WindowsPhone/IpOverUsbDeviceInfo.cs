namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Read-only facts probed through a Windows Phone IpOverUsb tunnel: the phone's handshake identity and negotiated
/// connection buffer size, whether Sirep accepts an <c>Eci0</c> connect on port 29817, and the CoreCon system
/// information when the ConMan client answers on port 6791. Each optional probe leaves only its own fields at their
/// defaults when it fails.
/// <para>通过 Windows Phone IpOverUsb 隧道只读探测到的事实：手机的握手身份与协商连接缓冲区大小、Sirep 是否在
/// 29817 端口接受 <c>Eci0</c> 连接，以及 ConMan 客户端在 6791 端口应答时的 CoreCon 系统信息。每项可选探测失败时
/// 只让其自身的字段保持默认值。</para>
/// </summary>
public sealed class IpOverUsbDeviceInfo
{
    /// <summary>Gets or sets the partner GUID the phone advertised in its handshake payload.
    /// <para>获取或设置手机在其握手负载中宣告的伙伴 GUID。</para></summary>
    /// <value>The phone's partner GUID. <para>手机的伙伴 GUID。</para></value>
    public Guid PartnerGuid { get; set; }

    /// <summary>Gets or sets the connection buffer size negotiated from the phone handshake, in bytes.
    /// <para>获取或设置由手机握手协商出的连接缓冲区大小（字节）。</para></summary>
    /// <value>The negotiated per-transfer stream data budget. <para>协商出的单次传输流数据预算。</para></value>
    public int ConnectionBufferSize { get; set; }

    /// <summary>Gets or sets whether a Sirep <c>Eci0</c> connect succeeded on port 29817.
    /// <para>获取或设置是否在 29817 端口成功完成 Sirep <c>Eci0</c> 连接。</para></summary>
    /// <value><see langword="true"/> when Sirep accepted the client; otherwise <see langword="false"/>.
    /// <para>Sirep 接受客户端时为 <see langword="true"/>；否则为 <see langword="false"/>。</para></value>
    public bool SirepConnected { get; set; }

    /// <summary>Gets or sets the short English diagnostic of the Sirep probe.
    /// <para>获取或设置 Sirep 探测的简短英文诊断。</para></summary>
    /// <value>Empty before the probe; otherwise a success or failure description. <para>探测前为空；否则为成功或失败描述。</para></value>
    public string SirepStatus { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the CoreCon client on port 6791 completed the handshake and answered command 1.
    /// <para>获取或设置 6791 端口上的 CoreCon 客户端是否完成握手并应答命令 1。</para></summary>
    /// <value><see langword="true"/> when the system information reply arrived; otherwise <see langword="false"/>.
    /// <para>收到系统信息应答时为 <see langword="true"/>；否则为 <see langword="false"/>。</para></value>
    public bool CoreConAvailable { get; set; }

    /// <summary>Gets or sets the OS major version from the CoreCon system information reply.
    /// <para>获取或设置 CoreCon 系统信息应答中的操作系统主版本。</para></summary>
    /// <value>The OS major version when <see cref="CoreConAvailable"/> is <see langword="true"/>; otherwise zero.
    /// <para><see cref="CoreConAvailable"/> 为 <see langword="true"/> 时的操作系统主版本；否则为零。</para></value>
    public uint OsMajor { get; set; }

    /// <summary>Gets or sets the OS minor version from the CoreCon system information reply.
    /// <para>获取或设置 CoreCon 系统信息应答中的操作系统次版本。</para></summary>
    /// <value>The OS minor version when <see cref="CoreConAvailable"/> is <see langword="true"/>; otherwise zero.
    /// <para><see cref="CoreConAvailable"/> 为 <see langword="true"/> 时的操作系统次版本；否则为零。</para></value>
    public uint OsMinor { get; set; }

    /// <summary>Gets or sets the OS build number from the CoreCon system information reply.
    /// <para>获取或设置 CoreCon 系统信息应答中的操作系统构建号。</para></summary>
    /// <value>The OS build number when <see cref="CoreConAvailable"/> is <see langword="true"/>; otherwise zero.
    /// <para><see cref="CoreConAvailable"/> 为 <see langword="true"/> 时的操作系统构建号；否则为零。</para></value>
    public uint OsBuild { get; set; }

    /// <summary>Gets or sets the CPU architecture word from the CoreCon system information reply.
    /// <para>获取或设置 CoreCon 系统信息应答中的 CPU 架构字。</para></summary>
    /// <value>The CPU architecture word when <see cref="CoreConAvailable"/> is <see langword="true"/>; otherwise zero.
    /// <para><see cref="CoreConAvailable"/> 为 <see langword="true"/> 时的 CPU 架构字；否则为零。</para></value>
    public uint CpuArchitecture { get; set; }

    /// <summary>Gets or sets the short English diagnostic of the CoreCon probe.
    /// <para>获取或设置 CoreCon 探测的简短英文诊断。</para></summary>
    /// <value>Empty before the probe; otherwise a success or failure description. <para>探测前为空；否则为成功或失败描述。</para></value>
    public string CoreConStatus { get; set; } = string.Empty;
}