namespace UotanStudio.Comm.Protocols.Mtk.Profile;

/// <summary>
/// Maps Boot ROM hardware codes to the hardware codes declared by download-agent directory entries.
/// Unlisted codes are returned unchanged; this is identity translation, not a wildcard match.
/// <para>将 Boot ROM 硬件码映射到下载代理目录条目声明的硬件码。未列出的硬件码原样返回；本映射只做身份换算，不是通配匹配。</para>
/// </summary>
public static class MtkBromDaHardwareMap
{
    private static readonly IReadOnlyDictionary<ushort, ushort> BromToDaCodes = new Dictionary<ushort, ushort>
    {
        [0x0279] = 0x6797,
        [0x0321] = 0x6735,
        [0x0326] = 0x6755,
        [0x0335] = 0x6735,
        [0x0337] = 0x6735,
        [0x0507] = 0x6758,
        [0x0551] = 0x6757,
        [0x0562] = 0x6799,
        [0x0601] = 0x6755,
        [0x0633] = 0x6570,
        [0x0688] = 0x6758,
        [0x0690] = 0x6763,
        [0x0699] = 0x6739,
        [0x0707] = 0x6768,
        [0x0717] = 0x6761,
        [0x0725] = 0x6779,
        [0x0766] = 0x6765,
        [0x0788] = 0x6771,
        [0x0813] = 0x6785,
        [0x0816] = 0x6885,
        [0x0886] = 0x6873,
        [0x0908] = 0x8696,
        [0x0930] = 0x8195,
        [0x0950] = 0x6893,
        [0x0959] = 0x6877,
        [0x0989] = 0x6833,
        [0x0996] = 0x6853,
        [0x1066] = 0x6781,
        [0x8172] = 0x8173,
        [0x8176] = 0x8173
    };

    /// <summary>
    /// Resolves the DA-directory hardware code corresponding to a Boot ROM hardware code.
    /// <para>解析与给定 Boot ROM 硬件码对应的 DA 目录硬件码。</para>
    /// </summary>
    /// <param name="bromHardwareCode">The hardware code reported by the Boot ROM handshake.<para>Boot ROM 握手上报的硬件码。</para></param>
    /// <returns>The mapped DA hardware code, or the input code when no mapping exists.<para>映射后的 DA 硬件码；无映射时原样返回输入值。</para></returns>
    public static ushort ResolveDaHardwareCode(ushort bromHardwareCode) =>
        BromToDaCodes.TryGetValue(bromHardwareCode, out var daHardwareCode) ? daHardwareCode : bromHardwareCode;
}