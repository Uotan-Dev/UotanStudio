namespace UotanStudio.Comm.Contracts;

/// <summary>
/// Canonical protocol identity used at routing and session boundaries.
/// <para>用于路由与会话边界的规范协议身份。</para>
/// </summary>
public readonly record struct ProtocolId
{
    private ProtocolId(string value) => Value = value;

    /// <summary>Gets the normalized lower-case protocol token.<para>获取规范化的小写协议标记。</para></summary>
    public string Value { get; }

    /// <summary>Gets the ADB protocol identity.<para>获取 ADB 协议身份。</para></summary>
    public static ProtocolId Adb { get; } = new("adb");
    /// <summary>Gets the HDC protocol identity.<para>获取 HDC 协议身份。</para></summary>
    public static ProtocolId Hdc { get; } = new("hdc");
    /// <summary>Gets the Fastboot protocol identity.<para>获取 Fastboot 协议身份。</para></summary>
    public static ProtocolId Fastboot { get; } = new("fastboot");
    /// <summary>Gets the Qualcomm EDL protocol identity.<para>获取高通 EDL 协议身份。</para></summary>
    public static ProtocolId Edl { get; } = new("edl");
    /// <summary>Gets the MediaTek protocol identity.<para>获取联发科协议身份。</para></summary>
    public static ProtocolId Mtk { get; } = new("mtk");
    /// <summary>Gets the Rockchip download protocol identity.<para>获取 Rockchip 下载协议身份。</para></summary>
    public static ProtocolId Rkdl { get; } = new("rkdl");
    /// <summary>Gets the Qualcomm diagnostic protocol identity.<para>获取高通诊断协议身份。</para></summary>
    public static ProtocolId Diag { get; } = new("diag");
    /// <summary>Gets the Allwinner protocol identity.<para>获取全志协议身份。</para></summary>
    public static ProtocolId Sunxi { get; } = new("sunxi");
    /// <summary>Gets the Unisoc protocol identity.<para>获取紫光展锐协议身份。</para></summary>
    public static ProtocolId Unisoc { get; } = new("unisoc");
    /// <summary>Gets the NVIDIA Tegra protocol identity.<para>获取 NVIDIA Tegra 协议身份。</para></summary>
    public static ProtocolId Tegra { get; } = new("tegra");
    /// <summary>Gets the Amlogic USB burning protocol identity.<para>获取 Amlogic USB 烧录协议身份。</para></summary>
    public static ProtocolId Amlogic { get; } = new("amlogic");
    /// <summary>HiSilicon Kirin VCOM download protocol.<para>海思麒麟 VCOM 下载协议。</para></summary>
    public static ProtocolId Hisi { get; } = new("hisi");
    /// <summary>HiSilicon SEBOOT/Ymodem flashing protocol.<para>海思 SEBOOT/Ymodem 烧录协议。</para></summary>
    public static ProtocolId HisiSeboot { get; } = new("hisi-seboot");
    /// <summary>HiSilicon USB Update (DLOAD/UAPP) flashing protocol.<para>海思麒麟 USB Update（DLOAD/UAPP）烧录协议。</para></summary>
    public static ProtocolId HisiUpdate { get; } = new("hisi-update");
    /// <summary>USB Device Firmware Upgrade class protocol.<para>USB 设备固件升级类协议。</para></summary>
    public static ProtocolId Dfu { get; } = new("dfu");
    /// <summary>Gets the Windows Phone (NewCombi JSON-RPC) protocol identity.<para>获取 Windows Phone（NewCombi JSON-RPC）协议身份。</para></summary>
    public static ProtocolId WindowsPhone { get; } = new("windowsphone");
    /// <summary>Gets the Windows Phone IpOverUsb tunnel protocol identity.<para>获取 Windows Phone IpOverUsb 隧道协议身份。</para></summary>
    public static ProtocolId IpOverUsb { get; } = new("ipoverusb");

    /// <summary>
    /// Creates a protocol identity from a canonical token.
    /// <para>从规范协议标记创建协议身份。</para>
    /// </summary>
    /// <param name="value">A non-empty lower-case token. <para>非空的小写协议标记。</para></param>
    /// <returns>The validated identity. <para>已验证的协议身份。</para></returns>
    /// <exception cref="ArgumentException">The token is empty or not canonical. <para>协议标记为空或不规范。</para></exception>
    public static ProtocolId Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var normalized = value.Trim().ToLowerInvariant();
        return IsKnown(normalized)
            ? new ProtocolId(normalized)
            : throw new ArgumentException($"Unknown protocol token '{value}'.", nameof(value));
    }

    /// <summary>Attempts to parse a known protocol token.<para>尝试解析已知协议标记。</para></summary>
    public static bool TryParse(string? value, out ProtocolId protocol)
    {
        protocol = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (!IsKnown(normalized))
        {
            return false;
        }

        protocol = new ProtocolId(normalized);
        return true;
    }

    /// <summary>Maps a session kind to its canonical wire protocol identity.<para>将会话类型映射为规范线协议身份。</para></summary>
    public static ProtocolId FromSessionKind(DeviceSessionKind kind) => kind switch
    {
        DeviceSessionKind.Adb => Adb,
        DeviceSessionKind.Hdc => Hdc,
        DeviceSessionKind.Fastboot => Fastboot,
        DeviceSessionKind.Edl => Edl,
        DeviceSessionKind.Mtk => Mtk,
        DeviceSessionKind.Bootrom => Rkdl,
        DeviceSessionKind.Diagnostic => Diag,
        DeviceSessionKind.Sunxi => Sunxi,
        DeviceSessionKind.Unisoc => Unisoc,
        DeviceSessionKind.Tegra => Tegra,
        DeviceSessionKind.Amlogic => Amlogic,
        DeviceSessionKind.Hisi => Hisi,
        DeviceSessionKind.HisiSeboot => HisiSeboot,
        DeviceSessionKind.HisiUpdate => HisiUpdate,
        DeviceSessionKind.Dfu => Dfu,
        DeviceSessionKind.WindowsPhone => WindowsPhone,
        DeviceSessionKind.IpOverUsb => IpOverUsb,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported device session kind.")
    };

    /// <summary>Returns the canonical protocol token.<para>返回规范协议标记。</para></summary>
    public override string ToString() => Value;

    private static bool IsKnown(string value) => value is
        "adb" or "hdc" or "fastboot" or "edl" or "mtk" or "rkdl" or "diag" or "sunxi" or "unisoc" or "tegra"
            or "amlogic" or "windowsphone" or "ipoverusb" or "hisi" or "hisi-seboot" or "dfu" or "hisi-update";
}