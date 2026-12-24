namespace UotanStudio.Comm.Protocols.WindowsPhone;

/// <summary>
/// Read-only identity and configuration facts a Lumia in normal mode reported through the Nokia Care Suite JSON-RPC
/// methods. Every property carries its default when the corresponding method, property or value was unsupported.
/// <para>正常模式 Lumia 经 Nokia Care Suite JSON-RPC 方法上报的只读身份与配置事实。对应方法、属性或取值不受支持时，
/// 每个属性保持默认值。</para>
/// </summary>
public sealed class WindowsPhoneDeviceInfo
{
    /// <summary>Gets or sets the operator name (<c>ReadOperatorName</c> → <c>OperatorName</c>).
    /// <para>获取或设置运营商名称（<c>ReadOperatorName</c> → <c>OperatorName</c>）。</para></summary>
    /// <value>The reported operator name; empty when unavailable. <para>上报的运营商名称；不可用时为空。</para></value>
    public string OperatorName { get; set; } = string.Empty;

    /// <summary>Gets or sets the manufacturer model name (<c>ReadManufacturerModelName</c> → <c>ManufacturerModelName</c>).
    /// <para>获取或设置厂商型号名称（<c>ReadManufacturerModelName</c> → <c>ManufacturerModelName</c>）。</para></summary>
    /// <value>The reported model name; empty when unavailable. <para>上报的型号名称；不可用时为空。</para></value>
    public string ManufacturerModelName { get; set; } = string.Empty;

    /// <summary>Gets or sets the product code (<c>ReadProductCode</c> → <c>ProductCode</c>).
    /// <para>获取或设置产品代码（<c>ReadProductCode</c> → <c>ProductCode</c>）。</para></summary>
    /// <value>The reported product code; empty when unavailable. <para>上报的产品代码；不可用时为空。</para></value>
    public string ProductCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the software version (<c>ReadSwVersion</c> → <c>SwVersion</c>).
    /// <para>获取或设置软件版本（<c>ReadSwVersion</c> → <c>SwVersion</c>）。</para></summary>
    /// <value>The reported software version; empty when unavailable. <para>上报的软件版本；不可用时为空。</para></value>
    public string SoftwareVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the hardware version (<c>ReadHwVersion</c> → <c>HWVersion</c>).
    /// <para>获取或设置硬件版本（<c>ReadHwVersion</c> → <c>HWVersion</c>）。</para></summary>
    /// <value>The reported hardware version; empty when unavailable. <para>上报的硬件版本；不可用时为空。</para></value>
    public string HardwareVersion { get; set; } = string.Empty;

    /// <summary>Gets or sets the primary serial number, the IMEI of subscription 0
    /// (<c>ReadSerialNumber</c> with <c>SubscriptionId</c> 0 → <c>SerialNumber</c>).
    /// <para>获取或设置主序列号，即订阅 0 的 IMEI（<c>ReadSerialNumber</c>，<c>SubscriptionId</c> 为 0 → <c>SerialNumber</c>）。</para></summary>
    /// <value>The reported serial number; empty when unavailable. <para>上报的序列号；不可用时为空。</para></value>
    public string SerialNumber { get; set; } = string.Empty;

    /// <summary>Gets or sets the secondary serial number, the IMEI of subscription 1 on a dual-SIM device
    /// (<c>ReadSerialNumber</c> with <c>SubscriptionId</c> 1 → <c>SerialNumber</c>).
    /// <para>获取或设置副序列号，即双卡设备订阅 1 的 IMEI（<c>ReadSerialNumber</c>，<c>SubscriptionId</c> 为 1 → <c>SerialNumber</c>）。</para></summary>
    /// <value>The reported secondary serial number; empty when unavailable. <para>上报的副序列号；不可用时为空。</para></value>
    public string SecondarySerialNumber { get; set; } = string.Empty;

    /// <summary>Gets or sets the security mode (<c>GetSecurityMode</c> → <c>SecMode</c>).
    /// <para>获取或设置安全模式（<c>GetSecurityMode</c> → <c>SecMode</c>）。</para></summary>
    /// <value>The reported security mode text; empty when unavailable. <para>上报的安全模式文本；不可用时为空。</para></value>
    public string SecurityMode { get; set; } = string.Empty;

    /// <summary>Gets or sets the UEFI boot policy (<c>GetUefiCertificateStatus</c> → <c>BootPolicy</c>).
    /// <para>获取或设置 UEFI 启动策略（<c>GetUefiCertificateStatus</c> → <c>BootPolicy</c>）。</para></summary>
    /// <value>The reported boot policy; empty when unavailable. <para>上报的启动策略；不可用时为空。</para></value>
    public string BootPolicy { get; set; } = string.Empty;

    /// <summary>Gets or sets the UEFI db certificate status (<c>GetUefiCertificateStatus</c> → <c>Db</c>).
    /// <para>获取或设置 UEFI db 证书状态（<c>GetUefiCertificateStatus</c> → <c>Db</c>）。</para></summary>
    /// <value>The reported db status; empty when unavailable. <para>上报的 db 状态；不可用时为空。</para></value>
    public string Db { get; set; } = string.Empty;

    /// <summary>Gets or sets the UEFI dbx certificate status (<c>GetUefiCertificateStatus</c> → <c>Dbx</c>).
    /// <para>获取或设置 UEFI dbx 证书状态（<c>GetUefiCertificateStatus</c> → <c>Dbx</c>）。</para></summary>
    /// <value>The reported dbx status; empty when unavailable. <para>上报的 dbx 状态；不可用时为空。</para></value>
    public string Dbx { get; set; } = string.Empty;

    /// <summary>Gets or sets the UEFI KEK certificate status (<c>GetUefiCertificateStatus</c> → <c>Kek</c>).
    /// <para>获取或设置 UEFI KEK 证书状态（<c>GetUefiCertificateStatus</c> → <c>Kek</c>）。</para></summary>
    /// <value>The reported KEK status; empty when unavailable. <para>上报的 KEK 状态；不可用时为空。</para></value>
    public string Kek { get; set; } = string.Empty;

    /// <summary>Gets or sets the UEFI PK certificate status (<c>GetUefiCertificateStatus</c> → <c>Pk</c>).
    /// <para>获取或设置 UEFI PK 证书状态（<c>GetUefiCertificateStatus</c> → <c>Pk</c>）。</para></summary>
    /// <value>The reported PK status; empty when unavailable. <para>上报的 PK 状态；不可用时为空。</para></value>
    public string Pk { get; set; } = string.Empty;

    /// <summary>Gets or sets the public id (<c>ReadPublicId</c> → <c>PublicId</c>).
    /// <para>获取或设置公共 ID（<c>ReadPublicId</c> → <c>PublicId</c>）。</para></summary>
    /// <value>The reported bytes, normally 20, or <see langword="null"/> when unavailable.
    /// <para>上报的字节数组（通常 20 字节）；不可用时为 <see langword="null"/>。</para></value>
    public byte[]? PublicId { get; set; }

    /// <summary>Gets or sets the Bluetooth MAC address (<c>ReadBtId</c> → <c>BtId</c>).
    /// <para>获取或设置蓝牙 MAC 地址（<c>ReadBtId</c> → <c>BtId</c>）。</para></summary>
    /// <value>The six reported bytes, or <see langword="null"/> when unavailable or not six bytes.
    /// <para>上报的 6 字节；不可用或不是 6 字节时为 <see langword="null"/>。</para></value>
    public byte[]? BluetoothAddress { get; set; }

    /// <summary>Gets or sets the WLAN MAC addresses (<c>ReadWlanMacAddress</c> → <c>WlanMacAddress1</c> through
    /// <c>WlanMacAddress4</c>). <para>获取或设置 WLAN MAC 地址（<c>ReadWlanMacAddress</c> → <c>WlanMacAddress1</c> 至
    /// <c>WlanMacAddress4</c>）。</para></summary>
    /// <value>The six-byte addresses present in order 1 through 4; empty when none was available.
    /// <para>按 1 至 4 的顺序排列的 6 字节地址；均不可用时为空列表。</para></value>
    public IReadOnlyList<byte[]> WlanMacAddresses { get; set; } = [];

    /// <summary>Gets or sets whether production completed (<c>ReadProductionDoneState</c> → <c>ProductionDone</c>).
    /// <para>获取或设置生产是否已完成（<c>ReadProductionDoneState</c> → <c>ProductionDone</c>）。</para></summary>
    /// <value>The reported flag, or <see langword="null"/> when unavailable.
    /// <para>上报的布尔值；不可用时为 <see langword="null"/>。</para></value>
    public bool? ProductionDone { get; set; }

    /// <summary>Gets or sets whether the SIM lock is active (<c>ReadSimlockActive</c> → <c>SimLockActive</c>).
    /// <para>获取或设置 SIM 锁是否激活（<c>ReadSimlockActive</c> → <c>SimLockActive</c>）。</para></summary>
    /// <value>The reported flag, or <see langword="null"/> when unavailable.
    /// <para>上报的布尔值；不可用时为 <see langword="null"/>。</para></value>
    public bool? SimLockActive { get; set; }
}