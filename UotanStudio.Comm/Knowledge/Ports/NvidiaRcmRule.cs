namespace UotanStudio.Comm.Knowledge.Ports;

/// <summary>
/// The NVIDIA RCM port rule: the NVIDIA vendor id plus the four RCM device ids matched through a low-byte mask.
/// <para>NVIDIA RCM 端口规则：NVIDIA 厂商 ID 加上经低字节掩码匹配的四个 RCM 设备 ID。</para>
/// </summary>
/// <remarks>
/// RCM matching compares only the low byte of a product id, so callers must never compare whole product ids.
/// The rule stays a predicate for that reason rather than becoming rows.
/// <para>RCM 匹配只比较产品 ID 的低字节，因此调用方绝不能比较完整产品 ID。
/// 正因如此，该规则保留为判定函数而不展开为行。</para>
/// </remarks>
internal static class NvidiaRcmRule
{
    /// <summary>NVIDIA's USB vendor id. <para>NVIDIA 的 USB 厂商 ID。</para></summary>
    internal const ushort NvidiaVendorId = 0x0955;

    /// <summary>
    /// The mask that reduces a product id to the RCM device id used for matching.
    /// <para>把产品 ID 归约为用于匹配的 RCM 设备 ID 的掩码。</para>
    /// </summary>
    internal const ushort ProductIdMask = 0x00FF;

    /// <summary>RCM device id of Tegra 2. <para>Tegra 2 的 RCM 设备 ID。</para></summary>
    internal const byte Tegra20RcmDeviceId = 0x20;

    /// <summary>RCM device id of Tegra 3. <para>Tegra 3 的 RCM 设备 ID。</para></summary>
    internal const byte Tegra30RcmDeviceId = 0x30;

    /// <summary>RCM device id of Tegra 4. <para>Tegra 4 的 RCM 设备 ID。</para></summary>
    internal const byte Tegra114RcmDeviceId = 0x35;

    /// <summary>RCM device id of Tegra K1. <para>Tegra K1 的 RCM 设备 ID。</para></summary>
    internal const byte Tegra124RcmDeviceId = 0x40;

    /// <summary>
    /// The RCM device ids, one per Tegra generation.
    /// <para>RCM 设备 ID，每个对应一个 Tegra 代际。</para>
    /// </summary>
    internal static readonly ushort[] RcmDeviceIds =
    [
        Tegra20RcmDeviceId,
        Tegra30RcmDeviceId,
        Tegra114RcmDeviceId,
        Tegra124RcmDeviceId,
    ];

    /// <summary>
    /// The concrete 16-bit NVIDIA APX hardware product ids the official APX driver claims for the four RCM
    /// device-id classes, each pairing a board high byte (0x70 through 0x7F) with one low-byte RCM device id.
    /// <para>官方 APX 驱动为四个 RCM 设备 ID 类别声明的具体 16 位 NVIDIA APX 硬件产品 ID，每个由板级高字节
    /// （0x70 至 0x7F）与一个低字节 RCM 设备 ID 组合而成。</para>
    /// </summary>
    /// <remarks>
    /// The classifier matches these classes by low byte, so a hardware id used for a driver signature must carry
    /// the real 16-bit product id rather than the bare low-byte device id.
    /// <para>分类器按低字节匹配这些类别，因此用于驱动签名的硬件 ID 必须携带真实的 16 位产品 ID，而不是裸低字节设备 ID。</para>
    /// </remarks>
    internal static readonly ushort[] KnownRcmProductIds = BuildKnownRcmProductIds();

    private static ushort[] BuildKnownRcmProductIds()
    {
        var productIds = new ushort[0x10 * RcmDeviceIds.Length];
        var index = 0;
        for (var highByte = 0x70; highByte <= 0x7F; highByte++)
        {
            foreach (var lowByte in RcmDeviceIds)
            {
                productIds[index++] = (ushort)((highByte << 8) | lowByte);
            }
        }

        return productIds;
    }

    /// <summary>
    /// Reports whether a product id is an RCM device id once the low-byte mask is applied.
    /// <para>套用低字节掩码后，报告产品 ID 是否为 RCM 设备 ID。</para>
    /// </summary>
    /// <param name="productId">The USB product id. <para>USB 产品 ID。</para></param>
    /// <returns><see langword="true"/> when the low byte names an RCM device.
    /// <para>低字节指向一个 RCM 设备时为 <see langword="true"/>。</para></returns>
    internal static bool IsRcmProduct(ushort productId)
        => RcmDeviceIds.Contains((ushort)(productId & ProductIdMask));

    /// <summary>
    /// Reports whether a vendor/product pair is an RCM endpoint: NVIDIA's vendor id plus an RCM product id.
    /// <para>报告某个厂商/产品组合是否为 RCM 端点：NVIDIA 厂商 ID 加 RCM 产品 ID。</para>
    /// </summary>
    /// <param name="vendorId">The USB vendor id. <para>USB 厂商 ID。</para></param>
    /// <param name="productId">The USB product id. <para>USB 产品 ID。</para></param>
    /// <returns><see langword="true"/> only when both parts match, so other NVIDIA products such as a Tegra
    /// fastboot port are rejected. <para>仅当两部分都匹配时为 <see langword="true"/>，因此其它 NVIDIA 产品（例如
    /// Tegra fastboot 端口）会被拒绝。</para></returns>
    internal static bool IsEndpoint(ushort vendorId, ushort productId)
        => vendorId == NvidiaVendorId && IsRcmProduct(productId);
}