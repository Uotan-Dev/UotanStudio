namespace UotanStudio.Comm.Knowledge.Ports;

internal static class RockchipBootromRule
{
    internal const ushort RockchipVendorId = 0x2207;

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