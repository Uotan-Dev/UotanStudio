using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Ftdi;

namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// Maps a USB device to its download or debug-bridge protocol from VID/PID bootrom signatures and
/// interface descriptor triples.
/// <para>依据 VID/PID 的 bootrom 特征与接口描述符三元组，把 USB 设备映射到其下载或调试桥协议。</para>
/// </summary>
/// <remarks>
/// The vendor/product half of the decision is not restated here: it belongs to
/// <see cref="BootPortTable.ProtocolFor"/>, which every other consumer of that knowledge also reads. This type only
/// adds the ambiguity-free interface-triple table and the path parsing a fast arrival watcher needs before any
/// inventory exists.
/// <para>判定的厂商/产品部分不在此重述：它属于 <see cref="BootPortTable.ProtocolFor"/>，同一份知识的其它消费方也读取它。
/// 本类型只补充无歧义的接口三元组表，以及快速到达监视器在任何清单之前所需的路径解析。</para>
/// </remarks>
public static class UsbProtocolClassifier
{
    /// <summary>
    /// Classifies a device-interface path by the VID/PID embedded in it, using the same bootrom tables as
    /// <see cref="Classify(UsbDeviceInfo)"/>. Fast arrival watchers get the path before any inventory exists, so
    /// this is the single place that decides which protocol a bare path belongs to.
    /// <para>按设备接口路径中嵌入的 VID/PID 分类，使用与 <see cref="Classify(UsbDeviceInfo)"/> 相同的 bootrom 表。
    /// 快速到达监视器在任何清单之前就拿到路径，因此这里是判定裸路径协议的唯一位置。</para>
    /// </summary>
    /// <param name="devicePath">The device-interface path carrying <c>vid_xxxx</c> and <c>pid_xxxx</c>.
    /// <para>带有 <c>vid_xxxx</c> 与 <c>pid_xxxx</c> 的设备接口路径。</para></param>
    /// <returns>The protocol name, or <see langword="null"/> when the path names no known boot protocol.
    /// <para>协议名；路径不指向任何已知启动协议时为 <see langword="null"/>。</para></returns>
    public static string? ClassifyPath(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return null;
        }

        var vid = ReadHexSegment(devicePath, "vid_");
        var pid = ReadHexSegment(devicePath, "pid_");
        return ClassifyBootrom(vid, pid);
    }

    private static ushort ReadHexSegment(string path, string marker)
    {
        var start = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0 || start + marker.Length + 4 > path.Length ||
            !ushort.TryParse(path.AsSpan(start + marker.Length, 4),
                System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return 0;
        }

        return value;
    }

    /// <summary>
    /// Classifies the device as <c>edl</c>, <c>mtk</c>, <c>rkdl</c>, <c>sunxi</c>, <c>unisoc</c>, <c>amlogic</c> or
    /// <c>tegra</c> from its bootrom VID/PID pair, otherwise from the first interface matching a known
    /// debug-bridge triple.
    /// <para>先按 bootrom 的 VID/PID 对把设备分类为 <c>edl</c>、<c>mtk</c>、<c>rkdl</c>、<c>sunxi</c>、<c>unisoc</c>、<c>amlogic</c> 或 <c>tegra</c>，否则按首个匹配已知调试桥三元组的接口分类。</para>
    /// </summary>
    /// <param name="device">
    /// The enumerated USB device. <para>已枚举的 USB 设备。</para>
    /// </param>
    /// <returns>The protocol name, or <see langword="null"/> when nothing identifies a known protocol.
    /// <para>协议名；没有任何已知协议特征时返回 <see langword="null"/>。</para></returns>
    public static string? Classify(UsbDeviceInfo device)
    {
        var bootrom = ClassifyBootrom(device.VendorId, device.ProductId);
        if (bootrom is not null)
            return bootrom;

        var bridge = ClassifyFtdiBridge(device.VendorId, device.ProductId);
        if (bridge is not null)
            return bridge;

        foreach (var iface in device.Interfaces)
        {
            var protocol = ClassifyInterface(iface.Class, iface.SubClass, iface.Protocol);
            if (protocol is not null) return protocol;
        }
        return device.InterfaceMetadataObserved
            ? ClassifyInterface(device.InterfaceClass, device.InterfaceSubClass, device.InterfaceProtocol)
            : null;
    }

    /// <summary>Classifies from an explicit VID/PID pair and one interface triple, using the same rules as <see cref="Classify(UsbDeviceInfo)"/>, so topology nodes and endpoint inventory never disagree.
    /// <para>按显式 VID/PID 与单个接口三元组分类，规则与 <see cref="Classify(UsbDeviceInfo)"/> 完全一致， 因此拓扑节点与端点清单的结论永不分歧。</para></summary>
    /// <param name="vendorId">USB vendor id.<para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or null when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 null。</para></param>
    /// <param name="interfaceClass">bInterfaceClass, or null when unknown.
    /// <para>bInterfaceClass；未知时为 null。</para></param>
    /// <param name="interfaceSubClass">bInterfaceSubClass, or null when unknown.
    /// <para>bInterfaceSubClass；未知时为 null。</para></param>
    /// <param name="interfaceProtocol">bInterfaceProtocol, or null when unknown.
    /// <para>bInterfaceProtocol；未知时为 null。</para></param>
    /// <returns>The protocol name, or <see langword="null"/> when nothing identifies a known protocol.
    /// <para>协议名；没有任何已知协议特征时返回 <see langword="null"/>。</para></returns>
    public static string? Classify(ushort vendorId, ushort? productId, byte? interfaceClass,
        byte? interfaceSubClass, byte? interfaceProtocol)
        => ClassifyBootrom(vendorId, productId) ?? ClassifyFtdiBridge(vendorId, productId)
            ?? ClassifyInterface(interfaceClass, interfaceSubClass, interfaceProtocol);

    /// <summary>Maps one interface triple to a debug-bridge protocol name.
    /// <para>把单个接口三元组映射到调试桥协议名。</para></summary>
    /// <param name="interfaceClass">bInterfaceClass.<para>bInterfaceClass。</para></param>
    /// <param name="interfaceSubClass">bInterfaceSubClass.<para>bInterfaceSubClass。</para></param>
    /// <param name="interfaceProtocol">bInterfaceProtocol.<para>bInterfaceProtocol。</para></param>
    /// <returns><c>hdc</c>, <c>adb</c> or <c>fastboot</c>, or <see langword="null"/> for any other triple.
    /// <para><c>hdc</c>、<c>adb</c> 或 <c>fastboot</c>；其它三元组返回 <see langword="null"/>。</para></returns>
    public static string? ClassifyInterface(byte? interfaceClass, byte? interfaceSubClass,
        byte? interfaceProtocol) =>
        (interfaceClass, interfaceSubClass, interfaceProtocol) switch
        {
            (0xff, 0x50, 1) => "hdc",
            (0xff, 0x42, 1) => "adb",
            (0xff, 0x42, 3) => "fastboot",
            _ => null
        };

    /// <summary>
    /// Classifies an FTDI bridge chip, whose configuration area this application can read and write. These
    /// chips run no download protocol, so they are recognized separately and keep the tree's protocol
    /// filter from hiding them.
    /// <para>识别 FTDI 桥接芯片，其配置区可被本应用读写。这类芯片不运行下载协议，因此单独识别，并避免被树的
    /// 协议过滤器隐藏。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or null when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 null。</para></param>
    /// <returns>The FTDI badge, or <see langword="null"/> when the pair is not an EEPROM-backed bridge.
    /// <para>FTDI 标记；该组合不是 EEPROM 型桥接芯片时为 <see langword="null"/>。</para></returns>
    public static string? ClassifyFtdiBridge(ushort vendorId, ushort? productId)
        => FtdiDeviceRecognizer.IsEepromBridge(vendorId, productId)
            ? FtdiDeviceRecognizer.ProtocolBadge
            : null;

    /// <summary>
    /// Classifies a bootrom VID/PID pair into a canonical protocol identity, the strongly typed counterpart of
    /// <see cref="Classify(ushort, ushort?, byte?, byte?, byte?)"/> for boot ports.
    /// <para>把 bootrom 的 VID/PID 对分类为规范协议身份，是启动端口上
    /// <see cref="Classify(ushort, ushort?, byte?, byte?, byte?)"/> 的强类型对应方法。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 <see langword="null"/>。</para></param>
    /// <returns>The validated bootrom protocol identity, or <see langword="null"/> when no known protocol claims the
    /// pair. <para>已验证的 bootrom 协议身份；没有已知协议声明该组合时为 <see langword="null"/>。</para></returns>
    public static ProtocolId? ClassifyBootromId(ushort vendorId, ushort? productId)
        => BootPortTable.ProtocolIdFor(vendorId, productId);

    /// <summary>
    /// Maps a bootrom VID/PID pair to <c>edl</c>, <c>mtk</c>, <c>rkdl</c>, <c>sunxi</c>, <c>unisoc</c>, <c>amlogic</c>
    /// or <c>tegra</c>, covering Qualcomm, MediaTek and NVIDIA bootrom and download ports, Rockchip loader ports,
    /// the Allwinner FEL/FES pair, the UNISOC download port and the Amlogic burning ports. The decision itself is
    /// <see cref="BootPortTable.ProtocolFor"/>; this method exists only so the two public classifiers share one
    /// private call site.
    /// <para>把 bootrom 的 VID/PID 对映射到 <c>edl</c>、<c>mtk</c>、<c>rkdl</c>、<c>sunxi</c>、<c>unisoc</c>、<c>amlogic</c> 或
    /// <c>tegra</c>，覆盖高通、联发科与 NVIDIA 的 bootrom/下载端口、瑞芯微 loader 端口、全志 FEL/FES 组合、紫光展锐下载端口与
    /// Amlogic 烧录端口。判定本身由
    /// <see cref="BootPortTable.ProtocolFor"/> 完成；本方法只让两个公共分类器共用一处私有调用点。</para>
    /// </summary>
    /// <param name="vendorId">
    /// USB vendor id. <para>USB 厂商 ID。</para>
    /// </param>
    /// <param name="productId">
    /// USB product id, or null when the node carries none. <para>USB 产品 ID；节点未携带时为 null。</para>
    /// </param>
    /// <returns>
    /// The bootrom protocol name, or <see langword="null"/> when the pair is not in any of the tables.
    /// <para>bootrom 协议名；该组合不在任何表内时返回 <see langword="null"/>。</para>
    /// </returns>
    private static string? ClassifyBootrom(ushort vendorId, ushort? productId)
        => BootPortTable.ProtocolFor(vendorId, productId);
}