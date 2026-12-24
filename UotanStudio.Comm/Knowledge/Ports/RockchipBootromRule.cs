namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// The Rockchip boot ROM port rule: one vendor id, a product-id range and the mass-storage pairs rejected before a
/// loader is sought.
/// <para>瑞芯微 boot ROM 端口规则：一个厂商 ID、一个产品 ID 区间，以及在寻找 loader 之前先行拒绝的大容量存储组合。</para>
/// </summary>
/// <remarks>
/// This is port-classification knowledge rather than wire behaviour, so it lives in the knowledge layer and the
/// protocol reads it from here. The rule is expressed as a predicate instead of rows because matching is
/// range-based: a product id belongs to the boot ROM range when its high byte is non-zero, or when it is one of
/// the explicitly known ids below.
/// <para>这是端口分类知识而非线路行为，因此它位于知识层，协议从这里读取。该规则以判定函数而非行来表达，因为
/// 匹配按区间进行：产品 ID 的高字节非零，或属于下面显式列出的已知取值时，就属于 boot ROM 区间。</para>
/// </remarks>
internal static class RockchipBootromRule
{
    /// <summary>Rockchip's USB vendor id. <para>瑞芯微的 USB 厂商 ID。</para></summary>
    internal const ushort RockchipVendorId = 0x2207;

    /// <summary>
    /// Curated product ids documented as Rockchip boot ROM or loader ports, used to enumerate concrete hardware
    /// ids for driver pre-installation alongside the non-zero high byte rule.
    /// <para>已记载为瑞芯微 boot ROM 或 loader 端口的精选产品 ID，用于在高字节非零规则之外为驱动预装枚举具体
    /// 硬件 ID。</para>
    /// </summary>
    internal static readonly ushort[] KnownBootromProductIds =
    [
        0x281A,
        0x290A,
        0x292A,
        0x300A,
        0x300B,
        0x301A,
        0x310A,
        0x310B,
        0x310C,
        0x320A,
        0x320B,
        0x320C,
        0x330A,
        0x330B,
        0x330C,
        0x350A,
        0x350B,
    ];

    /// <summary>
    /// VID/PID pairs excluded before checking for a Rockchip port: mass-storage implementations
    /// whose product ids fall inside the boot ROM numeric range but that answer no loader command.
    /// <para>在判定瑞芯微端口之前先排除的 VID/PID 组合：这些大容量存储实现的产品 ID 虽落在 boot ROM 数字
    /// 区间内，却不应答任何 loader 命令。</para>
    /// </summary>
    internal static readonly (ushort VendorId, ushort ProductId)[] MscExcludedDevices =
    [
        (0x071B, 0x3203),
        (0x071B, 0x3205),
        (0x0BB4, 0x2910),
        (0x2207, 0x0000),
        (0x2207, 0x0010),
    ];

    /// <summary>
    /// Reports whether a product id belongs to the boot ROM product range.
    /// <para>报告产品 ID 是否属于 boot ROM 产品区间。</para>
    /// </summary>
    /// <param name="productId">The USB product id to test. <para>待判定的 USB 产品 ID。</para></param>
    /// <returns><see langword="true"/> when the product id can be a boot ROM port.
    /// <para>该产品 ID 可能是 boot ROM 端口时为 <see langword="true"/>。</para></returns>
    internal static bool IsBootromProduct(ushort productId)
        => (productId >> 8) != 0 || KnownBootromProductIds.Contains(productId);

    /// <summary>
    /// Reports whether a VID/PID pair is one of the mass-storage ports excluded from Rockchip detection.
    /// <para>报告某个 VID/PID 组合是否属于被排除在瑞芯微端口识别之外的大容量存储端口。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id. <para>USB 产品 ID。</para></param>
    /// <returns><see langword="true"/> when the pair must not be treated as a Rockchip port.
    /// <para>该组合不得被视为瑞芯微端口时为 <see langword="true"/>。</para></returns>
    internal static bool IsMscExcluded(ushort vendorId, ushort productId)
        => MscExcludedDevices.Contains((vendorId, productId));
}