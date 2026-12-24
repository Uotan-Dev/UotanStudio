namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// Known Nokia Lumia normal-mode (Windows Phone) composite interface pairs and the NewCombi function number
/// that carries the Nokia Care Suite JSON-RPC protocol.
/// <para>已知 Nokia Lumia 正常模式（Windows Phone）复合接口的厂商/产品组合，以及承载 Nokia Care Suite JSON-RPC 协议
/// 的 NewCombi 功能号。</para>
/// </summary>
/// <remarks>
/// The NewCombi function enumerates as <c>MI_03</c> on current normal-mode Lumia devices and as <c>MI_04</c> on older
/// combinations; <c>MI_00</c> is WPD/MTP and <c>MI_01</c> is IpOverUsb, so neither may ever classify as this protocol.
/// <c>0421:0661</c> is the Lumia 925 (RM-910) observed with MI_03 at bulk OUT 0x09 and IN 0x88; the remaining rows are
/// the known Lumia normal-mode pairs, with the older combinations placing NewCombi at MI_04. The protocol itself is the
/// Nokia Care Suite JSON-RPC set WPinternals reaches through the NewCombi interface GUID
/// <c>{7eaff726-34cc-4204-b09d-f95471b873cf}</c>.
/// <para>NewCombi 功能在当前正常模式 Lumia 设备上枚举为 <c>MI_03</c>，在旧组合上枚举为 <c>MI_04</c>；<c>MI_00</c> 是
/// WPD/MTP，<c>MI_01</c> 是 IpOverUsb，两者绝不能被分类为该协议。<c>0421:0661</c> 为在 MI_03（批量 OUT 0x09、IN 0x88）
/// 上观测到的 Lumia 925（RM-910）；其余行是已知的 Lumia 正常模式组合，旧组合把 NewCombi 放在 MI_04。协议本身是
/// WPinternals 经 NewCombi 接口 GUID <c>{7eaff726-34cc-4204-b09d-f95471b873cf}</c> 访问的 Nokia Care Suite JSON-RPC 集合。</para>
/// </remarks>
internal static class WindowsPhoneNormalModeTable
{
    /// <summary>Canonical protocol token of the NewCombi JSON-RPC interface. <para>NewCombi JSON-RPC 接口的规范协议标记。</para></summary>
    internal const string ProtocolToken = "windowsphone";

    /// <summary>One known pair and the interface number that carries NewCombi for it.
    /// <para>一个已知组合及其承载 NewCombi 的接口号。</para></summary>
    /// <param name="VendorId">USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="ProductId">USB product id. <para>USB 产品 ID。</para></param>
    /// <param name="InterfaceNumber">The NewCombi interface number, 3 or 4. <para>NewCombi 接口号，3 或 4。</para></param>
    internal readonly record struct Entry(ushort VendorId, ushort ProductId, byte InterfaceNumber);

    /// <summary>The known Lumia normal-mode pairs in match order; each pair appears once.
    /// <para>已知的 Lumia 正常模式组合，按匹配顺序排列；每个组合只出现一次。</para></summary>
    internal static readonly Entry[] Entries =
    [
        new(0x0421, 0x0661, 3),
        new(0x0421, 0x06FC, 3),
        new(0x045E, 0x0A00, 3),
        new(0x0421, 0x0660, 4),
        new(0x0421, 0x0713, 4),
        new(0x045E, 0x0A01, 4),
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
}