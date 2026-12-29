namespace UotanStudio.Comm.Protocols.Fastboot;

internal enum FastbootMatchMode
{
    /// <summary>
    /// Only match devices exposing the standard fastboot interface
    /// (class 0xFF, subclass 0x42, protocol 0x03). This is the default; it never claims devices whose
    /// interface metadata is unavailable.
    /// <para>仅匹配暴露标准 fastboot 接口（class 0xFF、subclass 0x42、protocol 0x03）的设备。
    /// 这是默认行为；接口元数据不可用时绝不匹配。</para>
    /// </summary>
    InterfaceOnly = 0,

    /// <summary>
    /// Match the standard fastboot interface first; additionally accept devices listed in
    /// <see cref="FastbootDeviceProfiles.Default"/> by exact vendor/product id pair,
    /// even when their interface descriptor is not the standard fastboot one
    /// (e.g. legacy Amazon Kindle bootloaders).
    /// <para>优先匹配标准 fastboot 接口；此外按精确的厂商/产品 ID 对匹配
    /// <see cref="FastbootDeviceProfiles.Default"/> 中列出的设备，
    /// 即使其接口描述符并非标准 fastboot 接口（如老款 Amazon Kindle bootloader）。</para>
    /// </summary>
    InterfaceOrKnownVidPid = 1
}

internal sealed class FastbootDeviceProfile(ushort vendorId, ushort productId, string name)
{
    /// <summary>
    /// Gets the USB vendor id (VID).
    /// <para>获取 USB 厂商 ID（VID）。</para>
    /// </summary>
    public ushort VendorId { get; } = vendorId;

    /// <summary>
    /// Gets the USB product id (PID).
    /// <para>获取 USB 产品 ID（PID）。</para>
    /// </summary>
    public ushort ProductId { get; } = productId;

    /// <summary>
    /// Gets a human-readable name for the device family.
    /// <para>获取设备系列的易读名称。</para>
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Determines whether the given vendor/product id pair matches this profile.
    /// <para>判断给定的厂商/产品 ID 对是否匹配该档案。</para>
    /// </summary>
    public bool Matches(ushort vendorId, ushort productId)
        => VendorId == vendorId && ProductId == productId;
}

internal static class FastbootDeviceProfiles
{
    /// <summary>
    /// Gets the built-in known fastboot device profiles. Every entry pins an exact
    /// VID+PID pair; whole-vendor wildcard entries are deliberately excluded so that
    /// non-fastboot devices sharing a vendor id are never claimed.
    /// <para>获取内置的已知 fastboot 设备档案。每个条目都固定精确的 VID+PID 对；
    /// 刻意排除整厂商通配条目，避免误认同厂商下的非 fastboot 设备。</para>
    /// </summary>
    public static IReadOnlyList<FastbootDeviceProfile> Default { get; } =
    [
        new FastbootDeviceProfile(0x1949, 0x0006, "Amazon Kindle Fire (stock bootloader)"),
        new FastbootDeviceProfile(0x18D1, 0x0100, "Amazon Kindle Fire (FFF bootloader)"),
        new FastbootDeviceProfile(0x361C, 0x1001, "SpacemiT K1/K3 fastboot (BootROM FDL / U-Boot gadget)"),
        new FastbootDeviceProfile(0x12D1, 0x1100, "Huawei HarmonyOS fastboot (rescue mode)"),
        new FastbootDeviceProfile(0x12D1, 0x1101, "Huawei HarmonyOS fastboot")
    ];

    /// <summary>Searches the default profiles for one exact vendor/product pair.
    /// <para>在默认档案中按精确厂商/产品 ID 对查找。</para></summary>
    /// <param name="vendorId">USB vendor id.<para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unavailable.<para>USB 产品 ID；不可用时为 <see langword="null"/>。</para></param>
    /// <returns>The matching profile, or <see langword="null"/> when none matches.<para>匹配的档案；无匹配时为 <see langword="null"/>。</para></returns>
    internal static FastbootDeviceProfile? Find(ushort vendorId, ushort? productId)
    {
        if (productId is not ushort pid)
        {
            return null;
        }

        foreach (var profile in Default)
        {
            if (profile.Matches(vendorId, pid))
            {
                return profile;
            }
        }

        return null;
    }

    /// <summary>Reports whether one exact vendor/product pair is a known non-standard fastboot device.
    /// <para>报告某个精确厂商/产品 ID 对是否为已知的非标准 Fastboot 设备。</para></summary>
    /// <param name="vendorId">USB vendor id.<para>USB 厂商 ID。</para></param>
    /// <param name="productId">USB product id, or <see langword="null"/> when unavailable.<para>USB 产品 ID；不可用时为 <see langword="null"/>。</para></param>
    /// <returns><see langword="true"/> when a profile matches the pair.<para>档案匹配该组合时为 <see langword="true"/>。</para></returns>
    internal static bool IsKnown(ushort vendorId, ushort? productId)
        => Find(vendorId, productId) is not null;
}