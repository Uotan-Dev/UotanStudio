using UotanStudio.Comm.Contracts;
using UotanStudio.Comm.Protocols.Fastboot;
using UotanStudio.Comm.Protocols.Ftdi;

namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// Maps a USB device to its download, debug-bridge or normal-mode vendor protocol from VID/PID bootrom signatures,
/// interface descriptor triples and the observed interface number.
/// <para>依据 VID/PID 的 bootrom 特征、接口描述符三元组与已观测接口号，把 USB 设备映射到其下载、调试桥或正常模式厂商协议。</para>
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
        var bootrom = ClassifyBootrom(vid, pid);
        if (bootrom is not null)
        {
            return bootrom;
        }

        if (ReadInterfaceNumber(devicePath) is not byte interfaceNumber)
        {
            return null;
        }

        if (IsQualcommComposite(vid, pid))
        {
            return QualcommFunction(interfaceNumber);
        }

        if (WindowsPhoneNormalModeTable.IsIpOverUsbInterface(vid, pid, interfaceNumber))
        {
            return WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;
        }

        return WindowsPhoneNormalModeTable.IsNewCombiInterface(vid, pid, interfaceNumber)
            || WindowsPhoneNormalModeTable.IsOldCombiInterface(vid, pid, interfaceNumber)
            ? WindowsPhoneNormalModeTable.ProtocolToken
            : null;
    }

    /// <summary>Identifies the Qualcomm 90DB composite layout. <para>识别高通 90DB 复合接口布局。</para></summary>
    public static bool IsQualcommComposite(ushort vendorId, ushort? productId)
        => QualcommDiagProfile.IsComposite(vendorId, productId);

    private static string? QualcommFunction(byte number) => QualcommDiagProfile.ProtocolForInterface(number);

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
    /// Classifies the device as <c>edl</c>, <c>mtk</c>, <c>rkdl</c>, <c>sunxi</c>, <c>unisoc</c>, <c>hisi</c>, <c>amlogic</c> or
    /// <c>tegra</c> from its bootrom VID/PID pair, then as <c>ipoverusb</c> on the <c>MI_01</c> interface of a verified
    /// Lumia normal-mode pair, as <c>windowsphone</c> on its NewCombi interface (<c>MI_03</c>, or <c>MI_04</c> on the older
    /// pairs) or on the old Combi interface (<c>MI_02</c>, used only when NewCombi is absent), otherwise from the first
    /// interface matching a known debug-bridge triple. Known non-standard Fastboot profiles (including HarmonyOS
    /// rescue-mode devices exposing a vendor-specific interface) are the final fallback.
    /// <para>先按 bootrom 的 VID/PID 对把设备分类为 <c>edl</c>、<c>mtk</c>、<c>rkdl</c>、<c>sunxi</c>、<c>unisoc</c>、<c>hisi</c>、<c>amlogic</c> 或 <c>tegra</c>，再在已验证 Lumia 正常模式组合的 <c>MI_01</c> 接口上分类为 <c>ipoverusb</c>、在 NewCombi 接口（<c>MI_03</c>，旧组合为 <c>MI_04</c>）或旧 Combi 接口（<c>MI_02</c>，仅在 NewCombi 缺失时使用）上分类为 <c>windowsphone</c>，否则按首个匹配已知调试桥三元组的接口分类；仍无匹配时，已知的非标准 Fastboot 档案（含暴露厂商自定义接口的 HarmonyOS 救援模式设备）作为最终兜底。</para>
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

        if (IsQualcommComposite(device.VendorId, device.ProductId) && ObservedInterfaceNumber(device) is byte number)
        {
            return QualcommFunction(number);
        }

        var windowsPhone = ClassifyWindowsPhone(device);
        if (windowsPhone is not null)
            return windowsPhone;

        var declared = device.InterfaceMetadataObserved
            ? ClassifyDeviceInterface(device.VendorId, device.InterfaceClass, device.InterfaceSubClass, device.InterfaceProtocol)
            : null;
        if (string.Equals(declared, "hisi-update", StringComparison.Ordinal))
        {
            return declared;
        }

        string? dfuCandidate = null;
        string? hisiUpdateCandidate = null;
        foreach (var iface in device.Interfaces)
        {
            var protocol = ClassifyDeviceInterface(device.VendorId, iface.Class, iface.SubClass, iface.Protocol);
            if (protocol is null)
            {
                continue;
            }

            if (string.Equals(protocol, "dfu", StringComparison.Ordinal))
            {
                dfuCandidate ??= protocol;
                continue;
            }

            if (string.Equals(protocol, "hisi-update", StringComparison.Ordinal))
            {
                hisiUpdateCandidate ??= protocol;
                continue;
            }

            return protocol;
        }

        if (declared is not null && !string.Equals(declared, "dfu", StringComparison.Ordinal))
        {
            return declared;
        }

        return ClassifyKnownFastboot(device.VendorId, device.ProductId)
            ?? hisiUpdateCandidate
            ?? dfuCandidate
            ?? declared;
    }

    /// <summary>Classifies from an explicit VID/PID pair and one interface triple, using the same rules as <see cref="Classify(UsbDeviceInfo)"/>, so topology nodes and endpoint inventory never disagree. Without an interface number the normal-mode Windows Phone NewCombi interface is not claimed.
    /// <para>按显式 VID/PID 与单个接口三元组分类，规则与 <see cref="Classify(UsbDeviceInfo)"/> 完全一致， 因此拓扑节点与端点清单的结论永不分歧。未提供接口号时不认领正常模式 Windows Phone 的 NewCombi 接口。</para></summary>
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
        => Classify(vendorId, productId, interfaceClass, interfaceSubClass, interfaceProtocol, null);

    /// <summary>Classifies from an explicit VID/PID pair, one interface triple and the observed interface number. A known Lumia normal-mode pair claims <c>windowsphone</c> only at the NewCombi interface number (MI_03, or MI_04 for the older combinations) or at the old Combi interface (MI_02) of the current combinations; a verified pair claims <c>ipoverusb</c> only at MI_01. Discovery suppresses a shadowed old Combi endpoint when the same physical device also enumerates its NewCombi endpoint. When no interface triple matches, an exact known Fastboot profile (for example HarmonyOS <c>12D1:1100</c>/<c>12D1:1101</c>) classifies as <c>fastboot</c>.
    /// <para>按显式 VID/PID、单个接口三元组与已观测接口号分类。已知 Lumia 正常模式组合只在 NewCombi 接口号（MI_03，旧组合为 MI_04）或当前组合的旧 Combi 接口（MI_02）上认领 <c>windowsphone</c>；已验证组合只在 MI_01 上认领 <c>ipoverusb</c>。同一物理设备同时枚举 NewCombi 时，发现层会抑制被遮蔽的旧 Combi 端点。接口三元组均未匹配时，精确命中已知 Fastboot 档案（如 HarmonyOS <c>12D1:1100</c>/<c>12D1:1101</c>）组合分类为 <c>fastboot</c>。</para></summary>
    /// <param name="vendorId">USB vendor id.<para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or null when the node carries none.
    /// <para>USB 产品 ID；节点未携带时为 null。</para></param>
    /// <param name="interfaceClass">bInterfaceClass, or null when unknown.
    /// <para>bInterfaceClass；未知时为 null。</para></param>
    /// <param name="interfaceSubClass">bInterfaceSubClass, or null when unknown.
    /// <para>bInterfaceSubClass；未知时为 null。</para></param>
    /// <param name="interfaceProtocol">bInterfaceProtocol, or null when unknown.
    /// <para>bInterfaceProtocol；未知时为 null。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or null when unknown.
    /// <para>已观测的接口号；未知时为 null。</para></param>
    /// <returns>The protocol name, or <see langword="null"/> when nothing identifies a known protocol.
    /// <para>协议名；没有任何已知协议特征时为 <see langword="null"/>。</para></returns>
    public static string? Classify(ushort vendorId, ushort? productId, byte? interfaceClass,
        byte? interfaceSubClass, byte? interfaceProtocol, byte? interfaceNumber)
    {
        var bootrom = ClassifyBootrom(vendorId, productId);
        if (bootrom is not null)
        {
            return bootrom;
        }

        var bridge = ClassifyFtdiBridge(vendorId, productId);
        if (bridge is not null)
        {
            return bridge;
        }

        if (IsQualcommComposite(vendorId, productId) && interfaceNumber is byte number)
        {
            return QualcommFunction(number);
        }

        if (WindowsPhoneNormalModeTable.IsIpOverUsbInterface(vendorId, productId, interfaceNumber))
        {
            return WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;
        }

        return WindowsPhoneNormalModeTable.IsNewCombiInterface(vendorId, productId, interfaceNumber)
            || WindowsPhoneNormalModeTable.IsOldCombiInterface(vendorId, productId, interfaceNumber)
            ? WindowsPhoneNormalModeTable.ProtocolToken
            : ClassifyDeviceInterface(vendorId, interfaceClass, interfaceSubClass, interfaceProtocol)
                ?? ClassifyKnownFastboot(vendorId, productId);
    }

    private static string? ClassifyDeviceInterface(ushort vendorId, byte? interfaceClass, byte? interfaceSubClass,
        byte? interfaceProtocol)
    {
        var protocol = ClassifyInterface(interfaceClass, interfaceSubClass, interfaceProtocol);
        return string.Equals(protocol, "hisi-update", StringComparison.Ordinal) &&
            vendorId != BootPortTable.HuaweiVendorId
            ? null
            : protocol;
    }

    private static string? ClassifyKnownFastboot(ushort vendorId, ushort? productId)
        => FastbootDeviceProfiles.IsKnown(vendorId, productId) ? "fastboot" : null;

    /// <summary>Maps one interface triple to a debug-bridge protocol name.
    /// <para>把单个接口三元组映射到调试桥协议名。</para></summary>
    /// <remarks>
    /// The ADB gadget interface (<c>ff/42/01</c>) and the ADB Debug Cable interface (<c>DC/02/01</c>) both
    /// answer the ADB protocol, so both classify as <c>adb</c>.
    /// <para>ADB gadget 接口（<c>ff/42/01</c>）与 ADB Debug Cable 接口（<c>DC/02/01</c>）都应答 ADB 协议，
    /// 因此都分类为 <c>adb</c>。</para>
    /// </remarks>
    /// <param name="interfaceClass">bInterfaceClass.<para>bInterfaceClass。</para></param>
    /// <param name="interfaceSubClass">bInterfaceSubClass.<para>bInterfaceSubClass。</para></param>
    /// <param name="interfaceProtocol">bInterfaceProtocol.<para>bInterfaceProtocol。</para></param>
    /// <returns><c>hdc</c>, <c>adb</c>, <c>fastboot</c>, <c>hisi-update</c> or <c>dfu</c>, or <see langword="null"/> for any other triple.
    /// <para><c>hdc</c>、<c>adb</c>、<c>fastboot</c>、<c>hisi-update</c> 或 <c>dfu</c>；其它三元组返回 <see langword="null"/>。</para></returns>
    public static string? ClassifyInterface(byte? interfaceClass, byte? interfaceSubClass,
        byte? interfaceProtocol) =>
        (interfaceClass, interfaceSubClass, interfaceProtocol) switch
        {
            (0xff, 0x50, 1) => "hdc",
            (0xff, 0x42, 1) => "adb",
            (0xDC, 0x02, 1) => "adb",
            (0xff, 0x42, 3) => "fastboot",
            (0xff, 0x13, 0x23) => "hisi-update",
            (0xFE, 0x01, 0x01) => "dfu",
            (0xFE, 0x01, 0x02) => "dfu",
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

    private static string? ClassifyWindowsPhone(UsbDeviceInfo device)
    {
        var hasNewCombi = WindowsPhoneNormalModeTable.TryGetNewCombiInterface(device.VendorId, device.ProductId,
            out var newCombi);
        var hasOldCombi = WindowsPhoneNormalModeTable.TryGetOldCombiInterface(device.VendorId, device.ProductId,
            out var oldCombi);
        var hasIpOverUsb = WindowsPhoneNormalModeTable.TryGetIpOverUsbInterface(device.VendorId, device.ProductId,
            out var ipOverUsb);
        if (!hasNewCombi && !hasOldCombi && !hasIpOverUsb)
        {
            return null;
        }

        var observed = ObservedInterfaceNumber(device);
        if (observed is byte interfaceNumber)
        {
            if (hasIpOverUsb && interfaceNumber == ipOverUsb)
            {
                return WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;
            }

            if (hasNewCombi && interfaceNumber == newCombi)
            {
                return WindowsPhoneNormalModeTable.ProtocolToken;
            }

            return hasOldCombi && interfaceNumber == oldCombi ? WindowsPhoneNormalModeTable.ProtocolToken : null;
        }

        if (hasIpOverUsb)
        {
            foreach (var iface in device.Interfaces)
            {
                if (iface.InterfaceNumber == ipOverUsb)
                {
                    return WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;
                }
            }

            foreach (var iface in device.EnumeratedInterfaces)
            {
                if (iface.InterfaceNumber == ipOverUsb)
                {
                    return WindowsPhoneNormalModeTable.IpOverUsbProtocolToken;
                }
            }
        }

        if (hasNewCombi)
        {
            if (MatchesObservedInterface(device, newCombi))
            {
                return WindowsPhoneNormalModeTable.ProtocolToken;
            }
        }

        if (hasOldCombi && MatchesObservedInterface(device, oldCombi))
        {
            return WindowsPhoneNormalModeTable.ProtocolToken;
        }

        return null;
    }

    /// <summary>
    /// Reads the composite interface number carried by the device path or PnP instance id.
    /// <para>读取设备路径或 PnP 实例 ID 携带的复合接口号。</para>
    /// </summary>
    /// <param name="device">The enumerated USB device. <para>已枚举的 USB 设备。</para></param>
    /// <returns>The observed interface number, or <see langword="null"/> when neither path carries one.
    /// <para>已观测的接口号；两个路径都不携带时为 <see langword="null"/>。</para></returns>
    internal static byte? ObservedInterfaceNumber(UsbDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return ReadInterfaceNumber(device.DevicePath) ?? ReadInterfaceNumber(device.DeviceInstanceId);
    }

    /// <summary>
    /// Reports whether one enumerated USB node is the NewCombi interface of its own pair, reading the interface
    /// number from the node path and falling back to its observed interface tables.
    /// <para>报告一个已枚举 USB 节点是否为其所属组合的 NewCombi 接口：优先从节点路径读取接口号，缺失时回退到
    /// 已观测接口表。</para>
    /// </summary>
    /// <param name="device">The enumerated USB device. <para>已枚举的 USB 设备。</para></param>
    /// <returns><see langword="true"/> when the node is the pair's NewCombi interface. <para>节点为该组合的 NewCombi 接口时为 <see langword="true"/>。</para></returns>
    internal static bool IsNewCombiNode(UsbDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!WindowsPhoneNormalModeTable.TryGetNewCombiInterface(device.VendorId, device.ProductId, out var expected))
        {
            return false;
        }

        return ObservedInterfaceNumber(device) is byte observed
            ? observed == expected
            : MatchesObservedInterface(device, expected);
    }

    /// <summary>
    /// Reports whether one enumerated USB node is the old Combi interface of its own pair, reading the interface
    /// number from the node path and falling back to its observed interface tables.
    /// <para>报告一个已枚举 USB 节点是否为其所属组合的旧 Combi 接口：优先从节点路径读取接口号，缺失时回退到
    /// 已观测接口表。</para>
    /// </summary>
    /// <param name="device">The enumerated USB device. <para>已枚举的 USB 设备。</para></param>
    /// <returns><see langword="true"/> when the node is the pair's old Combi interface. <para>节点为该组合的旧 Combi 接口时为 <see langword="true"/>。</para></returns>
    internal static bool IsOldCombiNode(UsbDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (!WindowsPhoneNormalModeTable.TryGetOldCombiInterface(device.VendorId, device.ProductId, out var expected))
        {
            return false;
        }

        return ObservedInterfaceNumber(device) is byte observed
            ? observed == expected
            : MatchesObservedInterface(device, expected);
    }

    private static bool MatchesObservedInterface(UsbDeviceInfo device, byte interfaceNumber)
    {
        foreach (var iface in device.Interfaces)
        {
            if (iface.InterfaceNumber == interfaceNumber)
            {
                return true;
            }
        }

        foreach (var iface in device.EnumeratedInterfaces)
        {
            if (iface.InterfaceNumber == interfaceNumber)
            {
                return true;
            }
        }

        return false;
    }

    private static byte? ReadInterfaceNumber(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        for (var index = 0; index + 4 < path.Length; index++)
        {
            if (path[index] is not ('m' or 'M') || path[index + 1] is not ('i' or 'I') || path[index + 2] != '_')
            {
                continue;
            }

            if (index > 0 && path[index - 1] is not ('&' or '#' or '\\' or '/'))
            {
                continue;
            }

            var high = HexValue(path[index + 3]);
            var low = HexValue(path[index + 4]);
            if (high < 0 || low < 0)
            {
                continue;
            }

            if (index + 5 < path.Length && HexValue(path[index + 5]) >= 0)
            {
                continue;
            }

            return (byte)((high << 4) | low);
        }

        return null;
    }

    private static int HexValue(char value) => value switch
    {
        >= '0' and <= '9' => value - '0',
        >= 'a' and <= 'f' => value - 'a' + 10,
        >= 'A' and <= 'F' => value - 'A' + 10,
        _ => -1,
    };

    /// <summary>
    /// Maps a bootrom VID/PID pair to <c>edl</c>, <c>mtk</c>, <c>rkdl</c>, <c>sunxi</c>, <c>unisoc</c>, <c>hisi</c>, <c>amlogic</c>
    /// or <c>tegra</c>, covering Qualcomm, MediaTek and NVIDIA bootrom and download ports, Rockchip loader ports,
    /// the Allwinner FEL/FES pair, the Kirin VCOM and UNISOC download ports and the Amlogic burning ports. The decision itself is
    /// <see cref="BootPortTable.ProtocolFor"/>; this method exists only so the two public classifiers share one
    /// private call site.
    /// <para>把 bootrom 的 VID/PID 对映射到 <c>edl</c>、<c>mtk</c>、<c>rkdl</c>、<c>sunxi</c>、<c>unisoc</c>、<c>hisi</c>、<c>amlogic</c> 或
    /// <c>tegra</c>，覆盖高通、联发科与 NVIDIA 的 bootrom/下载端口、瑞芯微 loader 端口、全志 FEL/FES 组合、紫光展锐下载端口与
    /// 麒麟 VCOM 与 Amlogic 烧录端口。判定本身由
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