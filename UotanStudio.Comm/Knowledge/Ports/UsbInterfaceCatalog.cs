namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// One device interface whose download port can appear for only a few seconds. Pre-installing the WinUSB
/// signature ahead of time lets Windows bind the port before it disappears.
/// <para>一种设备接口，其下载端口可能只出现短短几秒。提前安装 WinUSB 签名可让 Windows 在端口消失前完成绑定。</para>
/// </summary>
/// <param name="Token">The canonical protocol token, also the locale key suffix. <para>规范协议标记，同时作为本地化键后缀。</para></param>
/// <param name="DisplayName">The label shown in the selector. <para>选择器中显示的标签。</para></param>
/// <param name="HardwareIds">The USB hardware ids a pre-installed package must match, in <c>USB\VID_xxxx&amp;PID_yyyy</c> form.
/// <para>预装包必须匹配的 USB 硬件 ID，格式为 <c>USB\VID_xxxx&amp;PID_yyyy</c>。</para></param>
public sealed record UsbInterfaceProfile(string Token, string DisplayName, IReadOnlyList<string> HardwareIds);

/// <summary>
/// The shared catalog of short-lived download interfaces that benefit from a pre-installed driver signature.
/// It derives hardware ids from the same boot-port knowledge the device classifier reads, so a port this
/// application recognizes is always covered and no pair is invented.
/// <para>可从预装驱动签名中受益的短暂下载接口共享目录。硬件 ID 来自设备分类器读取的同一份启动端口知识，
/// 因此本应用能识别的端口一定被覆盖，且不会臆造任何组合。</para>
/// </summary>
public static class UsbInterfaceCatalog
{
    /// <summary>The interfaces offered by the pre-install selector, in display order.
    /// <para>预装选择器提供的接口，按显示顺序排列。</para></summary>
    public static IReadOnlyList<UsbInterfaceProfile> All { get; } = Build();

    /// <summary>Formats a vendor/product pair as a USB hardware id. <para>把厂商/产品组合格式化为 USB 硬件 ID。</para></summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id. <para>USB 产品 ID。</para></param>
    /// <returns>The upper-case hardware id. <para>大写硬件 ID。</para></returns>
    public static string HardwareId(ushort vendorId, ushort productId)
        => $"USB\\VID_{vendorId:X4}&PID_{productId:X4}";

    private static IReadOnlyList<UsbInterfaceProfile> Build()
    {
        var byProtocol = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in BootPortTable.Entries)
        {
            if (!byProtocol.TryGetValue(entry.ProtocolToken, out var ids))
            {
                ids = [];
                byProtocol[entry.ProtocolToken] = ids;
            }

            ids.Add(HardwareId(entry.VendorId, entry.ProductId));
        }

        var rockchip = new List<string>();
        foreach (var productId in RockchipBootromRule.KnownBootromProductIds)
        {
            rockchip.Add(HardwareId(RockchipBootromRule.RockchipVendorId, productId));
        }

        var tegra = new List<string>();
        foreach (var productId in NvidiaRcmRule.KnownRcmProductIds)
        {
            tegra.Add(HardwareId(NvidiaRcmRule.NvidiaVendorId, productId));
        }

        return
        [
            new UsbInterfaceProfile("mtk", "MTK", Distinct(byProtocol, "mtk")),
            new UsbInterfaceProfile("unisoc", "UNISOC", Distinct(byProtocol, "unisoc")),
            new UsbInterfaceProfile("edl", "EDL", Distinct(byProtocol, "edl")),
            new UsbInterfaceProfile("rkdl", "RKDL", rockchip),
            new UsbInterfaceProfile("sunxi", "SUNXI", Distinct(byProtocol, "sunxi")),
            new UsbInterfaceProfile("amlogic", "AMLOGIC", Distinct(byProtocol, "amlogic")),
            new UsbInterfaceProfile("tegra", "TEGRA", tegra),
            new UsbInterfaceProfile("hisi", "Kirin VCOM", Distinct(byProtocol, "hisi"))
        ];
    }

    private static IReadOnlyList<string> Distinct(Dictionary<string, List<string>> source, string token)
        => source.TryGetValue(token, out var ids)
            ? ids.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
}