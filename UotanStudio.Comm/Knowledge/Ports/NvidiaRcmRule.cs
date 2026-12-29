namespace UotanStudio.Comm.Knowledge.Ports;

internal static class NvidiaRcmRule
{
    internal const ushort NvidiaVendorId = 0x0955;

    internal const ushort ProductIdMask = 0x00FF;

    internal const byte Tegra20RcmDeviceId = 0x20;

    internal const byte Tegra30RcmDeviceId = 0x30;

    internal const byte Tegra114RcmDeviceId = 0x35;

    internal const byte Tegra124RcmDeviceId = 0x40;

    internal static readonly ushort[] RcmDeviceIds =
    [
        Tegra20RcmDeviceId,
        Tegra30RcmDeviceId,
        Tegra114RcmDeviceId,
        Tegra124RcmDeviceId,
    ];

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