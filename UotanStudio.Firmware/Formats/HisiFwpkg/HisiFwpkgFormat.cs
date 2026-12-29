namespace UotanStudio.Firmware.Formats.HisiFwpkg;

/// <summary>
/// Header constants and flag predicates for HiSilicon FWPKG firmware packages.
/// <para>海思 FWPKG 固件包的头部常量与标志判定。</para>
/// </summary>
/// <remarks>
/// The legacy package begins with flag <c>0xEFBEADDF</c> and 32-byte image names; newer packages use a flag in
/// <c>0xEFBEADD0</c>..<c>0xEFBEADDE</c>, a 260-byte version name and 260-byte image names. Both variants store at
/// most <see cref="MaximumImageCount"/> images.
/// <para>旧格式包以标志 <c>0xEFBEADDF</c> 开头并使用 32 字节镜像名；新格式包的标志位于
/// <c>0xEFBEADD0</c>..<c>0xEFBEADDE</c>，带 260 字节版本名与 260 字节镜像名。两种变体最多存储
/// <see cref="MaximumImageCount"/> 个镜像。</para>
/// </remarks>
public static class HisiFwpkgFormat
{
    /// <summary>Header flag of the legacy FWPKG layout. <para>旧版 FWPKG 布局的头部标志。</para></summary>
    /// <value>The literal <c>0xEFBEADDF</c> read as a little-endian 32-bit integer at offset 0.
    /// <para>在偏移 0 以 little-endian 32 位整数读出的字面量 <c>0xEFBEADDF</c>。</para></value>
    public const uint LegacyFlag = 0xEFBEADDF;

    /// <summary>Lowest header flag of the new FWPKG layout. <para>新版 FWPKG 布局的最小头部标志。</para></summary>
    /// <value>The inclusive lower bound <c>0xEFBEADD0</c> of the new-format flag range.
    /// <para>新格式标志范围的下界（含）<c>0xEFBEADD0</c>。</para></value>
    public const uint NewFlagMinimum = 0xEFBEADD0;

    /// <summary>Highest header flag of the new FWPKG layout. <para>新版 FWPKG 布局的最大头部标志。</para></summary>
    /// <value>The inclusive upper bound <c>0xEFBEADDE</c> of the new-format flag range.
    /// <para>新格式标志范围的上界（含）<c>0xEFBEADDE</c>。</para></value>
    public const uint NewFlagMaximum = 0xEFBEADDE;

    /// <summary>Largest image count accepted from one package. <para>单个包允许的最大镜像数量。</para></summary>
    /// <value>The entry count limit <c>0xFF</c>; a package declaring more entries is rejected before its entry table is read.
    /// <para>条目数量的 <c>0xFF</c> 上限；声明更多条目的包会在读取条目表之前被拒绝。</para></value>
    public const int MaximumImageCount = 0xFF;

    /// <summary>Size of the fields shared by both header layouts. <para>两种头部布局共有的字段长度。</para></summary>
    /// <value>The 12-byte prefix holding flag, CRC, image count and total file size.
    /// <para>由标志、CRC、镜像数量与文件总长度组成的 12 字节前缀。</para></value>
    public const int CommonHeaderSize = 12;

    internal const int LegacyImageNameLength = 32;
    internal const int NewImageNameLength = 260;
    internal const int NewVersionNameLength = 260;
    internal const int LegacyImageEntrySize = 52;
    internal const int NewImageEntrySize = 280;

    /// <summary>
    /// Determines whether a header flag belongs to either supported FWPKG layout.
    /// <para>判断头部标志是否属于任一受支持的 FWPKG 布局。</para>
    /// </summary>
    /// <param name="flag">Flag value read from offset 0. <para>从偏移 0 读取的标志值。</para></param>
    /// <returns><see langword="true"/> for <see cref="LegacyFlag"/> or a flag in the new range; otherwise <see langword="false"/>.
    /// <para><see cref="LegacyFlag"/> 或新格式范围内的标志返回 <see langword="true"/>；否则返回 <see langword="false"/>。</para></returns>
    public static bool IsSupportedFlag(uint flag)
        => flag == LegacyFlag || IsNewFlag(flag);

    /// <summary>
    /// Determines whether a flag selects the new FWPKG layout.
    /// <para>判断标志是否选择新版 FWPKG 布局。</para>
    /// </summary>
    /// <param name="flag">Flag value read from offset 0. <para>从偏移 0 读取的标志值。</para></param>
    /// <returns><see langword="true"/> when the flag lies in <see cref="NewFlagMinimum"/>..<see cref="NewFlagMaximum"/> inclusive.
    /// <para>标志位于 <see cref="NewFlagMinimum"/>..<see cref="NewFlagMaximum"/>（含）时返回 <see langword="true"/>。</para></returns>
    public static bool IsNewFlag(uint flag)
        => flag >= NewFlagMinimum && flag <= NewFlagMaximum;
}