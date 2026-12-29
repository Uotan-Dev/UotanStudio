namespace UotanStudio.Comm.Protocols.Mtk.Profile;

/// <summary>Display-only estimates, independent of supported loader profiles.
/// <para>仅供显示的协议推测，与加载器支持的配置相互独立。</para></summary>
public enum MtkDaProtocolHint
{
    /// <summary>Legacy DA. <para>传统 DA。</para></summary>
    Legacy,
    /// <summary>Legacy IoT variant. <para>传统 DA 的物联网变体。</para></summary>
    LegacyIoT,
    /// <summary>Packet-based XFlash. <para>分包式 XFlash。</para></summary>
    XFlash,
    /// <summary>XML DA. <para>XML 下载代理。</para></summary>
    Xml
}

/// <summary>Provides display hints from the boot hardware code, not a negotiated DA or a loader selection.
/// <para>根据启动硬件码提供显示提示，不表示已协商的 DA，也不用于选择加载器。</para></summary>
public static class MtkChipCatalog
{
    /// <summary>Checks whether an IoT boot sequence is implemented, not just estimated.
    /// <para>检查是否已实现该物联网引导流程，而非仅推测协议族。</para></summary>
    /// <param name="hardwareCode">Raw boot hardware code. <para>启动握手原始硬件码。</para></param>
    /// <returns>True for supported IoT variants. <para>支持的物联网变体返回真。</para></returns>
    public static bool SupportsLegacyIoT(ushort hardwareCode) =>
        hardwareCode is 0x6261 or 0x2523 or 0x2625 or 0x7682 or 0x7686 or 0x5932;

    /// <summary>Looks up all model names sharing the code and the expected download protocol.
    /// <para>查找共享该硬件码的候选型号及预计的下载协议。</para></summary>
    /// <param name="hardwareCode">The unmodified FD reply code. <para>FD 命令返回的原始硬件码。</para></param>
    /// <returns>Model candidates and protocol; each unknown field is null.
    /// <para>候选型号与协议；没有依据的字段各自为 null。</para></returns>
    public static (string? Models, MtkDaProtocolHint? ExpectedProtocol) Lookup(ushort hardwareCode) => hardwareCode switch
    {
        0x0321 => ("MT6735/T,MT8735A", MtkDaProtocolHint.Legacy),
        0x0335 => ("MT6737M/MT6735G", MtkDaProtocolHint.Legacy),
        0x0337 => ("MT6753", MtkDaProtocolHint.Legacy),
        0x6516 => ("MT6516", MtkDaProtocolHint.Legacy),
        0x6571 => ("MT6571", MtkDaProtocolHint.Legacy),
        0x6572 => ("MT6572", MtkDaProtocolHint.Legacy),
        0x6573 => ("MT6573/MT6260", MtkDaProtocolHint.Legacy),
        0x6575 => ("MT6575/MT8317", MtkDaProtocolHint.Legacy),
        0x6577 => ("MT6577", MtkDaProtocolHint.Legacy),
        0x6580 => ("MT6580", MtkDaProtocolHint.Legacy),
        0x6582 => ("MT6582/MT6574/MT8382", MtkDaProtocolHint.Legacy),
        0x6583 => ("MT6583/MT6589", MtkDaProtocolHint.Legacy),
        0x6592 => ("MT6592/MT8392", MtkDaProtocolHint.Legacy),
        0x6595 => ("MT6595", MtkDaProtocolHint.Legacy),
        0x6752 => ("MT6752", MtkDaProtocolHint.Legacy),
        0x6795 => ("MT6795", MtkDaProtocolHint.Legacy),
        0x8127 => ("MT8127/MT3367/AC8227L", MtkDaProtocolHint.Legacy),
        0x8135 => ("MT8135", MtkDaProtocolHint.Legacy),
        0x8163 => ("MT8163", MtkDaProtocolHint.Legacy),
        0x8172 => ("MT8173", MtkDaProtocolHint.Legacy),
        0x8173 => ("MT8173", MtkDaProtocolHint.Legacy),
        0x8176 => ("MT8176", MtkDaProtocolHint.Legacy),
        0x8590 => ("MT8590/MT7683/MT8521/MT7623", MtkDaProtocolHint.Legacy),

        0x2523 => ("MT2523", MtkDaProtocolHint.LegacyIoT),
        0x2601 => ("MT2601", MtkDaProtocolHint.LegacyIoT),
        0x2625 => ("MT2625", MtkDaProtocolHint.LegacyIoT),
        0x5932 => ("MT5932", MtkDaProtocolHint.LegacyIoT),
        0x6225 => ("MT6225", MtkDaProtocolHint.LegacyIoT),
        0x6226 => ("MT6226", MtkDaProtocolHint.LegacyIoT),
        0x6236 => ("MT6236", MtkDaProtocolHint.LegacyIoT),
        0x6238 => ("MT6238", MtkDaProtocolHint.LegacyIoT),
        0x6253 => ("MT6253", MtkDaProtocolHint.LegacyIoT),
        0x6255 => ("MT6255", MtkDaProtocolHint.LegacyIoT),
        0x6256 => ("MT6256", MtkDaProtocolHint.LegacyIoT),
        0x625A => ("MT625A", MtkDaProtocolHint.LegacyIoT),
        0x6261 => ("MT6261/MT2503", MtkDaProtocolHint.LegacyIoT),
        0x6268 => ("MT6268", MtkDaProtocolHint.LegacyIoT),
        0x6270 => ("MT6270", MtkDaProtocolHint.LegacyIoT),
        0x6276 => ("MT6276", MtkDaProtocolHint.LegacyIoT),
        0x6280 => ("MT6280", MtkDaProtocolHint.LegacyIoT),
        0x6291 => ("MT6291", MtkDaProtocolHint.LegacyIoT),
        0x7682 => ("MT7682", MtkDaProtocolHint.LegacyIoT),
        0x7686 => ("MT7686", MtkDaProtocolHint.LegacyIoT),

        0x0279 => ("MT6797/MT6767", MtkDaProtocolHint.XFlash),
        0x0326 => ("MT6755/MT6750/M/T/S", MtkDaProtocolHint.XFlash),
        0x0507 => ("MT6759", MtkDaProtocolHint.XFlash),
        0x0551 => ("MT6757/MT6757D", MtkDaProtocolHint.XFlash),
        0x0562 => ("MT6799", MtkDaProtocolHint.XFlash),
        0x0601 => ("MT6750", MtkDaProtocolHint.XFlash),
        0x0633 => ("MT6570/MT8321", MtkDaProtocolHint.XFlash),
        0x0688 => ("MT6758", MtkDaProtocolHint.XFlash),
        0x0690 => ("MT6763", MtkDaProtocolHint.XFlash),
        0x0699 => ("MT6739/MT6731/MT8765", MtkDaProtocolHint.XFlash),
        0x0707 => ("MT6768/MT6769", MtkDaProtocolHint.XFlash),
        0x0717 => ("MT6761/MT6762/MT3369/MT8766B/MT8761/AC8259/AC8257", MtkDaProtocolHint.XFlash),
        0x0725 => ("MT6779", MtkDaProtocolHint.XFlash),
        0x0766 => ("MT6765/MT8768t", MtkDaProtocolHint.XFlash),
        0x0788 => ("MT6771/MT8385/MT8183/MT8666", MtkDaProtocolHint.XFlash),
        0x0813 => ("MT6785", MtkDaProtocolHint.XFlash),
        0x0816 => ("MT6885/MT6883/MT6889/MT6880/MT6890", MtkDaProtocolHint.XFlash),
        0x0886 => ("MT6873", MtkDaProtocolHint.XFlash),
        0x0908 => ("MT8696", MtkDaProtocolHint.XFlash),
        0x0930 => ("MT8195", MtkDaProtocolHint.XFlash),
        0x0950 => ("MT6891/MT6891Z/MT6893", MtkDaProtocolHint.XFlash),
        0x0959 => ("MT6877/MT6877V/MT8791N", MtkDaProtocolHint.XFlash),
        0x0989 => ("MT6833", MtkDaProtocolHint.XFlash),
        0x0992 => ("MT6880/MT6890", MtkDaProtocolHint.XFlash),
        0x0996 => ("MT6853", MtkDaProtocolHint.XFlash),
        0x1066 => ("MT6781", MtkDaProtocolHint.XFlash),
        0x8167 => ("MT8167/MT8516/MT8362", MtkDaProtocolHint.XFlash),
        0x8168 => ("MT8168/MT6357", MtkDaProtocolHint.XFlash),
        0x8512 => ("MT8512", MtkDaProtocolHint.XFlash),
        0x8518 => ("MT8518", MtkDaProtocolHint.XFlash),
        0x8695 => ("MT8695", MtkDaProtocolHint.XFlash),

        0x0907 => ("MT6983", MtkDaProtocolHint.Xml),
        0x1129 => ("MT6855", MtkDaProtocolHint.Xml),
        0x1172 => ("MT6895", MtkDaProtocolHint.Xml),
        0x1203 => ("MT6897", MtkDaProtocolHint.Xml),
        0x1208 => ("MT6789/MT8781V", MtkDaProtocolHint.Xml),
        0x1209 => ("MT6835V/ZA", MtkDaProtocolHint.Xml),
        0x1229 => ("MT6886", MtkDaProtocolHint.Xml),
        0x1236 => ("MT6989W", MtkDaProtocolHint.Xml),
        0x1296 => ("MT6985", MtkDaProtocolHint.Xml),
        0x1357 => ("MT6991", MtkDaProtocolHint.Xml),
        0x1375 => ("MT6878", MtkDaProtocolHint.Xml),
        0x1471 => ("MT6993", MtkDaProtocolHint.Xml),
        0x6899 => ("MT6899", MtkDaProtocolHint.Xml),

        0x1007 => ("MT6879", null),
        0x1529 => ("MT6995", null),
        0x1585 => ("MT6858", null),
        0x8188 => ("MT8188", null),

        0x0571 => ("MT0571", null),
        0x0598 => ("ELBRUS/MT0598", null),
        0x3967 => ("MT3967", null),
        0x5700 => ("MT5700", null),
        0x6588 => ("MT6588", null),
        _ => (null, null),
    };
}