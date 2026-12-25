namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// Known Nokia Lumia normal-mode (Windows Phone) composite interface pairs and the NewCombi function number
/// that carries the Nokia Care Suite JSON-RPC protocol, plus the IpOverUsb function number of the verified NewCombi
/// combinations and the old Combi function number the current combinations expose for Windows Phone 8.0.
/// <para>已知 Nokia Lumia 正常模式（Windows Phone）复合接口的厂商/产品组合、承载 Nokia Care Suite JSON-RPC 协议的
/// NewCombi 功能号、已验证 NewCombi 组合的 IpOverUsb 功能号，以及当前组合为 Windows Phone 8.0 暴露的旧 Combi 功能号。</para>
/// </summary>
/// <remarks>
/// The NewCombi function enumerates as <c>MI_03</c> on current normal-mode Lumia devices and as <c>MI_04</c> on older
/// combinations; <c>MI_00</c> is WPD/MTP and <c>MI_01</c> is IpOverUsb, so neither may ever classify as this protocol.
/// <c>0421:0661</c> is the Lumia 925 (RM-910) observed with MI_03 at bulk OUT 0x09 and IN 0x88; the remaining rows are
/// the known Lumia normal-mode pairs, with the older combinations placing NewCombi at MI_04. The protocol itself is the
/// Nokia Care Suite JSON-RPC set WPinternals reaches through the NewCombi interface GUID
/// <c>{7eaff726-34cc-4204-b09d-f95471b873cf}</c>. The IpOverUsb function enumerates as <c>MI_01</c> on the Lumia 925
/// (0x0421:0x0661) at bulk OUT 0x05 and IN 0x84 under the Windows Device Recovery Tool interface GUID
/// <c>{26fedc4e-6ac3-4241-9e4d-e3d4b2c5c534}</c>, the interface the reference client opens as vendor interface 1; the
/// same function number is claimed for the current NewCombi pairs <c>0x0421:0x0661</c>, <c>0x0421:0x06FC</c> and
/// <c>0x045E:0x0A00</c>. The older <c>MI_04</c> pairs (<c>0x0421:0x0660</c>, <c>0x0421:0x0713</c> and
/// <c>0x045E:0x0A01</c>) have no verified IpOverUsb observation and are deliberately not claimed there.
/// The old Combi function of the current combinations (<c>0x0421:0x0661</c>, <c>0x0421:0x06FC</c> and
/// <c>0x045E:0x0A00</c>) enumerates as <c>MI_02</c> and carries the same Nokia Care Suite JSON-RPC on Windows Phone 8.0;
/// Windows Phone 8.1 devices still enumerate it but leave its bulk endpoints unresponsive, so it is only a fallback
/// when the NewCombi function is absent and discovery drops a shadowed old Combi endpoint. The older <c>MI_04</c>
/// pairs do not claim an old Combi interface.
/// <para>NewCombi 功能在当前正常模式 Lumia 设备上枚举为 <c>MI_03</c>，在旧组合上枚举为 <c>MI_04</c>；<c>MI_00</c> 是
/// WPD/MTP，<c>MI_01</c> 是 IpOverUsb，两者绝不能被分类为该协议。<c>0421:0661</c> 为在 MI_03（批量 OUT 0x09、IN 0x88）
/// 上观测到的 Lumia 925（RM-910）；其余行是已知的 Lumia 正常模式组合，旧组合把 NewCombi 放在 MI_04。协议本身是
/// WPinternals 经 NewCombi 接口 GUID <c>{7eaff726-34cc-4204-b09d-f95471b873cf}</c> 访问的 Nokia Care Suite JSON-RPC 集合。
/// IpOverUsb 功能在 Lumia 925（0x0421:0x0661）上枚举为 <c>MI_01</c>，批量 OUT 0x05、IN 0x84，接口 GUID 为 Windows
/// 设备恢复工具使用的 <c>{26fedc4e-6ac3-4241-9e4d-e3d4b2c5c534}</c>，即参考客户端作为厂商接口 1 打开的接口；当前 NewCombi
/// 组合 <c>0x0421:0x0661</c>、<c>0x0421:0x06FC</c> 与 <c>0x045E:0x0A00</c> 按同一功能号认领。旧的 <c>MI_04</c>
/// 组合（<c>0x0421:0x0660</c>、<c>0x0421:0x0713</c> 与 <c>0x045E:0x0A01</c>）没有经过验证的 IpOverUsb 观测，特意不在该处认领。</para>
/// <para>当前组合（<c>0x0421:0x0661</c>、<c>0x0421:0x06FC</c> 与 <c>0x045E:0x0A00</c>）的旧 Combi 功能枚举为 <c>MI_02</c>，
/// 在 Windows Phone 8.0 上承载同一套 Nokia Care Suite JSON-RPC；Windows Phone 8.1 设备仍枚举它但不响应其批量端点，
/// 因此它只在 NewCombi 缺失时作为回退，发现层会丢弃被 NewCombi 遮蔽的旧 Combi 端点。旧的 <c>MI_04</c> 组合不认领旧
/// Combi 接口。</para>
/// </remarks>
internal static class WindowsPhoneNormalModeTable
{
    /// <summary>Canonical protocol token of the NewCombi JSON-RPC interface. <para>NewCombi JSON-RPC 接口的规范协议标记。</para></summary>
    internal const string ProtocolToken = "windowsphone";

    /// <summary>Canonical protocol token of the IpOverUsb tunnel interface. <para>IpOverUsb 隧道接口的规范协议标记。</para></summary>
    internal const string IpOverUsbProtocolToken = "ipoverusb";

    /// <summary>Interface number of the IpOverUsb function on every claimed pair. <para>每个被认领组合上 IpOverUsb 功能的接口号。</para></summary>
    internal const byte IpOverUsbInterfaceNumber = 1;

    /// <summary>Interface number of the old Combi function on the current combinations. <para>当前组合上旧 Combi 功能的接口号。</para></summary>
    internal const byte OldCombiInterfaceNumber = 2;

    /// <summary>One known pair and the interface numbers that carry NewCombi and, when present, the old Combi for it.
    /// <para>一个已知组合及其承载 NewCombi 的接口号，以及在存在时承载旧 Combi 的接口号。</para></summary>
    /// <param name="VendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="ProductId">USB product id. <para>USB 产品 ID。</para></param>
    /// <param name="InterfaceNumber">The NewCombi interface number, 3 or 4. <para>NewCombi 接口号，3 或 4。</para></param>
    /// <param name="OldCombiInterfaceNumber">The old Combi interface number, 2, or <see langword="null"/> when the pair claims none. <para>旧 Combi 接口号 2；该组合不认领时为 <see langword="null"/>。</para></param>
    internal readonly record struct Entry(ushort VendorId, ushort ProductId, byte InterfaceNumber,
        byte? OldCombiInterfaceNumber);

    /// <summary>The known Lumia normal-mode pairs in match order; each pair appears once.
    /// <para>已知的 Lumia 正常模式组合，按匹配顺序排列；每个组合只出现一次。</para></summary>
    internal static readonly Entry[] Entries =
    [
        new(0x0421, 0x0661, 3, 2),
        new(0x0421, 0x06FC, 3, 2),
        new(0x045E, 0x0A00, 3, 2),
        new(0x0421, 0x0660, 4, null),
        new(0x0421, 0x0713, 4, null),
        new(0x045E, 0x0A01, 4, null),
    ];

    /// <summary>Vendor/product pairs whose IpOverUsb function is the verified <c>MI_01</c> interface.
    /// <para>其 IpOverUsb 功能为已验证 <c>MI_01</c> 接口的厂商/产品组合。</para></summary>
    private static readonly (ushort VendorId, ushort ProductId)[] IpOverUsbPairs =
    [
        (0x0421, 0x0661),
        (0x0421, 0x06FC),
        (0x045E, 0x0A00),
    ];

    /// <summary>Resolves the NewCombi interface number of one vendor/product pair.
    /// <para>解析某个厂商/产品组合的 NewCombi 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives the NewCombi interface number when the pair is known.
    /// <para>组合已知时接收 NewCombi 接口号。</para></param>
    /// <returns><see langword="true"/> when the pair is a known normal-mode Lumia pair.
    /// <para>组合为已知正常模式 Lumia 组合时为 <see langword="true"/>。</para></returns>
    internal static bool TryGetNewCombiInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var entry in Entries)
            {
                if (entry.VendorId == vendorId && entry.ProductId == product)
                {
                    interfaceNumber = entry.InterfaceNumber;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>Reports whether one observed interface number is the NewCombi interface of a known pair.
    /// <para>报告某个观测到的接口号是否为某个已知组合的 NewCombi 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the exact NewCombi interface of a table row.
    /// <para>仅为表内行的精确 NewCombi 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsNewCombiInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && TryGetNewCombiInterface(vendorId, productId, out var expected)
            && number == expected;

    /// <summary>
    /// Resolves the IpOverUsb interface number of one verified vendor/product pair.
    /// <para>解析一个已验证厂商/产品组合的 IpOverUsb 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives <c>MI_01</c> when the pair is claimed. <para>组合被认领时接收 <c>MI_01</c>。</para></param>
    /// <returns><see langword="true"/> only for a pair whose IpOverUsb interface is verified.
    /// <para>仅为已验证 IpOverUsb 接口的组合时返回 <see langword="true"/>。</para></returns>
    internal static bool TryGetIpOverUsbInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var pair in IpOverUsbPairs)
            {
                if (pair.VendorId == vendorId && pair.ProductId == product)
                {
                    interfaceNumber = IpOverUsbInterfaceNumber;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>
    /// Reports whether one observed interface number is the IpOverUsb interface of a verified pair.
    /// <para>报告某个观测到的接口号是否为已验证组合的 IpOverUsb 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the <c>MI_01</c> interface of a verified pair.
    /// <para>仅为已验证组合的 <c>MI_01</c> 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsIpOverUsbInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && number == IpOverUsbInterfaceNumber
            && TryGetIpOverUsbInterface(vendorId, productId, out _);

    /// <summary>
    /// Resolves the old Combi interface number of one vendor/product pair that claims one.
    /// <para>解析一个认领旧 Combi 接口的厂商/产品组合的旧 Combi 接口号。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Receives <c>MI_02</c> when the pair claims an old Combi interface.
    /// <para>组合认领旧 Combi 接口时接收 <c>MI_02</c>。</para></param>
    /// <returns><see langword="true"/> only for a pair with an old Combi interface.
    /// <para>仅为带旧 Combi 接口的组合时返回 <see langword="true"/>。</para></returns>
    internal static bool TryGetOldCombiInterface(ushort vendorId, ushort? productId, out byte interfaceNumber)
    {
        if (productId is ushort product)
        {
            foreach (var entry in Entries)
            {
                if (entry.VendorId == vendorId && entry.ProductId == product
                    && entry.OldCombiInterfaceNumber is byte oldCombi)
                {
                    interfaceNumber = oldCombi;
                    return true;
                }
            }
        }

        interfaceNumber = 0;
        return false;
    }

    /// <summary>
    /// Reports whether one observed interface number is the old Combi interface of a claiming pair.
    /// <para>报告某个观测到的接口号是否为某个认领组合的旧 Combi 接口。</para>
    /// </summary>
    /// <param name="vendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unknown.
    /// <para>USB 产品 ID；未知时为 <see langword="null"/>。</para></param>
    /// <param name="interfaceNumber">Observed interface number, or <see langword="null"/> when unknown.
    /// <para>已观测的接口号；未知时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> only for the <c>MI_02</c> old Combi interface of a claiming pair.
    /// <para>仅为认领组合的 <c>MI_02</c> 旧 Combi 接口时返回 <see langword="true"/>。</para></returns>
    internal static bool IsOldCombiInterface(ushort vendorId, ushort? productId, byte? interfaceNumber)
        => interfaceNumber is byte number
            && number == OldCombiInterfaceNumber
            && TryGetOldCombiInterface(vendorId, productId, out _);
}
